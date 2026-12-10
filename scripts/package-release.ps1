[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [string]$Version
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repositoryRoot 'release'
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory = Join-Path $repositoryRoot $OutputDirectory
}

$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$normalizedOutputDirectory = $OutputDirectory.TrimEnd([char[]]@('\', '/'))
$normalizedRepositoryRoot = $repositoryRoot.TrimEnd([char[]]@('\', '/'))
$projectPath = Join-Path $repositoryRoot 'VibeSee.csproj'
$installerScript = Join-Path $repositoryRoot 'installer\VibeSee.iss'
$applicationIcon = Join-Path $repositoryRoot 'Assets\VibeSee.ico'

if ([string]::Equals($normalizedOutputDirectory, $normalizedRepositoryRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
    [string]::Equals($normalizedOutputDirectory, (Join-Path $repositoryRoot 'publish-standalone'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'The output directory must not be the repository root or a project build directory.'
}

$runningApplication = Get-Process -Name 'VibeSee' -ErrorAction SilentlyContinue
if ($runningApplication) {
    throw 'Close all running VibeSee.exe instances before packaging.'
}

if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "Project file not found: $projectPath"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $projectXml = [xml](Get-Content -LiteralPath $projectPath -Raw)
    $versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "Could not read the project version from $projectPath."
    }

    $Version = $versionNode.InnerText.Trim()
}

$Version = $Version.Trim()
if ($Version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw "The project version '$Version' is not a valid release version."
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$workDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "VibeSee-package-$([guid]::NewGuid().ToString('N'))"
$publishDirectory = Join-Path $workDirectory 'publish-standalone'
$installerOutputDirectory = Join-Path $workDirectory 'installer-output'
$stagedInstallerDirectory = Join-Path $workDirectory 'installer'
$stagedAssetsDirectory = Join-Path $workDirectory 'Assets'

try {
    New-Item -ItemType Directory -Path $publishDirectory, $installerOutputDirectory, $stagedInstallerDirectory, $stagedAssetsDirectory -Force | Out-Null
    & (Join-Path $PSScriptRoot 'generate-installer-assets.ps1')

    Write-Host "Publishing VibeSee $Version for win-x64..."
    & dotnet publish $projectPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $publishDirectory
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $applicationPath = Join-Path $publishDirectory 'VibeSee.exe'
    if (-not (Test-Path -LiteralPath $applicationPath)) {
        throw "Publish succeeded but the expected executable was not created: $applicationPath"
    }

    Get-ChildItem -LiteralPath $publishDirectory -Filter '*.pdb' -File -Recurse |
        Remove-Item -Force
    if (Get-ChildItem -LiteralPath $publishDirectory -Filter '*.pdb' -File -Recurse) {
        throw "PDB files remain in the publish output directory: $publishDirectory"
    }

    $portableArchive = Join-Path $OutputDirectory "VibeSee-v$Version-win-x64.zip"
    if (Test-Path -LiteralPath $portableArchive) {
        Remove-Item -LiteralPath $portableArchive -Force
    }
    $portableDocuments = @('README.md', 'CHANGELOG.txt', 'LICENSE', 'PRIVACY.md', 'VIBECODING.md')
    $missingPortableDocuments = $portableDocuments |
        Where-Object { -not (Test-Path -LiteralPath (Join-Path $repositoryRoot $_)) }
    if ($missingPortableDocuments.Count -gt 0) {
        throw "Missing portable release document(s): $($missingPortableDocuments -join ', ')"
    }
    $portablePaths = @(
        (Join-Path $publishDirectory '*')
        $portableDocuments | ForEach-Object { Join-Path $repositoryRoot $_ }
    )
    Compress-Archive -Path $portablePaths -DestinationPath $portableArchive -CompressionLevel Optimal
    $archive = [System.IO.Compression.ZipFile]::OpenRead($portableArchive)
    try {
        if ($archive.Entries | Where-Object { $_.FullName.EndsWith('.pdb', [System.StringComparison]::OrdinalIgnoreCase) }) {
            throw "PDB files were found in the portable archive: $portableArchive"
        }
    }
    finally {
        $archive.Dispose()
    }
    Write-Host "Created portable archive: $portableArchive"

    $isccCommand = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    $isccPath = if ($null -ne $isccCommand) { $isccCommand.Source } else { $null }
    if ([string]::IsNullOrWhiteSpace($isccPath)) {
        $isccCandidates = @(
            'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
            'C:\Program Files\Inno Setup 6\ISCC.exe',
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        )
        $isccPath = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }

    if ([string]::IsNullOrWhiteSpace($isccPath)) {
        Write-Host 'ISCC.exe was not found; skipping installer creation.'
    }
    else {
        if (-not (Test-Path -LiteralPath $installerScript)) {
            throw "Inno Setup script not found: $installerScript"
        }
        if (-not (Test-Path -LiteralPath $applicationIcon)) {
            throw "Application icon not found: $applicationIcon"
        }

        Copy-Item -LiteralPath $installerScript -Destination (Join-Path $stagedInstallerDirectory 'VibeSee.iss')
        Copy-Item -LiteralPath (Join-Path $repositoryRoot 'installer\wizard-sidebar.bmp') -Destination $stagedInstallerDirectory
        Copy-Item -LiteralPath (Join-Path $repositoryRoot 'installer\wizard-small.bmp') -Destination $stagedInstallerDirectory
        Copy-Item -LiteralPath $applicationIcon -Destination (Join-Path $stagedAssetsDirectory 'VibeSee.ico')

        $installerPath = Join-Path $installerOutputDirectory "VibeSee-Setup-$Version.exe"
        Write-Host "Building the $Version Windows installer..."
        & $isccPath "/DMyAppVersion=$Version" (Join-Path $stagedInstallerDirectory 'VibeSee.iss')
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
        }

        if (-not (Test-Path -LiteralPath $installerPath)) {
            throw "Installer compilation completed but the expected file was not created: $installerPath"
        }

        $releaseInstaller = Join-Path $OutputDirectory (Split-Path -Leaf $installerPath)
        Copy-Item -LiteralPath $installerPath -Destination $releaseInstaller -Force
        Write-Host "Created installer: $releaseInstaller"
    }

    $msixPath = Join-Path $OutputDirectory "VibeSee-$Version-x64.msix"
    & (Join-Path $PSScriptRoot 'package-msix.ps1') `
        -PublishDirectory $publishDirectory `
        -OutputPath $msixPath

    $checksumPath = Join-Path $OutputDirectory 'SHA256SUMS.txt'
    $checksumLines = @(
        Get-ChildItem -LiteralPath $OutputDirectory -File |
            Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
            Sort-Object Name |
            ForEach-Object {
                $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                '{0}  {1}' -f $hash, $_.Name
            }
    )

    if ($checksumLines.Count -eq 0) {
        throw "No release artifacts were found in $OutputDirectory."
    }

    [System.IO.File]::WriteAllLines($checksumPath, [string[]]$checksumLines)
    Write-Host "Created checksums: $checksumPath"
}
finally {
    if (Test-Path -LiteralPath $workDirectory) {
        Remove-Item -LiteralPath $workDirectory -Recurse -Force
    }
}
