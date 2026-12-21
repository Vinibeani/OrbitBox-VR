# Draws windows\app.ico and docs\images\logo.png from the paths in logo.svg, with Windows' own renderer.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$repo = Split-Path $PSScriptRoot
$svg = ([xml](Get-Content "$PSScriptRoot\logo.svg" -Raw)).svg
$culture = [Globalization.CultureInfo]::InvariantCulture
function Num($text) { [double]::Parse($text, $culture) }
function Brush($color) { [Windows.Media.SolidColorBrush][Windows.Media.ColorConverter]::ConvertFromString($color) }
function Png([int] $size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 72), ($size / 72)))
    $dc.PushTransform((New-Object Windows.Media.TranslateTransform -18, -18))
    foreach ($e in $svg.ChildNodes) {
        if ($e.Name -eq 'rect') {
            $area = New-Object Windows.Rect (Num $e.x), (Num $e.y), (Num $e.width), (Num $e.height)
            $dc.DrawRoundedRectangle((Brush $e.fill), $null, $area, (Num $e.rx), (Num $e.rx))
        }
        if ($e.Name -eq 'circle') {
            $dc.DrawEllipse((Brush $e.fill), $null, (New-Object Windows.Point (Num $e.cx), (Num $e.cy)), (Num $e.r), (Num $e.r))
        }
        if ($e.Name -eq 'path') {
            $fill = $null; $pen = $null
            if ($e.fill -ne 'none') { $fill = Brush $e.fill }
            if ($e.stroke) {
                $pen = New-Object Windows.Media.Pen (Brush $e.stroke), (Num $e.'stroke-width')
                if ($e.'stroke-linecap') { $pen.StartLineCap = $pen.EndLineCap = 'Round' }
            }
            if ($e.opacity) { $dc.PushOpacity((Num $e.opacity)) }
            $dc.DrawGeometry($fill, $pen, [Windows.Media.Geometry]::Parse($e.d))
            if ($e.opacity) { $dc.Pop() }
        }
    }
    $dc.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}
[IO.File]::WriteAllBytes("$repo\docs\images\logo.png", (Png 256))
$sizes = 16, 20, 24, 32, 48, 64, 256
$images = $sizes | ForEach-Object { , (Png $_) }
$out = New-Object IO.BinaryWriter ([IO.File]::Create("$repo\windows\app.ico"))
$out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $edge = [byte]($sizes[$i] % 256) # 0 means 256
    $out.Write($edge); $out.Write($edge); $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]32)
    $out.Write([uint32]$images[$i].Length); $out.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $out.Write([byte[]]$image) }
$out.Close()
