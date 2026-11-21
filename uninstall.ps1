# Removes QD-OLED Saver and its settings.
# Usage: powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
$desk = 'HKCU:\Control Panel\Desktop'
$current = (Get-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue).'SCRNSAVE.EXE'
if ($current -like '*QdOledSaver.scr') {
    Remove-ItemProperty $desk -Name 'SCRNSAVE.EXE'
    Set-ItemProperty $desk -Name 'ScreenSaveActive' -Value '0'
    Write-Host 'Screensaver unset.'
}
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA 'QdOledSaver') -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force 'HKCU:\Software\QdOledSaver' -ErrorAction SilentlyContinue
Write-Host 'QD-OLED Saver removed.'
