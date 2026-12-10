$ErrorActionPreference = 'Stop'

$projectPath = Join-Path $PSScriptRoot 'VibeSee.csproj'
$projectXml = [xml](Get-Content -LiteralPath $projectPath -Raw)
$versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Could not read the Version property from $projectPath."
}

$version = $versionNode.InnerText.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw "The project version '$version' is not a valid installer version."
}

$publishDir = Join-Path $PSScriptRoot 'publish-standalone'
$installerOutputDir = Join-Path $PSScriptRoot 'installer-output'
New-Item -ItemType Directory -Path $publishDir, $installerOutputDir -Force | Out-Null

$isccCandidates = @(
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
$isccPath = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($isccPath)) {
    throw 'ISCC.exe was not found. Install Inno Setup 6 and retry.'
}

Write-Host "Publishing VibeSee $version for win-x64..."
& dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$applicationPath = Join-Path $publishDir 'VibeSee.exe'
if (-not (Test-Path $applicationPath)) {
    throw "Publish succeeded but the expected executable was not created: $applicationPath"
}

Write-Host "Building the $version installer..."
& $isccPath "/DMyAppVersion=$version" (Join-Path $PSScriptRoot 'installer\VibeSee.iss')
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $installerOutputDir "VibeSee-Setup-$version.exe"
if (-not (Test-Path $installerPath)) {
    throw "Installer compilation completed but the expected file was not created: $installerPath"
}

Write-Host "Release artifacts are ready:"
Write-Host "  $applicationPath"
Write-Host "  $installerPath"
