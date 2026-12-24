# Рисует значок: src\Lab\app.ico и docs\icon.png.
$out = "$PSScriptRoot\..\src\Lab\app.ico"
Add-Type -AssemblyName System.Drawing
$pngs = foreach ($s in 16,20,24,32,48,64,256) {
  $b = New-Object Drawing.Bitmap $s,$s; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'; $g.ScaleTransform($s/64,$s/64)
  $p = New-Object Drawing.Drawing2D.GraphicsPath
  $p.AddBezier(16,14,8,14,2,38,4,48); $p.AddBezier(4,48,6,56,14,54,20,42); $p.AddLine(20,42,44,42); $p.AddBezier(44,42,50,54,58,56,60,48); $p.AddBezier(60,48,62,38,56,14,48,14); $p.CloseFigure()
  $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(47,111,228))),$p)
  $w=[Drawing.Brushes]::White; $g.FillRectangle($w,24,18,16,9); $g.FillEllipse($w,19,30,9,9); $g.FillEllipse($w,36,30,9,9)
  $m = New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,@($s,$m.ToArray()) }
$f = [IO.File]::Create($out); $w = New-Object IO.BinaryWriter $f; $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$pngs.Count); $o = 6+16*$pngs.Count
foreach($x in $pngs){$d=[byte]($x[0]%256);$w.Write($d);$w.Write($d);$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$x[1].Length);$w.Write([uint32]$o);$o+=$x[1].Length}
foreach($x in $pngs){$w.Write([byte[]]$x[1])}; $w.Close()
[IO.File]::WriteAllBytes("$PSScriptRoot\..\docs\icon.png",$pngs[6][1])
