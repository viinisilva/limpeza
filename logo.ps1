# Desenha a logo e grava limpeza.ico (programa) e ui\logo.png (janela).
# O anel é o disco; o brilho no vão é o espaço que ficou limpo.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Add-Type -AssemblyName System.Drawing

function New-Logo([int]$size) {
    $k = 4 # desenha maior e reduz, para as bordas saírem lisas
    $s = $size * $k
    $big = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $small = $size -le 24

    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = $s * .46
    $e = $s - $d - 1
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($e, 0, $d, $d, 270, 90)
    $path.AddArc($e, $e, $d, $d, 0, 90); $path.AddArc(0, $e, $d, $d, 90, 90)
    $path.CloseFigure()
    $area = New-Object Drawing.RectangleF 0, 0, $s, $s
    $back = New-Object Drawing.Drawing2D.LinearGradientBrush $area, ([Drawing.Color]::FromArgb(20, 168, 158)), ([Drawing.Color]::FromArgb(5, 104, 106)), 90
    $g.FillPath($back, $path)

    # Nos tamanhos pequenos o traço engrossa, senão some na barra de tarefas.
    $width = $s * $(if ($small) { .17 } else { .145 })
    $r = $s * .275
    $cx = $s * .47; $cy = $s * .53
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), $width
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, [single]($cx - $r), [single]($cy - $r), [single](2 * $r), [single](2 * $r), 22, 226)

    $sx = $s * .70; $sy = $s * .30; $a = $s * $(if ($small) { .21 } else { .19 }); $b = $a * .36
    $points = for ($i = 0; $i -lt 8; $i++) {
        $len = if ($i % 2) { $b } else { $a }
        $t = $i * [Math]::PI / 4
        New-Object Drawing.PointF ($sx + $len * [Math]::Sin($t)), ($sy - $len * [Math]::Cos($t))
    }
    $g.FillPolygon((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 209, 82))), [Drawing.PointF[]]$points)
    $g.Dispose()

    $out = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingMode = 'SourceCopy'
    $g.DrawImage($big, (New-Object Drawing.Rectangle 0, 0, $size, $size))
    $g.Dispose(); $big.Dispose()
    return $out
}

function Get-Png($bmp) {
    $m = New-Object IO.MemoryStream
    $bmp.Save($m, [Drawing.Imaging.ImageFormat]::Png)
    return , $m.ToArray()
}

# Formato clássico do Windows; só o de 256 vai como PNG.
function Get-Dib($bmp) {
    $n = $bmp.Width
    $m = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $m
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32)
    for ($i = 0; $i -lt 6; $i++) { $w.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write([int]$bmp.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([int][Math]::Ceiling($n / 32) * 4 * $n)))
    return , $m.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = foreach ($n in $sizes) {
    $bmp = New-Logo $n
    if ($n -eq 256) { $data = Get-Png $bmp; [IO.File]::WriteAllBytes("$root\ui\logo.png", $data) } else { $data = Get-Dib $bmp }
    [pscustomobject]@{ Size = $n; Data = [byte[]]$data }
}
$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($i in $images) {
    $w.Write([byte]($i.Size % 256)); $w.Write([byte]($i.Size % 256)); $w.Write([uint16]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i.Data.Length); $w.Write([uint32]$offset)
    $offset += $i.Data.Length
}
foreach ($i in $images) { $w.Write($i.Data) }
[IO.File]::WriteAllBytes("$root\limpeza.ico", $ico.ToArray())
