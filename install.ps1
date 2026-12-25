# Builds and installs QD-OLED Saver for the current user (no admin needed).
# Usage: powershell -ExecutionPolicy Bypass -File .\install.ps1 [-ShortcutFolder "C:\path\to\folder"] [-Minutes 5]
#   -Minutes: let Windows start it by itself after this many idle minutes; 0 turns that off. Leave it out to keep it as it is.
param(
    [string]$ShortcutFolder = (Join-Path $env:USERPROFILE 'Building\GitHub-Push'),
    [ValidateRange(0, 240)][int]$Minutes = 0
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ShortcutFolder -PathType Container)) { throw "Folder not found: $ShortcutFolder" }

# Build first, so that a failed build leaves an installed saver as it was.
& (Join-Path $PSScriptRoot 'build.ps1')
$src = Join-Path $PSScriptRoot 'dist\QdOledSaver.scr'

$dir = Join-Path $env:LOCALAPPDATA 'QdOledSaver'
New-Item -ItemType Directory -Force $dir | Out-Null
$dst = Join-Path $dir 'QdOledSaver.scr'
$exe = Join-Path $dir 'QdOledSaverTray.exe'

# Close a running saver or tray icon so the files can be replaced.
Get-Process 'QdOledSaver.scr', 'QdOledSaver', 'QdOledSaverTray' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Copy-Item $src $dst -Force
# Same program under an .exe name: a .scr shortcut would open whatever program owns .scr files (AutoCAD, for example).
Copy-Item $src $exe -Force

$ico = Join-Path $dir 'QdOledSaver.ico'
Start-Process $exe -ArgumentList ('/icon "' + $ico + '"') -Wait

$shell = New-Object -ComObject WScript.Shell
foreach ($s in @(
        @{ Name = 'QD-OLED Saver'; Arguments = '/s /now'; Description = 'Starts the screensaver now' },
        @{ Name = 'QD-OLED Saver Auto On-Off'; Arguments = "/idle $(if ($Minutes -gt 0) { $Minutes } else { 5 })"; Description = 'Turns the start after idle time on or off' },
        @{ Name = 'QD-OLED Saver Settings'; Arguments = '/c'; Description = 'Effect, monitor and brightness of the screensaver' })) {
    $link = $shell.CreateShortcut((Join-Path $ShortcutFolder ($s.Name + '.lnk')))
    $link.TargetPath = $exe
    $link.Arguments = $s.Arguments
    $link.IconLocation = $ico
    $link.Description = $s.Description
    $link.Save()
}

# Earlier versions put a tray icon there at every sign-in.
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QdOledSaverTray' -ErrorAction SilentlyContinue

# The idle start of Windows: only changed with -Minutes, so an update keeps what the shortcut set. Another screensaver is left alone.
Add-Type -Namespace QdOled -Name Spi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, System.IntPtr pv, uint flags);'
$desk = 'HKCU:\Control Panel\Desktop'
if ($Minutes -gt 0) {
    Set-ItemProperty $desk -Name 'SCRNSAVE.EXE' -Value $dst
    [void][QdOled.Spi]::SystemParametersInfo(0x0011, 1, [IntPtr]::Zero, 3)                      # SPI_SETSCREENSAVEACTIVE
    [void][QdOled.Spi]::SystemParametersInfo(0x000F, [uint32]($Minutes * 60), [IntPtr]::Zero, 3) # SPI_SETSCREENSAVETIMEOUT
}
elseif ($PSBoundParameters.ContainsKey('Minutes')) {
    $current = (Get-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue).'SCRNSAVE.EXE'
    if ($current -like '*QdOledSaver.scr') {
        Remove-ItemProperty $desk -Name 'SCRNSAVE.EXE'
        [void][QdOled.Spi]::SystemParametersInfo(0x0011, 0, [IntPtr]::Zero, 3)
    }
}
$now = Get-ItemProperty $desk
$idle = if ($now.'SCRNSAVE.EXE' -like '*QdOledSaver.scr' -and $now.ScreenSaveActive -eq '1') { "Windows also starts it after $([int]$now.ScreenSaveTimeOut / 60) idle minute(s)." }
else { 'It does not start by itself.' }

Write-Host "Installed. Open it with 'QD-OLED Saver' in $ShortcutFolder. $idle"
