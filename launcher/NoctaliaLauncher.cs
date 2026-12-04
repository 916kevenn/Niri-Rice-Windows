using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NoctaliaLauncher
{
    public class Program
    {
        private const string PipeName = "NoctaliaLauncher_Pipe_v1";
        private const string MutexName = "Global\\NoctaliaLauncher_Daemon_v1";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
            catch { try { SetProcessDPIAware(); } catch { } }

            bool isDaemon = (args != null && args.Length > 0 &&
                             string.Equals(args[0], "--daemon", StringComparison.OrdinalIgnoreCase));

            if (isDaemon)
            {
                RunDaemon(false);
                return;
            }

            if (TrySendCommand("toggle", 200))
            {
                return;
            }

            RunDaemon(true);
        }

        private static bool TrySendCommand(string cmd, int timeoutMs)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(timeoutMs);
                    byte[] bytes = Encoding.UTF8.GetBytes(cmd + "\n");
                    client.Write(bytes, 0, bytes.Length);
                    client.Flush();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void RunDaemon(bool showImmediately)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    TrySendCommand("toggle", 300);
                    return;
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                var win = new LauncherWindow();
                win.PrewarmAndStart(showImmediately);

                var pipeThread = new Thread(delegate()
                {
                    while (true)
                    {
                        try
                        {
                            using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4))
                            {
                                server.WaitForConnection();
                                using (var reader = new StreamReader(server, Encoding.UTF8))
                                {
                                    string line = reader.ReadLine();
                                    if (!string.IsNullOrWhiteSpace(line))
                                    {
                                        string captured = line.Trim().ToLowerInvariant();
                                        app.Dispatcher.BeginInvoke(new Action(delegate()
                                        {
                                            if (captured == "quit" || captured == "exit")
                                            {
                                                Application.Current.Shutdown();
                                            }
                                            else
                                            {
                                                win.ToggleLauncher();
                                            }
                                        }));
                                    }
                                }
                            }
                        }
                        catch
                        {
                            Thread.Sleep(50);
                        }
                    }
                });
                pipeThread.IsBackground = true;
                pipeThread.Start();

                app.Run();
            }
        }
    }

    internal class AppEntry
    {
        public string Name;
        public string Subtitle;
        public string Path;
        public string Args;
        public string Glyph;
        public bool UseGlyphOnly;
        public Action CustomAction;
        public BitmapSource Icon;
        public bool IconLoaded;
    }

    public class LauncherWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const uint VK_LWIN = 0x5B;
        private const uint VK_RWIN = 0x5C;
        private const byte VK_DUMMY = 0xE8; // Standard unassigned mask key to reliably cancel Win11 Start Menu
        private const uint KEYEVENTF_KEYUP = 0x0002;

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;

        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;

        // Dynamic Noctalia Palette
        private SolidColorBrush _bgBase = BrushFromHex("#EA181622");
        private SolidColorBrush _bgSurface = BrushFromHex("#EE242032");
        private SolidColorBrush _bgHover = BrushFromHex("#FF343047");
        private SolidColorBrush _borderSubtle = BrushFromHex("#664A4463");
        private SolidColorBrush _accentPrimary = BrushFromHex("#FFF3C3BE");
        private SolidColorBrush _accentSecondary = BrushFromHex("#FF9AD4D6");
        private SolidColorBrush _textPrimary = BrushFromHex("#FFECE8F4");
        private SolidColorBrush _textMuted = BrushFromHex("#FF9D96B0");
        private SolidColorBrush _textDark = BrushFromHex("#FF181622");

        private readonly string _configDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia");

        private readonly object _indexLock = new object();
        private readonly List<AppEntry> _allApps = new List<AppEntry>();
        private readonly List<AppEntry> _visibleResults = new List<AppEntry>();

        private Border _outerBorder;
        private Border _wallpaperPreviewCard;
        private Border _searchBoxBorder;
        private TextBox _searchInput;
        private TextBlock _placeholderText;
        private StackPanel _resultsPanel;
        private string _cachedWpPath;
        private BitmapImage _cachedWpImage;

        private int _selectedIndex = 0;
        private bool _isOpen = false;
        private DateTime _openedAt = DateTime.UtcNow;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;
        private LowLevelMouseProc _mouseProc;
        private IntPtr _kbHook = IntPtr.Zero;
        private LowLevelKeyboardProc _kbProc;
        private bool _winDown = false;
        private bool _winUsedAsCombo = false;

        public LauncherWindow()
        {
            Title = "Noctalia Search";
            Width = 680;
            Height = 376;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;

            LoadDynamicTheme();
            BuildUi();

            SourceInitialized += OnSourceInitialized;
            PreviewKeyDown += OnKeyDown;
            Closed += (s, e) =>
            {
                UninstallMouseHook();
                UninstallKeyboardHook();
            };
        }

        public void PrewarmAndStart(bool showImmediately)
        {
            Left = -10000;
            Top = -10000;
            Show();
            Hide();

            // Install WH_KEYBOARD_LL AFTER WPF first Show/Hide so startup never triggers LowLevelHooksTimeout
            InstallKeyboardHook();

            // Re-install keyboard hook after Lock/Unlock or RDP session switch
            SystemEvents.SessionSwitch += (s, e) =>
            {
                if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon)
                {
                    Dispatcher.BeginInvoke(new Action(ReinstallKeyboardHook));
                }
            };

            if (showImmediately)
            {
                BuildAppIndexSync();
                ShowLauncher();
            }
            else
            {
                ThreadPool.QueueUserWorkItem(delegate(object st) { BuildAppIndexSync(); });
            }
        }

        private void ReinstallKeyboardHook()
        {
            UninstallKeyboardHook();
            InstallKeyboardHook();
        }

        private void InstallKeyboardHook()
        {
            if (_kbHook != IntPtr.Zero) return;
            _kbProc = new LowLevelKeyboardProc(KeyboardHookCallback);
            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, GetModuleHandle(curModule.ModuleName), 0);
            }
        }

        private void UninstallKeyboardHook()
        {
            if (_kbHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                // Ignore injected dummy keys
                if ((info.flags & 0x10) == 0)
                {
                    int msg = wParam.ToInt32();
                    bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                    bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                    if (info.vkCode == VK_LWIN || info.vkCode == VK_RWIN)
                    {
                        if (isDown)
                        {
                            if (!_winDown)
                            {
                                _winDown = true;
                                _winUsedAsCombo = false;
                            }
                        }
                        else if (isUp)
                        {
                            bool soloTap = _winDown && !_winUsedAsCombo;
                            _winDown = false;
                            _winUsedAsCombo = false;

                            if (soloTap)
                            {
                                // Inject dummy key before releasing Win so Windows Start Menu cancels cleanly
                                keybd_event(VK_DUMMY, 0, 0, UIntPtr.Zero);
                                keybd_event(VK_DUMMY, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                                Dispatcher.BeginInvoke(new Action(ToggleLauncher));
                            }
                        }
                    }
                    else if (_winDown && isDown)
                    {
                        // Another key was pressed while Win was held -> combo shortcut (Win+1..4, Win+W, etc.)
                        _winUsedAsCombo = true;
                    }
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            // Pure WPF per-pixel alpha rounding (AllowsTransparency=true) so CornerRadius(14)
            // renders cleanly without a rectangular DWM Acrylic backdrop box.
        }

        private void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            _mouseProc = new LowLevelMouseProc(MouseHookCallback);
            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(curModule.ModuleName), 0);
            }
        }

        private void UninstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _isOpen && _hwnd != IntPtr.Zero)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN)
                {
                    if ((DateTime.UtcNow - _openedAt).TotalMilliseconds > 220)
                    {
                        var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                        RECT rect;
                        if (GetWindowRect(_hwnd, out rect))
                        {
                            bool inside = info.pt.X >= rect.Left && info.pt.X <= rect.Right &&
                                          info.pt.Y >= rect.Top && info.pt.Y <= rect.Bottom;
                            if (!inside)
                            {
                                Dispatcher.BeginInvoke(new Action(HideLauncher));
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        public void ToggleLauncher()
        {
            if (_isOpen) HideLauncher();
            else ShowLauncher();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        private Rect GetCursorMonitorDipRect()
        {
            try
            {
                POINT pt;
                if (GetCursorPos(out pt))
                {
                    IntPtr hMon = MonitorFromPoint(pt, 2);
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
                    {
                        double dpiX = 1.0, dpiY = 1.0;
                        var src = PresentationSource.FromVisual(this);
                        if (src != null && src.CompositionTarget != null)
                        {
                            dpiX = src.CompositionTarget.TransformToDevice.M11;
                            dpiY = src.CompositionTarget.TransformToDevice.M22;
                        }
                        return new Rect(
                            mi.rcMonitor.Left / dpiX,
                            mi.rcMonitor.Top / dpiY,
                            (mi.rcMonitor.Right - mi.rcMonitor.Left) / dpiX,
                            (mi.rcMonitor.Bottom - mi.rcMonitor.Top) / dpiY);
                    }
                }
            }
            catch { }
            return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        }

        private void ShowLauncher()
        {
            LoadDynamicTheme();
            ApplyThemeToChrome();
            RefreshWallpaperPreview();

            lock (_indexLock)
            {
                if (_allApps.Count == 0)
                {
                    ThreadPool.QueueUserWorkItem(delegate(object st)
                    {
                        BuildAppIndexSync();
                        Dispatcher.BeginInvoke(new Action(delegate() { UpdateResults(_searchInput.Text); }));
                    });
                }
            }

            _searchInput.Text = "";
            _selectedIndex = 0;
            UpdateResults("");

            // Dead-center on whichever monitor the cursor is on (multi-monitor aware!)
            Rect mon = GetCursorMonitorDipRect();
            Left = Math.Round(mon.Left + (mon.Width - Width) * 0.5);
            Top = Math.Round(mon.Top + (mon.Height - Height) * 0.5);

            _openedAt = DateTime.UtcNow;
            _isOpen = true;
            InstallMouseHook();

            Show();
            if (_hwnd != IntPtr.Zero) SetForegroundWindow(_hwnd);
            Activate();
            _searchInput.Focus();
            Keyboard.Focus(_searchInput);
        }

        private DateTime _cachedWpMtime = DateTime.MinValue;
        private MediaElement _wallpaperVideo;

        private void RefreshWallpaperPreview()
        {
            if (_wallpaperPreviewCard == null) return;
            try
            {
                string noctaliaDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "noctalia");

                string wpPath = null;
                string unifiedWp = System.IO.Path.Combine(noctaliaDir, "current-wallpaper.jpg");
                if (File.Exists(unifiedWp))
                {
                    wpPath = unifiedWp;
                }
                else
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                    {
                        if (key != null) wpPath = key.GetValue("WallPaper") as string;
                    }
                }

                if (!string.IsNullOrEmpty(wpPath) && File.Exists(wpPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(wpPath);
                    if (!string.Equals(wpPath, _cachedWpPath, StringComparison.OrdinalIgnoreCase) || mtime != _cachedWpMtime || _cachedWpImage == null)
                    {
                        byte[] bytes = File.ReadAllBytes(wpPath);
                        using (var ms = new MemoryStream(bytes))
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelHeight = 420;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            _cachedWpPath = wpPath;
                            _cachedWpMtime = mtime;
                            _cachedWpImage = bmp;
                        }
                    }

                    var ib = new ImageBrush(_cachedWpImage)
                    {
                        Stretch = Stretch.UniformToFill,
                        AlignmentX = AlignmentX.Center,
                        AlignmentY = AlignmentY.Center
                    };
                    ib.Freeze();
                    _wallpaperPreviewCard.Background = ib;
                }

                // If a live Wallpaper Engine video exists, play it seamlessly inside the rounded card
                if (_wallpaperVideo != null)
                {
                    string startDir = System.IO.Path.Combine(noctaliaDir, "startpage");
                    string[] candidates = new string[]
                    {
                        System.IO.Path.Combine(startDir, "wallpaper-video.mp4"),
                        System.IO.Path.Combine(startDir, "wallpaper-video.webm"),
                        System.IO.Path.Combine(startDir, "wallpaper-video.ogg")
                    };
                    string liveVideo = null;
                    foreach (string c in candidates)
                    {
                        if (File.Exists(c)) { liveVideo = c; break; }
                    }

                    if (liveVideo != null)
                    {
                        _wallpaperVideo.Stop();
                        _wallpaperVideo.Close();
                        _wallpaperVideo.Source = new Uri(liveVideo, UriKind.Absolute);
                        _wallpaperVideo.Visibility = Visibility.Visible;
                        _wallpaperVideo.Play();
                    }
                    else
                    {
                        _wallpaperVideo.Stop();
                        _wallpaperVideo.Close();
                        _wallpaperVideo.Source = null;
                        _wallpaperVideo.Visibility = Visibility.Collapsed;
                    }
                }
            }
            catch { }
        }

        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        private static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        private void HideLauncher()
        {
            _isOpen = false;
            if (_wallpaperVideo != null)
            {
                try
                {
                    _wallpaperVideo.Stop();
                    _wallpaperVideo.Close();
                    _wallpaperVideo.Source = null;
                    _wallpaperVideo.Visibility = Visibility.Collapsed;
                }
                catch { }
            }
            UninstallMouseHook();
            Hide();
            ThreadPool.QueueUserWorkItem(delegate { TrimWorkingSet(); });
        }

        private void LoadDynamicTheme()
        {
            try
            {
                string iniPath = System.IO.Path.Combine(_configDir, "theme.ini");
                if (!File.Exists(iniPath)) return;

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadAllLines(iniPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (v.StartsWith("#") && v.Length == 7) map[k] = v;
                }

                string hex;
                if (map.TryGetValue("bg_base", out hex)) _bgBase = BrushFromHex("#EC" + hex.Substring(1));
                if (map.TryGetValue("bg_surface", out hex)) _bgSurface = BrushFromHex("#F0" + hex.Substring(1));
                if (map.TryGetValue("bg_hover", out hex)) _bgHover = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("border_unfocused", out hex)) _borderSubtle = BrushFromHex("#88" + hex.Substring(1));
                if (map.TryGetValue("accent_primary", out hex)) _accentPrimary = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("accent_secondary", out hex)) _accentSecondary = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("text_primary", out hex)) _textPrimary = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("text_muted", out hex)) _textMuted = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("text_dark", out hex)) _textDark = BrushFromHex("#FF" + hex.Substring(1));
            }
            catch { }
        }

        private void ApplyThemeToChrome()
        {
            if (_outerBorder != null)
            {
                _outerBorder.Background = _bgBase;
                _outerBorder.BorderBrush = _borderSubtle;
            }
            if (_wallpaperPreviewCard != null)
            {
                _wallpaperPreviewCard.BorderBrush = _borderSubtle;
            }
            if (_searchBoxBorder != null)
            {
                _searchBoxBorder.Background = _bgSurface;
                _searchBoxBorder.BorderBrush = _borderSubtle;
            }
            if (_searchInput != null)
            {
                _searchInput.Foreground = _textPrimary;
                _searchInput.CaretBrush = _accentPrimary;
            }
            if (_placeholderText != null) _placeholderText.Foreground = _textMuted;
        }

        private void BuildUi()
        {
            // Flush Margin(0) with DWM rounded corners -> clean single rounded glass card, no double-box halo!
            _outerBorder = new Border
            {
                Background = _bgBase,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14),
                Margin = new Thickness(0)
            };

            var splitGrid = new Grid();
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left column: Current Wallpaper Preview Card (supports both static HD image and live looping video)
            _wallpaperPreviewCard = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = _bgSurface,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            _wallpaperVideo = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Manual,
                IsMuted = true,
                Stretch = Stretch.UniformToFill,
                Visibility = Visibility.Collapsed
            };
            _wallpaperVideo.MediaEnded += delegate
            {
                try
                {
                    _wallpaperVideo.Position = TimeSpan.Zero;
                    _wallpaperVideo.Play();
                }
                catch { }
            };
            _wallpaperVideo.MediaFailed += delegate
            {
                _wallpaperVideo.Visibility = Visibility.Collapsed;
            };
            _wallpaperPreviewCard.SizeChanged += delegate
            {
                if (_wallpaperPreviewCard.ActualWidth > 0 && _wallpaperPreviewCard.ActualHeight > 0)
                {
                    _wallpaperVideo.Clip = new RectangleGeometry(
                        new Rect(0, 0, _wallpaperPreviewCard.ActualWidth, _wallpaperPreviewCard.ActualHeight), 11, 11);
                }
            };
            _wallpaperPreviewCard.Child = _wallpaperVideo;
            Grid.SetColumn(_wallpaperPreviewCard, 0);
            splitGrid.Children.Add(_wallpaperPreviewCard);

            // Right column: Search Box + Clean Single-Line App List
            var rightStack = new Grid();
            rightStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            rightStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _searchBoxBorder = new Border
            {
                Background = _bgSurface,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9)
            };

            var textHost = new Grid();
            _placeholderText = new TextBlock
            {
                Text = "Search...",
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 13,
                Foreground = _textMuted,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            _searchInput = new TextBox
            {
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = _textPrimary,
                CaretBrush = _accentPrimary,
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchInput.TextChanged += (s, e) =>
            {
                _placeholderText.Visibility = string.IsNullOrEmpty(_searchInput.Text) ? Visibility.Visible : Visibility.Collapsed;
                _selectedIndex = 0;
                UpdateResults(_searchInput.Text);
            };

            textHost.Children.Add(_placeholderText);
            textHost.Children.Add(_searchInput);
            _searchBoxBorder.Child = textHost;

            Grid.SetRow(_searchBoxBorder, 0);
            rightStack.Children.Add(_searchBoxBorder);

            _resultsPanel = new StackPanel();
            Grid.SetRow(_resultsPanel, 2);
            rightStack.Children.Add(_resultsPanel);

            Grid.SetColumn(rightStack, 2);
            splitGrid.Children.Add(rightStack);

            _outerBorder.Child = splitGrid;
            Content = _outerBorder;
        }

        private void BuildAppIndexSync()
        {
            var found = new List<AppEntry>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Built-in Rice & Desktop quick actions
            AddQuick(found, seenNames, "Noctalia Frosted Terminal", "Rice · Terminal", "\uE756", "wt", "-p \"Noctalia Frosted\"", null);
            AddQuick(found, seenNames, "Wallpaper Selector", "Rice · Dynamic Theme", "\uEB9F", System.IO.Path.Combine(_configDir, "WallpaperSelector.exe"), "", null);
            AddQuick(found, seenNames, "Random Konachan Wallpaper", "Rice · Fetch HD Anime Wall + Theme", "\uE8B1", "powershell.exe", "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + System.IO.Path.Combine(_configDir, "random-konachan-wall.ps1") + "\"", null);
            AddQuick(found, seenNames, "Niri Workspace Overview", "Rice · Workspaces", "\uE80A", System.IO.Path.Combine(_configDir, "NiriWorkspaceAnimator.exe"), "overview", null);
            AddQuick(found, seenNames, "Noctalia Control Center", "Rice · Quick Settings", "\uE713", System.IO.Path.Combine(_configDir, "NoctaliaPanel.exe"), "", null);
            AddQuick(found, seenNames, "Reload Rice (Komorebi + YASB)", "Rice · Action", "\uE72C", null, null, () =>
            {
                RunProcess("komorebic", "reload-configuration", true);
                RunProcess("yasbc", "reload", true);
            });
            AddQuick(found, seenNames, "Task Manager", "Windows · System", "\uE9D9", "taskmgr.exe", "", null);
            AddQuick(found, seenNames, "File Explorer", "Windows · Files", "\uE8B7", "explorer.exe", "", null);
            AddQuick(found, seenNames, "Screenshot Snip", "Windows · Capture", "\uE722", "ms-screenclip:", "", null);
            AddQuick(found, seenNames, "Windows Settings", "Windows · System", "\uE713", "ms-settings:", "", null);
            AddQuick(found, seenNames, "Calculator", "Windows · Utility", "\uE8EF", "calc.exe", "", null);
            AddQuick(found, seenNames, "Notepad", "Windows · Editor", "\uE70F", "notepad.exe", "", null);
            AddQuick(found, seenNames, "Lock PC", "Power · Action", "\uE72E", "rundll32.exe", "user32.dll,LockWorkStation", null);
            AddQuick(found, seenNames, "Sleep PC", "Power · Action", "\uE708", "rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0", null);
            AddQuick(found, seenNames, "Restart PC", "Power · Action", "\uE777", "shutdown", "/r /t 0", null);
            AddQuick(found, seenNames, "Shut Down PC", "Power · Action", "\uE7E8", "shutdown", "/s /t 0", null);

            // 2. Scan Start Menu & Desktop shortcuts
            string[] dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            };

            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    foreach (string file in Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        string name = System.IO.Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (name.IndexOf("readme", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (name.IndexOf("help", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (!seenNames.Add(name)) continue;

                        found.Add(new AppEntry
                        {
                            Name = name,
                            Subtitle = "Application",
                            Path = file,
                            Glyph = "\uE737"
                        });
                    }
                    foreach (string file in Directory.GetFiles(dir, "*.url", SearchOption.AllDirectories))
                    {
                        string name = System.IO.Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name)) continue;
                        found.Add(new AppEntry
                        {
                            Name = name,
                            Subtitle = "Game / Shortcut",
                            Path = file,
                            Glyph = "\uE7FC"
                        });
                    }
                }
                catch { }
            }

            lock (_indexLock)
            {
                _allApps.Clear();
                _allApps.AddRange(found);
            }
        }

        private static void AddQuick(List<AppEntry> list, HashSet<string> seen, string name, string sub, string glyph, string path, string args, Action custom)
        {
            if (seen.Add(name))
            {
                list.Add(new AppEntry
                {
                    Name = name,
                    Subtitle = sub,
                    Glyph = glyph,
                    UseGlyphOnly = true,
                    Path = path,
                    Args = args,
                    CustomAction = custom
                });
            }
        }

        private static BitmapSource LoadEntryIcon(AppEntry entry)
        {
            if (entry.UseGlyphOnly) return null;
            if (entry.IconLoaded) return entry.Icon;
            entry.IconLoaded = true;
            if (string.IsNullOrEmpty(entry.Path) || !File.Exists(entry.Path)) return null;

            // Use Win32 SHGetFileInfo to accurately resolve .lnk targets, Steam .url icons, and .exe icons!
            try
            {
                var shfi = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(entry.Path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), SHGFI_ICON | SHGFI_LARGEICON);
                if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            shfi.hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(28, 28));
                        src.Freeze();
                        entry.Icon = src;
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(shfi.hIcon);
                    }
                }
            }
            catch { }

            try
            {
                using (Icon ico = System.Drawing.Icon.ExtractAssociatedIcon(entry.Path))
                {
                    if (ico == null) return null;
                    using (Bitmap bmp = ico.ToBitmap())
                    {
                        IntPtr hBmp = bmp.GetHbitmap();
                        try
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                                hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(28, 28));
                            src.Freeze();
                            entry.Icon = src;
                            return src;
                        }
                        finally { DeleteObject(hBmp); }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private void UpdateResults(string rawQuery)
        {
            string query = (rawQuery ?? "").Trim();
            _visibleResults.Clear();

            // 1. Check for inline math expression (e.g. "24*60" or "= 1920/16")
            if (query.Length >= 3)
            {
                string expr = query.StartsWith("=") ? query.Substring(1).Trim() : query;
                if (LooksLikeMath(expr))
                {
                    try
                    {
                        var dt = new DataTable();
                        object val = dt.Compute(expr, "");
                        if (val != null && !(val is DBNull))
                        {
                            string ans = Convert.ToString(val);
                            _visibleResults.Add(new AppEntry
                            {
                                Name = "= " + ans,
                                Subtitle = "Calculator · Press Enter to copy",
                                Glyph = "\uE8EF",
                                CustomAction = () => { try { Clipboard.SetText(ans); } catch { } }
                            });
                        }
                    }
                    catch { }
                }
            }

            // 2. Score and rank installed apps
            List<AppEntry> snapshot;
            lock (_indexLock) { snapshot = new List<AppEntry>(_allApps); }

            if (string.IsNullOrEmpty(query))
            {
                for (int i = 0; i < Math.Min(7, snapshot.Count); i++)
                {
                    _visibleResults.Add(snapshot[i]);
                }
            }
            else
            {
                var scored = new List<KeyValuePair<int, AppEntry>>();
                string qLower = query.ToLowerInvariant();
                foreach (var app in snapshot)
                {
                    int score = ScoreMatch(app.Name, app.Subtitle, qLower);
                    if (score > 0)
                    {
                        scored.Add(new KeyValuePair<int, AppEntry>(score, app));
                    }
                }
                scored.Sort((a, b) => b.Key.CompareTo(a.Key));
                for (int i = 0; i < Math.Min(7, scored.Count); i++)
                {
                    _visibleResults.Add(scored[i].Value);
                }
            }

            // 3. Fallback web search / direct URL if query is non-empty and few matches
            if (!string.IsNullOrEmpty(query) && _visibleResults.Count < 7)
            {
                string capturedQ = query;
                bool isUrl = query.Contains(".") && !query.Contains(" ");
                _visibleResults.Add(new AppEntry
                {
                    Name = isUrl ? ("Open " + query) : ("Search web for \"" + query + "\""),
                    Subtitle = isUrl ? "Browser · Open URL" : "Browser · Google Search",
                    Glyph = "\uE774",
                    CustomAction = () =>
                    {
                        string url = isUrl
                            ? (capturedQ.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? capturedQ : "https://" + capturedQ)
                            : "https://www.google.com/search?q=" + Uri.EscapeDataString(capturedQ);
                        RunProcess(url, "", false);
                    }
                });
            }

            if (_selectedIndex >= _visibleResults.Count) _selectedIndex = Math.Max(0, _visibleResults.Count - 1);
            RenderResultsList();
        }

        private static bool LooksLikeMath(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool hasDigit = false, hasOp = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsDigit(c)) hasDigit = true;
                else if (c == '+' || c == '-' || c == '*' || c == '/') hasOp = true;
                else if (c != '.' && c != '(' && c != ')' && c != ' ') return false;
            }
            return hasDigit && hasOp;
        }

        private static int ScoreMatch(string name, string subtitle, string q)
        {
            string n = name.ToLowerInvariant();
            if (n == q) return 1000;
            if (n.StartsWith(q)) return 800 - n.Length;
            int idx = n.IndexOf(" " + q, StringComparison.Ordinal);
            if (idx >= 0) return 600 - idx;
            idx = n.IndexOf(q, StringComparison.Ordinal);
            if (idx >= 0) return 400 - idx;
            if (!string.IsNullOrEmpty(subtitle) && subtitle.ToLowerInvariant().Contains(q)) return 200;

            // Fuzzy subsequence match
            int qi = 0;
            for (int i = 0; i < n.Length && qi < q.Length; i++)
            {
                if (n[i] == q[qi]) qi++;
            }
            return (qi == q.Length) ? (120 - n.Length) : 0;
        }

        private void RenderResultsList()
        {
            _resultsPanel.Children.Clear();

            for (int i = 0; i < _visibleResults.Count; i++)
            {
                int idx = i;
                var item = _visibleResults[i];
                bool selected = (i == _selectedIndex);

                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                UIElement iconElem;
                BitmapSource bmp = LoadEntryIcon(item);
                if (bmp != null)
                {
                    iconElem = new System.Windows.Controls.Image
                    {
                        Source = bmp,
                        Width = 22,
                        Height = 22,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                else
                {
                    iconElem = new TextBlock
                    {
                        Text = item.Glyph ?? "\uE737",
                        FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                        FontSize = 15,
                        Foreground = selected ? _accentPrimary : _textMuted,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }

                var titleTb = new TextBlock
                {
                    Text = item.Name,
                    FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                    FontSize = 12.5,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = selected ? _textPrimary : _textMuted,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                Grid.SetColumn(iconElem, 0);
                Grid.SetColumn(titleTb, 2);
                rowGrid.Children.Add(iconElem);
                rowGrid.Children.Add(titleTb);

                var row = new Border
                {
                    Background = selected ? _bgHover : System.Windows.Media.Brushes.Transparent,
                    BorderBrush = selected ? _borderSubtle : System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 2, 0, 2),
                    Cursor = Cursors.Hand,
                    Child = rowGrid
                };

                row.MouseEnter += (s, e) =>
                {
                    if (_selectedIndex != idx)
                    {
                        _selectedIndex = idx;
                        RenderResultsList();
                    }
                };
                row.MouseLeftButtonUp += (s, e) =>
                {
                    _selectedIndex = idx;
                    LaunchSelected();
                };

                _resultsPanel.Children.Add(row);
            }
        }

        private void LaunchSelected()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _visibleResults.Count) return;
            var entry = _visibleResults[_selectedIndex];
            HideLauncher();

            if (entry.CustomAction != null)
            {
                try { entry.CustomAction(); } catch { }
            }
            else if (!string.IsNullOrEmpty(entry.Path))
            {
                bool useShell = string.IsNullOrEmpty(entry.Args) || entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith(":");
                RunProcess(entry.Path, entry.Args ?? "", !useShell);
            }
        }

        private static void RunProcess(string file, string args, bool hidden)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = !hidden;
                if (hidden) psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideLauncher();
            }
            else if (e.Key == Key.Down || (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
            {
                e.Handled = true;
                if (_visibleResults.Count > 0)
                {
                    _selectedIndex = (_selectedIndex + 1) % _visibleResults.Count;
                    RenderResultsList();
                }
            }
            else if (e.Key == Key.Up || (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
            {
                e.Handled = true;
                if (_visibleResults.Count > 0)
                {
                    _selectedIndex = (_selectedIndex - 1 + _visibleResults.Count) % _visibleResults.Count;
                    RenderResultsList();
                }
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && !string.IsNullOrWhiteSpace(_searchInput.Text))
                {
                    string q = _searchInput.Text.Trim();
                    HideLauncher();
                    RunProcess("https://www.google.com/search?q=" + Uri.EscapeDataString(q), "", false);
                }
                else
                {
                    LaunchSelected();
                }
            }
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var b = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }
}
