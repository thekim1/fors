#!/usr/bin/env bash
# Builds the service images that the tests with Docker use, as fors/<name>:latest in the local Docker. Needs the .NET SDK
# and Node.
#
#   deploy/tests/build-images.sh [name ...]     # gateway adminapi migrations dataapi fake-llm; all without names
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
[ $# -gt 0 ] || set -- gateway adminapi migrations dataapi fake-llm
for name; do
  extra=()
  case "$name" in
    gateway) project=Gateway ;;
    adminapi) project=AdminApi; extra=(-p:PublishAdminUi=true); (cd src/admin-ui && npm ci && npm run build) ;;
    migrations) project=MigrationService ;;
    dataapi) project=DataApi ;;
    fake-llm) project=FakeLlm ;;
    *) echo "error: no image is called $name" >&2; exit 1 ;;
  esac
  dotnet publish "src/Fors.$project" -c Release -t:PublishContainer --os linux --arch x64 --nologo "${extra[@]}"
done
