# Checks that the saver never gets stuck. It shows the saver on the real screens: leave mouse and keyboard alone.
# Usage: powershell -ExecutionPolicy Bypass -File .\tests\hang.ps1 -Mode Freeze|Stress [-Exe path] [-Rounds 2] [-Seconds 20]
#   Freeze: stops the saver's UI thread on purpose; the saver must be gone within 8 seconds.
#   Stress: runs every effect and measures whether the windows keep answering; saves a dump if they do not.
param(
    [ValidateSet('Freeze', 'Stress')][string]$Mode = 'Freeze',
    [string]$Exe = (Join-Path $PSScriptRoot '..\dist\QdOledSaver.scr'),
    [string]$SaverArgs = '/s',
    [int]$Rounds = 2,
    [int]$Seconds = 20,
    [string]$DumpFolder = $env:TEMP
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).ProviderPath

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
public static class SaverProbe
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern uint SuspendThread(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("dbghelp.dll")] static extern bool MiniDumpWriteDump(IntPtr p, int pid, SafeHandle f, uint type, IntPtr a, IntPtr b, IntPtr c);

    public static IntPtr[] Windows(int pid)
    {
        List<IntPtr> list = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid && IsWindowVisible(h)) list.Add(h);
            return true; }, IntPtr.Zero);
        return list.ToArray();
    }
    public static bool Freeze(IntPtr window)
    {
        uint pid; uint tid = GetWindowThreadProcessId(window, out pid);
        IntPtr t = OpenThread(2 /*THREAD_SUSPEND_RESUME*/, false, tid);
        if (t == IntPtr.Zero) return false;
        uint r = SuspendThread(t); CloseHandle(t);
        return r != 0xFFFFFFFF;
    }
    // Milliseconds until the window answered, or -1 when it did not within the limit.
    public static int Ping(IntPtr h, uint limit)
    {
        IntPtr res; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
        return SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 0, limit, out res) == IntPtr.Zero ? -1 : (int)w.ElapsedMilliseconds;
    }
    public static bool Hung(IntPtr h) { return IsHungAppWindow(h); }
    public static void PressKey(IntPtr h) { PostMessage(h, 0x0100, new IntPtr(0x20), IntPtr.Zero); }
    public static bool Dump(IntPtr process, int pid, string file)
    {
        using (FileStream f = File.Create(file)) return MiniDumpWriteDump(process, pid, f.SafeFileHandle, 0x1006, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

function Start-Saver {
    # ProcessStartInfo, because Start-Process on a .scr follows the file association.
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe, $SaverArgs
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    [void]$p.Handle # keeps the exit code readable
    $until = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $until -and -not $p.HasExited -and [SaverProbe]::Windows($p.Id).Count -eq 0) { Start-Sleep -Milliseconds 100 }
    if ($p.HasExited -or [SaverProbe]::Windows($p.Id).Count -eq 0) { throw 'The saver did not open a window. Is the chosen monitor connected?' }
    $p
}

$failed = $false
if ($Mode -eq 'Freeze') {
    $p = Start-Saver
    try {
        Start-Sleep -Seconds 2
        if ($p.HasExited) { throw 'The saver closed before the test began (mouse or key used?). Run it again.' }
        if (-not [SaverProbe]::Freeze([SaverProbe]::Windows($p.Id)[0])) { throw 'Could not stop the UI thread.' }
        $w = [Diagnostics.Stopwatch]::StartNew()
        $gone = $p.WaitForExit(8000)
        if ($gone) { 'PASS  frozen saver was gone after {0:N1} s' -f $w.Elapsed.TotalSeconds }
        else { $failed = $true; 'FAIL  frozen saver is still on screen after 8 s' }
    }
    finally { if (-not $p.HasExited) { $p.Kill() } }
}
else {
    $key = 'HKCU:\Software\QdOledSaver'
    $hadKey = Test-Path $key
    $before = if ($hadKey) { (Get-ItemProperty $key).Effect }
    if (-not $hadKey) { [void](New-Item $key) }
    $names = @{ 1 = 'Clock'; 2 = 'Starfield'; 3 = 'Aurora'; 4 = 'Black' }
    try {
        foreach ($round in 1..$Rounds) {
            foreach ($effect in 1..4) {
                Set-ItemProperty $key -Name Effect -Value $effect -Type DWord
                $p = Start-Saver
                try {
                    $worst = 0; $stuck = $false; $w = [Diagnostics.Stopwatch]::StartNew()
                    while ($w.Elapsed.TotalSeconds -lt $Seconds -and -not $p.HasExited -and -not $stuck) {
                        foreach ($h in [SaverProbe]::Windows($p.Id)) {
                            $ms = [SaverProbe]::Ping($h, 5000)
                            if ($ms -gt $worst) { $worst = $ms }
                            if (($ms -lt 0 -or [SaverProbe]::Hung($h)) -and -not $p.WaitForExit(200)) { $stuck = $true }
                        }
                        Start-Sleep -Milliseconds 100
                    }
                    $label = 'round {0} {1,-9}' -f $round, $names[$effect]
                    if ($stuck) {
                        $failed = $true
                        $dump = Join-Path $DumpFolder ('QdOledSaver-{0:HHmmss}.dmp' -f (Get-Date))
                        $ok = [SaverProbe]::Dump($p.Handle, $p.Id, $dump)
                        "FAIL  $label stopped answering after {0:N1} s; dump saved: $ok $dump" -f $w.Elapsed.TotalSeconds
                    }
                    elseif ($p.HasExited) { "SKIP  $label closed by itself after {0:N1} s (mouse or key used?), exit code $($p.ExitCode)" -f $w.Elapsed.TotalSeconds }
                    else {
                        $x = [Diagnostics.Stopwatch]::StartNew()
                        foreach ($h in [SaverProbe]::Windows($p.Id)) { [SaverProbe]::PressKey($h) }
                        if ($p.WaitForExit(5000)) { "PASS  $label slowest answer $worst ms, closed in $($x.ElapsedMilliseconds) ms, exit code $($p.ExitCode)" }
                        else { $failed = $true; "FAIL  $label did not close on a key" }
                    }
                }
                finally { if (-not $p.HasExited) { $p.Kill() } }
                Start-Sleep -Milliseconds 500
            }
        }
    }
    finally {
        if (-not $hadKey) { Remove-Item $key }
        elseif ($null -eq $before) { Remove-ItemProperty $key -Name Effect }
        else { Set-ItemProperty $key -Name Effect -Value $before -Type DWord }
    }
}
if ($failed) { exit 1 }
