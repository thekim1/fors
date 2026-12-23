# Build and release

For those who develop Fors. You need none of this to install it: [Production setup](production-setup.md) uses the
images of a release.

## Make a release

Pushing a tag `vX.Y.Z` runs `.github/workflows/release.yml`, which builds with `-p:Version=X.Y.Z` from the tag
(`<Version>` in `Directory.Build.props` stays the local placeholder). Before tagging, move the CHANGELOG's *Unreleased*
notes under `## X.Y.Z - date`, which become the release notes. Also run the performance regression guard
(`dotnet run -c Release --project benchmarks/Fors.Benchmarks -- check`, about a minute, needs Docker); it
fails when a request allocates 20 % more or makes another Postgres statement or Redis call
([details](performance.md#regression-guard-check)). The workflow:

1. runs the full verify workflow (build, tests, UI, audits, SBOM, Compose validation) and the
   [browser tests](local-development.md#browser-tests);
2. pushes `ghcr.io/<owner>/<repo>/gateway`, `adminapi` (with the admin UI), `migrations`, `dataapi` and `fake-llm`
   (only for the trial stack) tagged `X.Y.Z` (linux/amd64);
3. builds the deploy bundle with `deploy/build-release-bundle.sh`, which pins the image defaults in
   `compose.prod.yaml` and `compose.portainer.yaml` to those digests (the optional `deploy/keycloak` is included as is,
   and so is `docs/`, the guides the scripts and Compose files name; the build fails when one of them is missing);
4. boots the bundle with `init-deployment.sh` and `compose.prod.yaml` (data profile included) as a smoke test, and the
   trial stack with `deploy/tests/trial-boot.sh`;
5. moves the images' `latest` tag to this version, so a release that fails a smoke test never becomes `latest` (a
   pre-release does not move it);
6. creates the GitHub release with `fors-X.Y.Z.tar.gz`, `compose.portainer.yaml`, `compose.trial.yaml`, the SPDX SBOM
   and `SHA256SUMS`. A tag with a suffix (`v1.0.0-rc.1`) becomes a pre-release.

```bash
git tag v0.2.0 && git push origin v0.2.0
```

A new package on GHCR is private when it is first pushed. Make it public in the package's settings on GitHub, or the
installation commands in the guides fail. `fake-llm` is new in 0.16.0: the smoke test does not notice, because the
workflow is signed in.

## Build the images yourself

Stop the exact local AppHost before backend builds. Generate from the AppHost, never
hand-edit the generated YAML:

```powershell
aspire stop --apphost src\Fors.AppHost\Fors.AppHost.csproj --non-interactive
aspire publish -o deploy\generated --non-interactive
Set-Location src\admin-ui
npm ci
npm run build
Set-Location ..\..
dotnet publish src\Fors.Gateway -c Release /t:PublishContainer --os linux --arch x64
dotnet publish src\Fors.AdminApi -c Release /t:PublishContainer --os linux --arch x64 /p:PublishAdminUi=true
dotnet publish src\Fors.MigrationService -c Release /t:PublishContainer --os linux --arch x64
dotnet publish src\Fors.DataApi -c Release /t:PublishContainer --os linux --arch x64   # optional Data API
```

`--os linux --arch x64` precompiles the images as in a release, so they start faster. Without it they work the same but start slower.

Locally built images are tagged with `<Version>` from `Directory.Build.props`. Push to the approved private registry and deploy
by immutable digest, not `latest`. .NET base and Postgres/Redis image digests are pinned (the .NET base digest in `Directory.Build.targets`).
Scan dependency/image reports and generate/review an SBOM per release (see upgrade guide).
No production `aspire prepare/deploy` secret-resolution file is required: this procedure
uses publish placeholders and operator-mounted secret files, not resolved `.env` secrets.

Always compose both files:
`docker compose -p fors-gateway -f deploy\generated\docker-compose.yaml -f deploy\compose.hardening.yaml config --quiet`.
Then run the same command with `up -d --wait --wait-timeout 180` instead of `config --quiet`.
Use host-native paths on Linux; the PowerShell examples are for the Windows build host.

## Compose files

`deploy/compose.prod.yaml` is the recommended, self-contained production file (hardened,
read-only, non-root, internal data network). The older route, `aspire publish -o deploy\generated`
plus `compose.hardening.yaml`, is what `.\deploy\Test-Deployment.ps1` verifies; it is kept in sync
with the new file.

The Aspire-generated alternative: generate Compose with
`aspire publish -o deploy\generated --non-interactive`.
**Never deploy the generated base alone**: use the mandatory hardening override and
operator-mounted secrets/certificates in [the runbook](runbook.md).
`.\deploy\Test-Deployment.ps1` builds and verifies an isolated production-shaped stack
with RAM-only test secrets and cleans up only its own resources.
