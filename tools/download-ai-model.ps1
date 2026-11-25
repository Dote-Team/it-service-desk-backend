# Downloads the local embedding model used by the smart features (multilingual-e5-small, MIT licence, ONNX int8)
# at a pinned revision and verifies every file's SHA-256. Run once per server; the data never leaves it afterwards.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\download-ai-model.ps1 [-Destination D:\ServiceDesk\models\multilingual-e5-small]
# Then point the API at the folder with  Ai__ModelPath  (development default: src\ServiceDesk.Api\App_Data\models\multilingual-e5-small).
param(
    [string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) "src\ServiceDesk.Api\App_Data\models\multilingual-e5-small")
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest is very slow with the progress bar on Windows PowerShell
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$revision = "761b726dd34fb83930e26aab4e9ac3899aa1fa78"   # Xenova/multilingual-e5-small
$files = @(
    @{ Remote = "onnx/model_quantized.onnx"; Local = "model.onnx";              Sha256 = "f80102d3f2a1229f387d3c81909990d8945513e347b0eab049f7de3c6f98c193" },
    @{ Remote = "sentencepiece.bpe.model";   Local = "sentencepiece.bpe.model"; Sha256 = "cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865" }
)

New-Item -ItemType Directory -Force -Path $Destination | Out-Null
foreach ($f in $files) {
    $target = Join-Path $Destination $f.Local
    if ((Test-Path $target) -and (Get-FileHash $target -Algorithm SHA256).Hash -eq $f.Sha256) {
        Write-Host "OK (already present): $($f.Local)"
        continue
    }
    $url = "https://huggingface.co/Xenova/multilingual-e5-small/resolve/$revision/$($f.Remote)"
    $partial = "$target.download"
    Write-Host "Downloading $($f.Remote) ..."
    Invoke-WebRequest -Uri $url -OutFile $partial -UseBasicParsing
    $hash = (Get-FileHash $partial -Algorithm SHA256).Hash
    if ($hash -ne $f.Sha256) {
        Remove-Item $partial -Force
        throw "SHA-256 mismatch for $($f.Remote): got $hash, expected $($f.Sha256). Nothing was installed."
    }
    Move-Item $partial $target -Force
    Write-Host "OK (verified): $($f.Local)"
}
Write-Host "Model ready in $Destination"
