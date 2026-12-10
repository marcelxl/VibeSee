[CmdletBinding()]
param()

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

$runningApplication = Get-Process -Name 'VibeSee' -ErrorAction SilentlyContinue
if ($runningApplication) {
    throw 'Close all running VibeSee.exe instances before building a release.'
}

$publishDir = Join-Path $PSScriptRoot 'publish-standalone'
$installerOutputDir = Join-Path $PSScriptRoot 'installer-output'
$releaseDir = Join-Path $PSScriptRoot "release\v$version"
New-Item -ItemType Directory -Path $publishDir, $installerOutputDir, $releaseDir -Force | Out-Null

$isccCandidates = @(
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
$isccPath = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($isccPath)) {
    throw 'ISCC.exe was not found. Install Inno Setup 6 and retry.'
}

& (Join-Path $PSScriptRoot 'scripts\generate-installer-assets.ps1')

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
if (-not (Test-Path -LiteralPath $applicationPath -PathType Leaf)) {
    throw "Publish succeeded but the expected executable was not created: $applicationPath"
}

Get-ChildItem -LiteralPath $publishDir -Filter '*.pdb' -File -Recurse |
    Remove-Item -Force

Write-Host "Building the $version installer..."
& $isccPath "/DMyAppVersion=$version" (Join-Path $PSScriptRoot 'installer\VibeSee.iss')
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $installerOutputDir "VibeSee-Setup-$version.exe"
if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Installer compilation completed but the expected file was not created: $installerPath"
}
$releaseInstallerPath = Join-Path $releaseDir (Split-Path -Leaf $installerPath)
Copy-Item -LiteralPath $installerPath -Destination $releaseInstallerPath -Force

$portableArchive = Join-Path $releaseDir "VibeSee-v$version-win-x64.zip"
if (Test-Path -LiteralPath $portableArchive) {
    Remove-Item -LiteralPath $portableArchive -Force
}
$portableDocuments = @('README.md', 'CHANGELOG.txt', 'LICENSE', 'PRIVACY.md', 'VIBECODING.md')
$missingPortableDocuments = $portableDocuments |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $PSScriptRoot $_)) }
if ($missingPortableDocuments.Count -gt 0) {
    throw "Missing portable release document(s): $($missingPortableDocuments -join ', ')"
}
$portablePaths = @(
    (Join-Path $publishDir '*')
    $portableDocuments | ForEach-Object { Join-Path $PSScriptRoot $_ }
)
Compress-Archive -Path $portablePaths -DestinationPath $portableArchive -CompressionLevel Optimal
Write-Host "Created portable archive: $portableArchive"

$msixPath = Join-Path $releaseDir "VibeSee-$version-x64.msix"
& (Join-Path $PSScriptRoot 'scripts\package-msix.ps1') `
    -PublishDirectory $publishDir `
    -OutputPath $msixPath

$releaseArtifacts = @($releaseInstallerPath, $portableArchive, $msixPath)
$checksumPath = Join-Path $releaseDir 'SHA256SUMS.txt'
$checksumLines = @(
    $releaseArtifacts |
        ForEach-Object {
            $hash = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()
            '{0}  {1}' -f $hash, (Split-Path -Leaf $_)
        }
)
[System.IO.File]::WriteAllLines($checksumPath, [string[]]$checksumLines)

Write-Host "Release artifacts are ready in $releaseDir"
Write-Host "  $releaseInstallerPath"
Write-Host "  $portableArchive"
Write-Host "  $msixPath"
Write-Host "  $checksumPath"
