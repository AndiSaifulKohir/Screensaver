# QD-OLED Saver

A lightweight, burn-in-friendly Windows screensaver (`.scr`) made for QD-OLED / OLED monitors.

## Why it's good for an OLED panel
- **Mostly true black.** On OLED, black pixels are fully off. Every effect keeps most of the screen at exact `0,0,0`.
- **Nothing stays still.** The clock drifts and bounces, the starfield's centre wanders, and the aurora flows, so no pixel shows the same image for long.
- **Goes fully black after N minutes** (default 30) so the panel can rest if you leave the PC on for a long time.
- **Grayscale text smoothing.** ClearType assumes RGB-stripe subpixels and causes coloured fringes on QD-OLED's triangular layout, so it isn't used.
- **Low CPU.** Measured at 2560×1440: Clock ~12%, Starfield ~30%, Aurora ~12% of one CPU core.

## Only on the OLED monitor
- Effects run only on the monitor chosen in Settings. The default is the **Alienware AW2726DM** (hardware ID `DELD1E7`).
- Any other screen that's on (for example the laptop panel in Extend mode) goes **plain black** while the saver runs, unless **Leave other monitors on** is ticked in Settings (see below).
- If the OLED **isn't connected**, the saver does nothing and Windows just turns the display off on its normal schedule.
- To pick a different monitor, open Settings (`.\dist\QdOledSaver.scr /c`) → **Show effects on**. Choose "All monitors" to use every screen.
- To see which IDs your monitors have, run `.\dist\QdOledSaver.scr /monitors`.

## OLED only, other monitors keep working
Tick **Leave other monitors on (don't black them out)** in Settings, or use **Start on OLED only** in the tray menu.
- Only the OLED shows the saver. The other monitors stay on and you can keep working there: the saver never takes focus.
- Moving the mouse, clicking, or typing on the other monitors does **not** stop it.
- It stops when the mouse moves onto the OLED, when you click on the OLED, or via tray → **Stop saver**.
- If the mouse is already on the OLED when you pick it from the tray, move it off first; the next time it comes back onto the OLED, the saver stops.
- Not available when Settings → **Show effects on** is "All monitors".
- If Windows is set to "On resume, display logon screen", Windows locks the PC when the saver stops, even if you were using another monitor.

## Esc-only mode
Tray → **Start now (Esc to exit)** (all monitors) or **Start on OLED only (Esc to exit)**.
- The mouse and every other key are ignored; only **Esc** stops it.
- Esc works even while another app has focus (OLED-only version). The key still reaches that app too.
- Esc may not register while a window running as administrator has focus; use tray → **Stop saver** then.

## Starts automatically
After `install.ps1`, Windows starts the saver by itself whenever the PC is idle for 5 minutes, every time you turn on the laptop. Nothing needs to run at startup.

## Tray icon
`install.ps1` also puts a small ring icon in the notification area (the hidden icons behind **^** next to the clock), and it starts each time you sign in. Right-click it for:

- **Settings...**: opens the settings dialog (double-clicking the icon does this too)
- **Start saver now**: runs the screensaver right away
- **Start now (Esc to exit)**: runs it on all monitors; only Esc stops it
- **Start on OLED only** / **Start on OLED only (Esc to exit)**: see the sections above
- **Stop saver**: stops a running saver (greyed out when none is running)
- **Screensaver enabled**: a checkmark that turns the Windows screensaver on or off (same as picking QdOledSaver / (None) in Windows)
- **Start after idle**: 1 / 3 / 5 / 10 / 15 / 30 minutes
- **Exit tray icon**: hides the icon until the next sign-in. The screensaver keeps working.

To keep the icon always visible, drag it from the hidden area onto the taskbar, or turn it on under **Settings → Personalization → Taskbar → Other system tray icons**.
To start it by hand: `& "$env:LOCALAPPDATA\QdOledSaver\QdOledSaverTray.exe" /tray`. Only one runs at a time.
The tray is a copy of the saver named `QdOledSaverTray.exe`, because Windows would force `/S` on a `.scr` started at sign-in.

## Turn it off
Pick whichever fits:

1. **Pause it (keep it installed):** Windows Settings → **Personalization → Lock screen → Screen saver**. Set **Screen saver** to **(None)** and click **OK**. To turn it back on, choose **QdOledSaver** again in the same place, or run `install.ps1` again.
2. **Remove it completely:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
   ```
   This unsets the screensaver, removes the tray icon and its sign-in entry, and deletes `%LOCALAPPDATA%\QdOledSaver\` and the saved settings.
3. **Change the idle time instead:** `powershell -ExecutionPolicy Bypass -File .\install.ps1 -Minutes 10`

## Effects
| Effect | What it looks like |
|---|---|
| Cycle (default) | Rotates Clock → Starfield → Aurora every few minutes |
| Drifting Clock | Large thin clock and date that slowly bounce around, colour shifting over 10 minutes |
| Starfield | Coloured stars flying toward you, pin-point sharp on true black |
| Aurora | Dim, saturated curtains of light that show off the QD colour gamut |
| Pure Black | All pixels off (panel rest) |

## Requirements
Windows 10/11. Nothing to install: it builds with the C# compiler that ships with Windows
(`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

## Build, install, uninstall (PowerShell)
Run these from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1        # -> dist\QdOledSaver.scr
powershell -ExecutionPolicy Bypass -File .\install.ps1      # set as screensaver, starts after 5 min idle
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Minutes 3   # custom idle time
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1    # remove it and its settings
```

`install.ps1` copies the saver to `%LOCALAPPDATA%\QdOledSaver\` (no admin rights needed), selects it
in Windows, and adds the tray icon (an HKCU `Run` entry named `QdOledSaverTray`). You can also pick it later under **Settings → Personalization → Lock screen → Screen saver**.

## Try it / change settings
```powershell
.\dist\QdOledSaver.scr /s     # run fullscreen now (move the mouse or press a key to exit)
.\dist\QdOledSaver.scr /c     # open the settings dialog
.\dist\QdOledSaver.scr /s /oled        # only the OLED, other monitors stay usable
.\dist\QdOledSaver.scr /s /esc         # only Esc exits (add /oled for OLED only)
```
Note: in PowerShell, run the `.scr` directly as above. `Start-Process` on a `.scr` always forces `/S` and ignores other arguments.

Settings are saved in `HKCU\Software\QdOledSaver`: effect, monitor, leave other monitors on, brightness (10–100%), cycle minutes, go-black-after minutes, and 24-hour clock.

After rebuilding, run `install.ps1` again so Windows uses the new version in `%LOCALAPPDATA%\QdOledSaver\`.

Developer helper (renders a PNG without opening a window):
```powershell
.\dist\QdOledSaver.scr /shot <1=Clock|2=Stars|3=Aurora> out.png [width height seconds]
```

## Tips for your QD-OLED
- Set **Windows → System → Power → Screen timeout** to 15–30 minutes. When the display turns off, the monitor can run its own short pixel refresh in standby. Don't cut power at the wall right after use.
- Auto-hide the taskbar and use dark mode to reduce static bright UI.
- Leave the monitor's own burn-in protection (pixel shift, logo/taskbar dimming) **on**.

## Project layout
```
src\QdOledSaver.cs   all source (screensaver, effects, settings dialog, tray icon)
build.ps1            compile to dist\QdOledSaver.scr
install.ps1          install for the current user
uninstall.ps1        remove
```
