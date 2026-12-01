# Draws app.ico: a gold-ringed magnifying glass with dark glass and an amber plus, in the Ready Launcher colors.
# Each size is drawn on its own (so small sizes stay crisp) and packed into one multi-size .ico.
# Only needed when the logo changes; the finished app.ico is kept with the source.
param([string]$Path = (Join-Path $PSScriptRoot 'app.ico'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Color([string]$hex, [int]$a = 255) {
    $c = [System.Drawing.ColorTranslator]::FromHtml($hex)
    [System.Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B)
}

function Draw-Icon([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $small = $s -le 24

    $cx = $s * 0.42; $cy = $s * 0.42
    $r = $s * ($(if ($small) { 0.335 } else { 0.32 }))
    $ring = $s * ($(if ($small) { 0.12 } else { 0.085 }))

    # handle, from the lens edge to the bottom-right corner
    $hw = $s * ($(if ($small) { 0.17 } else { 0.14 }))
    $a = [Math]::PI / 4
    $x1 = $cx + [Math]::Cos($a) * ($r + $ring * 0.2); $y1 = $cy + [Math]::Sin($a) * ($r + $ring * 0.2)
    $x2 = $s * 0.885; $y2 = $s * 0.885
    $hb = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF ($x1 - $hw), ($y1 + $hw)), (New-Object System.Drawing.PointF ($x1 + $hw), ($y1 - $hw)), (New-Color '#3A2A08'), (New-Color '#7A5410')
    $hp = New-Object System.Drawing.Pen $hb, $hw
    $hp.StartCap = 'Round'; $hp.EndCap = 'Round'
    $g.DrawLine($hp, [single]$x1, [single]$y1, [single]$x2, [single]$y2)
    if (-not $small) {
        $cap = New-Object System.Drawing.Pen (New-Color '#FFD94C' 150), ($hw * 0.18)
        $cap.StartCap = 'Round'; $cap.EndCap = 'Round'
        $g.DrawLine($cap, [single]($x1 + $hw * 0.18), [single]($y1 - $hw * 0.18), [single]($x2 - $hw * 0.1), [single]($y2 - $hw * 0.38))
    }

    # glass: dark, a little lighter at the top
    $glassRect = New-Object System.Drawing.RectangleF ([single]($cx - $r)), ([single]($cy - $r)), ([single]($r * 2)), ([single]($r * 2))
    $gb = New-Object System.Drawing.Drawing2D.LinearGradientBrush $glassRect, (New-Color '#2B3346'), (New-Color '#12151D'), 90.0
    $g.FillEllipse($gb, $glassRect)

    # amber plus
    $pl = $r * ($(if ($small) { 0.62 } else { 0.55 }))
    $pw = $s * ($(if ($small) { 0.115 } else { 0.075 }))
    $pp = New-Object System.Drawing.Pen (New-Color '#F5B820'), $pw
    $pp.StartCap = 'Round'; $pp.EndCap = 'Round'
    $g.DrawLine($pp, [single]($cx - $pl), [single]$cy, [single]($cx + $pl), [single]$cy)
    $g.DrawLine($pp, [single]$cx, [single]($cy - $pl), [single]$cx, [single]($cy + $pl))

    # glint on the glass
    if ($s -ge 40) {
        $gl = New-Object System.Drawing.Pen (New-Color '#FFFFFF' 70), ($s * 0.035)
        $gl.StartCap = 'Round'; $gl.EndCap = 'Round'
        $inner = $r * 0.72
        $g.DrawArc($gl, [single]($cx - $inner), [single]($cy - $inner), [single]($inner * 2), [single]($inner * 2), 200, 55)
    }

    # gold ring
    $ringRect = New-Object System.Drawing.RectangleF ([single]($cx - $r)), ([single]($cy - $r)), ([single]($r * 2)), ([single]($r * 2))
    $gold = New-Object System.Drawing.Drawing2D.LinearGradientBrush $ringRect, (New-Color '#8A5A00'), (New-Color '#E2A504'), 45.0
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend 6
    $blend.Colors = @((New-Color '#8A5A00'), (New-Color '#FFD94C'), (New-Color '#B07A02'), (New-Color '#FFE47A'), (New-Color '#93620A'), (New-Color '#E2A504'))
    $blend.Positions = @(0.0, 0.22, 0.42, 0.6, 0.85, 1.0)
    $gold.InterpolationColors = $blend
    $rp = New-Object System.Drawing.Pen $gold, $ring
    $g.DrawEllipse($rp, $ringRect)

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$images = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($s in $sizes) {
    $one = Draw-Icon $s
    $ms = New-Object System.IO.MemoryStream
    if ($s -ge 256) { $one.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png) }
    else {
        # 32-bit bitmap entry (readable everywhere): header with double height, rows bottom-up, then a 1-bit mask
        $bw = New-Object System.IO.BinaryWriter $ms
        $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
        $bw.Write([uint32]40); $bw.Write([int32]$s); $bw.Write([int32]($s * 2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]0); $bw.Write([uint32]($s * $s * 4 + $maskRow * $s)); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
        $data = $one.LockBits((New-Object System.Drawing.Rectangle 0, 0, $s, $s), 'ReadOnly', ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
        $px = New-Object byte[] ($data.Stride * $s)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $px, 0, $px.Length)
        $one.UnlockBits($data)
        for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($px, $y * $data.Stride, $s * 4) }
        for ($y = $s - 1; $y -ge 0; $y--) {
            $mask = New-Object byte[] $maskRow
            for ($x = 0; $x -lt $s; $x++) {
                if ($px[$y * $data.Stride + $x * 4 + 3] -eq 0) { $mask[[int][Math]::Floor($x / 8)] = $mask[[int][Math]::Floor($x / 8)] -bor (0x80 -shr ($x % 8)) }
            }
            $bw.Write($mask)
        }
        $bw.Flush()
    }
    if ($s -eq 256) { $one.Save((Join-Path $PSScriptRoot 'app-icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $one.Dispose()
    $images.Add($ms.ToArray())
}

$fs = [System.IO.File]::Create($Path)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($b in $images) { $w.Write($b) }
$w.Close()
Write-Host "Wrote $Path ($($sizes -join ', '))"
