#!/usr/bin/env bash
# Runs the browser tests against the trial stack (deploy/compose.trial.yaml) with a database of its own, and removes the
# stack afterwards. Needs Docker with Compose, and in this folder npm ci and npx playwright install chromium.
#
#   tests/e2e/run-on-trial-stack.sh [playwright arguments]     # all but the setup wizard; or, say, specs/keyForm.spec.ts
#   tests/e2e/run-on-trial-stack.sh --setup                    # the setup wizard, on a stack in setup mode
#
# Uses the local images fors/*:latest, or GATEWAY_IMAGE, ADMINAPI_IMAGE, MIGRATIONS_IMAGE and FAKELLM_IMAGE. Several can
# run at the same time, each with its own E2E_PROJECT and FORS_TRIAL_*_PORT.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
export FORS_TRIAL_ADMIN_PORT="${FORS_TRIAL_ADMIN_PORT:-28443}" FORS_TRIAL_GATEWAY_PORT="${FORS_TRIAL_GATEWAY_PORT:-28080}" FORS_TRIAL_LOGIN_PORT="${FORS_TRIAL_LOGIN_PORT:-28081}"
stack=(docker compose -p "${E2E_PROJECT:-fors-e2e-trial}" -f ../../deploy/compose.trial.yaml -f compose.e2e.yaml)
setup=""; if [ "${1:-}" = --setup ]; then setup=1; shift; stack+=(-f compose.setup.yaml); fi
trap '"${stack[@]}" down -v >/dev/null 2>&1 || true' EXIT
fail() { echo "error: $*" >&2; "${stack[@]}" ps -a >&2; "${stack[@]}" logs --no-color --tail 40 migrations gateway adminapi keycloak >&2; exit 1; }
"${stack[@]}" up -d --wait --wait-timeout 300 >/dev/null 2>&1 || fail "the stack did not start"

# The trial stack's passwords are published in its file. No pause between admin requests: compose.e2e.yaml raises the limit.
export ADMIN_UI_URL="https://localhost:$FORS_TRIAL_ADMIN_PORT" E2E_PASSWORD=fors-trial E2E_ADMIN_PAUSE_MS=0
if [ -n "$setup" ]; then
  code=""
  for _ in $(seq 15); do
    code="$("${stack[@]}" logs --no-color adminapi | sed -n 's/.*Setup code: \([0-9A-Z-]*\).*/\1/p' | tail -n 1)"
    [ -n "$code" ] && break; sleep 2
  done
  # Without setup mode the tests are skipped, which would look like a pass.
  [ -n "$code" ] || fail "the admin API is not in setup mode"
  export E2E_SETUP_CODE="$code" E2E_OIDC_AUTHORITY="http://keycloak:$FORS_TRIAL_LOGIN_PORT/realms/fors" E2E_OIDC_CLIENT_SECRET=fors-trial E2E_LOCAL_HOST=keycloak
  set -- specs/setup.spec.ts "$@"
fi
npx playwright test "$@" || { status=$?; "${stack[@]}" logs --no-color --tail 40 gateway adminapi >&2; exit "$status"; }
