param(
    [string]$OutputPath = "$PSScriptRoot\..\assets\app.ico"
)

Add-Type -AssemblyName System.Drawing

$pngLogoPath = Join-Path $PSScriptRoot "..\assets\app.png"
if (-not (Test-Path $pngLogoPath)) {
    Write-Error "app.png bulunamadi: $pngLogoPath"
    exit 1
}

$srcLogo = [System.Drawing.Image]::FromFile($pngLogoPath)

function New-TransparentIconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $ratio = [Math]::Min([double]$size / $srcLogo.Width, [double]$size / $srcLogo.Height)
    $drawW = [float]($srcLogo.Width * $ratio)
    $drawH = [float]($srcLogo.Height * $ratio)
    $dx = [float](($size - $drawW) / 2.0)
    $dy = [float](($size - $drawH) / 2.0)
    $g.DrawImage($srcLogo, $dx, $dy, $drawW, $drawH)

    $g.Dispose()
    return $bmp
}

$sizes = @(256, 128, 64, 48, 32, 16)
$pngBuffers = @()

foreach ($s in $sizes) {
    $bmp = New-TransparentIconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBuffers += ,($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}

$srcLogo.Dispose()

$fs = [System.IO.File]::Create($OutputPath)
$bw = New-Object System.IO.BinaryWriter($fs)

$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $buf = $pngBuffers[$i]
    $dimByte = if ($s -ge 256) { [byte]0 } else { [byte]$s }
    $bw.Write($dimByte)
    $bw.Write($dimByte)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$buf.Length)
    $bw.Write([uint32]$offset)
    $offset += $buf.Length
}

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write($pngBuffers[$i])
}

$bw.Flush()
$bw.Close()
$fs.Close()
Write-Host "Pure transparent app.ico generated directly from app.png: $OutputPath"
