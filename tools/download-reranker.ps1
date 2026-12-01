# Downloads a local reranker (cross-encoder) for the smart features: it re-orders the closest knowledge-base articles
# found by the embedding model, reading the question and each article together (more accurate than vectors alone).
# Pinned revisions, every file's SHA-256 verified; nothing leaves the server afterwards. Both models are Apache-2.0.
#   small: cross-encoder/mmarco-mMiniLMv2-L12-H384-v1 (int8, 119 MB)  — fast
#   large: BAAI/bge-reranker-v2-m3 via onnx-community (int8, 571 MB)  — most accurate, slower
# Usage:  powershell -ExecutionPolicy Bypass -File tools\download-reranker.ps1 [-Model small|large|all] [-Root D:\ServiceDesk\models]
# Then point the API at the folder with  Ai__RerankerPath  (e.g. App_Data/models/reranker-mminilm).
param(
    [ValidateSet("small", "large", "all")][string]$Model = "large",
    [string]$Root = (Join-Path (Split-Path -Parent $PSScriptRoot) "src\ServiceDesk.Api\App_Data\models")
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# The tokenizer (XLM-R SentencePiece) is the same file for both models and the embedding model.
$tokenizer = @{ Remote = "sentencepiece.bpe.model"; Local = "sentencepiece.bpe.model"; Sha256 = "cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865" }

$models = @{
    small = @{
        Folder = "reranker-mminilm"
        Repo = "cross-encoder/mmarco-mMiniLMv2-L12-H384-v1"; Revision = "1427fd652930e4ba29e8149678df786c240d8825"
        Files = @(
            @{ Remote = "onnx/model_quint8_avx2.onnx"; Local = "model.onnx"; Sha256 = "6c2513767fb63d008a4377bef7a7a3555433d9436342bb53e35a3a72ffc52d4b" },
            $tokenizer)
    }
    large = @{
        Folder = "reranker-bge-m3"
        Repo = "onnx-community/bge-reranker-v2-m3-ONNX"; Revision = "6f5ff65298512715a1e669753bc754d2bc8f367b"
        Files = @(
            @{ Remote = "onnx/model_int8.onnx"; Local = "model.onnx"; Sha256 = "912fc1215c2dbff6499700534bd8d31253af01573861abbfc43afd1fab6cce5d" },
            # Not in the ONNX repo: taken from the original BAAI repository (same file as above).
            @{ Remote = "sentencepiece.bpe.model"; Local = "sentencepiece.bpe.model"; Sha256 = $tokenizer.Sha256
               Repo = "BAAI/bge-reranker-v2-m3"; Revision = "953dc6f6f85a1b2dbfca4c34a2796e7dde08d41e" })
    }
}

$selected = if ($Model -eq "all") { @("small", "large") } else { @($Model) }
foreach ($name in $selected) {
    $m = $models[$name]
    $destination = Join-Path $Root $m.Folder
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    foreach ($f in $m.Files) {
        $target = Join-Path $destination $f.Local
        if ((Test-Path $target) -and (Get-FileHash $target -Algorithm SHA256).Hash -eq $f.Sha256) {
            Write-Host "OK (already present): $($m.Folder)\$($f.Local)"
            continue
        }
        $repo = if ($f.Repo) { $f.Repo } else { $m.Repo }
        $revision = if ($f.Revision) { $f.Revision } else { $m.Revision }
        $url = "https://huggingface.co/$repo/resolve/$revision/$($f.Remote)"
        $partial = "$target.download"
        Write-Host "Downloading $repo/$($f.Remote) ..."
        if (Get-Command curl.exe -ErrorAction SilentlyContinue) {
            # Resumes an interrupted download (large files) and retries on network drops.
            & curl.exe -L --fail --silent --show-error --retry 10 --retry-all-errors --retry-delay 3 -C - -o $partial $url
            if ($LASTEXITCODE -ne 0) { throw "Download failed for $($f.Remote) (curl exit $LASTEXITCODE); run the script again to resume." }
        } else {
            Invoke-WebRequest -Uri $url -OutFile $partial -UseBasicParsing
        }
        $hash = (Get-FileHash $partial -Algorithm SHA256).Hash
        if ($hash -ne $f.Sha256) {
            Remove-Item $partial -Force
            throw "SHA-256 mismatch for $($f.Remote): got $hash, expected $($f.Sha256). Nothing was installed."
        }
        Move-Item $partial $target -Force
        Write-Host "OK (verified): $($m.Folder)\$($f.Local)"
    }
    Write-Host "Reranker ready in $destination"
}
