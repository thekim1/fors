#!/usr/bin/env bash
# Shared helpers for run.sh and scale.sh (sourced, not executed).
REPO="$(cd ../.. && pwd)"
PEPPER="compare-only-pepper-0123456789abcdef0123456789abcdef"
COMPOSE=(docker compose)

# One CPU layout for run.sh, scale.sh and latency.sh, so their numbers can be compared. This machine has 8 cores /
# 16 hardware threads (siblings 2k/2k+1); every component gets whole physical cores of its own:
#   fake LLM 0-3, load generator (k6, stream probe) 4-7, application 8-11, Postgres 12-13, Redis 14-15.
# The fake LLM and the load generator get as many threads as the application, so they stay below their limit when the
# application is at its peak; report.py and scale_report.py show how busy each one was.
export FAKE_CPUS="${FAKE_CPUS:-0-3}" K6_CPUS="${K6_CPUS:-4-7}" APP_CPUS="${APP_CPUS:-8-11}"
export PG_CPUS="${PG_CPUS:-12-13}" REDIS_CPUS="${REDIS_CPUS:-14-15}"
results_dir() { mkdir -p "$1" && chmod a+rwx "$1"; } # k6 and the probe write there as another user
results_dir results

log() { printf '\n== %s\n' "$*"; }

wait_http() { # url, expected-pattern-of-status
  for _ in $(seq 1 120); do
    code=$(curl -s -o /dev/null -w '%{http_code}' "$1" || true)
    [[ "$code" =~ $2 ]] && return 0
    sleep 2
  done
  echo "Timed out waiting for $1" >&2
  return 1
}

# Cumulative CPU time (ns) and current memory (bytes) of one container, from the Docker API.
container_stats() {
  local id
  id=$("${COMPOSE[@]}" ps -q "$1")
  curl -s --unix-socket /var/run/docker.sock "http://localhost/containers/$id/stats?stream=false&one-shot=true" |
    python3 -c 'import json,sys; s=json.load(sys.stdin); print(s["cpu_stats"]["cpu_usage"]["total_usage"], s["memory_stats"].get("usage", 0))'
}

# Rows the platform has stored per message so far: the gateway's usage records, Bifrost's request logs. Bifrost drops a
# log entry when its write queue is full (plugins/logging/writer.go), so rows per request show whether all were logged.
records_of() { case "$1" in fors) echo 'SELECT count(*) FROM "UsageRecords"' ;; bifrost) echo 'SELECT count(*) FROM logs' ;; esac; }
stored_records() {
  local q; q=$(records_of "$1"); [[ -n "$q" ]] || return 1
  read -r svc db < <(db_of "$1")
  "${COMPOSE[@]}" exec -T "$svc" psql -U postgres -d "$db" -tAc "$q"
}

# Postgres statements and Redis commands executed so far (everything: request path and background work).
db_of() { case "$1" in fors) echo "fors-db gatewaydb" ;; eneo) echo "eneo-db eneo" ;; bifrost) echo "bifrost-db bifrost" ;; esac; }
redis_of() { case "$1" in fors) echo fors-redis ;; eneo) echo eneo-redis ;; esac; } # Bifrost has no Redis: reported as null
pg_calls() {
  read -r svc db < <(db_of "$1")
  "${COMPOSE[@]}" exec -T "$svc" psql -U postgres -d "$db" -tAc \
    "SELECT coalesce(sum(calls), 0) FROM pg_stat_statements WHERE query NOT ILIKE '%pg_stat_statements%'"
}
redis_calls() {
  [[ -n "$(redis_of "$1")" ]] || return 1
  "${COMPOSE[@]}" exec -T "$(redis_of "$1")" redis-cli INFO stats | tr -d '\r' | awk -F: '/^total_commands_processed/ {print $2}'
}

