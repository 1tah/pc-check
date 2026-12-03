param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
function New-PCIconBitmap([int]$size) {
    $large = [Drawing.Bitmap]::new($size*4,$size*4,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($large)
    try {
        $g.Clear([Drawing.Color]::Transparent)
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform($size/4.0,$size/4.0)
        $path = [Drawing.Drawing2D.GraphicsPath]::new()
        $path.AddArc([single]0,[single]0,[single]6,[single]6,[single]180,[single]90)
        $path.AddArc([single]10,[single]0,[single]6,[single]6,[single]270,[single]90)
        $path.AddArc([single]10,[single]10,[single]6,[single]6,[single]0,[single]90)
        $path.AddArc([single]0,[single]10,[single]6,[single]6,[single]90,[single]90)
        $path.CloseFigure()
        $red = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,244,56,62))
        $white = [Drawing.Pen]::new([Drawing.Color]::White,[single]1.15)
        $white.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        $white.StartCap = [Drawing.Drawing2D.LineCap]::Round
        $white.EndCap = [Drawing.Drawing2D.LineCap]::Round
        try {
            $g.FillPath($red,$path)
            $g.DrawRectangle($white,[single]2.6,[single]3.6,[single]10.8,[single]7)
            $g.DrawLine($white,[single]8,[single]10.7,[single]8,[single]13)
            $g.DrawLine($white,[single]5.5,[single]13,[single]10.5,[single]13)
            $g.DrawLines($white,[Drawing.PointF[]]@([Drawing.PointF]::new(5.3,7.1),[Drawing.PointF]::new(7.2,8.8),[Drawing.PointF]::new(10.7,5.6)))
        } finally { $path.Dispose();$red.Dispose();$white.Dispose() }
        $result = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $outGraphics = [Drawing.Graphics]::FromImage($result)
        try { $outGraphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic; $outGraphics.DrawImage($large,0,0,$size,$size) } finally { $outGraphics.Dispose() }
        return ,$result
    } finally { $g.Dispose();$large.Dispose() }
}
$sizes = @(16,20,24,32,40,48,64,128,256)
$frames = [Collections.Generic.List[byte[]]]::new()
foreach($size in $sizes) {
    $bitmap = New-PCIconBitmap $size
    try {
        if($size -eq 256) { $bitmap.Save((Join-Path $OutputDirectory 'Logo.png'),[Drawing.Imaging.ImageFormat]::Png) }
        $memory = [IO.MemoryStream]::new(); $writer = [IO.BinaryWriter]::new($memory)
        try {
            $maskStride = [int]([Math]::Ceiling($size/32.0)*4)
            $writer.Write([uint32]40);$writer.Write([int32]$size);$writer.Write([int32]($size*2));$writer.Write([uint16]1);$writer.Write([uint16]32)
            $writer.Write([uint32]0);$writer.Write([uint32]($size*$size*4+$maskStride*$size));$writer.Write([int32]0);$writer.Write([int32]0);$writer.Write([uint32]0);$writer.Write([uint32]0)
            for($y=$size-1;$y -ge 0;$y--) {for($x=0;$x -lt $size;$x++){$c=$bitmap.GetPixel($x,$y);$writer.Write([byte]$c.B);$writer.Write([byte]$c.G);$writer.Write([byte]$c.R);$writer.Write([byte]$c.A)}}
            for($y=$size-1;$y -ge 0;$y--) {
                $mask = [byte[]]::new($maskStride)
                for($x=0;$x -lt $size;$x++) {if($bitmap.GetPixel($x,$y).A -eq 0){$idx=[int][Math]::Floor($x/8.0);$mask[$idx]=$mask[$idx] -bor (128 -shr ($x%8))}}
                $writer.Write($mask)
            }
            $frames.Add($memory.ToArray())
        } finally { $writer.Dispose();$memory.Dispose() }
    } finally { $bitmap.Dispose() }
}
$file = [IO.File]::Create((Join-Path $OutputDirectory 'AppIcon.ico'));$outWriter=[IO.BinaryWriter]::new($file)
try {
    $outWriter.Write([uint16]0);$outWriter.Write([uint16]1);$outWriter.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    for($i=0;$i -lt $frames.Count;$i++){
        $side=if($sizes[$i] -eq 256){0}else{$sizes[$i]}
        $outWriter.Write([byte]$side);$outWriter.Write([byte]$side);$outWriter.Write([byte]0);$outWriter.Write([byte]0);$outWriter.Write([uint16]1);$outWriter.Write([uint16]32);$outWriter.Write([uint32]$frames[$i].Length);$outWriter.Write([uint32]$offset)
        $offset+=$frames[$i].Length
    }
    foreach($frame in $frames){$outWriter.Write([byte[]]$frame)}
}finally{$outWriter.Dispose();$file.Dispose()}
