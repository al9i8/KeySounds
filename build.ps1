# Makes the sounds, draws the icon, compiles KeySounds.exe, runs the self-test (plays all 10 quietly).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.Drawing

# Icon: a white key cap with a sound wave on it.
$sizes = 16, 32, 48, 256
$pngs = foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($s / 256, $s / 256)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(12, 12, 80, 80, 180, 90); $path.AddArc(164, 12, 80, 80, 270, 90)
    $path.AddArc(164, 164, 80, 80, 0, 90); $path.AddArc(12, 164, 80, 80, 90, 90); $path.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White, $path)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(44, 94, 245)), 26
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    foreach ($bar in @(68, 40), @(108, 72), @(148, 52), @(188, 28)) { $g.DrawLine($pen, $bar[0], 128 - $bar[1], $bar[0], 128 + $bar[1]) }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
}
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\keysounds.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = [byte]($sizes[$i] % 256)
    $w.Write($d); $w.Write($d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p) }
$w.Close()

python make_sounds.py
if ($LASTEXITCODE) { throw 'sounds failed' }
$res = @('/resource:sounds.txt,sounds.txt') + (Get-Content sounds.txt | ForEach-Object { $k = $_.Split('|')[0]; "/resource:$k.wav,$k.wav" })
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /platform:x64 /optimize /codepage:65001 `
    /win32icon:keysounds.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll /r:System.Core.dll $res /out:KeySounds.exe KeySounds.cs
if ($LASTEXITCODE) { throw 'compile failed' }
$t = Start-Process .\KeySounds.exe -ArgumentList --selftest -Wait -PassThru
if ($t.ExitCode) { throw "self-test case $($t.ExitCode) failed" }
'build ok, self-test passed'
