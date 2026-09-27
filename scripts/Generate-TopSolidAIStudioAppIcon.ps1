param(
    [string]$BrandingDirectory = (Join-Path $PSScriptRoot '..\TopSolid.Automation.AI.Studio\Assets\TopSolid\Branding'),
    [string]$PreviewPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sourcePath = Join-Path $BrandingDirectory 'TopSolidAIStudioLogo_Transparent_Blue.png'
$iconPath = Join-Path $BrandingDirectory 'TopSolidAIStudioAppIcon.ico'
if (-not (Test-Path -LiteralPath $sourcePath)) {
    throw "Blue app icon source was not found: $sourcePath"
}

$source = [System.Drawing.Bitmap]::FromFile($sourcePath)
try {
    # Crop to visible artwork and preserve a small transparent safety margin.
    $minX = $source.Width; $minY = $source.Height; $maxX = -1; $maxY = -1
    for ($y = 0; $y -lt $source.Height; $y += 2) {
        for ($x = 0; $x -lt $source.Width; $x += 2) {
            if ($source.GetPixel($x, $y).A -gt 16) {
                $minX = [Math]::Min($minX, $x); $maxX = [Math]::Max($maxX, $x)
                $minY = [Math]::Min($minY, $y); $maxY = [Math]::Max($maxY, $y)
            }
        }
    }
    if ($maxX -lt $minX -or $maxY -lt $minY) { throw "Logo source has no visible pixels." }
    $margin = [int][Math]::Round([Math]::Max($maxX - $minX + 1, $maxY - $minY + 1) * 0.025)
    $left = [Math]::Max(0, $minX - $margin); $top = [Math]::Max(0, $minY - $margin)
    $right = [Math]::Min($source.Width - 1, $maxX + $margin); $bottom = [Math]::Min($source.Height - 1, $maxY + $margin)
    $crop = [System.Drawing.Rectangle]::new($left, $top, $right - $left + 1, $bottom - $top + 1)
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
    $frames = [System.Collections.Generic.List[object]]::new()
    foreach ($size in $sizes) {
        $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $stream = [System.IO.MemoryStream]::new()
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $destination = [System.Drawing.Rectangle]::new(0, 0, $size, $size)
            $graphics.DrawImage($source, $destination, $crop, [System.Drawing.GraphicsUnit]::Pixel)
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $frames.Add([pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() })
        }
        finally {
            $stream.Dispose()
            $graphics.Dispose()
            $bitmap.Dispose()
        }
    }

    $directory = [System.IO.MemoryStream]::new()
    $writer = [System.IO.BinaryWriter]::new($directory, [System.Text.Encoding]::UTF8, $true)
    try {
        $writer.Write([UInt16]0) # Reserved
        $writer.Write([UInt16]1) # ICO resource type
        $writer.Write([UInt16]$frames.Count)
        $offset = 6 + (16 * $frames.Count)
        foreach ($frame in $frames) {
            $dimension = if ($frame.Size -eq 256) { [byte]0 } else { [byte]$frame.Size }
            $writer.Write($dimension)
            $writer.Write($dimension)
            $writer.Write([byte]0) # Palette entries
            $writer.Write([byte]0) # Reserved
            $writer.Write([UInt16]1) # Color planes
            $writer.Write([UInt16]32) # Bits per pixel
            $writer.Write([UInt32]$frame.Bytes.Length)
            $writer.Write([UInt32]$offset)
            $offset += $frame.Bytes.Length
        }
        foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
        $writer.Flush()
        [System.IO.File]::WriteAllBytes($iconPath, $directory.ToArray())
    }
    finally {
        $writer.Dispose()
        $directory.Dispose()
    }

    if ($PreviewPath) {
        $preview = [System.Drawing.Bitmap]::new(256, 256, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($preview)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.DrawImage($source, [System.Drawing.Rectangle]::new(0, 0, 256, 256), $crop, [System.Drawing.GraphicsUnit]::Pixel)
            $preview.Save($PreviewPath, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $graphics.Dispose()
            $preview.Dispose()
        }
    }
}
finally {
    $source.Dispose()
}

Write-Output "Generated $iconPath with $($sizes.Count) icon sizes."


