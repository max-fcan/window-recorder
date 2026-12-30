# Builds the app and adds it to the Start menu. Run with -Uninstall to remove the Start menu entry.
param([switch]$Uninstall)
$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Window Recorder.lnk'
if ($Uninstall) { Remove-Item $lnk -ErrorAction SilentlyContinue; 'Removed from the Start menu'; return }
& "$PSScriptRoot\build.ps1"
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = "$PSScriptRoot\Window Recorder.exe"
$s.WorkingDirectory = $PSScriptRoot
$s.Description = 'Record a single window'
$s.Save()
"Added to the Start menu: $lnk"
