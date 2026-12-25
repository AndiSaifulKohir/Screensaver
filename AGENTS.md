# AGENTS.md

Panduan untuk agen AI (Codex, Claude Code, dll.) yang bekerja di repo ini.

## Lingkungan pengguna (Windows)
- Pengguna memakai Windows; terminalnya Windows PowerShell 5.1.
- PowerShell 5.1 tidak mengenal `&&`/`||`: tulis perintah per baris, pisahkan dengan `;`, atau pakai opsi seperti `npm <cmd> --prefix <folder>`.
- Path di panduan pakai gaya Windows (`C:\...`) atau relatif; jangan anggap bash/Unix tersedia.
- Setiap perubahan perilaku/perintah: perbarui panduan di README.md.

## Build Rule

Do not make any changes until you have 95% confidence in what you need to build. Ask me follow-up questions until you reach that confidence.

## Applied Learning

When something fails repeatedly, when user has to re-explain, or when a workaround is found for a platform/tool limitation, add a one-line bullet here. Keep each bullet under 15 words. No explanations. Only add things that will save time in future sessions.

- Built-in csc.exe is C# 5: no interpolation, `?.`, `out var`, expression bodies.
- `Start-Process` on .scr forces `/S`; launch via ProcessStartInfo UseShellExecute=false.
- Shortcuts must target the `QdOledSaverTray.exe` copy; `.scr` opens AutoCAD here.
- Run `/s ...` tests from PowerShell; Git Bash rewrites the flags into paths.
- GDI+ DrawImage scaling and full-screen redraws are slow; use DIB section + BitBlt.
- Test visuals with `QdOledSaver.scr /shot <id> out.png w h secs`, not fullscreen.
- .NET Framework `Screen.DeviceName` has trailing NULs; trim before EnumDisplayDevices.
- User's OLED: Alienware AW2726DM, hardware ID DELD1E7, 2560x1440.

## Response Style

Answer concisely.
