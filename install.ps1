# Installs QD-OLED Saver as the current user's screensaver (no admin needed).
# Usage: powershell -ExecutionPolicy Bypass -File .\install.ps1 [-Minutes 5]
param([int]$Minutes = 5)
$ErrorActionPreference = 'Stop'

$src = Join-Path $PSScriptRoot 'dist\QdOledSaver.scr'
if (-not (Test-Path $src)) { & (Join-Path $PSScriptRoot 'build.ps1') }

$dir = Join-Path $env:LOCALAPPDATA 'QdOledSaver'
New-Item -ItemType Directory -Force $dir | Out-Null
$dst = Join-Path $dir 'QdOledSaver.scr'
$tray = Join-Path $dir 'QdOledSaverTray.exe'

# Close an old tray icon so its file can be replaced.
Get-Process QdOledSaverTray -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300
Copy-Item $src $dst -Force
# Same program under an .exe name: Windows would force /S on a .scr started from the Run key.
Copy-Item $src $tray -Force

$desk = 'HKCU:\Control Panel\Desktop'
Set-ItemProperty $desk -Name 'SCRNSAVE.EXE' -Value $dst
Set-ItemProperty $desk -Name 'ScreenSaveActive' -Value '1'
Set-ItemProperty $desk -Name 'ScreenSaveTimeOut' -Value ([string]($Minutes * 60))

# Tell Windows about the change right away.
Add-Type -Namespace QdOled -Name Spi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, System.IntPtr pv, uint flags);'
[void][QdOled.Spi]::SystemParametersInfo(0x0011, 1, [IntPtr]::Zero, 3)                     # SPI_SETSCREENSAVEACTIVE
[void][QdOled.Spi]::SystemParametersInfo(0x000F, [uint32]($Minutes * 60), [IntPtr]::Zero, 3) # SPI_SETSCREENSAVETIMEOUT

# Tray icon: start at every sign-in, and start it now.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Set-ItemProperty $run -Name 'QdOledSaverTray' -Value ('"' + $tray + '" /tray')
$psi = New-Object System.Diagnostics.ProcessStartInfo $tray, '/tray'
$psi.UseShellExecute = $false
[void][System.Diagnostics.Process]::Start($psi)

Write-Host "Installed to $dst; starts after $Minutes minute(s) idle. Tray icon added."
