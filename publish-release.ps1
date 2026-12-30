param(
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csprojPath = Join-Path $root "src\ZaloWebView.csproj"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$projXml = Get-Content $csprojPath -Encoding UTF8
    $Version = ($projXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
}
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Could not resolve <Version> from $csprojPath"
}

$publishDir = Join-Path $root "dist\publish"
$releasesDir = Join-Path $root "releases"
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"

Write-Host "==> Target Release Version: v$Version"

if (-not (Test-Path $iscc)) {
    throw "Inno Setup 6 ISCC.exe not found at $iscc"
}

Write-Host "==> Cleaning previous build artifacts..."
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
New-Item -ItemType Directory -Force -Path $releasesDir | Out-Null

Write-Host "==> Publishing ZaloWebView (win-x64, self-contained single-file)..."
dotnet publish (Join-Path $root "src\ZaloWebView.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "==> Building Portable ZIP..."
$portableZip = Join-Path $releasesDir "ZaloWebView-Portable-$Version.zip"
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
Compress-Archive -Path "$publishDir\*" -DestinationPath $portableZip -CompressionLevel Optimal

Write-Host "==> Building Single-File Installer (Inno Setup)..."
& $iscc "/DMyAppVersion=$Version" (Join-Path $root "ZaloWebView-Setup.iss")
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE"
}

Write-Host "==> Generating SHA-256 Checksums..."
$checksumFile = Join-Path $releasesDir "CHECKSUMS.sha256.txt"
$setupExe = Join-Path $releasesDir "ZaloWebView-Setup-$Version.exe"
$lines = @()
foreach ($artifact in @($setupExe, $portableZip)) {
    $hash = (Get-FileHash -Path $artifact -Algorithm SHA256).Hash.ToLowerInvariant()
    $name = Split-Path -Leaf $artifact
    $lines += "$hash  $name"
}
Set-Content -Path $checksumFile -Value $lines -Encoding UTF8

Write-Host "==> Done! Release artifacts:"
Get-ChildItem $releasesDir | Select-Object Name, Length
