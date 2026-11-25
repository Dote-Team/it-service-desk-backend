# Builds a release package of the API and the idempotent database script.
# Usage (from the repository root):  powershell -ExecutionPolicy Bypass -File deploy\publish.ps1
param(
    [string]$Output = "deploy\out"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# The output's api folder is deleted below: resolve the path (".." included) and refuse anything outside deploy\out
# (so tracked files such as deploy\sql\migrations.sql are never overwritten) or reached through a link or junction.
$allowedRoot = [System.IO.Path]::GetFullPath((Join-Path $root "deploy\out")).TrimEnd('\')
$outputFull = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($root, $Output)).TrimEnd('\')
if (-not ($outputFull.Equals($allowedRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
          $outputFull.StartsWith($allowedRoot + '\', [System.StringComparison]::OrdinalIgnoreCase))) {
    throw "Refusing to use '$outputFull' as the output folder: it must be '$allowedRoot' or a folder inside it."
}
$apiOut = Join-Path $outputFull "api"
foreach ($dir in @((Join-Path $root "deploy"), $allowedRoot, $outputFull, $apiOut)) {
    if ((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to use '$dir': it is a link or junction."
    }
}

Write-Host "1/2 Publishing the API to $apiOut ..."
if (Test-Path -LiteralPath $apiOut) { Remove-Item -LiteralPath $apiOut -Recurse -Force }
dotnet publish src\ServiceDesk.Api -c Release -o "$apiOut" --nologo
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }
# Development settings must never reach the server.
Remove-Item -LiteralPath (Join-Path $apiOut "appsettings.Development.json") -ErrorAction SilentlyContinue

Write-Host "2/2 Generating the idempotent migration script..."
dotnet ef migrations script --idempotent -p src\ServiceDesk.Infrastructure -s src\ServiceDesk.Api -o (Join-Path $outputFull "migrations.sql")
if ($LASTEXITCODE -ne 0) { throw "Migration script generation failed." }

Write-Host "Done. Copy '$apiOut' to the server and run '$(Join-Path $outputFull "migrations.sql")' on the database (see deploy\README.md)."
