# Dev helper: capture the PromptHannis window to a PNG. Usage: .\tools\shot.ps1 out.png
param([string]$Out = "shot.png")
Add-Type -AssemblyName System.Drawing
Add-Type -Name W -Namespace Shot -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr h);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
public struct RECT { public int L, T, R, B; }
'@
[Shot.W]::SetProcessDPIAware() | Out-Null
$h = (Get-Process PromptHannis | Select-Object -First 1).MainWindowHandle
[Shot.W]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 400
$r = New-Object Shot.W+RECT
[Shot.W]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
$bmp.Save((Join-Path (Get-Location) $Out))
"$w x $hh -> $Out"
