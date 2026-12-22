<#
.SYNOPSIS
  Writes the admin UI's API types (src/admin-ui/src/api/generated.ts) from the admin API.
.DESCRIPTION
  Run it after changing a request or response record of the admin API, and commit the file. It starts the admin API in the
  test host (which needs Docker, as the backend tests do) and writes its OpenAPI document as TypeScript. The test it runs,
  ApiTypesTests, fails in CI when the file is out of date.
  Works in Windows PowerShell 5.1 and in pwsh on Linux and macOS.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

$env:UPDATE_API_TYPES = '1'
try {
    dotnet run -c Release --project tests/Fors.AdminApi.Tests -- -class 'Fors.AdminApi.Tests.ApiTypes.ApiTypesTests'
    if ($LASTEXITCODE -ne 0) { throw "The types were not written (exit $LASTEXITCODE)." }
} finally {
    Remove-Item Env:UPDATE_API_TYPES
}

git diff --stat -- src/admin-ui/src/api/generated.ts
