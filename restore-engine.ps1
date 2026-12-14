# Restore the optional local inference runtime for a fresh source checkout.
param([switch]$VulkanOnly)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path '.test','engine' | Out-Null
    function Get-VerifiedLlamaPackage([string]$variant, [string]$sha) {
        $file = "llama-b12977-bin-win-$variant-x64.zip"
        $zip = Join-Path '.test' $file
        $unpacked = Join-Path '.test' $variant
        curl.exe --fail --location --retry 2 -o $zip "https://github.com/ggml-org/llama.cpp/releases/download/b12977/$file"
        if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $sha) {
            throw "Could not verify $file"
        }
        Expand-Archive -LiteralPath $zip -DestinationPath $unpacked -Force
        Get-ChildItem -LiteralPath $unpacked -File | Where-Object Name -Match '^(ggml.*\.dll|llama-server(-impl\.dll|\.exe)|llama(-common)?\.dll|mtmd\.dll|libomp\.dll|LICENSE.*)$' | Copy-Item -Destination '.\engine' -Force
    }
    Get-VerifiedLlamaPackage 'vulkan' '7eb25d19b6279242eadcd6bca45a1ffb2660b7de7fe074014ae6e2dc739c511f'
    if (!$VulkanOnly) {
        Get-VerifiedLlamaPackage 'cuda-12.4' '0a95aeee1a1289fb88b982f40885d9a404a5d924d127c8f8b75e6242a24a9591'
    }
} finally {
    Pop-Location
}
