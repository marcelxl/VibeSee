[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$iconPath = Join-Path $repositoryRoot 'Assets\VibeSee.ico'
$logoPath = Join-Path $repositoryRoot 'Assets\VibeSeeLogo.png'
$installerDirectory = Join-Path $repositoryRoot 'installer'
$msixAssetsDirectory = Join-Path $repositoryRoot 'msix\Assets'
$sidebarPath = Join-Path $installerDirectory 'wizard-sidebar.bmp'
$smallImagePath = Join-Path $installerDirectory 'wizard-small.bmp'

if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
    throw "Application icon not found: $iconPath"
}

if (-not (Test-Path -LiteralPath $logoPath -PathType Leaf)) {
    throw "Application logo not found: $logoPath"
}

New-Item -ItemType Directory -Path $installerDirectory, $msixAssetsDirectory -Force | Out-Null

function Get-Color {
    param([string]$HtmlColor)

    return [System.Drawing.ColorTranslator]::FromHtml($HtmlColor)
}

function Draw-VerticalGradient {
    param(
        [System.Drawing.Graphics]$Graphics,
        [System.Drawing.Rectangle]$Bounds,
        [System.Drawing.Color]$StartColor,
        [System.Drawing.Color]$EndColor
    )

    $span = [Math]::Max(1, $Bounds.Height - 1)
    for ($row = 0; $row -lt $Bounds.Height; $row++) {
        $ratio = $row / $span
        $color = [System.Drawing.Color]::FromArgb(
            [int]($StartColor.A + (($EndColor.A - $StartColor.A) * $ratio)),
            [int]($StartColor.R + (($EndColor.R - $StartColor.R) * $ratio)),
            [int]($StartColor.G + (($EndColor.G - $StartColor.G) * $ratio)),
            [int]($StartColor.B + (($EndColor.B - $StartColor.B) * $ratio))
        )

        $brush = [System.Drawing.SolidBrush]::new($color)
        try {
            $Graphics.FillRectangle($brush, $Bounds.Left, $Bounds.Top + $row, $Bounds.Width, 1)
        }
        finally {
            $brush.Dispose()
        }
    }
}

function Draw-CrispIcon {
    param(
        [System.Drawing.Bitmap]$TargetBitmap,
        [string]$SourcePath,
        [int]$Left,
        [int]$Top,
        [int]$Size
    )

    $sourceBitmap = $null
    $graphics = $null

    try {
        $sourceBitmap = [System.Drawing.Bitmap]::new($SourcePath)
        $graphics = [System.Drawing.Graphics]::FromImage($TargetBitmap)
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $destination = [System.Drawing.Rectangle]::new($Left, $Top, $Size, $Size)
        $graphics.DrawImage($sourceBitmap, $destination)
    }
    finally {
        if ($null -ne $graphics) { $graphics.Dispose() }
        if ($null -ne $sourceBitmap) { $sourceBitmap.Dispose() }
    }
}

function Save-SidebarImage {
    $bitmap = [System.Drawing.Bitmap]::new(164, 314, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = $null
    $titleFont = $null
    $subtitleFont = $null
    $titleBrush = $null
    $subtitleBrush = $null
    $accentBrush = $null
    $textFormat = $null

    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

        Draw-VerticalGradient `
            -Graphics $graphics `
            -Bounds ([System.Drawing.Rectangle]::new(0, 0, $bitmap.Width, $bitmap.Height)) `
            -StartColor (Get-Color '#1E2430') `
            -EndColor (Get-Color '#12161F')

        $accentBrush = [System.Drawing.SolidBrush]::new((Get-Color '#4C8BF5'))
        $graphics.FillRectangle($accentBrush, $bitmap.Width - 4, 0, 4, $bitmap.Height)

        $graphics.Dispose()
        $graphics = $null
        Draw-CrispIcon -TargetBitmap $bitmap -SourcePath $iconPath -Left 46 -Top 42 -Size 72

        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
        $titleFont = [System.Drawing.Font]::new('Segoe UI', 21, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $subtitleFont = [System.Drawing.Font]::new('Segoe UI', 11, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        $titleBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
        $subtitleBrush = [System.Drawing.SolidBrush]::new((Get-Color '#AAB4C3'))
        $textFormat = [System.Drawing.StringFormat]::new()
        $textFormat.Alignment = [System.Drawing.StringAlignment]::Center
        $textFormat.LineAlignment = [System.Drawing.StringAlignment]::Center

        $graphics.DrawString(
            'VibeSee',
            $titleFont,
            $titleBrush,
            [System.Drawing.RectangleF]::new(8, 145, 144, 34),
            $textFormat
        )
        $graphics.DrawString(
            'Fast Image Viewer',
            $subtitleFont,
            $subtitleBrush,
            [System.Drawing.RectangleF]::new(8, 183, 144, 24),
            $textFormat
        )

        $bitmap.Save($sidebarPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    }
    finally {
        if ($null -ne $textFormat) { $textFormat.Dispose() }
        if ($null -ne $subtitleBrush) { $subtitleBrush.Dispose() }
        if ($null -ne $titleBrush) { $titleBrush.Dispose() }
        if ($null -ne $accentBrush) { $accentBrush.Dispose() }
        if ($null -ne $subtitleFont) { $subtitleFont.Dispose() }
        if ($null -ne $titleFont) { $titleFont.Dispose() }
        if ($null -ne $graphics) { $graphics.Dispose() }
        $bitmap.Dispose()
    }
}

function Save-SmallImage {
    $bitmap = [System.Drawing.Bitmap]::new(55, 58, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = $null
    $backgroundBrush = $null

    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic

        $backgroundBrush = [System.Drawing.SolidBrush]::new((Get-Color '#F3F5F8'))
        $graphics.FillRectangle($backgroundBrush, 0, 0, $bitmap.Width, $bitmap.Height)

        $graphics.Dispose()
        $graphics = $null
        Draw-CrispIcon -TargetBitmap $bitmap -SourcePath $iconPath -Left 7 -Top 9 -Size 40

        $bitmap.Save($smallImagePath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    }
    finally {
        if ($null -ne $backgroundBrush) { $backgroundBrush.Dispose() }
        if ($null -ne $graphics) { $graphics.Dispose() }
        $bitmap.Dispose()
    }
}

function Save-SquareLogo {
    param(
        [string]$DestinationPath,
        [int]$Size
    )

    $sourceBitmap = $null
    $bitmap = $null
    $graphics = $null

    try {
        $sourceBitmap = [System.Drawing.Bitmap]::new($logoPath)
        $bitmap = [System.Drawing.Bitmap]::new($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.DrawImage($sourceBitmap, 0, 0, $Size, $Size)
        $bitmap.Save($DestinationPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        if ($null -ne $graphics) { $graphics.Dispose() }
        if ($null -ne $bitmap) { $bitmap.Dispose() }
        if ($null -ne $sourceBitmap) { $sourceBitmap.Dispose() }
    }
}

Save-SidebarImage
Save-SmallImage
Save-SquareLogo -DestinationPath (Join-Path $msixAssetsDirectory 'StoreLogo.png') -Size 50
Save-SquareLogo -DestinationPath (Join-Path $msixAssetsDirectory 'Square44x44Logo.png') -Size 44
Save-SquareLogo -DestinationPath (Join-Path $msixAssetsDirectory 'Square150x150Logo.png') -Size 150

Write-Host "Generated $sidebarPath"
Write-Host "Generated $smallImagePath"
Write-Host "Generated MSIX assets in $msixAssetsDirectory"