services_for() {
  case "$1" in
    fors) echo "fors-gateway $(for i in $(seq 2 "${REPLICAS:-1}"); do printf 'fors-gateway-%s ' "$i"; done)fors-db fors-redis fake-llm" ;;
    eneo) echo "eneo-backend eneo-worker eneo-db eneo-redis fake-llm" ;;
    bifrost) echo "bifrost bifrost-db fake-llm" ;;
    fake) echo "fake-llm" ;;
  esac
}

k6() { # target stream vus duration out
  "${COMPOSE[@]}" --profile tools run --rm -e TARGET="$1" -e STREAM="$2" -e VUS="$3" -e PROMPT_KB="${PROMPT_KB:-0}" -e DURATION="$4" -e OUT="$5" -e KEY="${KEY:-}" -e NO_REUSE="${NO_REUSE:-false}" -e FORS_TARGETS="${FORS_TARGETS:-}" \
    -e ENEO_ASSISTANT="${ENEO_ASSISTANT:-}" -e ENEO_KEY="${ENEO_KEY:-}" -e BIFROST_MODEL="${BIFROST_MODEL:-fake-chat}" \
    k6 run -q /scripts/chat.js 2>&1 | grep -vE '^\s*$|level=warn' || true
}

# The virtual key in bifrost/config.json (prefix sk-bf-, plugins/governance/main.go).
BIFROST_KEY="sk-bf-compare-0123456789abcdef"

start_platform() {
  "${COMPOSE[@]}" --profile fors --profile eneo --profile bifrost down -v --remove-orphans >/dev/null 2>&1 || true
  case "$1" in
    fake)
      "${COMPOSE[@]}" up -d fake-llm >/dev/null
      wait_http http://127.0.0.1:18090/ '^200$'
      ;;
    fors)
      "${COMPOSE[@]}" --profile fors up -d --wait fors-db fors-redis fake-llm >/dev/null
      "${COMPOSE[@]}" exec -T fors-db psql -U postgres -d gatewaydb -qc "CREATE EXTENSION IF NOT EXISTS pg_stat_statements" >/dev/null
      # Postgres is healthy inside Docker a moment before the host port forwards connections: retry the seed.
      KEY=""
      for attempt in 1 2 3 4 5; do
        KEY=$(dotnet run -c Release --project "$REPO/benchmarks/Fors.Benchmarks" -- compare-seed \
          "Host=127.0.0.1;Port=15432;Database=gatewaydb;Username=postgres;Password=postgres" "$PEPPER" http://fake-llm:8080/v1 \
          2>results/seed-error.log | tail -1) || true
        [[ "$KEY" == fors-sk-* ]] && break
        sleep 3
      done
      [[ "$KEY" == fors-sk-* ]] || { echo "Seeding the gateway database failed:" >&2; tail -20 results/seed-error.log >&2; exit 1; }
      "${COMPOSE[@]}" --profile fors up -d fors-gateway >/dev/null
      wait_http http://127.0.0.1:18080/v1/models '^401$' # up: answers, but wants a key
      ;;
    eneo)
      "${COMPOSE[@]}" --profile eneo up -d >/dev/null
      "${COMPOSE[@]}" --profile eneo up -d --wait eneo-db >/dev/null
      "${COMPOSE[@]}" exec -T eneo-db psql -U postgres -d eneo -qc "CREATE EXTENSION IF NOT EXISTS pg_stat_statements" >/dev/null
      # Migrations and seeding run before gunicorn binds the port, so any HTTP answer means ready.
      wait_http http://127.0.0.1:18000/api/v1/ '^[2-5][0-9][0-9]$'
      "${COMPOSE[@]}" --profile eneo up -d --wait eneo-worker >/dev/null
      # ENEO_AUTH=apikey: messages go through a service API key, like an external application (see README.md).
      ENEO_ASSISTANT="" ENEO_KEY=""
      if [[ ${ENEO_AUTH:-user} == apikey ]]; then
        read -r ENEO_ASSISTANT ENEO_KEY < <("${COMPOSE[@]}" exec -T eneo-backend python /bench/seed_api_key.py | tail -1)
        [[ "$ENEO_KEY" == sk_* ]] || { echo "Creating the eneo service API key failed" >&2; exit 1; }
      fi
      ;;
    bifrost)
      # bifrost/config.json seeds everything on first start (providers, virtual key, budgets, rate limit, prices).
      "${COMPOSE[@]}" --profile bifrost up -d --wait bifrost-db fake-llm >/dev/null
      "${COMPOSE[@]}" exec -T bifrost-db psql -U postgres -d bifrost -qc "CREATE EXTENSION IF NOT EXISTS pg_stat_statements" >/dev/null
      "${COMPOSE[@]}" --profile bifrost up -d bifrost >/dev/null
      wait_http http://127.0.0.1:18100/health '^200$'
      KEY="$BIFROST_KEY"
      if [[ ${BIFROST_CONFIG:-config.json} == config-bare.json ]]; then KEY=""; fi # no key store: a key would be refused
      ;;
  esac
}

