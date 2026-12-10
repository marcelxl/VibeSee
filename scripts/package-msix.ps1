[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$PublishDirectory,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [string]$ManifestPath,

    [string]$AssetsDirectory
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$PublishDirectory = [System.IO.Path]::GetFullPath($PublishDirectory)
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = Join-Path $repositoryRoot 'msix\AppxManifest.xml'
}
if ([string]::IsNullOrWhiteSpace($AssetsDirectory)) {
    $AssetsDirectory = Join-Path $repositoryRoot 'msix\Assets'
}

if (-not (Test-Path -LiteralPath $PublishDirectory -PathType Container)) {
    throw "Publish directory not found: $PublishDirectory"
}
if (-not (Test-Path -LiteralPath (Join-Path $PublishDirectory 'VibeSee.exe') -PathType Leaf)) {
    throw "Published executable not found in: $PublishDirectory"
}
if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "App manifest not found: $ManifestPath"
}
if (-not (Test-Path -LiteralPath $AssetsDirectory -PathType Container)) {
    throw "MSIX assets directory not found: $AssetsDirectory"
}

$requiredAssets = @('StoreLogo.png', 'Square44x44Logo.png', 'Square150x150Logo.png')
$missingAssets = $requiredAssets |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $AssetsDirectory $_) -PathType Leaf) }
if ($missingAssets.Count -gt 0) {
    throw "Missing MSIX asset(s): $($missingAssets -join ', ')"
}

$windowsKitsRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$makeAppxCandidate = if (Test-Path -LiteralPath $windowsKitsRoot -PathType Container) {
    Get-ChildItem -LiteralPath $windowsKitsRoot -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        ForEach-Object {
            $candidate = Join-Path $_.FullName 'x64\MakeAppx.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                [pscustomobject]@{
                    Path = $candidate
                    Version = [version]$_.Name
                }
            }
        } |
        Sort-Object -Property Version -Descending |
        Select-Object -First 1
}

if ($null -eq $makeAppxCandidate) {
    throw 'The latest Windows SDK MakeAppx.exe was not found under the Windows Kits x64 tools.'
}

$stagingDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "VibeSee-msix-$([guid]::NewGuid().ToString('N'))"
try {
    $stagedAssetsDirectory = Join-Path $stagingDirectory 'Assets'
    New-Item -ItemType Directory -Path $stagedAssetsDirectory -Force | Out-Null

    Get-ChildItem -LiteralPath $PublishDirectory -Force |
        Copy-Item -Destination $stagingDirectory -Recurse -Force
    Copy-Item -LiteralPath $ManifestPath -Destination (Join-Path $stagingDirectory 'AppxManifest.xml') -Force
    Get-ChildItem -LiteralPath $AssetsDirectory -File -Filter '*.png' -Force |
        Copy-Item -Destination $stagedAssetsDirectory -Force

    $outputDirectory = Split-Path -Parent $OutputPath
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
    if (Test-Path -LiteralPath $OutputPath) {
        Remove-Item -LiteralPath $OutputPath -Force
    }

    Write-Host "Packaging unsigned MSIX with $($makeAppxCandidate.Path)..."
    & $makeAppxCandidate.Path pack /d $stagingDirectory /p $OutputPath /o
    if ($LASTEXITCODE -ne 0) {
        throw "MakeAppx.exe failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $OutputPath -PathType Leaf)) {
        throw "MakeAppx.exe completed without creating: $OutputPath"
    }

    Write-Host "Created unsigned MSIX: $OutputPath"
}
finally {
    if (Test-Path -LiteralPath $stagingDirectory) {
        Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
    }
}
