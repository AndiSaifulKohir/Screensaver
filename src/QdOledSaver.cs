// QD-OLED Saver - a burn-in friendly Windows screensaver.
// Written for the C# 5 compiler that ships with Windows (.NET Framework 4.x csc.exe),
// so avoid newer syntax (no string interpolation, ?., expression-bodied members, out var).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("QD-OLED Saver")]
[assembly: System.Reflection.AssemblyProduct("QD-OLED Saver")]
[assembly: System.Reflection.AssemblyVersion("1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.0")]

namespace QdOledSaver
{
    // ------------------------------------------------------------------ entry point
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        static void Main(string[] args)
        {
            // Per-monitor DPI awareness: without it Windows bitmap-stretches (blurs) our output on any
            // monitor whose scaling differs from the main one, e.g. a 100% OLED next to a 150% laptop panel.
            bool dpiSet = false;
            try { dpiSet = SetProcessDpiAwarenessContext(new IntPtr(-4) /*PER_MONITOR_AWARE_V2*/); } catch { }
            if (!dpiSet) { try { SetProcessDPIAware(); } catch { } }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string mode = "/c";
            string arg = null;
            if (args.Length > 0)
            {
                string first = args[0].Trim().ToLowerInvariant();
                mode = first.Length >= 2 ? first.Substring(0, 2) : first;
                if (first.Length > 3 && first[2] == ':') arg = first.Substring(3);
                else if (args.Length > 1) arg = args[1];
            }

            if (args.Length > 2 && args[0].ToLowerInvariant() == "/shot")
            {
                // Developer helper: QdOledSaver.scr /shot <effectId> <out.png> [width height seconds]
                int id = int.Parse(args[1]);
                int w = args.Length > 3 ? int.Parse(args[3]) : 1280;
                int hgt = args.Length > 4 ? int.Parse(args[4]) : 720;
                double secs = args.Length > 5 ? double.Parse(args[5]) : 20;
                RenderShot(id, args[2], w, hgt, secs);
            }
            else if (args.Length > 1 && args[0].ToLowerInvariant() == "/icon")
            {
                // Used by install.ps1: writes the icon file for the shortcuts.
                TrayApp.WriteIcon(args[1]);
            }
            else if (args.Length > 0 && args[0].ToLowerInvariant() == "/monitors")
            {
                // Diagnostic: list connected monitors and their hardware IDs.
                MessageBox.Show(Monitors.DescribeAll(), "QD-OLED Saver - monitors");
            }
            else if (args.Length > 0 && args[0].ToLowerInvariant() == "/tray")
            {
                // Notification-area icon with a quick menu (settings, start now, on/off, idle time).
                TrayApp.Run();
            }
            else if (args.Length > 0 && args[0].ToLowerInvariant() == "/idle")
            {
                // The on/off shortcut: /idle [minutes] lets Windows start the saver after idle time, or stops that.
                int minutes;
                if (args.Length < 2 || !int.TryParse(args[1], out minutes) || minutes < 1) minutes = 5;
                TrayApp.ToggleIdleStart(Math.Min(minutes, 240));
            }
            else if (mode == "/s")
            {
                // Extra flags: /oled = only the chosen monitor, others stay usable;
                // /esc = ignore mouse and other keys, only Esc exits;
                // /now = started by hand: ignore the hand still moving, and say so if the monitor is missing.
                RunFullscreen(HasFlag(args, "/oled"), HasFlag(args, "/esc"), HasFlag(args, "/now"));
            }
            else if (mode == "/p")
            {
                long h;
                if (arg != null && long.TryParse(arg, out h))
                    Application.Run(new SaverForm(new IntPtr(h), Settings.Load()));
            }
            else
            {
                Application.Run(new ConfigForm());
            }
        }


