# Removes QD-OLED Saver and its settings.
# Usage: powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
$desk = 'HKCU:\Control Panel\Desktop'
$current = (Get-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue).'SCRNSAVE.EXE'
if ($current -like '*QdOledSaver.scr') {
    Remove-ItemProperty $desk -Name 'SCRNSAVE.EXE'
    Set-ItemProperty $desk -Name 'ScreenSaveActive' -Value '0'
    Write-Host 'Screensaver unset.'
}
Get-Process QdOledSaverTray -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QdOledSaverTray' -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA 'QdOledSaver') -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force 'HKCU:\Software\QdOledSaver' -ErrorAction SilentlyContinue
Write-Host 'QD-OLED Saver removed.'
