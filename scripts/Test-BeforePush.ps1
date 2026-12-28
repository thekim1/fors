<#
.SYNOPSIS
  Runs the checks of the Verify workflow locally, so a pull request is green on its first CI run.
.DESCRIPTION
  CI should run once per change (docs/local-development.md, "CI and Actions minutes"). This runs what CI runs:
  a Release build of the solution (warnings and unnecessary usings are errors), the tests without the Flaky ones, the
  .NET and npm vulnerability audits, the admin UI's lint, typecheck, tests and build, and the website. It also regenerates the deployment
  files that hold copies of others (the Portainer stack, the Kubernetes base) and fails when one was out of date, and checks
  the handbook against its rules and the admin UI's texts.
  -Quick   skips the backend tests (they need Docker and take a few minutes).
  -NoUi    skips the admin UI, e2e and website checks.
  Warns when the local .NET SDK is not the one CI uses: a different SDK reports different unnecessary usings.
  Works in Windows PowerShell 5.1 and in pwsh on Linux and macOS.
#>
[CmdletBinding()]
param([switch]$Quick, [switch]$NoUi)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Invoke-Step([string]$Name, [scriptblock]$Command) {
    Write-Output "== $Name"
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit $LASTEXITCODE)." }
}

$ciSdk = (Select-String -Path '.github/actions/toolchain/action.yml' -Pattern 'dotnet-version:\s*(\S+)').Matches[0].Groups[1].Value
$localSdk = (dotnet --version).Trim()
if ($localSdk -ne $ciSdk) {
    Write-Warning "Local .NET SDK $localSdk, CI uses $ciSdk. Install $ciSdk, or CI may flag usings this build accepts."
}

# First, because it takes a second: CI fails when a copy was not regenerated (for example after a change of app-roles.sql).
if (Get-Command sh -ErrorAction SilentlyContinue) {
    Invoke-Step 'Generated deployment files' {
        $hashes = { @('deploy/compose.portainer.yaml') + @(Get-ChildItem 'deploy/kubernetes' -Recurse -File | ForEach-Object { $_.FullName }) |
            Get-FileHash | ForEach-Object { "$($_.Hash) $($_.Path)" } }
        $before = & $hashes
        sh deploy/build-portainer-stack.sh | Out-Null
        if ($LASTEXITCODE -eq 0) { sh deploy/kubernetes/sync-config.sh | Out-Null }
        if ($LASTEXITCODE -eq 0) {
            $changed = @(Compare-Object $before (& $hashes) | ForEach-Object { ($_.InputObject -split ' ', 2)[1] } | Sort-Object -Unique)
            if ($changed.Count -gt 0) {
                Write-Output '  These were out of date and have been regenerated. Commit them and run this again:'
                $changed | ForEach-Object { Write-Output "  $_" }
                $global:LASTEXITCODE = 1
            }
        }
    }
} else {
    Write-Warning 'No sh here: the generated deployment files are not checked (deploy/build-portainer-stack.sh, deploy/kubernetes/sync-config.sh).'
}

$python = if ($env:OS -eq 'Windows_NT') { 'python' } else { 'python3' }
if (Get-Command $python -ErrorAction SilentlyContinue) {
    Invoke-Step 'Handbook' { & $python -I scripts/handbook/check.py }
    Invoke-Step 'Handbook scripts' { & $python -I scripts/handbook/test_handbook.py }
} else {
    Write-Warning "No $python here: the handbook is not checked (scripts/handbook/check.py)."
}

Invoke-Step 'Build (Release, like CI)' { dotnet build Fors.slnx -c Release --no-incremental --nologo -v:q }
if (-not $Quick) {
    Invoke-Step 'Backend tests (without Flaky)' {
        dotnet test --solution Fors.slnx -c Release --no-build --filter-not-trait 'Category=Flaky'
    }
}
Invoke-Step '.NET vulnerability audit' {
    $audit = dotnet list Fors.slnx package --vulnerable --include-transitive --format json | ConvertFrom-Json
    $vulnerable = @($audit.projects | ForEach-Object { $_.frameworks } | ForEach-Object { @($_.topLevelPackages) + @($_.transitivePackages) } |
        Where-Object { $_ -and $_.vulnerabilities })
    if ($vulnerable.Count -gt 0) { $vulnerable | ForEach-Object { Write-Output "  $($_.id) $($_.resolvedVersion)" }; $global:LASTEXITCODE = 1 }
}

if (-not $NoUi) {
    Push-Location 'src/admin-ui'
    try {
        Invoke-Step 'Admin UI install' { npm ci --no-audit --no-fund }
        Invoke-Step 'Admin UI lint' { npm run lint }
        Invoke-Step 'Admin UI typecheck' { npm run typecheck }
        Invoke-Step 'Admin UI tests' { npm test }
        Invoke-Step 'Admin UI build' { npm run build }
        Invoke-Step 'Admin UI audit' { npm audit --audit-level=low }
    } finally { Pop-Location }
    Push-Location 'tests/e2e'
    try {
        Invoke-Step 'Browser tests install' { npm ci --no-audit --no-fund }
        Invoke-Step 'Browser tests typecheck' { npx tsc --noEmit }
        Invoke-Step 'Browser tests audit' { npm audit --audit-level=low }
    } finally { Pop-Location }
    # The Website workflow: a broken link in docs/ or CHANGELOG.md, or something the site reads that has moved, fails the build.
    Push-Location 'site'
    try {
        Invoke-Step 'Website install' { npm ci --no-audit --no-fund }
        Invoke-Step 'Website audit' { npm audit --audit-level=low }
        Invoke-Step 'Website build' { npm run build }
    } finally { Pop-Location }
}

Write-Output 'All checks passed. Push once you are done with the change: every push to a ready pull request runs CI.'
