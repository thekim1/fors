<#
.SYNOPSIS
  Starts compose.prod.yaml as an isolated, throw-away stack and checks what the other tests do not: the containers' hardening, the
  database roles and Redis rights, the admin UI under its content security policy, and backup and restore.
.DESCRIPTION
  Needs Docker, Node and the browser of tests/e2e. The secrets are made for the run and kept in memory. Runs on Windows (PowerShell 5.1 or pwsh) and on
  Linux, WSL included (pwsh).
  -SkipBuild   uses the local images fors/*:<version> as they are.
#>
param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = 'fors-proof-' + [Guid]::NewGuid().ToString('N').Substring(0, 10)
$volume = $project + '-memory'
# For openssl, curl and bash only; nothing is built with it.
$provisionImage = 'mcr.microsoft.com/dotnet/sdk:10.0.401-noble@sha256:e70cdb7f80b0348f5cb85f19a8f670fca061f033d57eed12fa003d58b0e06317'
function Check-Exit { if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE." } }
function Invoke-DataCheck([string]$Service, [string]$Check) {
    $id = docker @compose ps -q $Service
    Check-Exit
    Get-Content "$PSScriptRoot/tests/verify-data.sh" -Raw | docker exec -i $id sh -c "tr -d '\r' | sh -s -- $Check"
    Check-Exit
}
$compose = @('compose', '-p', $project, '-f', "$PSScriptRoot/compose.prod.yaml")
$composeConfigured = $false
$volumeCreated = $false
$folder = $null
$holder = $null
$archive = Join-Path ([IO.Path]::GetTempPath()) ($project + '.dump')
$imageTag = dotnet msbuild "$repo/src/Fors.Gateway/Fors.Gateway.csproj" -getProperty:ContainerImageTag -nologo
Check-Exit
try {
    if (-not $SkipBuild) {
        Push-Location "$repo/src/admin-ui"
        try { npm run build; Check-Exit } finally { Pop-Location }
        foreach ($service in @('Gateway', 'AdminApi', 'MigrationService')) {
            dotnet publish "$repo/src/Fors.$service/Fors.$service.csproj" -c Release /t:PublishContainer --os linux --arch x64 /p:PublishAdminUi=true -v q -nologo
            Check-Exit
        }
    }
    # The secrets are only ever in memory: on Linux in /dev/shm, on Windows in a tmpfs volume, whose path inside Docker Desktop can be
    # mounted from there (from WSL the same path would be a folder of the distribution).
    if ($IsLinux) {
        $folder = "/dev/shm/$project"
        New-Item -ItemType Directory $folder | Out-Null
        $mount = $folder
        $workspace = "type=bind,source=$folder,target=/workspace"
    } else {
        docker volume create --driver local --opt type=tmpfs --opt device=tmpfs --opt o=size=32m $volume | Out-Null
        Check-Exit
        $volumeCreated = $true
        $mount = docker volume inspect $volume --format '{{.Mountpoint}}'
        Check-Exit
        $workspace = "type=volume,source=$volume,target=/workspace"
    }
    $holder = docker run -d --mount $workspace --mount "type=bind,source=$PSScriptRoot/redis,target=/config,readonly" --entrypoint sleep $provisionImage infinity
    Check-Exit
    Get-Content "$PSScriptRoot/tests/provision.sh" -Raw | docker exec -i $holder sh -c "tr -d '\r' | sh"
    Check-Exit
    $env:FORS_CERTS_DIR = "$mount/certs"
    $env:FORS_SECRETS_DIR = "$mount/secrets"
    $env:FORS_INTEGRATION_MANIFESTS_DIR = "$mount/integration-manifests"
    $env:FORS_INTEGRATION_SECRETS_DIR = "$mount/integration-secrets"
    $env:FORS_OIDC_AUTHORITY = 'https://idp.example.invalid/realms/fors'
    $env:FORS_GATEWAY_PUBLIC_URL = 'https://localhost:18443'
    $env:FORS_GATEWAY_PORT = '18443'
    $env:FORS_ADMIN_PORT = '19443'
    $env:GATEWAY_IMAGE = docker image inspect "fors/gateway:$imageTag" --format '{{.Id}}'
    Check-Exit
    $env:ADMINAPI_IMAGE = docker image inspect "fors/adminapi:$imageTag" --format '{{.Id}}'
    Check-Exit
    $env:MIGRATIONS_IMAGE = docker image inspect "fors/migrations:$imageTag" --format '{{.Id}}'
    Check-Exit
    $composeConfigured = $true
    $model = docker @compose config --format json | ConvertFrom-Json
    Check-Exit
    if (@($model.services.psobject.Properties).Count -ne 5) { throw 'Unexpected production services.' }
    foreach ($name in @('postgres', 'redis')) {
        $service = $model.services.$name
        if ($service.ports -or $service.networks.psobject.Properties.Name -notcontains 'data') { throw 'Data service isolation failed.' }
    }
    if (-not $model.networks.data.internal) { throw 'Data network is not internal.' }
    foreach ($service in $model.services.psobject.Properties.Value) {
        if (-not $service.read_only -or $service.cap_drop -notcontains 'ALL') { throw 'Container hardening missing.' }
        if ($service.image -notmatch 'sha256:') { throw 'Images must use immutable digests.' }
    }
    docker @compose up -d --wait --wait-timeout 180
    if ($LASTEXITCODE -ne 0) {
        foreach ($name in @('postgres', 'redis', 'migrations', 'gateway', 'adminapi')) {
            $id = docker ps -aq --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=$name"
            if ($id) {
                $ErrorActionPreference = 'Continue'
                $lines = docker logs $id 2>&1
                $ErrorActionPreference = 'Stop'
                $lines | Where-Object { "$_" -match 'error|fatal|can.t|failed|denied|not permitted|not found' -and "$_" -notmatch 'STATEMENT:|DETAIL:|CONTEXT:' } |
                    ForEach-Object { Write-Output ("$name`: $_" -replace '[A-Fa-f0-9]{64,}', '[redacted]') }
            }
        }
        throw 'Production Compose startup failed.'
    }
    Check-Exit
    foreach ($name in @('postgres', 'redis')) { Invoke-DataCheck $name $name }
    foreach ($name in @('gateway', 'adminapi')) {
        $id = docker @compose ps -q $name
        $state = docker inspect $id --format '{{.State.Health.Status}}'
        Check-Exit
        if ($state -ne 'healthy') { throw "$name is not healthy." }
    }
    $net = $project + '_edge'
    $probe = 'curl -fsS --cacert /workspace/ca.pem https://adminapi:8443/ | grep -q ''id="app"''; curl -fsS --cacert /workspace/ca.pem https://adminapi:8443/settings | grep -q ''type="module"''; curl -fsS --cacert /workspace/ca.pem https://gateway:8443/health/ready | grep -q Healthy'
    $probe | docker run --rm -i --network $net --mount "$workspace,readonly" --entrypoint 'bash' $provisionImage -c "tr -d '\r' | bash -e"
    Check-Exit
    Push-Location $repo
    try { node "$PSScriptRoot/tests/spa-smoke.mjs" $holder; Check-Exit } finally { Pop-Location }
    # Into a new, empty database, as after losing the host: the backup alone has to be enough.
    Invoke-DataCheck postgres mark
    & "$PSScriptRoot/Backup-Database.ps1" -ComposeProject $project -Destination $archive
    docker @compose down --volumes | Out-Null
    Check-Exit
    docker @compose up -d --wait --wait-timeout 180 postgres | Out-Null
    Check-Exit
    & "$PSScriptRoot/Restore-Database.ps1" -ComposeProject $project -Backup $archive -ConfirmRestore
    docker @compose up -d --wait --wait-timeout 180 | Out-Null
    Check-Exit
    Invoke-DataCheck postgres marked
    Invoke-DataCheck postgres postgres
    Write-Output 'Hardened production Compose: five immutable, nonroot, read-only services; TLS/ACL/roles, readiness, SPA and restore into a new database verified.'
} finally {
    if ($composeConfigured) { docker @compose down --volumes --remove-orphans | Out-Null }
    # The services' users own the files in the folder: take them back, so this user can delete the folder.
    if ($folder -and $holder) { docker exec $holder chown -R "$(id -u):$(id -g)" /workspace }
    if ($holder) { docker rm -f $holder | Out-Null }
    if ($folder -and (Test-Path -LiteralPath $folder)) { Remove-Item -LiteralPath $folder -Recurse }
    if ($volumeCreated) { docker volume rm $volume | Out-Null }
    if (Test-Path $archive -PathType Leaf) { Remove-Item -LiteralPath $archive }
}
