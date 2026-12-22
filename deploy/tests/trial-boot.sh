#!/usr/bin/env bash
# Boots the trial stack (compose.trial.yaml) as a newcomer does and checks what docs/try-it.md promises: the demo key gets
# an answer from the fake LLM, gateway-admin signs in through Keycloak with the published password, the admin console
# reaches the gateway's operations address, and every port is bound to this computer only.
#
#   deploy/tests/trial-boot.sh [compose.trial.yaml]     # uses the local images fors/*:latest, or GATEWAY_IMAGE,
#                                                       # ADMINAPI_IMAGE, MIGRATIONS_IMAGE and FAKELLM_IMAGE;
#                                                       # needs Docker with Compose, curl and jq
set -euo pipefail
file="${1:-$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/compose.trial.yaml}"
work="$(mktemp -d)"
export FORS_TRIAL_ADMIN_PORT=27443 FORS_TRIAL_GATEWAY_PORT=27080 FORS_TRIAL_LOGIN_PORT=27081
admin="https://localhost:$FORS_TRIAL_ADMIN_PORT"; gateway="http://localhost:$FORS_TRIAL_GATEWAY_PORT"
stack=(docker compose -p fors-trial-boot -f "$file")
cleanup() { "${stack[@]}" down -v >/dev/null 2>&1 || true; rm -f "$work/jar" "$work/answer"; rmdir "$work"; }
trap cleanup EXIT
fail() { echo "error: $*" >&2; "${stack[@]}" ps -a >&2 || true; "${stack[@]}" logs --no-color --tail 40 migrations gateway adminapi keycloak >&2 || true; exit 1; }

open="$("${stack[@]}" config --format json | jq -r '[.services[].ports[]? | select(.host_ip != "127.0.0.1") | .published] | join(" ")')"
[ -z "$open" ] || fail "ports open to the network: $open"
"${stack[@]}" up -d --wait --wait-timeout 300 >/dev/null 2>&1 || fail "the stack did not start"
echo "ok: started, and every port is bound to 127.0.0.1"

key="$("${stack[@]}" config --format json | jq -r '.services.migrations.environment.Seed__DevKey')"
curl -fsS "$gateway/v1/chat/completions" -H "Authorization: Bearer $key" -H 'Content-Type: application/json' \
  -d '{"model":"fors/chat-standard","messages":[{"role":"user","content":"Hej"}]}' \
  | jq -e '.choices[0].message.content | length > 0' >/dev/null || fail "no answer with the demo key"
echo "ok: the demo key gets an answer"

browser() { curl -ksS -L -b "$work/jar" -c "$work/jar" "$@"; } # -k: the certificate is self-signed, as the guide says
form="$(browser "$admin/bff/login" | grep -o 'action="[^"]*"' | head -n 1 | sed 's/^action="//; s/"$//; s/&amp;/\&/g')" || true
[ -n "$form" ] || fail "no sign-in form from Keycloak"
browser -o "$work/answer" "$form" --data-urlencode username=gateway-admin --data-urlencode password=fors-trial
# With response_mode=form_post Keycloak answers with a form that the browser submits by itself.
if grep -qi 'name="code"' "$work/answer"; then
  field() { grep -oi "name=\"$1\" value=\"[^\"]*\"" "$work/answer" | sed 's/^.*value="//I; s/"$//'; }
  args=(); for name in code state iss session_state; do args+=(--data-urlencode "$name=$(field "$name")"); done
  browser -o /dev/null "$admin/signin-oidc" "${args[@]}"
fi
browser "$admin/bff/user" | jq -e '.isAuthenticated and (.roles | index("gateway-admin") != null)' >/dev/null || fail "gateway-admin did not get in"
echo "ok: gateway-admin signs in"

browser "$admin/api/ops/health" | jq -e . >/dev/null || fail "/api/ops/health did not answer"
# grep reads all of the logs (no -q): with pipefail, grep -q leaving early fails the pipeline through SIGPIPE.
if "${stack[@]}" logs --no-color adminapi | grep -F 'Gateway operations unavailable' >&2; then fail "the admin console does not reach the gateway"; fi
echo "ok: the admin console reaches the gateway"
