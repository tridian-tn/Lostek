<#
.SYNOPSIS
    Draws assets/lostek.ico: an orange rounded square with a white L, at the sizes Windows asks for.

.DESCRIPTION
    A placeholder mark until there's a proper one. Each size is drawn separately rather than scaled
    down from the largest, so the small ones stay crisp, and stored as a PNG inside the .ico.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$out = Join-Path (Split-Path -Parent $PSScriptRoot) 'assets/lostek.ico'
New-Item -ItemType Directory -Path (Split-Path -Parent $out) -Force | Out-Null

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

# The 256 image as a PNG, the rest as the classic bitmap entry (a BITMAPINFOHEADER, 32-bit pixels
# bottom-up, then an all-clear AND mask). Some Windows tools still can't read small PNG entries.
function Get-IconImage([System.Drawing.Bitmap]$bitmap) {
    $size = $bitmap.Width
    if ($size -ge 256) {
        $png = New-Object System.IO.MemoryStream
        $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$png.ToArray()
    }

    $data = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($data)
    $w.Write([uint32]40); $w.Write([int32]$size); $w.Write([int32]($size * 2))
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]0)
    $w.Write([uint32]0); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
    for ($y = $size - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $size; $x++) {
            $c = $bitmap.GetPixel($x, $y)
            $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A)
        }
    }
    $maskRow = [Math]::Ceiling($size / 32) * 4
    $w.Write((New-Object byte[] ($maskRow * $size)))
    $w.Flush()
    return ,$data.ToArray()
}

$images = foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = [Math]::Max(0.5, $size / 32)
    $body = New-RoundedRect $inset $inset ($size - 2 * $inset) ($size - 2 * $inset) ($size * 0.22)
    $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(232, 118, 43))), $body)

    # The L as two bars rather than a font glyph, so it looks the same on every machine.
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $stroke = [Math]::Max(2, [Math]::Round($size * 0.16))
    $left = [Math]::Round($size * 0.32)
    $top = [Math]::Round($size * 0.2)
    $bottom = [Math]::Round($size * 0.8)
    $right = [Math]::Round($size * 0.72)
    $g.FillRectangle($white, $left, $top, $stroke, $bottom - $top)
    $g.FillRectangle($white, $left, $bottom - $stroke, $right - $left, $stroke)
    $g.Dispose()

    [pscustomobject]@{ Size = $size; Bytes = [byte[]](Get-IconImage $bitmap) }
    $bitmap.Dispose()
}

# ICONDIR, then one ICONDIRENTRY per image, then the PNGs. A 256 size is written as 0.
$stream = [System.IO.File]::Create($out)
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$image.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $writer.Write($image.Bytes) }
$writer.Dispose()

Write-Host "Wrote $out"
