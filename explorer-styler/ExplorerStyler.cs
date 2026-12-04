using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ExplorerStyler
{
    public class Program
    {
        private const string MutexName = "Global\\NoctaliaExplorerStyler_Daemon_v1";

        [STAThread]
        public static void Main(string[] args)
        {
            bool restoreOnly = (args != null && args.Length > 0 &&
                                string.Equals(args[0], "--restore", StringComparison.OrdinalIgnoreCase));

            if (restoreOnly)
            {
                ExplorerThemeEngine.RestoreAllExplorerWindows();
                ExplorerThemeEngine.SetTaskbarVisible(true);
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew) return;

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                var daemon = new StylerDaemon(app.Dispatcher);
                daemon.Start();

                app.Exit += (s, e) => daemon.Stop();
                app.Run();
            }
        }
    }

    internal static class ExplorerThemeEngine
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x00080000;
        private const uint LWA_ALPHA = 0x00000002;

        // Windows 11 DWM attributes
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        private const int DWMWCP_ROUND = 2;
        private const int DWMSBT_AUTO = 0;
        private const int DWMSBT_TRANSIENTWINDOW = 3; // Native Win11 GPU Acrylic backdrop
        private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

        // ~94% opacity: subtle frosted glass over wallpaper with high readability
        private const byte ExplorerAlpha = 240;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string lclassName, string windowTitle);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        public struct ThemeColors
        {
            public uint BgBaseBgr;
            public uint AccentPrimaryBgr;
            public uint TextPrimaryBgr;
        }

        public static ThemeColors LoadThemeColors()
        {
            // Defaults (Noctalia dark indigo + pastel peach)
            uint bg = HexToColorRef("#181622");
            uint accent = HexToColorRef("#f3c3be");
            uint text = HexToColorRef("#ece8f4");

            try
            {
                string ini = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "noctalia", "theme.ini");
                if (File.Exists(ini))
                {
                    foreach (string line in File.ReadAllLines(ini))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        if (!v.StartsWith("#") || v.Length != 7) continue;

                        if (string.Equals(k, "bg_base", StringComparison.OrdinalIgnoreCase))
                            bg = HexToColorRef(v);
                        else if (string.Equals(k, "accent_primary", StringComparison.OrdinalIgnoreCase))
                            accent = HexToColorRef(v);
                        else if (string.Equals(k, "text_primary", StringComparison.OrdinalIgnoreCase))
                            text = HexToColorRef(v);
                    }
                }
            }
            catch { }

            return new ThemeColors
            {
                BgBaseBgr = bg,
                AccentPrimaryBgr = accent,
                TextPrimaryBgr = text
            };
        }

        // Win32 COLORREF is 0x00BBGGRR
        private static uint HexToColorRef(string hex)
        {
            byte r = Convert.ToByte(hex.Substring(1, 2), 16);
            byte g = Convert.ToByte(hex.Substring(3, 2), 16);
            byte b = Convert.ToByte(hex.Substring(5, 2), 16);
            return (uint)(r | (g << 8) | (b << 16));
        }

        public static bool IsTaskbarWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            var sb = new StringBuilder(64);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            if (len <= 0) return false;
            string cls = sb.ToString();
            return string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsExplorerWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
            var sb = new StringBuilder(64);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            if (len <= 0) return false;
            string cls = sb.ToString();
            return string.Equals(cls, "CabinetWClass", StringComparison.Ordinal) ||
                   string.Equals(cls, "ExploreWClass", StringComparison.Ordinal);
        }

        public static void StyleWindow(IntPtr hwnd, ThemeColors colors)
        {
            if (!IsExplorerWindow(hwnd)) return;

            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

                int acrylic = DWMSBT_TRANSIENTWINDOW;
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref acrylic, sizeof(int));

                // Leave DWMWA_CAPTION_COLOR at default on Win11 tabbed Explorer so the XAML tab strip
                // renders cleanly over the Acrylic backdrop without a solid rectangle clipping the tabs.
                uint defCaption = DWMWA_COLOR_DEFAULT;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref defCaption, sizeof(uint));

                uint border = colors.AccentPrimaryBgr;
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(uint));

                uint text = colors.TextPrimaryBgr;
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(uint));

                // Smooth GPU-composited semi-transparency (180Hz drag-friendly)
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                if ((exStyle & WS_EX_LAYERED) == 0)
                {
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_LAYERED);
                }
                SetLayeredWindowAttributes(hwnd, 0, ExplorerAlpha, LWA_ALPHA);
            }
            catch { }
        }

        public static void RestoreWindow(IntPtr hwnd)
        {
            if (!IsExplorerWindow(hwnd)) return;
            try
            {
                int autoBackdrop = DWMSBT_AUTO;
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref autoBackdrop, sizeof(int));

                uint defColor = DWMWA_COLOR_DEFAULT;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref defColor, sizeof(uint));
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref defColor, sizeof(uint));
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref defColor, sizeof(uint));

                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                if ((exStyle & WS_EX_LAYERED) != 0)
                {
                    SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_LAYERED);
                }
            }
            catch { }
        }

        public static void SetTaskbarVisible(bool visible)
        {
            // Use an empty 0x0 window region instead of SW_HIDE so Windows keeps Shell_TrayWnd
            // logically active for YASB's systray icon hook while making the taskbar 100% invisible
            // and unclickable (never pops up on bottom-edge hover).
            Action<IntPtr> apply = delegate(IntPtr hwnd)
            {
                if (hwnd == IntPtr.Zero) return;
                ShowWindow(hwnd, SW_SHOW);
                if (visible)
                {
                    SetWindowRgn(hwnd, IntPtr.Zero, true);
                    int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                    if ((ex & WS_EX_LAYERED) != 0)
                    {
                        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                        SetWindowLong(hwnd, GWL_EXSTYLE, ex & ~WS_EX_LAYERED);
                    }
                }
                else
                {
                    // Combine 0x0 region (unclickable) + LWA_ALPHA=0 (invisible even for XAML/Windhawk taskbars!)
                    // while keeping SW_SHOW so YASB's systray continues working cleanly.
                    IntPtr emptyRgn = CreateRectRgn(0, 0, 0, 0);
                    SetWindowRgn(hwnd, emptyRgn, true);
                    int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                    if ((ex & WS_EX_LAYERED) == 0)
                    {
                        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_LAYERED);
                    }
                    SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
                }
            };

            try
            {
                apply(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null));
                IntPtr secondary = IntPtr.Zero;
                while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                {
                    apply(secondary);
                }
            }
            catch { }
        }

        public static void StyleAllExplorerWindows()
        {
            ThemeColors colors = LoadThemeColors();
            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (IsExplorerWindow(hwnd))
                {
                    StyleWindow(hwnd, colors);
                }
                return true;
            }, IntPtr.Zero);
        }

        public static void RestoreAllExplorerWindows()
        {
            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (IsExplorerWindow(hwnd))
                {
                    RestoreWindow(hwnd);
                }
                return true;
            }, IntPtr.Zero);
        }
    }

    internal class StylerDaemon
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        private readonly Dispatcher _dispatcher;
        private WinEventDelegate _eventProc;
        private IntPtr _fgHook = IntPtr.Zero;
        private IntPtr _showHook = IntPtr.Zero;
        private FileSystemWatcher _themeWatcher;
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        private ExplorerThemeEngine.ThemeColors _cachedColors;
        private bool _hasCachedColors = false;

        private ExplorerThemeEngine.ThemeColors GetCachedColors()
        {
            if (!_hasCachedColors)
            {
                _cachedColors = ExplorerThemeEngine.LoadThemeColors();
                _hasCachedColors = true;
            }
            return _cachedColors;
        }

        private void TrimMemory()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        private DispatcherTimer _pollTimer;

        public StylerDaemon(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public void Start()
        {
            // Hide Windows taskbar completely (no hover pop-up) & style any open Explorer windows
            ExplorerThemeEngine.SetTaskbarVisible(false);
            ExplorerThemeEngine.StyleAllExplorerWindows();

            // Hook window foreground & show events so newly opened File Explorer windows get styled instantly
            _eventProc = new WinEventDelegate(OnWinEvent);
            _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _eventProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            _showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _eventProc, 0, 0, WINEVENT_OUTOFCONTEXT);

            // Watch theme.ini so switching wallpapers immediately recolors every open Explorer window!
            try
            {
                string noctaliaDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia");
                if (!Directory.Exists(noctaliaDir)) Directory.CreateDirectory(noctaliaDir);

                _themeWatcher = new FileSystemWatcher(noctaliaDir, "theme.ini");
                _themeWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Size;
                FileSystemEventHandler onThemeChanged = delegate(object s, FileSystemEventArgs e)
                {
                    _dispatcher.BeginInvoke(new Action(delegate()
                    {
                        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                        delay.Tick += (s2, e2) =>
                        {
                            delay.Stop();
                            _hasCachedColors = false;
                            GetCachedColors();
                            ExplorerThemeEngine.StyleAllExplorerWindows();
                        };
                        delay.Start();
                    }));
                };
                _themeWatcher.Changed += onThemeChanged;
                _themeWatcher.Created += onThemeChanged;
                _themeWatcher.EnableRaisingEvents = true;
            }
            catch { }

            // Light safety sweep every 2.5s (0% CPU, zero disk I/O) + instant WinEventHook re-hide
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            _pollTimer.Tick += (s, e) =>
            {
                ExplorerThemeEngine.SetTaskbarVisible(false);
            };
            _pollTimer.Start();
            TrimMemory();
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (idObject != 0 || hwnd == IntPtr.Zero) return;
            if (ExplorerThemeEngine.IsTaskbarWindow(hwnd))
            {
                ExplorerThemeEngine.SetTaskbarVisible(false);
            }
            else if (ExplorerThemeEngine.IsExplorerWindow(hwnd))
            {
                ExplorerThemeEngine.StyleWindow(hwnd, GetCachedColors());
            }
        }

        public void Stop()
        {
            if (_pollTimer != null) _pollTimer.Stop();
            if (_themeWatcher != null) { _themeWatcher.EnableRaisingEvents = false; _themeWatcher.Dispose(); }
            if (_fgHook != IntPtr.Zero) { UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
            if (_showHook != IntPtr.Zero) { UnhookWinEvent(_showHook); _showHook = IntPtr.Zero; }
        }
    }
}
