param([string]$OutIco, [string]$OutPreview)
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function Draw-Icon([int]$n) {
    $bmp = New-Object Drawing.Bitmap $n, $n, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = $n / 256.0
    function Rect-F($x, $y, $w, $h) { New-Object Drawing.RectangleF ([float]($x*$s)), ([float]($y*$s)), ([float]($w*$s)), ([float]($h*$s)) }
    function RoundRect($rect, [float]$rad) {
        $p = New-Object Drawing.Drawing2D.GraphicsPath; $d = $rad * 2 * $s
        $p.AddArc($rect.X, $rect.Y, $d, $d, 180, 90); $p.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
        $p.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90); $p.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
        $p.CloseFigure(); $p }

    # Folder back + tab
    $back = New-Object Drawing.Drawing2D.GraphicsPath ([Drawing.Drawing2D.FillMode]::Winding)
    $back.AddPath((RoundRect (Rect-F 14 46 228 176) 18), $false)
    $back.AddPath((RoundRect (Rect-F 14 30 96 40) 14), $false)
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 214, 150, 30))), $back)
    # Folder front (gradient)
    $front = RoundRect (Rect-F 14 74 228 150) 18
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush (Rect-F 0 74 256 150), ([Drawing.Color]::FromArgb(255,255,214,102)), ([Drawing.Color]::FromArgb(255,245,176,52)), 90
    $g.FillPath($lg, $front)
    $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255,190,125,20)), ([float][Math]::Max(1, 4*$s))), $front)

    # Magnifying glass: handle, then lens
    $hp = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 40, 52, 70)), ([float](30*$s))
    $hp.StartCap = 'Round'; $hp.EndCap = 'Round'
    $g.DrawLine($hp, [float](188*$s), [float](188*$s), [float](236*$s), [float](236*$s))
    $lens = Rect-F 92 92 112 112
    $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(235, 205, 232, 255))), $lens)
    $g.DrawEllipse((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 30, 110, 210)), ([float]([Math]::Max(2, 18*$s)))), $lens)
    if ($n -ge 32) {
        $hl = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(200, 255, 255, 255)), ([float](10*$s)); $hl.StartCap='Round'; $hl.EndCap='Round'
        $g.DrawArc($hl, (Rect-F 114 114 68 68), 190, 70)
    }
    $g.Dispose(); $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) { $b = Draw-Icon $sz; $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); ,$ms.ToArray() }

# ICO container with PNG entries
$fs = [IO.File]::Create($OutIco); $w = New-Object IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $d = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()

# Preview strip on white
$pv = New-Object Drawing.Bitmap 620, 280; $g = [Drawing.Graphics]::FromImage($pv); $g.Clear([Drawing.Color]::White); $x = 10
foreach ($sz in 16, 32, 48, 256) { $b = Draw-Icon $sz; $g.DrawImage($b, $x, 10, $sz, $sz); $x += $sz + 30; $b.Dispose() }
$g.Dispose(); $pv.Save($OutPreview, [Drawing.Imaging.ImageFormat]::Png)
"ok"



