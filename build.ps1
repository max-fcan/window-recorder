# Builds "Window Recorder.exe" with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src'
$ico = Join-Path $src 'app.ico'

if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $pngs = foreach ($n in 16, 24, 32, 48, 256) {
        $b = New-Object Drawing.Bitmap $n, $n
        $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.ScaleTransform($n / 64, $n / 64)
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $p.AddArc(3, 7, 16, 16, 180, 90); $p.AddArc(45, 7, 16, 16, 270, 90); $p.AddArc(45, 41, 16, 16, 0, 90); $p.AddArc(3, 41, 16, 16, 90, 90); $p.CloseFigure()
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(236, 237, 239))), $p)
        $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(217, 48, 71))), 20, 20, 24, 24)
        $m = New-Object IO.MemoryStream; $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
        , @($n, $m.ToArray())
    }
    $w = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
    $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$pngs.Count)
    $at = 6 + 16 * $pngs.Count
    foreach ($e in $pngs) {
        $w.Write([byte]($e[0] % 256)); $w.Write([byte]($e[0] % 256)); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
        $w.Write([int]$e[1].Length); $w.Write([int]$at); $at += $e[1].Length
    }
    foreach ($e in $pngs) { $w.Write([byte[]]$e[1]) }
    $w.Close()
}

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'System.Xaml.dll', 'System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll' | ForEach-Object { "/r:$fw\$_" }
$refs += 'Windows.Graphics.winmd', 'Windows.Foundation.winmd' | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\$_" }

# Windows can rename a running program but not overwrite it, so an open copy is moved aside.
$exe = "$PSScriptRoot\Window Recorder.exe"; $old = "$PSScriptRoot\Window Recorder.old.exe"
Remove-Item $old -ErrorAction SilentlyContinue
if ((Get-Process 'Window Recorder' -ErrorAction SilentlyContinue) -and (Test-Path $exe) -and -not (Test-Path $old)) { Rename-Item $exe $old }
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize /unsafe "/out:$exe" "/win32icon:$ico" "/win32manifest:$src\app.manifest" `
    "/res:$src\Main.xaml,Main.xaml" "/res:$src\Pill.xaml,Pill.xaml" "/res:$ico,app.ico" $refs "$src\App.cs" "$src\Recorder.cs" "$src\GpuVideo.cs" "$src\Com.cs" "$src\Native.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
'Built Window Recorder.exe'