# Runs one k6 scenario and stores CPU (per container), memory, Postgres statements and Redis commands next to the
# k6 summary: results/<out>.json and results/<out>.cpu.json. <out> may contain a subfolder.
measure() { # platform stream vus duration out
  local platform=$1 out=$5 s cpu mem first pg_before=0 pg_after=0 redis_before=0 redis_after=0 records_before records_after
  local -A before=() after=()
  results_dir "results/$(dirname "$out")"
  # Stored rows are counted outside the CPU and statement windows, so the count itself is never measured.
  records_before=$(stored_records "$platform" 2>/dev/null || true)
  for s in $(services_for "$platform"); do before[$s]=$(container_stats "$s" | cut -d' ' -f1); done
  # A failed probe (e.g. Postgres out of connections) must not abort the run: the count is then reported as null.
  if [[ $platform != fake ]]; then pg_before=$(pg_calls "$platform" || true); redis_before=$(redis_calls "$platform" || true); fi
  k6 "$platform" "$2" "$3" "$4" "$out"
  # Let background writers catch up so their statements are counted: the gateway's usage records (50 ms batches), Bifrost's
  # log batches (at most every 5 s, plugins/logging) and its counter dump to the config store (every 10 s, governance/tracker.go).
  if [[ $platform == bifrost ]]; then sleep 11; else sleep 3; fi
  if [[ $platform != fake ]]; then pg_after=$(pg_calls "$platform" || true); redis_after=$(redis_calls "$platform" || true); fi
  for s in $(services_for "$platform"); do after[$s]=$(container_stats "$s"); done
  records_after=$(stored_records "$platform" 2>/dev/null || true)
  {
    echo "{"
    first=1
    for s in $(services_for "$platform"); do
      read -r cpu mem <<< "${after[$s]}"
      [[ $first == 1 ]] || echo ","
      first=0
      printf '"%s": {"cpu_ns": %s, "memory_bytes": %s}' "$s" "$((cpu - before[$s]))" "$mem"
    done
    printf ', "pg_statements": %s, "redis_commands": %s, "records_stored": %s\n' "$(delta "$pg_before" "$pg_after" 0)" "$(delta "$redis_before" "$redis_after" 1)" "$(delta "$records_before" "$records_after" 0)"
    echo "}"
  } > "results/$out.cpu.json"
}

delta() { # before after correction → after-before-correction, or null if a probe failed
  if [[ "$1" =~ ^[0-9]+$ && "$2" =~ ^[0-9]+$ ]]; then echo $(($2 - $1 - $3)); else echo null; fi
}

warm_up() { # platform
  k6 "$1" false 8 "$WARMUP" "warmup-$1" >/dev/null
  k6 "$1" true 8 "$WARMUP" "warmup-$1" >/dev/null
  if [[ $1 == bifrost ]]; then sleep 11; fi # its warm-up log rows and counter dump land before the first scenario
}

stop_all() { "${COMPOSE[@]}" --profile fors --profile eneo --profile bifrost down -v --remove-orphans >/dev/null 2>&1 || true; }