        static bool HasFlag(string[] args, string flag)
        {
            for (int i = 1; i < args.Length; i++)
                if (string.Equals(args[i].Trim(), flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public const string RunningMutexName = @"Local\QdOledSaverRunning";
        public const string StopEventName = @"Local\QdOledSaverStop";

        // Low-level keyboard hook: sees Esc even while another app has focus (the key is passed on, not eaten).
        delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        static LowLevelKeyboardProc hookProc; // kept in a field so the GC doesn't collect it
        static IntPtr hook;
        static volatile bool escPressed;

        static IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && (wParam.ToInt32() == 0x0100 /*WM_KEYDOWN*/ || wParam.ToInt32() == 0x0104 /*WM_SYSKEYDOWN*/)
                && Marshal.ReadInt32(lParam) == 0x1B /*VK_ESCAPE*/)
                escPressed = true;
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        static bool KeyDown(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

        // True during the first second of a start by hand: the saver ignores mouse and keys.
        public static volatile bool Settling;
        // Set by system events (which may arrive on another thread); the poll below acts on it.
        static volatile bool leave;

        static void RunFullscreen(bool oledFlag, bool escOnly, bool now)
        {
            // Without this .NET opens an error dialog and the saver stays on screen behind it.
            Application.ThreadException += delegate(object o, System.Threading.ThreadExceptionEventArgs e) { Guard.Fail(e.Exception); };
            bool shown = false;
            try { shown = ShowSaver(oledFlag, escOnly, now); }
            catch (Exception ex) { shown = true; Guard.Fail(ex); }
            // Leave without the .NET shutdown, which could itself get stuck with the windows still on screen.
            if (shown) Guard.EndProcess(0);
        }

        // False when nothing was shown.
        static bool ShowSaver(bool oledFlag, bool escOnly, bool now)
        {
            Settings s = Settings.Load();
            Screen[] screens = Screen.AllScreens;
            List<Screen> targets = new List<Screen>();
            foreach (Screen screen in screens)
                if (s.Monitor == Settings.AllMonitors || Monitors.HardwareIds(screen).Contains(s.Monitor))
                    targets.Add(screen);

            // The chosen (OLED) monitor isn't connected: do nothing, Windows just turns the display off as usual.
            if (targets.Count == 0)
            {
                if (now) MessageBox.Show(Monitors.Label(s.Monitor) + " isn't connected, so the screensaver does nothing.",
                                         "QD-OLED Saver", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            // Other monitors stay on and usable (only meaningful when one monitor is chosen).
            bool othersOn = (oledFlag || s.OthersStayOn) && s.Monitor != Settings.AllMonitors;

            bool firstInstance;
            using (System.Threading.Mutex running = new System.Threading.Mutex(true, RunningMutexName, out firstInstance))
            using (System.Threading.EventWaitHandle stop = new System.Threading.EventWaitHandle(
                       false, System.Threading.EventResetMode.ManualReset, StopEventName))
            {
                if (!firstInstance) return false; // a saver is already running (e.g. Windows' idle start during an Esc-only run)
                stop.Reset();
                Settling = now;
                Guard.Start();

                int seed = Environment.TickCount;
                foreach (Screen screen in screens)
                {
                    bool target = targets.Contains(screen);
                    if (othersOn && !target) continue; // leave this monitor alone
                    // Effects on the chosen monitor(s); every other screen is plain black.
                    SaverForm f = new SaverForm(screen.Bounds, s, seed++, !target, othersOn, escOnly);
                    f.Show();
                    Guard.Beat();
                }

                // When others stay on: exit once the mouse enters the OLED. If it starts there, a /oled (tray)
                // start waits until it has left once; an idle start exits on a real move, like a normal saver.
                Point start = Cursor.Position;
                bool startInside = InAny(targets, start);
                bool armed = !startInside;

                // Keys and buttons that were already down don't count until they are released.
                bool[] held = new bool[255];
                for (int k = 1; k < held.Length; k++) held[k] = KeyDown(k);

                // Windows ends a saver that it started itself when the display turns off or the PC locks.
                // One started by hand has to do that on its own, or it would still cover the screen afterwards.
                SystemEvents.DisplaySettingsChanged += delegate { leave = true; };
                SystemEvents.PowerModeChanged += delegate(object o, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Suspend) leave = true; };
                SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock) leave = true; };

                Stopwatch age = Stopwatch.StartNew();
                Timer poll = new Timer();
                poll.Interval = 50;
                poll.Tick += delegate
                {
                    Guard.Beat();
                    if (escPressed || leave || stop.WaitOne(0)) { poll.Stop(); Guard.Quit(); return; }
                    // The hook can be dropped by Windows, so look at Esc directly as well.
                    if (escOnly) { if (KeyDown(0x1B /*VK_ESCAPE*/)) { poll.Stop(); Guard.Quit(); } return; }
                    Point p = Cursor.Position;
                    if (Settling)
                    {
                        start = p;
                        if (age.ElapsedMilliseconds < 1000) return;
                        for (int k = 1; k < held.Length; k++) held[k] = KeyDown(k);
                        Settling = false;
                    }
                    bool moved = Math.Abs(p.X - start.X) > 8 || Math.Abs(p.Y - start.Y) > 8;
                    if (!othersOn)
                    {
                        // The windows also react to input themselves; this works when another app has the focus.
                        bool pressed = false;
                        for (int k = 1; k < held.Length; k++)
                        {
                            bool down = KeyDown(k);
                            if (down && !held[k]) pressed = true;
                            if (!down) held[k] = false;
                        }
                        if (moved || pressed) { poll.Stop(); Guard.Quit(); }
                        return;
                    }
                    bool inside = InAny(targets, p);
                    if (!inside) { armed = true; return; }
                    if (armed || (!oledFlag && moved)) { poll.Stop(); Guard.Quit(); }
                };
                poll.Start();

                if (escOnly)
                {
                    hookProc = KeyboardHook;
                    hook = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, hookProc, GetModuleHandle(null), 0);
                }
                try { Application.Run(); }
                finally
                {
                    if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
                    poll.Dispose();
                    running.ReleaseMutex();
                }
            }
            return true;
        }

        static bool InAny(List<Screen> screens, Point p)
        {
            foreach (Screen sc in screens) if (sc.Bounds.Contains(p)) return true;
            return false;
        }

        static void RenderShot(int id, string path, int w, int h, double secs)
        {
            Settings s = Settings.Load();
            Effect e = Effect.Create(id, s);
            e.Init(w, h, s.Brightness / 100f, new Random(42));
            using (Bitmap bmp = new Bitmap(w, h))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                for (double t = 0; t < secs; t += 1.0 / 30)
                {
                    e.Update(1f / 30f);
                    if (t > secs - 1.0) { g.Clear(Color.Black); e.Draw(g); } // warm up Draw state
                }
                g.Clear(Color.Black);
                e.Draw(g);
                bmp.Save(path, ImageFormat.Png);
            }
            e.Dispose();
        }
    }

    // ------------------------------------------------------------------ guard against getting stuck
    // Drawing, mouse, keys and closing all run on one thread. If that thread stops, the saver freezes and
    // nothing can close it. This second thread notices that, writes down where it stopped, and ends the process.
    static class Guard
    {
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint exitCode);
        const int CheckMs = 250, SilentChecks = 20 /*5 s*/, QuitChecks = 8 /*2 s*/, LogWaitMs = 1000;

        // What the UI thread is doing, for the log. Only plain writes, so that it costs nothing.
        public static volatile string Step = "start";
        public static volatile int EffectId = -1;

        static volatile int beats;
        static volatile bool quitting, failed;
        static volatile string problem;
        static System.Threading.Thread ui;
        static readonly Stopwatch age = new Stopwatch();
        static readonly System.Threading.AutoResetEvent writeLog = new System.Threading.AutoResetEvent(false);
        static readonly System.Threading.AutoResetEvent logDone = new System.Threading.AutoResetEvent(false);

        static string LogPath
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"QdOledSaver\saver.log"); }
        }

        public static void Start()
        {
            ui = System.Threading.Thread.CurrentThread;
            age.Start();
            Marshal.Prelink(typeof(Guard).GetMethod("TerminateProcess", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
            // The log has its own thread, made in advance: if writing gets stuck too, the process still ends.
            System.Threading.Thread log = new System.Threading.Thread(LogLoop);
            log.IsBackground = true;
            log.Start();
            System.Threading.Thread watch = new System.Threading.Thread(Watch);
            watch.IsBackground = true;
            watch.Priority = System.Threading.ThreadPriority.AboveNormal;
            watch.Start();
        }

        public static void Beat() { beats++; } // UI thread only

        public static void Quit()
        {
            Step = "close";
            quitting = true;
            Application.Exit();
        }

        // An error in the saver: note the first one and close.
        public static void Fail(Exception ex)
        {
            if (failed) return;
            failed = true;
            Write("error: " + ex);
            Quit();
        }

        public static void EndProcess(uint code) { TerminateProcess(new IntPtr(-1) /*this process*/, code); }

        // Counts its own checks instead of looking at the clock, so time spent asleep doesn't count as silence.
        static void Watch()
        {
            int last = beats, silent = 0, closing = 0;
            while (true)
            {
                System.Threading.Thread.Sleep(CheckMs);
                if (beats != last) { last = beats; silent = 0; } else silent++;
                if (quitting) closing++;
                if (closing >= QuitChecks) problem = "stuck: did not close within 2 s";
                else if (silent >= SilentChecks) problem = "stuck: no response for 5 s";
                else continue;
                writeLog.Set();
                logDone.WaitOne(LogWaitMs);
                EndProcess(2);
            }
        }

        static void LogLoop()
        {
            writeLog.WaitOne();
            Write(problem);
            try { Write("stack:" + Environment.NewLine + UiStack()); } catch { }
            logDone.Set();
        }

        // Obsolete because it can block; here that only costs the log thread its one second.
#pragma warning disable 618
        static string UiStack()
        {
            ui.Suspend();
            return new StackTrace(ui, false).ToString();
        }
#pragma warning restore 618

        static void Write(string what)
        {
            try
            {
                int id = EffectId;
                string effect = id >= 0 && id < Settings.EffectNames.Length ? Settings.EffectNames[id] : "none";
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogPath));
                System.IO.File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) +
                    " | effect " + effect + " | ran " + (int)age.Elapsed.TotalSeconds + " s | step " + Step + " | " + what + Environment.NewLine);
            }
            catch { } // no log is better than no exit
        }
    }

    // ------------------------------------------------------------------ monitor detection
    static class Monitors
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

        public static bool IsConnected(string id)
        {
            foreach (Screen sc in Screen.AllScreens)
                if (HardwareIds(sc).Contains(id)) return true;
            return false;
        }

        // Hardware IDs (e.g. "DELD1E7") of the physical monitor(s) showing this screen.
        // DeviceID looks like MONITOR\DELD1E7\{4d36e96e-...}\0003.
        public static List<string> HardwareIds(Screen s)
        {
            List<string> ids = new List<string>();
            // .NET Framework's Screen.DeviceName can carry trailing NUL garbage; cut it off.
            string dev = s.DeviceName;
            int nul = dev.IndexOf('\0');
            if (nul >= 0) dev = dev.Substring(0, nul);
            for (uint i = 0; i < 16; i++)
            {
                DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (!EnumDisplayDevices(dev, i, ref dd, 0)) break;
                string[] parts = (dd.DeviceID ?? "").Split('\\');
                if (parts.Length > 1 && parts[1].Length > 0) ids.Add(parts[1].ToUpperInvariant());
            }
            return ids;
        }

        static Dictionary<string, string> names;

        // Model name from the monitor's EDID via WMI, e.g. "AW2726DM". Falls back to the ID.
        public static string FriendlyName(string id)
        {
            if (names == null)
            {
                names = new Dictionary<string, string>();
                try
                {
                    using (System.Management.ManagementObjectSearcher q = new System.Management.ManagementObjectSearcher(
                        @"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                    {
                        foreach (System.Management.ManagementObject mo in q.Get())
                        {
                            string[] parts = ((string)mo["InstanceName"]).Split('\\');
                            ushort[] raw = mo["UserFriendlyName"] as ushort[];
                            if (parts.Length < 2 || raw == null) continue;
                            System.Text.StringBuilder sb = new System.Text.StringBuilder();
                            foreach (ushort c in raw) if (c != 0) sb.Append((char)c);
                            names[parts[1].ToUpperInvariant()] = sb.ToString().Trim();
                        }
                    }
                }
                catch { }
            }
            string n;
            return names.TryGetValue(id, out n) && n.Length > 0 ? n : id;
        }

        public static string Label(string id) { string n = FriendlyName(id); return n == id ? id : n + " (" + id + ")"; }

        public static string DescribeAll()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (Screen s in Screen.AllScreens)
            {
                List<string> ids = HardwareIds(s);
                List<string> labels = new List<string>();
                foreach (string id in ids) labels.Add(Label(id));
                sb.AppendLine(s.DeviceName + "  " + s.Bounds.Width + "x" + s.Bounds.Height +
                              (s.Primary ? "  (main)" : "") + "  ->  " + (labels.Count > 0 ? string.Join(", ", labels.ToArray()) : "unknown"));
            }
            sb.AppendLine();
            sb.AppendLine("Effects run on: " + (Settings.Load().Monitor == Settings.AllMonitors ? "all monitors" : Label(Settings.Load().Monitor)));
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ settings
    class Settings
    {
        public const int Cycle = 0, Clock = 1, Stars = 2, Aurora = 3, Black = 4;
        public static readonly string[] EffectNames =
            { "Cycle (Clock, Starfield, Aurora)", "Drifting Clock", "Starfield", "Aurora", "Pure Black (panel rest)" };

        public int Effect = Cycle;
        public int Brightness = 60;        // percent, 10..100
        public int CycleMinutes = 5;       // 1..60
        public int BlackAfterMinutes = 30; // 0 = never
        public bool Clock24h = true;
        // Hardware ID of the monitor that gets the effects (other screens go black).
        // DELD1E7 = Alienware AW2726DM. "*" = run effects on every monitor.
        public string Monitor = "DELD1E7";
        public const string AllMonitors = "*";
        // True: only the chosen monitor runs the saver; other monitors stay on and usable.
        public bool OthersStayOn = false;

        const string KeyPath = @"Software\QdOledSaver";

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k != null)
                    {
                        s.Effect = Clamp(ReadInt(k, "Effect", s.Effect), 0, EffectNames.Length - 1);
                        s.Brightness = Clamp(ReadInt(k, "Brightness", s.Brightness), 10, 100);
                        s.CycleMinutes = Clamp(ReadInt(k, "CycleMinutes", s.CycleMinutes), 1, 60);
                        s.BlackAfterMinutes = Clamp(ReadInt(k, "BlackAfterMinutes", s.BlackAfterMinutes), 0, 240);
                        s.Clock24h = ReadInt(k, "Clock24h", 1) != 0;
                        s.OthersStayOn = ReadInt(k, "OthersStayOn", 0) != 0;
                        string m = k.GetValue("Monitor") as string;
                        if (!string.IsNullOrEmpty(m)) s.Monitor = m.Trim().ToUpperInvariant();
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                k.SetValue("Effect", Effect, RegistryValueKind.DWord);
                k.SetValue("Brightness", Brightness, RegistryValueKind.DWord);
                k.SetValue("CycleMinutes", CycleMinutes, RegistryValueKind.DWord);
                k.SetValue("BlackAfterMinutes", BlackAfterMinutes, RegistryValueKind.DWord);
                k.SetValue("Clock24h", Clock24h ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("OthersStayOn", OthersStayOn ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("Monitor", Monitor, RegistryValueKind.String);
            }
        }

        static int ReadInt(RegistryKey k, string name, int def)
        {
            object v = k.GetValue(name);
            if (v is int) return (int)v;
            int r;
            if (v != null && int.TryParse(v.ToString(), out r)) return r;
            return def;
        }

        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    // ------------------------------------------------------------------ effects
    abstract class Effect : IDisposable
    {
        protected int W, H;
        protected float Bright;
        protected Random Rng;

        public virtual void Init(int w, int h, float bright, Random rng)
        {
            W = Math.Max(1, w); H = Math.Max(1, h); Bright = bright; Rng = rng;
        }
        public abstract bool Update(float dt); // returns true when a redraw is needed
        public abstract void Draw(Graphics g);
        public virtual void Dispose() { }
        public virtual bool IsStatic { get { return false; } }
        // Area that changed in the last Update; Rectangle.Empty means "the whole screen".
        public virtual Rectangle Dirty { get { return Rectangle.Empty; } }
        // True when Draw paints every pixel itself, so the window needn't clear first.
        public virtual bool CoversScreen { get { return false; } }

        public static Effect Create(int id, Settings s)
        {
            switch (id)
            {
                case Settings.Clock: return new ClockEffect(s.Clock24h);
                case Settings.Stars: return new StarfieldEffect();
                case Settings.Aurora: return new AuroraEffect();
                default: return new BlackEffect();
            }
        }

        public static Color Hsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb(To255(r + m), To255(g + m), To255(b + m));
        }

        protected static int To255(double v)
        {
            int i = (int)(v * 255 + 0.5);
            return i < 0 ? 0 : (i > 255 ? 255 : i);
        }
    }

    class BlackEffect : Effect
    {
        public override bool Update(float dt) { return false; }
        public override void Draw(Graphics g) { }
        public override bool IsStatic { get { return true; } }
    }

    // A dim clock that slowly bounces around so no pixel stays lit; hue drifts over time.
    class ClockEffect : Effect
    {
        readonly bool h24;
        Font timeFont, dateFont;
        float x, y, vx, vy;
        double hue, cachedHue = double.NaN;
        string timeText = "", dateText = "";
        // Text pre-rendered once; per frame we only blit it. A Dib and not a Bitmap: GDI+ DrawImage to the screen
        // made the UI thread wait for the display about half of the time.
        Dib cache;
        Rectangle lastRect, dirty;

        public ClockEffect(bool h24) { this.h24 = h24; }

        public override void Init(int w, int h, float bright, Random rng)
        {
            base.Init(w, h, bright, rng);
            float fs = Math.Max(10f, H / 6.5f);
            timeFont = new Font("Segoe UI Light", fs, FontStyle.Regular, GraphicsUnit.Pixel);
            dateFont = new Font("Segoe UI", Math.Max(6f, fs * 0.2f), FontStyle.Regular, GraphicsUnit.Pixel);
            x = (float)(Rng.NextDouble() * W * 0.5);
            y = (float)(Rng.NextDouble() * H * 0.5);
            double ang = (25 + Rng.NextDouble() * 40) * Math.PI / 180; // avoid near-horizontal/vertical paths
            float speed = H * 0.03f;
            vx = (float)Math.Cos(ang) * speed * (Rng.Next(2) == 0 ? -1 : 1);
            vy = (float)Math.Sin(ang) * speed * (Rng.Next(2) == 0 ? -1 : 1);
            hue = Rng.Next(360);
        }

        void RenderCache(string t, string d)
        {
            timeText = t; dateText = d; cachedHue = hue;
            SizeF ts, ds;
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics pg = Graphics.FromImage(probe))
            {
                ts = pg.MeasureString(t, timeFont);
                ds = pg.MeasureString(d, dateFont);
            }
            int bw = (int)Math.Ceiling(Math.Max(ts.Width, ds.Width)) + 2;
            int bh = (int)Math.Ceiling(ts.Height * 0.92f + ds.Height) + 2;
            if (cache == null || cache.Width != bw || cache.Height != bh)
            {
                if (cache != null) cache.Dispose();
                cache = new Dib(bw, bh);
            }
            using (Bitmap view = new Bitmap(bw, bh, bw * 4, PixelFormat.Format32bppPArgb, cache.Bits)) // same pixels, no copy
            using (Graphics g = Graphics.FromImage(view))
            using (SolidBrush tb = new SolidBrush(Hsv(hue, 0.55, Bright)))
            using (SolidBrush db = new SolidBrush(Hsv(hue + 30, 0.35, Bright * 0.6)))
            {
                g.Clear(Color.Black);
                // Grayscale AA: ClearType assumes RGB stripes and fringes on QD-OLED's triangular subpixels.
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.DrawString(t, timeFont, tb, (bw - ts.Width) / 2, 0);
                g.DrawString(d, dateFont, db, (bw - ds.Width) / 2, ts.Height * 0.92f);
            }
        }

        public override bool Update(float dt)
        {
            hue += dt * 0.6; // full colour cycle every 10 minutes
            DateTime now = DateTime.Now;
            string t = now.ToString(h24 ? "HH:mm" : "h:mm tt");
            string d = now.ToString("dddd, d MMMM");
            bool rerender = cache == null || t != timeText || d != dateText || Math.Abs(hue - cachedHue) > 1.0;
            if (rerender) RenderCache(t, d);

            x += vx * dt; y += vy * dt;
            float maxX = Math.Max(0, W - cache.Width), maxY = Math.Max(0, H - cache.Height);
            if (x < 0) { x = 0; vx = Math.Abs(vx); }
            if (x > maxX) { x = maxX; vx = -Math.Abs(vx); }
            if (y < 0) { y = 0; vy = Math.Abs(vy); }
            if (y > maxY) { y = maxY; vy = -Math.Abs(vy); }

            Rectangle r = new Rectangle((int)x, (int)y, cache.Width, cache.Height);
            if (r == lastRect && !rerender) return false; // nothing visibly changed
            dirty = lastRect.IsEmpty ? r : Rectangle.Union(lastRect, r);
            lastRect = r;
            return true;
        }

        public override Rectangle Dirty { get { return dirty; } }
        public override bool CoversScreen { get { return true; } }

        public override void Draw(Graphics g)
        {
            // Paint the text block, then black only around it: each pixel is written once, so no flicker
            // even though the window isn't double-buffered.
            if (cache != null)
            {
                cache.Blit(g, lastRect.X, lastRect.Y, lastRect.Width, lastRect.Height);
                g.ExcludeClip(lastRect);
            }
            g.FillRectangle(Brushes.Black, new Rectangle(0, 0, W, H));
            g.ResetClip();
        }

        public override void Dispose()
        {
            if (timeFont != null) timeFont.Dispose();
            if (dateFont != null) dateFont.Dispose();
            if (cache != null) cache.Dispose();
        }
    }

    // Stars flying towards the viewer: tiny lit points on true black (very low average brightness).
    class StarfieldEffect : Effect
    {
        struct Star { public float X, Y, Z; public int Tint; }
        static readonly Color[] Tints =
        {
            Color.FromArgb(255, 255, 255), Color.FromArgb(255, 255, 255), Color.FromArgb(170, 200, 255),
            Color.FromArgb(255, 205, 160), Color.FromArgb(140, 255, 230), Color.FromArgb(255, 160, 220)
        };
        Star[] stars;
        float f, time;
        // Stars are plotted straight into a screen-sized pixel buffer. Each frame only the previous
        // star pixels are erased and redrawn, then the buffer is blitted once (no full-screen clear).
        Dib dib;
        int[] prevX, prevY, prevS; // last drawn box of each star, for erasing

        public override void Init(int w, int h, float bright, Random rng)
        {
            base.Init(w, h, bright, rng);
            int count = Settings.Clamp(W * H / 3600, 40, 1000);
            stars = new Star[count];
            prevX = new int[count]; prevY = new int[count]; prevS = new int[count];
            for (int i = 0; i < count; i++) { Respawn(ref stars[i]); stars[i].Z = (float)(0.05 + Rng.NextDouble() * 0.95); }
            f = Math.Max(W, H) * 0.5f;
            time = (float)(Rng.NextDouble() * 1000);
            dib = new Dib(W, H);
        }

        public override bool CoversScreen { get { return true; } }

        void Respawn(ref Star s)
        {
            s.X = (float)(Rng.NextDouble() * 2 - 1);
            s.Y = (float)(Rng.NextDouble() * 2 - 1);
            s.Z = 1f;
            s.Tint = Rng.Next(Tints.Length);
        }

        public override bool Update(float dt)
        {
            time += dt;
            for (int i = 0; i < stars.Length; i++)
            {
                stars[i].Z -= dt * 0.12f;
                if (stars[i].Z < 0.02f) Respawn(ref stars[i]);
            }
            Render();
            return true;
        }

        unsafe void Render()
        {
            int* px = (int*)dib.Bits;
            // 1) erase last frame's stars
            for (int i = 0; i < stars.Length; i++)
            {
                int s = prevS[i];
                if (s == 0) continue;
                int x0 = Math.Max(0, prevX[i]), y0 = Math.Max(0, prevY[i]);
                int x1 = Math.Min(W, prevX[i] + s), y1 = Math.Min(H, prevY[i] + s);
                for (int y = y0; y < y1; y++)
                {
                    int* row = px + (long)y * W;
                    for (int x = x0; x < x1; x++) row[x] = 0;
                }
                prevS[i] = 0;
            }
            // 2) draw this frame's stars as small anti-aliased discs.
            // The vanishing point wanders slowly so the centre is never a fixed spot.
            float cx = W * (0.5f + 0.12f * (float)Math.Sin(time * 0.031));
            float cy = H * (0.5f + 0.12f * (float)Math.Sin(time * 0.023 + 1.3));
            float maxSize = Math.Max(1.5f, H / 220f);
            for (int i = 0; i < stars.Length; i++)
            {
                Star st = stars[i];
                float sx = cx + st.X / st.Z * f, sy = cy + st.Y / st.Z * f;
                if (sx < -10 || sy < -10 || sx > W + 10 || sy > H + 10) { Respawn(ref stars[i]); continue; }
                // Brightness/size grow as the star approaches; fade in right after spawning.
                float k = Math.Min(1f, (1 - st.Z) * 1.4f);
                float fadeIn = Math.Min(1f, (1 - st.Z) * 12f);
                float r = (1.5f + k * k * maxSize) * 0.5f;
                Color t = Tints[st.Tint];
                float a = (0.45f + 0.55f * k) * fadeIn * Bright;
                float cr = t.R * a, cg = t.G * a, cb = t.B * a;

                int bx = (int)Math.Floor(sx - r), by = (int)Math.Floor(sy - r);
                int size = (int)Math.Ceiling(r * 2) + 1;
                prevX[i] = bx; prevY[i] = by; prevS[i] = size;
                int x1 = Math.Min(W, bx + size), y1 = Math.Min(H, by + size);
                for (int y = Math.Max(0, by); y < y1; y++)
                {
                    int* row = px + (long)y * W;
                    float dy = y + 0.5f - sy;
                    for (int x = Math.Max(0, bx); x < x1; x++)
                    {
                        float dx = x + 0.5f - sx;
                        float cov = r + 0.5f - (float)Math.Sqrt(dx * dx + dy * dy); // pixel coverage
                        if (cov <= 0) continue;
                        if (cov > 1) cov = 1;
                        int old = row[x];
                        int nr = Math.Max((old >> 16) & 255, (int)(cr * cov));
                        int ng = Math.Max((old >> 8) & 255, (int)(cg * cov));
                        int nb = Math.Max(old & 255, (int)(cb * cov));
                        row[x] = (nr << 16) | (ng << 8) | nb;
                    }
                }
            }
        }

        public override void Draw(Graphics g) { dib.Blit(g, W, H); }

        public override void Dispose() { if (dib != null) dib.Dispose(); }
    }

    // Slowly moving aurora curtains in saturated colours. Rendered small and scaled up;
    // everything away from the curtains is clamped to exact black so those pixels stay off.
    class AuroraEffect : Effect
    {
        // Output is built at half the screen resolution in a GDI DIB section and stretched by GDI
        // (far faster than GDI+ scaling; the aurora is soft, so the 2x pixel doubling is invisible).
        Dib dib;
        int ow, oh;               // DIB size
        int bw, bh;               // low-res field size
        int[] buf, rows;          // low-res field, horizontally upscaled rows
        int[] xi0, xi1, xw, yi0, yi1, yw;
        bool[] rowLit;
        double t, hueBase;
        float pending;
        bool first = true;
        const int Curtains = 3;
        float[] center = new float[Curtains], thick = new float[Curtains], shimmer = new float[Curtains];
        float[][] colLow = new float[Curtains][], colHigh = new float[Curtains][];

        public override void Init(int w, int h, float bright, Random rng)
        {
            base.Init(w, h, bright, rng);
            bw = Math.Min(240, Math.Max(16, W));
            bh = Math.Max(9, (int)Math.Round(bw * (double)H / W));
            ow = Math.Max(1, (W + 1) / 2);
            oh = Math.Max(1, (H + 1) / 2);
            buf = new int[bw * bh];
            rows = new int[bh * ow];
            rowLit = new bool[bh];
            dib = new Dib(ow, oh);
            BuildMap(ow, bw, out xi0, out xi1, out xw);
            BuildMap(oh, bh, out yi0, out yi1, out yw);
            t = Rng.NextDouble() * 1000;
            hueBase = 120 + Rng.NextDouble() * 60; // start in green/teal, classic aurora
            for (int c = 0; c < Curtains; c++) { colLow[c] = new float[3]; colHigh[c] = new float[3]; }
        }

        static void Rgb(Color c, float[] dst) { dst[0] = c.R / 255f; dst[1] = c.G / 255f; dst[2] = c.B / 255f; }

        // For each destination pixel: the two source samples and the blend weight (0..256), pixel-centre aligned.
        static void BuildMap(int dst, int src, out int[] i0, out int[] i1, out int[] w)
        {
            i0 = new int[dst]; i1 = new int[dst]; w = new int[dst];
            for (int i = 0; i < dst; i++)
            {
                double s = (i + 0.5) * src / dst - 0.5;
                if (s < 0) s = 0;
                int a = (int)s;
                if (a > src - 1) a = src - 1;
                i0[i] = a;
                i1[i] = Math.Min(a + 1, src - 1);
                w[i] = (int)((s - a) * 256);
            }
        }

        static int Lerp(int p, int q, int w)
        {
            uint up = (uint)p, uq = (uint)q, iw = (uint)(256 - w), uw = (uint)w;
            uint rb = (((up & 0xFF00FFu) * iw + (uq & 0xFF00FFu) * uw) >> 8) & 0xFF00FFu;
            uint g = (((up & 0x00FF00u) * iw + (uq & 0x00FF00u) * uw) >> 8) & 0x00FF00u;
            return (int)(rb | g);
        }

        void Upscale()
        {
            // Most of the frame is pure black, so skip all-black rows and pixels.
            for (int sy = 0; sy < bh; sy++)
            {
                int so = sy * bw, ro = sy * ow;
                bool any = false;
                for (int x = 0; x < bw; x++) if (buf[so + x] != 0) { any = true; break; }
                rowLit[sy] = any;
                if (!any) continue;
                for (int x = 0; x < ow; x++)
                {
                    int p = buf[so + xi0[x]], q = buf[so + xi1[x]];
                    rows[ro + x] = (p | q) == 0 ? 0 : Lerp(p, q, xw[x]);
                }
            }
            // Vertical pass writes straight into the DIB via pointers (no bounds checks, no extra copy).
            unsafe
            {
                fixed (int* rp = rows)
                {
                    int* o = (int*)dib.Bits;
                    for (int y = 0; y < oh; y++)
                    {
                        int* end = o + ow;
                        bool la = rowLit[yi0[y]], lb = rowLit[yi1[y]];
                        if (!la && !lb) { while (o < end) *o++ = 0; continue; }
                        int* pa = rp + yi0[y] * ow;
                        int* pb = rp + yi1[y] * ow;
                        uint uw = (uint)yw[y], iw = 256 - uw;
                        if (!la) iw = 0; // an unlit row is black: only the lit row contributes
                        if (!lb) uw = 0;
                        while (o < end)
                        {
                            uint p = (uint)*pa++, q = (uint)*pb++;
                            if ((p | q) == 0) { *o++ = 0; continue; }
                            uint rb = (((p & 0xFF00FFu) * iw + (q & 0xFF00FFu) * uw) >> 8) & 0xFF00FFu;
                            uint g = (((p & 0x00FF00u) * iw + (q & 0x00FF00u) * uw) >> 8) & 0x00FF00u;
                            *o++ = (int)(rb | g);
                        }
                    }
                }
            }
        }

        public override bool Update(float dt)
        {
            t += dt;
            // Motion is slow, so ~30 fps is plenty for this effect and halves the CPU cost.
            pending += dt;
            const float interval = 1f / 30f;
            if (pending < interval - 0.001f && !first) return false;
            pending = 0; first = false;
            double hb = hueBase + t * 0.5; // whole palette rotates every 12 minutes
            for (int c = 0; c < Curtains; c++)
            {
                Rgb(Hsv(hb + c * 55, 0.95, 1.0), colLow[c]);
                Rgb(Hsv(hb + c * 55 + 70, 0.85, 1.0), colHigh[c]);
            }

            float gain = Bright;
            for (int x = 0; x < bw; x++)
            {
                double nx = x / (double)bw;
                for (int c = 0; c < Curtains; c++)
                {
                    center[c] = (float)(0.30 + c * 0.17
                        + 0.09 * Math.Sin(nx * 5.0 + t * 0.11 + c * 2.1)
                        + 0.05 * Math.Sin(nx * 12.0 - t * 0.19 + c * 0.7)
                        + 0.07 * Math.Sin(t * 0.027 + c * 1.9));
                    thick[c] = (float)(0.07 + 0.03 * Math.Sin(nx * 3.0 + t * 0.15 + c * 3.0));
                    double sh = 0.5 + 0.5 * Math.Sin(nx * 21.0 + t * 0.7 + c * 5.0) * Math.Sin(nx * 6.0 - t * 0.33 + c);
                    double fade = 0.55 + 0.45 * Math.Sin(nx * 2.2 + t * 0.05 + c * 4.0); // curtains thin out in places
                    shimmer[c] = (float)(Math.Max(0, sh) * fade);
                }
                for (int y = 0; y < bh; y++)
                {
                    float ny = y / (float)bh, r = 0, g = 0, b = 0;
                    for (int c = 0; c < Curtains; c++)
                    {
                        float d = (ny - center[c]) / thick[c];
                        // sharp lower edge, long soft glow upward (like real aurora)
                        // (cheap rational falloff instead of Math.Exp: this loop runs ~100k times per frame)
                        float q = d > 0 ? 1 + d * d * 2.5f : 1 + d * d * 0.18f;
                        float i = shimmer[c] / (q * q);
                        if (i < 0.003f) continue;
                        float up = d < 0 ? Math.Min(1f, -d / 3f) : 0f; // top of curtain shifts hue
                        float[] lo = colLow[c], hi = colHigh[c];
                        r += i * (lo[0] + (hi[0] - lo[0]) * up);
                        g += i * (lo[1] + (hi[1] - lo[1]) * up);
                        b += i * (lo[2] + (hi[2] - lo[2]) * up);
                    }
                    buf[y * bw + x] = (Px(r, gain) << 16) | (Px(g, gain) << 8) | Px(b, gain);
                }
            }
            Upscale();
            return true;
        }

        static int Px(float v, float gain)
        {
            v = (v - 0.03f) / 0.97f; // floor -> true black
            if (v <= 0) return 0;
            v = v * 1.6f / (1 + v * 1.1f) * gain; // soft tone-map, no hard clipping
            return To255(v);
        }

        public override bool CoversScreen { get { return true; } }

        public override void Draw(Graphics g) { dib.Blit(g, W, H); }

        public override void Dispose() { if (dib != null) dib.Dispose(); }
    }

    // A GDI DIB section: raw 32-bit pixels we write via pointers, blitted with BitBlt/StretchBlt.
    // Much faster than GDI+ for full-screen updates.
    sealed class Dib : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        const uint SRCCOPY = 0x00CC0020;

        public readonly int Width, Height;
        public readonly IntPtr Bits;   // top-down rows, stride = Width * 4, zero-initialised (black)
        IntPtr memDC, hbmp, oldObj;

        public Dib(int w, int h)
        {
            Width = w; Height = h;
            BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
            bi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bi.biWidth = w; bi.biHeight = -h; // negative = top-down
            bi.biPlanes = 1; bi.biBitCount = 32;
            memDC = CreateCompatibleDC(IntPtr.Zero);
            hbmp = CreateDIBSection(memDC, ref bi, 0, out Bits, IntPtr.Zero, 0);
            if (hbmp == IntPtr.Zero) { DeleteDC(memDC); throw new OutOfMemoryException("CreateDIBSection failed"); }
            oldObj = SelectObject(memDC, hbmp);
        }

        public void Blit(Graphics g, int dw, int dh) { Blit(g, 0, 0, dw, dh); }

        public void Blit(Graphics g, int x, int y, int dw, int dh)
        {
            GdiFlush();
            IntPtr hdc = g.GetHdc();
            try
            {
                if (dw == Width && dh == Height) BitBlt(hdc, x, y, dw, dh, memDC, 0, 0, SRCCOPY);
                else
                {
                    SetStretchBltMode(hdc, 3 /*COLORONCOLOR*/);
                    StretchBlt(hdc, x, y, dw, dh, memDC, 0, 0, Width, Height, SRCCOPY);
                }
            }
            finally { g.ReleaseHdc(hdc); }
        }

        public void Dispose()
        {
            if (memDC != IntPtr.Zero) { SelectObject(memDC, oldObj); DeleteDC(memDC); memDC = IntPtr.Zero; }
            if (hbmp != IntPtr.Zero) { DeleteObject(hbmp); hbmp = IntPtr.Zero; }
        }
    }

    // ------------------------------------------------------------------ saver window
    class SaverForm : Form
    {
        [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        readonly Settings settings;
        readonly bool preview;
        readonly IntPtr previewParent;
        readonly Random rng;
        readonly Timer timer = new Timer();
        readonly Stopwatch clock = new Stopwatch();
        Effect effect;
        int effectId = -1, cycleIndex;
        double lastTime, effectStart;
        Point mouseStart;
        bool mouseSeen;
        Size initSize;

        readonly bool blackOnly;   // non-target screens: plain black, no effects
        readonly bool othersOn;    // other monitors stay usable: never take focus; exit is handled by Program's poll
        readonly bool escOnly;     // ignore mouse and keys; only Esc (global hook in Program) exits
        Rectangle fullBounds;
        static Cursor blankCursor;

        public SaverForm(Rectangle bounds, Settings s, int seed, bool blackOnly, bool othersOn, bool escOnly) : this(s, seed)
        {
            this.blackOnly = blackOnly;
            this.othersOn = othersOn;
            this.escOnly = escOnly;
            fullBounds = bounds;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            if (othersOn) Cursor = BlankCursor(); // per-window, so the cursor stays visible on the other monitors
        }

        static Cursor BlankCursor()
        {
            if (blankCursor == null)
                using (Bitmap b = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                    blankCursor = new Cursor(b.GetHicon());
            return blankCursor;
        }

        // When other monitors stay on, showing or clicking the saver must not steal focus from the app in use.
        protected override bool ShowWithoutActivation { get { return othersOn; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (othersOn) cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/;
                return cp;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Esc-only: don't let Alt+F4 close one screen's window and leave the rest running.
            if (escOnly && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            // Moving onto a monitor with different scaling sends WM_DPICHANGED; we're per-monitor aware and
            // size ourselves in physical pixels, so ignore it and keep covering the screen exactly.
            if (m.Msg == 0x02E0 /*WM_DPICHANGED*/ && !preview)
            {
                if (Bounds != fullBounds) Bounds = fullBounds;
                return;
            }
            base.WndProc(ref m);
        }

        public SaverForm(IntPtr parent, Settings s) : this(s, Environment.TickCount)
        {
            preview = true;
            previewParent = parent;
            SetParent(Handle, parent);
            SetWindowLong(Handle, -16 /*GWL_STYLE*/, GetWindowLong(Handle, -16) | 0x40000000 /*WS_CHILD*/);
            RECT r;
            GetClientRect(parent, out r);
            Size = new Size(r.Right - r.Left, r.Bottom - r.Top);
            Location = Point.Empty;
        }

        SaverForm(Settings s, int seed)
        {
            settings = s;
            rng = new Random(seed);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            // No WinForms double buffer: effects paint every pixel once (or blit a finished frame),
            // and the extra full-screen buffer copy was the main CPU cost.
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
            timer.Interval = 15;
            timer.Tick += OnTick;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!preview && !othersOn) Cursor.Hide();
            if (!preview && Bounds != fullBounds) Bounds = fullBounds;
            cycleIndex = rng.Next(3);
            if (blackOnly) SetEffect(Settings.Black);
            else SetEffect(settings.Effect == Settings.Cycle ? cycleIndex + 1 : settings.Effect);
            clock.Start();
            timer.Start();
        }

        void SetEffect(int id)
        {
            if (effect != null) effect.Dispose();
            effectId = id;
            effect = Effect.Create(id, settings);
            initSize = ClientSize;
            effect.Init(ClientSize.Width, ClientSize.Height, settings.Brightness / 100f, rng);
            effectStart = clock.Elapsed.TotalSeconds;
            timer.Interval = effect.IsStatic ? 500 : 15; // don't burn power redrawing pure black
            Invalidate();
        }

        void OnTick(object sender, EventArgs e)
        {
            if (preview && !IsWindow(previewParent)) { Application.Exit(); return; }

            double now = clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.1, now - lastTime);
            lastTime = now;

            if (ClientSize != initSize && ClientSize.Width > 0) SetEffect(effectId);

            if (!preview && settings.BlackAfterMinutes > 0 && effectId != Settings.Black && now >= settings.BlackAfterMinutes * 60.0)
                SetEffect(Settings.Black);
            else if (!blackOnly && settings.Effect == Settings.Cycle && effectId != Settings.Black && now - effectStart >= settings.CycleMinutes * 60.0)
            {
                cycleIndex = (cycleIndex + 1) % 3;
                SetEffect(cycleIndex + 1);
            }

            if (!blackOnly) Guard.EffectId = effectId;
            Guard.Step = "update";
            bool redraw = effect.Update(dt);
            Guard.Step = "wait";
            if (redraw)
            {
                Rectangle d = effect.Dirty;
                if (d.IsEmpty) Invalidate(); else Invalidate(d); // repaint only what moved when possible
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Guard.Step = "draw";
            if (effect == null || !effect.CoversScreen) e.Graphics.FillRectangle(Brushes.Black, e.ClipRectangle);
            if (effect != null) effect.Draw(e.Graphics);
            Guard.Step = "wait";
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (preview || othersOn || escOnly) return; // othersOn: Program polls the cursor position instead
            if (Program.Settling) { mouseSeen = false; return; }
            if (!mouseSeen) { mouseSeen = true; mouseStart = e.Location; return; }
            if (Math.Abs(e.X - mouseStart.X) > 8 || Math.Abs(e.Y - mouseStart.Y) > 8) Guard.Quit();
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!preview && !escOnly && !Program.Settling) Guard.Quit(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!preview && !escOnly && !Program.Settling) Guard.Quit(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); if (effect != null) effect.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------ settings dialog
    class ConfigForm : Form
    {
        readonly ComboBox effect = new ComboBox();
        readonly TrackBar bright = new TrackBar();
        readonly Label brightVal = new Label();
        readonly NumericUpDown cycle = new NumericUpDown();
        readonly NumericUpDown blackAfter = new NumericUpDown();
        readonly CheckBox h24 = new CheckBox();
        readonly CheckBox othersOn = new CheckBox();
        readonly ComboBox monitor = new ComboBox();
        readonly List<string> monitorIds = new List<string>();

        public ConfigForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "QD-OLED Saver Settings";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(470, 390);

            Settings s = Settings.Load();
            int lx = 16, cx = 230, y = 18;

            AddLabel("Effect", lx, y);
            effect.DropDownStyle = ComboBoxStyle.DropDownList;
            effect.Items.AddRange(Settings.EffectNames);
            effect.SelectedIndex = s.Effect;
            effect.SetBounds(cx, y - 3, 220, 24);
            Controls.Add(effect);

            y += 40;
            AddLabel("Show effects on", lx, y);
            monitor.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (Screen sc in Screen.AllScreens)
                foreach (string id in Monitors.HardwareIds(sc))
                    if (!monitorIds.Contains(id)) { monitorIds.Add(id); monitor.Items.Add(Monitors.Label(id)); }
            if (s.Monitor != Settings.AllMonitors && !monitorIds.Contains(s.Monitor))
            {
                monitorIds.Add(s.Monitor);
                monitor.Items.Add(Monitors.Label(s.Monitor) + " - not connected");
            }
            monitorIds.Add(Settings.AllMonitors);
            monitor.Items.Add("All monitors");
            monitor.SelectedIndex = monitorIds.IndexOf(s.Monitor);
            monitor.SetBounds(cx, y - 3, 220, 24);
            Controls.Add(monitor);

            y += 40;
            AddLabel("Brightness", lx, y);
            bright.Minimum = 10; bright.Maximum = 100; bright.TickFrequency = 10; bright.SmallChange = 5; bright.LargeChange = 10;
            bright.Value = s.Brightness;
            bright.SetBounds(cx - 6, y - 6, 180, 40);
            bright.ValueChanged += delegate { brightVal.Text = bright.Value + "%"; };
            Controls.Add(bright);
            brightVal.SetBounds(cx + 180, y, 50, 20);
            brightVal.Text = s.Brightness + "%";
            Controls.Add(brightVal);

            y += 46;
            AddLabel("Cycle effects every (minutes)", lx, y);
            cycle.Minimum = 1; cycle.Maximum = 60; cycle.Value = s.CycleMinutes;
            cycle.SetBounds(cx, y - 3, 70, 24);
            Controls.Add(cycle);

            y += 36;
            AddLabel("Go fully black after (min, 0 = never)", lx, y);
            blackAfter.Minimum = 0; blackAfter.Maximum = 240; blackAfter.Value = s.BlackAfterMinutes;
            blackAfter.SetBounds(cx, y - 3, 70, 24);
            Controls.Add(blackAfter);

            y += 36;
            h24.Text = "24-hour clock";
            h24.Checked = s.Clock24h;
            h24.SetBounds(lx, y, 200, 22);
            Controls.Add(h24);

            y += 28;
            othersOn.Text = "Leave other monitors on (don't black them out)";
            othersOn.Checked = s.OthersStayOn;
            othersOn.SetBounds(lx, y, 440, 22);
            Controls.Add(othersOn);
            monitor.SelectedIndexChanged += delegate { othersOn.Enabled = monitorIds[monitor.SelectedIndex] != Settings.AllMonitors; };
            othersOn.Enabled = s.Monitor != Settings.AllMonitors;

            y += 34;
            Label tip = new Label();
            tip.ForeColor = SystemColors.GrayText;
            tip.Text = "Tip: also set Windows to turn the display off after 15-30 minutes so the " +
                       "monitor can run its automatic pixel refresh while in standby.";
            tip.SetBounds(lx, y, 440, 40);
            Controls.Add(tip);

            Button test = new Button(); test.Text = "Save + test";
            test.SetBounds(lx, 346, 100, 28);
            test.Click += delegate
            {
                Settings c = Collect();
                c.Save();
                if (c.Monitor != Settings.AllMonitors && !Monitors.IsConnected(c.Monitor))
                {
                    MessageBox.Show(this, Monitors.Label(c.Monitor) + " isn't connected, so the screensaver does nothing.",
                                    "QD-OLED Saver", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "/s /now");
                psi.UseShellExecute = false;
                Process.Start(psi);
            };
            Controls.Add(test);

            Button ok = new Button(); ok.Text = "OK";
            ok.SetBounds(274, 346, 88, 28);
            ok.Click += delegate { Collect().Save(); Close(); };
            Controls.Add(ok);

            Button cancel = new Button(); cancel.Text = "Cancel";
            cancel.SetBounds(368, 346, 88, 28);
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            AcceptButton = ok; CancelButton = cancel;
            ResumeLayout(false);
        }

        void AddLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            Controls.Add(l);
        }

        Settings Collect()
        {
            Settings s = new Settings();
            s.Effect = effect.SelectedIndex;
            s.Brightness = bright.Value;
            s.CycleMinutes = (int)cycle.Value;
            s.BlackAfterMinutes = (int)blackAfter.Value;
            s.Clock24h = h24.Checked;
            s.OthersStayOn = othersOn.Checked;
            if (monitor.SelectedIndex >= 0) s.Monitor = monitorIds[monitor.SelectedIndex];
            return s;
        }
    }

    // ------------------------------------------------------------------ tray icon
    static class TrayApp
    {
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int pv, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        const uint SPI_GETSCREENSAVETIMEOUT = 0x000E, SPI_SETSCREENSAVETIMEOUT = 0x000F;
        const uint SPI_GETSCREENSAVEACTIVE = 0x0010, SPI_SETSCREENSAVEACTIVE = 0x0011;
        const uint SPIF_UPDATE_AND_BROADCAST = 3;
        const string DesktopKey = @"Control Panel\Desktop";
        static readonly int[] IdleChoices = { 1, 3, 5, 10, 15, 30 };

        static NotifyIcon icon;
        static ConfigForm config;
        static ToolStripMenuItem enableItem, idleMenu, oledItem, oledEscItem, stopItem;

        // The .scr Windows should run. The tray runs as QdOledSaverTray.exe next to it after install.ps1.
        static string ScrPath
        {
            get
            {
                string exe = Application.ExecutablePath;
                if (exe.EndsWith(".scr", StringComparison.OrdinalIgnoreCase)) return exe;
                string scr = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe), "QdOledSaver.scr");
                return System.IO.File.Exists(scr) ? scr : exe;
            }
        }

        public static void Run()
        {
            bool first;
            using (System.Threading.Mutex m = new System.Threading.Mutex(true, @"Local\QdOledSaverTray", out first))
            {
                if (!first) return; // already in the tray
                ContextMenuStrip menu = new ContextMenuStrip();
                ToolStripMenuItem settings = new ToolStripMenuItem("Settings...", null, delegate { ShowSettings(); });
                settings.Font = new Font(settings.Font, FontStyle.Bold);
                menu.Items.Add(settings);
                menu.Items.Add(new ToolStripMenuItem("Start saver now", null, delegate { StartNow(false, false); }));
                menu.Items.Add(new ToolStripMenuItem("Start now (Esc to exit)", null, delegate { StartNow(false, true); }));
                oledItem = new ToolStripMenuItem("Start on OLED only", null, delegate { StartNow(true, false); });
                menu.Items.Add(oledItem);
                oledEscItem = new ToolStripMenuItem("Start on OLED only (Esc to exit)", null, delegate { StartNow(true, true); });
                menu.Items.Add(oledEscItem);
                stopItem = new ToolStripMenuItem("Stop saver", null, delegate { StopSaver(); });
                menu.Items.Add(stopItem);
                menu.Items.Add(new ToolStripSeparator());
                enableItem = new ToolStripMenuItem("Screensaver enabled", null, delegate { SetEnabled(!IsEnabled()); });
                menu.Items.Add(enableItem);
                idleMenu = new ToolStripMenuItem("Start after idle");
                menu.Items.Add(idleMenu);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem("Exit tray icon", null, delegate { Application.Exit(); }));
                menu.Opening += delegate { RefreshMenu(); };

                icon = new NotifyIcon();
                icon.Icon = MakeIcon(SystemInformation.SmallIconSize.Width);
                icon.Text = "QD-OLED Saver";
                icon.ContextMenuStrip = menu;
                icon.MouseDoubleClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSettings(); };
                icon.Visible = true;
                RefreshMenu();

                Application.Run();
                icon.Visible = false;
                icon.Dispose();
            }
        }

        // Turns the idle start on or off and says which, because the shortcut itself can't show it.
        public static void ToggleIdleStart(int minutes)
        {
            bool on = !IsEnabled();
            if (on) SetIdleMinutes(minutes);
            SetEnabled(on);
            bool done = IsEnabled() == on;
            string text;
            if (!done) text = "Windows didn't accept the change. The start after idle time is still " + (on ? "OFF." : "ON.");
            else if (on) text = "Start after idle time is ON.\n\nThe screensaver starts after " + IdleMinutes() +
                                (IdleMinutes() == 1 ? " minute" : " minutes") + " without mouse or keyboard. Open this shortcut again to turn it off.";
            else text = "Start after idle time is OFF.\n\nThe screensaver only starts when you open it. Open this shortcut again to turn it on.";
            MessageBox.Show(text, "QD-OLED Saver", MessageBoxButtons.OK, done ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        static void RefreshMenu()
        {
            if (icon == null) return; // changed by the shortcut, there is no menu
            enableItem.Checked = IsEnabled();
            bool oneMonitor = Settings.Load().Monitor != Settings.AllMonitors;
            oledItem.Enabled = oledEscItem.Enabled = oneMonitor; // "All monitors" chosen: nothing would stay on
            stopItem.Enabled = SaverRunning();
            int cur = IdleMinutes();
            idleMenu.DropDownItems.Clear();
            List<int> choices = new List<int>(IdleChoices);
            if (cur > 0 && !choices.Contains(cur)) { choices.Add(cur); choices.Sort(); }
            foreach (int min in choices)
            {
                int m = min;
                ToolStripMenuItem it = new ToolStripMenuItem(m + (m == 1 ? " minute" : " minutes"), null, delegate { SetIdleMinutes(m); });
                it.Checked = m == cur;
                idleMenu.DropDownItems.Add(it);
            }
            icon.Text = "QD-OLED Saver - " + (enableItem.Checked ? "on, after " + cur + " min idle" : "off");
        }

        static void ShowSettings()
        {
            if (config != null && !config.IsDisposed) { config.Activate(); return; }
            config = new ConfigForm();
            config.Icon = icon.Icon;
            config.ShowInTaskbar = true;
            config.Show();
            config.Activate();
        }

        static bool SaverRunning()
        {
            System.Threading.Mutex m;
            if (!System.Threading.Mutex.TryOpenExisting(Program.RunningMutexName, out m)) return false;
            m.Dispose();
            return true;
        }

        static void StopSaver()
        {
            System.Threading.EventWaitHandle ev;
            if (System.Threading.EventWaitHandle.TryOpenExisting(Program.StopEventName, out ev))
                using (ev) ev.Set();
        }

        static void StartNow(bool oledOnly, bool escOnly)
        {
            Settings s = Settings.Load();
            if (s.Monitor != Settings.AllMonitors && !Monitors.IsConnected(s.Monitor))
            {
                icon.ShowBalloonTip(4000, "QD-OLED Saver", Monitors.Label(s.Monitor) + " isn't connected, so the screensaver does nothing.", ToolTipIcon.Info);
                return;
            }
            if (SaverRunning()) return;
            ProcessStartInfo psi = new ProcessStartInfo(ScrPath, "/s /now" + (oledOnly ? " /oled" : "") + (escOnly ? " /esc" : ""));
            psi.UseShellExecute = false; // ShellExecute on a .scr would force /S anyway, but keep it explicit
            Process.Start(psi);
        }

        static bool IsEnabled()
        {
            int active = 0;
            SystemParametersInfo(SPI_GETSCREENSAVEACTIVE, 0, ref active, 0);
            string current = null;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(DesktopKey))
                if (k != null) current = k.GetValue("SCRNSAVE.EXE") as string;
            return active != 0 && current != null &&
                   string.Equals(System.IO.Path.GetFullPath(current), ScrPath, StringComparison.OrdinalIgnoreCase);
        }

        // Same as picking QdOledSaver / (None) in Windows' screen saver settings.
        static void SetEnabled(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(DesktopKey))
            {
                if (on) k.SetValue("SCRNSAVE.EXE", ScrPath);
                else k.DeleteValue("SCRNSAVE.EXE", false);
            }
            SystemParametersInfo(SPI_SETSCREENSAVEACTIVE, on ? 1u : 0u, IntPtr.Zero, SPIF_UPDATE_AND_BROADCAST);
            RefreshMenu();
        }

        static int IdleMinutes()
        {
            int secs = 0;
            SystemParametersInfo(SPI_GETSCREENSAVETIMEOUT, 0, ref secs, 0);
            return (secs + 30) / 60;
        }

        static void SetIdleMinutes(int min)
        {
            SystemParametersInfo(SPI_SETSCREENSAVETIMEOUT, (uint)(min * 60), IntPtr.Zero, SPIF_UPDATE_AND_BROADCAST);
            RefreshMenu();
        }

        // Small cyan-to-magenta ring on black, drawn at the size it is shown.
        static Bitmap DrawIcon(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float pw = Math.Max(2f, size / 7f);
                RectangleF r = new RectangleF(pw / 2f, pw / 2f, size - pw - 1, size - pw - 1);
                using (SolidBrush fill = new SolidBrush(Color.Black)) g.FillEllipse(fill, r);
                using (LinearGradientBrush grad = new LinearGradientBrush(new PointF(0, 0), new PointF(size, size),
                           Color.FromArgb(0, 230, 255), Color.FromArgb(255, 40, 200)))
                using (Pen p = new Pen(grad, pw)) g.DrawEllipse(p, r);
                float d = Math.Max(2f, size / 6f);
                using (SolidBrush star = new SolidBrush(Color.White)) g.FillEllipse(star, size * 0.55f - d / 2, size * 0.38f - d / 2, d, d);
            }
            return bmp;
        }

        // The icon file for the shortcuts: a header, one entry, then the picture as PNG.
        public static void WriteIcon(string file)
        {
            System.IO.MemoryStream png = new System.IO.MemoryStream();
            using (Bitmap b = DrawIcon(256)) b.Save(png, ImageFormat.Png);
            using (System.IO.BinaryWriter w = new System.IO.BinaryWriter(System.IO.File.Create(file)))
            {
                foreach (short v in new short[] { 0, 1, 1, 0, 0, 1, 32 }) w.Write(v); // a size of 0 means 256
                w.Write((int)png.Length);
                w.Write(22);
                w.Write(png.ToArray());
            }
        }

        static Icon MakeIcon(int size)
        {
            using (Bitmap bmp = DrawIcon(size))
            {
                IntPtr h = bmp.GetHicon();
                Icon ic = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return ic;
            }
        }
    }
}
