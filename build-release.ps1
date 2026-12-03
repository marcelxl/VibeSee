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

$certificate = Get-ChildItem -Path 'Cert:\CurrentUser\My' |
    Where-Object {
        $_.Subject -eq 'CN=VibeSee' -and
        $_.HasPrivateKey -and
        $_.NotAfter -gt (Get-Date) -and
        @($_.EnhancedKeyUsageList | Where-Object { $_.ObjectId.Value -eq '1.3.6.1.5.5.7.3.3' }).Count -gt 0
    } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if ($null -eq $certificate) {
    $certificate = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject 'CN=VibeSee' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -NotAfter (Get-Date).AddYears(3)
}

$sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$signToolCommand = Get-Command signtool.exe -ErrorAction SilentlyContinue
if ($null -ne $signToolCommand) {
    $signToolPath = $signToolCommand.Source
}
elseif (Test-Path $sdkBin) {
    $signToolPath = Get-ChildItem -Path $sdkBin -Filter signtool.exe -Recurse |
        Where-Object { $_.Directory.Name -eq 'x64' } |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
else {
    $signToolPath = $null
}

if ([string]::IsNullOrWhiteSpace($signToolPath) -or -not (Test-Path $signToolPath)) {
    throw 'signtool.exe was not found. Install the Windows SDK signing tools and retry.'
}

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

Write-Host 'Signing the application...'
& $signToolPath sign /fd SHA256 /sha1 $certificate.Thumbprint /s My /tr 'http://timestamp.digicert.com' /td SHA256 $applicationPath
if ($LASTEXITCODE -ne 0) {
    throw "Signing the application failed with exit code $LASTEXITCODE."
}

$previousVersion = $env:VIBESEE_APP_VERSION
try {
    $env:VIBESEE_APP_VERSION = $version
    Write-Host "Building the $version installer..."
    & $isccPath "/DAppVersion=$version" (Join-Path $PSScriptRoot 'installer\VibeSee.iss')
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
    }
}
finally {
    $env:VIBESEE_APP_VERSION = $previousVersion
}

$installerPath = Join-Path $installerOutputDir "VibeSee-Setup-$version.exe"
if (-not (Test-Path $installerPath)) {
    throw "Installer compilation completed but the expected file was not created: $installerPath"
}

Write-Host 'Signing the installer...'
& $signToolPath sign /fd SHA256 /sha1 $certificate.Thumbprint /s My /tr 'http://timestamp.digicert.com' /td SHA256 $installerPath
if ($LASTEXITCODE -ne 0) {
    throw "Signing the installer failed with exit code $LASTEXITCODE."
}

Write-Host "Signed release artifacts are ready:"
Write-Host "  $applicationPath"
Write-Host "  $installerPath"
