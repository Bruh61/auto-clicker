# Renders the application icon (multi-size .ico with PNG entries) using System.Drawing (Windows PowerShell 5.1).
# Usage: powershell -File build/make-icon.ps1 -Output src/AutoClicker.App/Assets/app.ico [-PreviewPng preview.png]
param(
    [Parameter(Mandatory = $true)][string]$Output,
    [string]$PreviewPng
)

Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)

    # Rounded square background
    $r = 56; $x = 8; $y = 8; $w = 240; $h = 240
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $r, $r, 180, 90)
    $path.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
    $path.AddArc($x + $w - $r, $y + $h - $r, $r, $r, 0, 90)
    $path.AddArc($x, $y + $h - $r, $r, $r, 90, 90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 8), (New-Object System.Drawing.PointF 0, 248), ([System.Drawing.Color]::FromArgb(255, 44, 47, 53)), ([System.Drawing.Color]::FromArgb(255, 16, 17, 20))
    $g.FillPath($bg, $path)
    $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 255, 122, 26)), 4
    $g.DrawPath($edge, $path)

    # Click rays (white) around the cursor tip
    $tipX = 104; $tipY = 84
    $ray = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(240, 245, 245, 245)), 15
    $ray.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $ray.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    foreach ($deg in @(195, 232, 270)) {
        $rad = $deg * [Math]::PI / 180
        $g.DrawLine($ray, [float]($tipX + [Math]::Cos($rad) * 30), [float]($tipY + [Math]::Sin($rad) * 30), [float]($tipX + [Math]::Cos($rad) * 56), [float]($tipY + [Math]::Sin($rad) * 56))
    }

    # Cursor arrow (orange gradient)
    $pts = @(
        (New-Object System.Drawing.PointF 104, 84),
        (New-Object System.Drawing.PointF 104, 214),
        (New-Object System.Drawing.PointF 136, 184),
        (New-Object System.Drawing.PointF 160, 232),
        (New-Object System.Drawing.PointF 186, 220),
        (New-Object System.Drawing.PointF 162, 172),
        (New-Object System.Drawing.PointF 206, 170)
    )
    $arrow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $arrow.AddPolygon([System.Drawing.PointF[]]$pts)
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 104, 84), (New-Object System.Drawing.PointF 190, 230), ([System.Drawing.Color]::FromArgb(255, 255, 160, 70)), ([System.Drawing.Color]::FromArgb(255, 235, 84, 20))
    $g.FillPath($fill, $arrow)
    $outline = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 20, 20, 22)), 7
    $outline.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($outline, $arrow)

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = @()
foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($PreviewPng -and $size -eq 256) { $bmp.Save($PreviewPng, [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $images += , @($size, $ms.ToArray())
}

$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $size = $img[0]; $data = $img[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
$bw.Flush()
$dir = Split-Path -Parent $Output
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
[System.IO.File]::WriteAllBytes((Resolve-Path -LiteralPath $dir).Path + "\" + (Split-Path -Leaf $Output), $out.ToArray())
"Wrote $Output ($($out.Length) bytes)"
