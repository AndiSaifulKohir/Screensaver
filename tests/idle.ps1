# Checks the on/off shortcut for the start after idle time (/idle). Your own setting is put back afterwards.
# Usage: powershell -ExecutionPolicy Bypass -File .\tests\idle.ps1 [-Exe path]
param([string]$Exe = (Join-Path $PSScriptRoot '..\dist\QdOledSaver.scr'))
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).ProviderPath

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class IdleProbe
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr w, EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int pv, uint flags);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);

    public static int Get(uint action) { int v = 0; SystemParametersInfo(action, 0, ref v, 0); return v; }
    public static void Set(uint action, int value) { SystemParametersInfo(action, (uint)value, IntPtr.Zero, 3); }

    static string Text(IntPtr h) { StringBuilder s = new StringBuilder(1024); GetWindowText(h, s, s.Capacity); return s.ToString(); }

    // All text of the process' visible window, or null while there is none. Closes the window when asked.
    public static string Message(int pid, bool close)
    {
        string found = null;
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            StringBuilder all = new StringBuilder(Text(h));
            EnumChildWindows(h, delegate(IntPtr c, IntPtr l2) { all.Append(" | ").Append(Text(c)); return true; }, IntPtr.Zero);
            found = all.ToString();
            if (close) PostMessage(h, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero);
            return false; }, IntPtr.Zero);
        return found;
    }
}
'@

$desk = 'HKCU:\Control Panel\Desktop'
function Get-Saver { (Get-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue).'SCRNSAVE.EXE' }
function Set-Saver($path) {
    if ($path) { Set-ItemProperty $desk -Name 'SCRNSAVE.EXE' -Value $path }
    else { Remove-ItemProperty $desk -Name 'SCRNSAVE.EXE' -ErrorAction SilentlyContinue }
}

# Runs the saver, returns what its message says, and closes the message.
function Invoke-Idle([string]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe, $arguments
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    try {
        $until = (Get-Date).AddSeconds(10)
        while ((Get-Date) -lt $until -and -not $p.HasExited -and -not [IdleProbe]::Message($p.Id, $false)) { Start-Sleep -Milliseconds 100 }
        Start-Sleep -Milliseconds 300
        $text = [IdleProbe]::Message($p.Id, $true)
        [void]$p.WaitForExit(3000)
        $text
    }
    finally { if (-not $p.HasExited) { $p.Kill() } }
}

$script:failed = $false
function Test-That([string]$name, [bool]$ok, $got) {
    if ($ok) { "PASS  $name" } else { $script:failed = $true; "FAIL  $name; got: $got" }
}

$before = @{ Saver = (Get-Saver); Active = [IdleProbe]::Get(0x10); Seconds = [IdleProbe]::Get(0x0E) }
try {
    Set-Saver $null
    [IdleProbe]::Set(0x11, 0)
    [IdleProbe]::Set(0x0F, 600)

    $m = Invoke-Idle '/idle 5'
    Test-That 'first click: Windows runs this saver' ((Get-Saver) -eq $Exe) (Get-Saver)
    Test-That 'first click: idle start is on' ([IdleProbe]::Get(0x10) -eq 1) ([IdleProbe]::Get(0x10))
    Test-That 'first click: after 5 minutes' ([IdleProbe]::Get(0x0E) -eq 300) ([IdleProbe]::Get(0x0E))
    Test-That 'first click: says so' ($m -match 'is ON' -and $m -match '5 minutes') $m

    $m = Invoke-Idle '/idle 5'
    Test-That 'second click: no saver is set' (-not (Get-Saver)) (Get-Saver)
    Test-That 'second click: idle start is off' ([IdleProbe]::Get(0x10) -eq 0) ([IdleProbe]::Get(0x10))
    Test-That 'second click: says so' ($m -match 'is OFF') $m

    [void](Invoke-Idle '/idle nonsense')
    Test-That 'unreadable minutes: uses 5' ([IdleProbe]::Get(0x10) -eq 1 -and [IdleProbe]::Get(0x0E) -eq 300) ([IdleProbe]::Get(0x0E))
}
finally {
    Set-Saver $before.Saver
    [IdleProbe]::Set(0x0F, $before.Seconds)
    [IdleProbe]::Set(0x11, $before.Active)
}
if ($script:failed) { exit 1 }
