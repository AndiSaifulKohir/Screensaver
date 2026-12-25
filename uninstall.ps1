# Removes QD-OLED Saver and its settings.
# Usage: powershell -ExecutionPolicy Bypass -File .\uninstall.ps1 [-ShortcutFolder "C:\path\to\folder"]
param([string]$ShortcutFolder = (Join-Path $env:USERPROFILE 'Building\GitHub-Push'))
$desk = 'HKCU:\Control Panel\Desktop'
$current = (Get-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue).'SCRNSAVE.EXE'
if ($current -like '*QdOledSaver.scr') {
    Remove-ItemProperty $desk -Name 'SCRNSAVE.EXE'
    Set-ItemProperty $desk -Name 'ScreenSaveActive' -Value '0'
    Write-Host 'Screensaver unset.'
}
Get-Process 'QdOledSaver.scr', 'QdOledSaver', 'QdOledSaverTray' -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QdOledSaverTray' -ErrorAction SilentlyContinue
foreach ($name in 'QD-OLED Saver.lnk', 'QD-OLED Saver Auto On-Off.lnk', 'QD-OLED Saver Settings.lnk') {
    Remove-Item -LiteralPath (Join-Path $ShortcutFolder $name) -ErrorAction SilentlyContinue
}
Start-Sleep -Milliseconds 500
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA 'QdOledSaver') -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force 'HKCU:\Software\QdOledSaver' -ErrorAction SilentlyContinue
Write-Host 'QD-OLED Saver removed.'
