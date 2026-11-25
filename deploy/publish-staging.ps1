# Builds the staging package (Swagger on, sample lookups, localhost CORS) for a shared IIS host such as MonsterASP.NET.
# Usage (from the repository root):
#   powershell -ExecutionPolicy Bypass -File deploy\publish-staging.ps1 [-ConnectionString "<from the host's panel>"] [-IncludeAiModel]
# Output: deploy\out\staging\site (upload its contents), deploy\out\staging\servicedesk-staging.zip, and
# deploy\out\staging\secrets.json (JWT key + first admin password, generated once and reused; never commit it).
param(
    [string]$ConnectionString = "",
    # Copies the local AI model (~120 MB). Without it the smart features use the statistical fallback.
    [switch]$IncludeAiModel
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$outRoot = Join-Path $root "deploy\out\staging"
$site = Join-Path $outRoot "site"
$zip = Join-Path $outRoot "servicedesk-staging.zip"
$secretsFile = Join-Path $outRoot "secrets.json"
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
foreach ($dir in @((Join-Path $root "deploy\out"), $outRoot)) {
    if ((Get-Item -LiteralPath $dir -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to use '$dir': it is a link or junction."
    }
}

function New-Secret([int]$bytes) {
    $b = New-Object byte[] $bytes
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    return [Convert]::ToBase64String($b)
}

# Generated once: the admin account is created on the first start only, so its password must not change later.
if (Test-Path -LiteralPath $secretsFile) {
    $secrets = Get-Content -LiteralPath $secretsFile -Raw | ConvertFrom-Json
} else {
    $secrets = [pscustomobject]@{
        JwtSigningKey = New-Secret 48
        AdminPassword = ((New-Secret 15) -replace '[+/=]', 'x') + "Aa1!"
    }
    $secrets | ConvertTo-Json | Set-Content -LiteralPath $secretsFile -Encoding UTF8
}
# The general manager (view-only) account is seeded like admin; its password is generated once too.
if (-not $secrets.PSObject.Properties["GeneralManagerPassword"]) {
    $secrets | Add-Member -NotePropertyName GeneralManagerPassword -NotePropertyValue (((New-Secret 15) -replace '[+/=]', 'x') + "Aa1!")
    $secrets | ConvertTo-Json | Set-Content -LiteralPath $secretsFile -Encoding UTF8
}

Write-Host "1/2 Publishing to $site ..."
if (Test-Path -LiteralPath $site) { Remove-Item -LiteralPath $site -Recurse -Force }
dotnet publish src\ServiceDesk.Api -c Release -o "$site" --nologo
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }
Remove-Item -LiteralPath (Join-Path $site "appsettings.Development.json") -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $site "appsettings.Production.json") -ErrorAction SilentlyContinue
# IIS runs on Windows: drop the native libraries for Linux, macOS and mobile (~250 MB). Both win-x64 and win-x86
# stay, since a shared host may run the site in a 32-bit application pool.
Get-ChildItem -LiteralPath (Join-Path $site "runtimes") -Directory |
    Where-Object { $_.Name -notin @("win", "win-x64", "win-x86") } |
    Remove-Item -Recurse -Force

if ($IncludeAiModel) {
    $model = Join-Path $root "src\ServiceDesk.Api\App_Data\models\multilingual-e5-small"
    if (-not (Test-Path -LiteralPath (Join-Path $model "model.onnx"))) { throw "Model not found; run tools\download-ai-model.ps1 first." }
    $target = Join-Path $site "App_Data\models\multilingual-e5-small"
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item -Path (Join-Path $model "*") -Destination $target
}

# Settings for IIS: environment and secrets as process variables of the site (web.config is never served by IIS).
$webConfig = Join-Path $site "web.config"
[xml]$xml = Get-Content -LiteralPath $webConfig -Raw
$aspNetCore = $xml.SelectSingleNode("//aspNetCore")
$vars = $aspNetCore.SelectSingleNode("environmentVariables")
if (-not $vars) { $vars = $aspNetCore.AppendChild($xml.CreateElement("environmentVariables")) }
$values = [ordered]@{
    "ASPNETCORE_ENVIRONMENT"     = "Staging"
    "Jwt__SigningKey"            = $secrets.JwtSigningKey
    "Seed__AdminPassword"        = $secrets.AdminPassword
    "Seed__GeneralManagerPassword" = $secrets.GeneralManagerPassword
    "ConnectionStrings__Default" = $ConnectionString
}
foreach ($name in $values.Keys) {
    $node = $vars.SelectSingleNode("environmentVariable[@name='$name']")
    if (-not $node) {
        $node = $vars.AppendChild($xml.CreateElement("environmentVariable"))
        $node.SetAttribute("name", $name)
    }
    $node.SetAttribute("value", $values[$name])
}
$xml.Save($webConfig)

Write-Host "2/2 Zipping..."
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -Path (Join-Path $site "*") -DestinationPath $zip

Write-Host "Done. Upload '$zip' (or the contents of '$site') to the site's root folder."
if (-not $ConnectionString) {
    Write-Warning "ConnectionStrings__Default is empty in web.config: set it to the database from the host's panel, or the site refuses to start."
}
if ($ConnectionString -match '(?i)Encrypt\s*=\s*(False|No|Optional)') {
    Write-Warning "The connection string disables TLS (Encrypt=False): the database password and data cross the network in clear text. Use Encrypt=True if the host supports it."
}
Write-Host "Admin user: admin  (password in $secretsFile)"
