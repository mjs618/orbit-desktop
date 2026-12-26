$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
Add-Type -AssemblyName PresentationFramework
$root=[System.Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText("$PSScriptRoot\Panel.xaml"))
$logo=$root.FindResource('Logo')
$drawing = New-Object Windows.Media.DrawingVisual
$context=$drawing.RenderOpen()
$context.DrawRoundedRectangle([Windows.Media.BrushConverter]::new().ConvertFromString('#152139'),$null,[Windows.Rect]::new(0,0,128,128),31,31)
$context.DrawImage($logo,[Windows.Rect]::new(11,14,106,100))
$context.Close()
$bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new(128,128,96,96,[Windows.Media.PixelFormats]::Pbgra32)
$bmp.Render($drawing)
$png=New-Object Windows.Media.Imaging.PngBitmapEncoder
$png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
$mem=New-Object IO.MemoryStream
$png.Save($mem)
$out=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\Orbit.ico"))
try{
 $out.Write([byte[]](0,0,1,0,1,0,128,128,0,0,1,0,32,0))
 $out.Write([int]$mem.Length)
 $out.Write([int]22)
 $out.Write($mem.ToArray())
}finally{$out.Close()}
