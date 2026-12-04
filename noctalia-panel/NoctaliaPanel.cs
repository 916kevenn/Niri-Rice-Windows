using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NoctaliaPanel
{
    public class Program
    {
        public const string PipeName = "NoctaliaControlPanel_Pipe_v1";

        [STAThread]
        public static void Main(string[] args)
        {
            bool isDaemon = false;
            string cmd = "toggle";
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? "").Trim().ToLowerInvariant();
                    if (a == "--daemon") isDaemon = true;
                    else if (a == "show" || a == "hide" || a == "toggle" || a == "quit") cmd = a;
                }
            }

            if (!isDaemon)
            {
                if (TrySendPipeCommand(cmd)) return;
                isDaemon = true;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\NoctaliaControlPanel_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    if (cmd != "quit") TrySendPipeCommand(cmd);
                    return;
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var win = new NoctaliaWindow();
                win.StartPipeServer();

                if (args == null || args.Length == 0 || (args.Length == 1 && args[0].ToLowerInvariant() != "--daemon"))
                {
                    win.ShowPanel();
                }

                app.Run();
            }
        }

        private static bool TrySendPipeCommand(string cmd)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(200);
                    byte[] data = Encoding.UTF8.GetBytes(cmd);
                    client.Write(data, 0, data.Length);
                    client.Flush();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    public class NoctaliaWindow : Window
    {
        // --- Win32 Interop for Acrylic Blur, Rounded Corners, Media Keys & Caffeine ---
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

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint esFlags);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;

        private const byte VK_VOLUME_MUTE = 0xAD;
        private const byte VK_VOLUME_DOWN = 0xAE;
        private const byte VK_VOLUME_UP = 0xAF;
        private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        private const byte VK_MEDIA_PREV_TRACK = 0xB1;
        private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;

        // --- Noctalia Dynamic Palette (loaded from ~/.config/noctalia/theme.ini on open) ---
        private SolidColorBrush BgPanel = BrushFromHex("#DE181622");
        private SolidColorBrush BgRail = BrushFromHex("#CC1C1928");
        private SolidColorBrush BgCard = BrushFromHex("#E0221F2E");
        private SolidColorBrush BgTile = BrushFromHex("#E6292638");
        private SolidColorBrush BgTileHover = BrushFromHex("#FF343047");
        private SolidColorBrush BorderSubtle = BrushFromHex("#554A4463");
        private SolidColorBrush AccentPeach = BrushFromHex("#FFF3C3BE");
        private SolidColorBrush AccentCyan = BrushFromHex("#FF9AD4D6");
        private SolidColorBrush TextPrimary = BrushFromHex("#FFECE8F4");
        private SolidColorBrush TextMuted = BrushFromHex("#FF9D96B0");
        private SolidColorBrush TextDark = BrushFromHex("#FF181622");

        // --- UI State ---
        private TextBlock _headerTitle;
        private ContentControl _pageHost;
        private TextBlock _clockTimeText;
        private TextBlock _clockDateText;
        private TextBlock _clockSubText;
        private TextBlock _uptimeText;
        private TextBlock _ramText;
        private TextBlock _mediaStatusText;
        private Border _navHomeBtn;
        private Border _navAudioBtn;
        private Border _navDisplayBtn;
        private Border _navSystemBtn;
        private Border _navPowerBtn;
        private Border _navSettingsBtn;

        private Border _nightLightTile;
        private TextBlock _nightLightIcon;
        private TextBlock _nightLightLabel;
        private bool _nightLightOn = false;
        private double _nightLightWarmth = 0.65;

        private string _activePage = "Home";
        private DispatcherTimer _timer;
        private DateTime _openedAt = DateTime.UtcNow;
        private bool _isClosing = false;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;
        private LowLevelMouseProc _mouseProc;

        private readonly string _configDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia");

        public NoctaliaWindow()
        {
            Title = "Noctalia Control Center";
            Width = 604;
            Height = 408;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;

            // Position cleanly under the top-right of the floating YASB bar
            var workArea = SystemParameters.WorkArea;
            Left = Math.Max(12, workArea.Right - Width - 22);
            Top = 50;

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) SafeClose();
            };

            ContentRendered += (s, e) =>
            {
                _openedAt = DateTime.UtcNow;
                Activate();
                Focus();
            };

            Deactivated += (s, e) =>
            {
                // Close when clicking anywhere outside the menu (small startup grace period)
                if (!_isClosing && (DateTime.UtcNow - _openedAt).TotalMilliseconds > 250)
                {
                    SafeClose();
                }
            };

            SourceInitialized += OnSourceInitialized;
            Closed += (s, e) =>
            {
                _isClosing = true;
                if (_mouseHook != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_mouseHook);
                    _mouseHook = IntPtr.Zero;
                }
                if (_timer != null) _timer.Stop();
            };

            LoadDynamicTheme();
            BuildLayout();
            StartLiveUpdates();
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
                if (map.TryGetValue("accent_primary", out hex)) AccentPeach = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("accent_secondary", out hex)) AccentCyan = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("text_primary", out hex)) TextPrimary = BrushFromHex("#FF" + hex.Substring(1));
                if (map.TryGetValue("text_muted", out hex)) TextMuted = BrushFromHex("#CC" + hex.Substring(1));
                if (map.TryGetValue("text_dark", out hex)) TextDark = BrushFromHex("#FF" + hex.Substring(1));

                // Frosted translucent glass surfaces matching MediaIsland & CalendarIsland
                BgCard = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                BgTile = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
                BgTileHover = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
                BorderSubtle = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));

                Color tint = AccentPeach.Color;
                byte r0 = (byte)(14 + (tint.R * 0.08));
                byte g0 = (byte)(18 + (tint.G * 0.08));
                byte b0 = (byte)(24 + (tint.B * 0.08));

                byte r1 = (byte)(16 + (tint.R * 0.22));
                byte g1 = (byte)(22 + (tint.G * 0.22));
                byte b1 = (byte)(28 + (tint.B * 0.22));

                byte r2 = (byte)(18 + (tint.R * 0.36));
                byte g2 = (byte)(24 + (tint.G * 0.36));
                byte b2 = (byte)(30 + (tint.B * 0.36));

                _islandBgBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 0.85)
                };
                _islandBgBrush.GradientStops.Add(new GradientStop(Color.FromArgb(238, r0, g0, b0), 0.0));
                _islandBgBrush.GradientStops.Add(new GradientStop(Color.FromArgb(234, r1, g1, b1), 0.55));
                _islandBgBrush.GradientStops.Add(new GradientStop(Color.FromArgb(238, r2, g2, b2), 1.0));
            }
            catch { }
        }

        private LinearGradientBrush _islandBgBrush;
        private Border _outerBorder;
        private ScaleTransform _panelScale;
        private TranslateTransform _panelTranslate;
        private bool _isVisibleState = false;

        public void StartPipeServer()
        {
            var t = new Thread(PipeServerLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void PipeServerLoop()
        {
            while (true)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(Program.PipeName, PipeDirection.In, 4))
                    {
                        server.WaitForConnection();
                        byte[] buf = new byte[128];
                        int n = server.Read(buf, 0, buf.Length);
                        string cmd = Encoding.UTF8.GetString(buf, 0, n).Trim().ToLowerInvariant();

                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (cmd == "show") ShowPanel();
                            else if (cmd == "hide") SafeClose();
                            else if (cmd == "quit") Application.Current.Shutdown();
                            else TogglePanel();
                        }));
                    }
                }
                catch { Thread.Sleep(120); }
            }
        }

        public void TogglePanel()
        {
            if (_isVisibleState) SafeClose();
            else ShowPanel();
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
            var wa = SystemParameters.WorkArea;
            return new Rect(wa.Left, wa.Top, wa.Width, wa.Height);
        }

        public void ShowPanel()
        {
            LoadDynamicTheme();
            if (_outerBorder != null && _islandBgBrush != null) _outerBorder.Background = _islandBgBrush;
            SwitchPage(_activePage);

            Rect mon = GetCursorMonitorDipRect();
            Left = Math.Round(Math.Max(mon.Left + 12, mon.Right - Width - 22));
            Top = Math.Round(mon.Top + 50);

            _isClosing = false;
            _isVisibleState = true;
            _openedAt = DateTime.UtcNow;

            if (!this.IsVisible)
            {
                this.Opacity = 0;
                this.Show();
            }

            Activate();
            Focus();
            InstallMouseHook();
            if (_timer != null) _timer.Start();

            var dur = new Duration(TimeSpan.FromMilliseconds(180));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            this.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            if (_panelScale != null)
            {
                _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, dur) { EasingFunction = ease });
                _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            }
            if (_panelTranslate != null)
            {
                _panelTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8.0, 0.0, dur) { EasingFunction = ease });
            }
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

        private void SafeClose()
        {
            if (!_isVisibleState) return;
            _isVisibleState = false;
            _isClosing = true;
            RemoveMouseHook();
            if (_timer != null) _timer.Stop();

            var dur = new Duration(TimeSpan.FromMilliseconds(120));
            var fade = new DoubleAnimation(this.Opacity, 0.0, dur);
            fade.Completed += delegate
            {
                if (!_isVisibleState)
                {
                    this.Hide();
                    if (_pageHost != null) _pageHost.Content = null;
                    ThreadPool.QueueUserWorkItem(delegate { TrimWorkingSet(); });
                }
            };
            this.BeginAnimation(OpacityProperty, fade);
            if (_panelTranslate != null)
            {
                _panelTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, -6.0, dur));
            }
        }

        private void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            try
            {
                _mouseProc = new LowLevelMouseProc(MouseHookCallback);
                using (var curProcess = Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(curModule.ModuleName), 0);
                }
            }
            catch { }
        }

        private void RemoveMouseHook()
        {
            if (_mouseHook == IntPtr.Zero) return;
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _isVisibleState && _hwnd != IntPtr.Zero)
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
                                Dispatcher.BeginInvoke(new Action(SafeClose));
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
        }

        private void BuildLayout()
        {
            _panelScale = new ScaleTransform(1.0, 1.0);
            _panelTranslate = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(_panelScale);
            tg.Children.Add(_panelTranslate);

            Brush panelBg = (_islandBgBrush != null) ? (Brush)_islandBgBrush : BgPanel;

            // Dynamic Island rounded glass shell matching MediaIsland & CalendarIsland
            _outerBorder = new Border
            {
                Margin = new Thickness(0),
                Background = panelBg,
                BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(24),
                Padding = new Thickness(18, 12, 18, 16),
                RenderTransformOrigin = new Point(0.5, 0.0),
                RenderTransform = tg
            };

            var mainStack = new Grid();
            mainStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Island Header + Pill Tabs
            mainStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            mainStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Page Host

            var header = BuildHeader();
            Grid.SetRow(header, 0);
            mainStack.Children.Add(header);

            _pageHost = new ContentControl();
            Grid.SetRow(_pageHost, 2);
            mainStack.Children.Add(_pageHost);

            _outerBorder.Child = mainStack;
            Content = _outerBorder;

            SwitchPage("Home");
        }

        private Border CreateTabPill(string label, bool active, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = active ? TextDark : TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };

            var pill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(2, 0, 2, 0),
                Background = active ? AccentPeach : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = tb
            };

            pill.MouseEnter += (s, e) =>
            {
                if (pill.Background != AccentPeach) pill.Background = BgTileHover;
            };
            pill.MouseLeave += (s, e) =>
            {
                if (pill.Background != AccentPeach) pill.Background = Brushes.Transparent;
            };
            pill.MouseLeftButtonUp += (s, e) => onClick();
            return pill;
        }

        private UIElement BuildHeader()
        {
            var grid = new Grid { Background = Brushes.Transparent };
            grid.MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == grid) { try { DragMove(); } catch { } }
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left frosted Island badge (matches "• Music" and "• Calendar")
            var brandPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            var brandRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brandRow.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = AccentPeach,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            _headerTitle = new TextBlock
            {
                Text = "Noctalia",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandRow.Children.Add(_headerTitle);
            brandPill.Child = brandRow;
            brandPill.MouseLeftButtonDown += (s, e) => { try { DragMove(); } catch { } };
            Grid.SetColumn(brandPill, 0);
            grid.Children.Add(brandPill);

            // Center horizontal pill tab switcher
            var tabsContainer = new Border
            {
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3, 2, 3, 2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var tabRow = new StackPanel { Orientation = Orientation.Horizontal };
            _navHomeBtn = CreateTabPill("Home", true, () => SwitchPage("Home"));
            _navAudioBtn = CreateTabPill("Audio", false, () => SwitchPage("Audio"));
            _navDisplayBtn = CreateTabPill("Display", false, () => SwitchPage("Display"));
            _navSystemBtn = CreateTabPill("System", false, () => SwitchPage("System"));
            _navPowerBtn = CreateTabPill("Power", false, () => SwitchPage("Power"));

            tabRow.Children.Add(_navHomeBtn);
            tabRow.Children.Add(_navAudioBtn);
            tabRow.Children.Add(_navDisplayBtn);
            tabRow.Children.Add(_navSystemBtn);
            tabRow.Children.Add(_navPowerBtn);
            tabsContainer.Child = tabRow;
            Grid.SetColumn(tabsContainer, 1);
            grid.Children.Add(tabsContainer);

            // Right compact circular actions
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _navSettingsBtn = CreateHeaderIconButton("\uE713", "Rice Settings (Keybinds & Workspaces)", () => SwitchPage("Settings"));
            actions.Children.Add(_navSettingsBtn);
            actions.Children.Add(CreateHeaderIconButton("\uE711", "Close (Esc)", () => SafeClose()));
            Grid.SetColumn(actions, 2);
            grid.Children.Add(actions);

            return grid;
        }

        private Border CreateHeaderIconButton(string glyph, string tooltip, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 11,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var b = new Border
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(6, 0, 0, 0),
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Child = tb
            };

            b.MouseEnter += (s, e) => b.Background = BgTileHover;
            b.MouseLeave += (s, e) => b.Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private void SwitchPage(string page)
        {
            _activePage = page;
            _headerTitle.Text = (page == "Home") ? "Noctalia" : page;

            SetRailActive(_navHomeBtn, page == "Home");
            SetRailActive(_navAudioBtn, page == "Audio");
            SetRailActive(_navDisplayBtn, page == "Display");
            SetRailActive(_navSystemBtn, page == "System");
            SetRailActive(_navPowerBtn, page == "Power");
            if (_navSettingsBtn != null)
            {
                bool sActive = (page == "Settings");
                _navSettingsBtn.Background = sActive ? AccentPeach : new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
                var stb = _navSettingsBtn.Child as TextBlock;
                if (stb != null) stb.Foreground = sActive ? TextDark : Brushes.White;
            }

            if (page == "Home") _pageHost.Content = BuildHomePage();
            else if (page == "Audio") _pageHost.Content = BuildAudioPage();
            else if (page == "Display") _pageHost.Content = BuildDisplayPage();
            else if (page == "System") _pageHost.Content = BuildSystemPage();
            else if (page == "Power") _pageHost.Content = BuildPowerPage();
            else if (page == "Settings") _pageHost.Content = BuildSettingsPage();

            RefreshDynamicData();
        }

        private void SetRailActive(Border btn, bool active)
        {
            if (btn == null) return;
            btn.Background = active ? AccentPeach : Brushes.Transparent;
            var tb = btn.Child as TextBlock;
            if (tb != null) tb.Foreground = active ? TextDark : TextPrimary;
        }

        // ==================== HOME PAGE (DYNAMIC ISLAND STYLE) ====================
        private UIElement BuildHomePage()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(86) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var profileCard = BuildProfileBannerCard();
            Grid.SetRow(profileCard, 0);
            grid.Children.Add(profileCard);

            var lowerGrid = new Grid();
            lowerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            lowerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            lowerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

            // Left: 2x3 Quick Toggles
            var togglesGrid = BuildQuickTogglesGrid();
            Grid.SetColumn(togglesGrid, 0);
            lowerGrid.Children.Add(togglesGrid);

            // Right: Live Clock + Quick Island Shortcuts
            var rightStack = new Grid();
            rightStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.05, GridUnitType.Star) });
            rightStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            rightStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.95, GridUnitType.Star) });

            var clockCard = BuildClockCard();
            Grid.SetRow(clockCard, 0);
            rightStack.Children.Add(clockCard);

            var islandsCard = BuildQuickIslandsCard();
            Grid.SetRow(islandsCard, 2);
            rightStack.Children.Add(islandsCard);

            Grid.SetColumn(rightStack, 2);
            lowerGrid.Children.Add(rightStack);

            Grid.SetRow(lowerGrid, 2);
            grid.Children.Add(lowerGrid);

            return grid;
        }

        private UIElement BuildQuickIslandsCard()
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(12, 10, 12, 10)
            };

            var stack = new Grid();
            stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var mediaBtn = CreateShortcutPill("\uf001  Media & Lyrics", () =>
            {
                SafeClose();
                RunHidden(System.IO.Path.Combine(_configDir, "MediaIsland.exe"), "");
            });
            var calBtn = CreateShortcutPill("\uf073  Calendar & Notes", () =>
            {
                SafeClose();
                RunHidden(System.IO.Path.Combine(_configDir, "CalendarIsland.exe"), "");
            });

            Grid.SetRow(mediaBtn, 0);
            Grid.SetRow(calBtn, 2);
            stack.Children.Add(mediaBtn);
            stack.Children.Add(calBtn);

            card.Child = stack;
            return card;
        }

        private Border CreateShortcutPill(string label, Action onClick)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 0, 12, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = label,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            b.MouseEnter += (s, e) => b.Background = BgTileHover;
            b.MouseLeave += (s, e) => b.Background = BgTile;
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private UIElement BuildProfileBannerCard()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 10, 14, 10)
            };

            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Circular Avatar
            var avatarRing = new Border
            {
                Width = 54,
                Height = 54,
                CornerRadius = new CornerRadius(27),
                BorderBrush = AccentPeach,
                BorderThickness = new Thickness(2),
                Background = BgTile,
                VerticalAlignment = VerticalAlignment.Center
            };

            string avatarPath = FindAsset("avatar");
            if (avatarPath != null)
            {
                avatarRing.Background = new ImageBrush(new BitmapImage(new Uri(avatarPath)))
                {
                    Stretch = Stretch.UniformToFill
                };
            }
            else
            {
                string initial = Environment.UserName.Length > 0
                    ? Environment.UserName.Substring(0, 1).ToUpper()
                    : "N";
                avatarRing.Child = new TextBlock
                {
                    Text = initial,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = AccentPeach,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            // User & System Info
            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            infoStack.Children.Add(new TextBlock
            {
                Text = Environment.UserName,
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });

            _uptimeText = new TextBlock
            {
                Text = "Uptime  --",
                FontFamily = new FontFamily("JetBrainsMono NFP, Consolas"),
                FontSize = 11,
                Foreground = AccentPeach,
                Margin = new Thickness(0, 2, 0, 0)
            };
            infoStack.Children.Add(_uptimeText);

            infoStack.Children.Add(new TextBlock
            {
                Text = "Komorebi + YASB • Noctalia",
                FontFamily = new FontFamily("JetBrainsMono NFP, Consolas"),
                FontSize = 10.5,
                Foreground = TextMuted,
                Margin = new Thickness(0, 2, 0, 0)
            });

            // Right quick pills: Wallpapers & Overview
            var quickPills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var wpPill = CreateShortcutPill("\uf03e  Walls", () =>
            {
                SafeClose();
                RunHidden(System.IO.Path.Combine(_configDir, "WallpaperSelector.exe"), "");
            });
            wpPill.Height = 30;
            wpPill.Margin = new Thickness(0, 0, 6, 0);

            var ovPill = CreateShortcutPill("\uf009  Overview", () =>
            {
                SafeClose();
                RunHidden(System.IO.Path.Combine(_configDir, "NiriWorkspaceAnimator.exe"), "overview");
            });
            ovPill.Height = 30;

            quickPills.Children.Add(wpPill);
            quickPills.Children.Add(ovPill);

            Grid.SetColumn(avatarRing, 0);
            Grid.SetColumn(infoStack, 2);
            Grid.SetColumn(quickPills, 3);
            content.Children.Add(avatarRing);
            content.Children.Add(infoStack);
            content.Children.Add(quickPills);

            card.Child = content;
            return card;
        }

        private UIElement BuildMediaCard()
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Album Art Placeholder Tile
            var art = new Border
            {
                Width = 74,
                Height = 74,
                CornerRadius = new CornerRadius(12),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FF547AA5"),
                    (Color)ColorConverter.ConvertFromString("#FF2B2440"),
                    new Point(0, 0), new Point(1, 1)),
                Child = new TextBlock
                {
                    Text = "\uE8D6",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 28,
                    Foreground = TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = "Now Playing",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            _mediaStatusText = new TextBlock
            {
                Text = "Media Controls Ready",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 10.5,
                Foreground = TextMuted,
                Margin = new Thickness(0, 2, 0, 8)
            };
            info.Children.Add(_mediaStatusText);

            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            controls.Children.Add(CreateMediaBtn("\uE892", "Previous", () => SendMediaKey(VK_MEDIA_PREV_TRACK, "Previous Track")));
            controls.Children.Add(CreateMediaBtn("\uE768", "Play / Pause", () => SendMediaKey(VK_MEDIA_PLAY_PAUSE, "Toggled Playback"), true));
            controls.Children.Add(CreateMediaBtn("\uE893", "Next", () => SendMediaKey(VK_MEDIA_NEXT_TRACK, "Next Track")));
            info.Children.Add(controls);

            Grid.SetColumn(art, 0);
            Grid.SetColumn(info, 2);
            grid.Children.Add(art);
            grid.Children.Add(info);

            card.Child = grid;
            return card;
        }

        private Border CreateMediaBtn(string glyph, string tip, Action onClick, bool highlight = false)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Foreground = highlight ? TextDark : TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border
            {
                Width = 30,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 0),
                CornerRadius = new CornerRadius(8),
                Background = highlight ? AccentPeach : BgTile,
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Child = tb
            };
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private UIElement BuildClockCard()
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 12, 16, 12)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _clockTimeText = new TextBlock
            {
                Text = DateTime.Now.ToString("HH:mm"),
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 27,
                FontWeight = FontWeights.Bold,
                Foreground = AccentPeach,
                VerticalAlignment = VerticalAlignment.Center
            };

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _clockDateText = new TextBlock
            {
                Text = DateTime.Now.ToString("ddd, dd/MM/yyyy"),
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11.5,
                Foreground = TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            right.Children.Add(_clockDateText);

            var subRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 0)
            };
            subRow.Children.Add(new TextBlock
            {
                Text = "\uE7F4",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10.5,
                Foreground = AccentCyan,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });
            _clockSubText = new TextBlock
            {
                Text = "RAM --%",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 10,
                Foreground = TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            subRow.Children.Add(_clockSubText);
            right.Children.Add(subRow);

            Grid.SetColumn(_clockTimeText, 0);
            Grid.SetColumn(right, 2);
            grid.Children.Add(_clockTimeText);
            grid.Children.Add(right);

            card.Child = grid;
            return card;
        }

        private UIElement BuildQuickTogglesGrid()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            TextBlock tIcon, tLabel;

            // 1. Screenshot (NoctaliaShot Studio)
            var snipTile = CreateQuickTile("\uE722", "Screenshot", false, out tIcon, out tLabel, () =>
            {
                Close();
                RunHidden(System.IO.Path.Combine(_configDir, "NoctaliaShot.exe"), "");
            });
            Grid.SetRow(snipTile, 0);
            Grid.SetColumn(snipTile, 0);
            grid.Children.Add(snipTile);

            // 2. Volume Mixer (opens in-panel Audio Mixer page)
            var mixerTile = CreateQuickTile("\uE9E9", "Mixer", false, out tIcon, out tLabel,
                () => SwitchPage("Audio"));
            Grid.SetRow(mixerTile, 0);
            Grid.SetColumn(mixerTile, 2);
            grid.Children.Add(mixerTile);

            // 3. Frosted Terminal
            var termTile = CreateQuickTile("\uE756", "Terminal", false, out tIcon, out tLabel, () =>
            {
                Close();
                RunHidden("wt", "-p \"Noctalia Frosted\"");
            });
            Grid.SetRow(termTile, 2);
            Grid.SetColumn(termTile, 0);
            grid.Children.Add(termTile);

            // 4. Night Light (opens in-panel Display & Night Light page)
            _nightLightOn = DisplayHelper.IsNightLightActive();
            _nightLightTile = CreateQuickTile("\uE708", "Night Light", _nightLightOn, out _nightLightIcon, out _nightLightLabel,
                () => SwitchPage("Display"));
            Grid.SetRow(_nightLightTile, 2);
            Grid.SetColumn(_nightLightTile, 2);
            grid.Children.Add(_nightLightTile);

            // 5. Task Manager
            var tmTile = CreateQuickTile("\uE9D9", "Task Mgr", false, out tIcon, out tLabel,
                () => RunHidden("taskmgr.exe", ""));
            Grid.SetRow(tmTile, 4);
            Grid.SetColumn(tmTile, 0);
            grid.Children.Add(tmTile);

            // 6. Reload Rice (Komorebi + YASB)
            var reloadTile = CreateQuickTile("\uE72C", "Reload Rice", false, out tIcon, out tLabel, () =>
            {
                RunHidden("komorebic", "reload-configuration");
                RunHidden("yasbc", "reload");
                if (_mediaStatusText != null) _mediaStatusText.Text = "Reloaded Komorebi & YASB";
            });
            Grid.SetRow(reloadTile, 4);
            Grid.SetColumn(reloadTile, 2);
            grid.Children.Add(reloadTile);

            return grid;
        }

        private Border CreateQuickTile(string glyph, string label, bool active, out TextBlock iconTb, out TextBlock labelTb, Action onClick)
        {
            iconTb = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 18,
                Foreground = active ? TextDark : TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            labelTb = new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = active ? TextDark : TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 6, 4, 0)
            };

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            stack.Children.Add(iconTb);
            stack.Children.Add(labelTb);

            var tile = new Border
            {
                Background = active ? AccentPeach : BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Cursor = Cursors.Hand,
                Child = stack
            };

            tile.MouseEnter += (s, e) =>
            {
                if (tile.Background != AccentPeach) tile.Background = BgTileHover;
            };
            tile.MouseLeave += (s, e) =>
            {
                if (tile.Background != AccentPeach) tile.Background = BgTile;
            };
            tile.MouseLeftButtonUp += (s, e) => onClick();

            return tile;
        }

        // ==================== SETTINGS PAGE (WORKSPACES & KEYBINDS) ====================
        private class KeybindEntry
        {
            public int LineIndex;
            public string Label;
            public string KeyCombo;
            public string Command;
            public TextBox InputBox;
        }

        private UIElement BuildSettingsPage()
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var stack = new StackPanel();
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string komorebiPath = System.IO.Path.Combine(userProfile, "komorebi.json");
            string whkdPath = System.IO.Path.Combine(userProfile, ".config", "whkdrc");

            var statusText = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentPeach,
                Margin = new Thickness(4, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            Action<string> showStatus = (msg) =>
            {
                statusText.Text = msg;
                statusText.Visibility = Visibility.Visible;
            };
            stack.Children.Add(statusText);

            // ---- 1. Workspaces Count Card (2..9) ----
            int wsCount = ReadWorkspaceCount(komorebiPath);
            var wsCountText = new TextBlock
            {
                Text = wsCount.ToString(),
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 34,
                TextAlignment = TextAlignment.Center
            };

            var wsRow = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            wsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            wsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            wsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            wsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var wsDescStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            wsDescStack.Children.Add(new TextBlock
            {
                Text = "Total Workspaces",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            });
            wsDescStack.Children.Add(new TextBlock
            {
                Text = "Updates komorebi.json & Win+1..N binds",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10.5,
                Foreground = TextMuted
            });
            Grid.SetColumn(wsDescStack, 0);
            wsRow.Children.Add(wsDescStack);

            var stepper = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var minusBtn = CreateMiniStepBtn("-", () =>
            {
                if (wsCount > 2) { wsCount--; wsCountText.Text = wsCount.ToString(); }
            });
            var plusBtn = CreateMiniStepBtn("+", () =>
            {
                if (wsCount < 9) { wsCount++; wsCountText.Text = wsCount.ToString(); }
            });
            stepper.Children.Add(minusBtn);
            stepper.Children.Add(wsCountText);
            stepper.Children.Add(plusBtn);
            Grid.SetColumn(stepper, 1);
            wsRow.Children.Add(stepper);

            var applyWsBtn = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = AccentPeach,
                Padding = new Thickness(12, 6, 12, 6),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "Apply",
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = TextDark
                }
            };
            applyWsBtn.MouseLeftButtonUp += (s, e) =>
            {
                if (ApplyWorkspaceCount(komorebiPath, whkdPath, wsCount))
                {
                    SwitchPage("Settings");
                }
                else
                {
                    showStatus("Could not update komorebi.json.");
                }
            };
            Grid.SetColumn(applyWsBtn, 3);
            wsRow.Children.Add(applyWsBtn);

            stack.Children.Add(CreateSectionCard("Workspaces", new UIElement[] { wsRow }));

            // ---- 2. Keybinds Editor Card ----
            var whkdLines = File.Exists(whkdPath)
                ? new List<string>(File.ReadAllLines(whkdPath, Encoding.UTF8))
                : new List<string>();
            var entries = ParseEditableKeybinds(whkdLines);

            var kbItems = new List<UIElement>();
            foreach (var entry in entries)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });

                var lbl = new TextBlock
                {
                    Text = entry.Label,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 11.5,
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var boxBorder = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    BorderBrush = BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 3, 8, 3)
                };
                var tb = new TextBox
                {
                    Text = entry.KeyCombo,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = AccentPeach,
                    CaretBrush = Brushes.White,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                entry.InputBox = tb;
                boxBorder.Child = tb;

                Grid.SetColumn(lbl, 0);
                Grid.SetColumn(boxBorder, 1);
                row.Children.Add(lbl);
                row.Children.Add(boxBorder);
                kbItems.Add(row);
            }

            var saveKbBtn = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = AccentPeach,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 6, 0, 4),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock
                {
                    Text = "Save & Reload Keybinds",
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = TextDark
                }
            };
            saveKbBtn.MouseLeftButtonUp += (s, e) =>
            {
                if (SaveKeybindsAndReload(whkdPath, whkdLines, entries))
                {
                    showStatus("Saved keybinds & restarted WHKD!");
                }
                else
                {
                    showStatus("Failed to save whkdrc.");
                }
            };
            kbItems.Add(saveKbBtn);

            var kbCard = CreateSectionCard("Keybinds (whkdrc)", kbItems.ToArray());
            kbCard.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(kbCard);

            // ---- 3. Quick System Settings Row ----
            var winCard = CreateSectionCard("Windows", new UIElement[]
            {
                CreateActionRow("\uE713", "Open Windows Settings", () => { SafeClose(); OpenUri("ms-settings:"); })
            });
            winCard.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(winCard);

            scroll.Content = stack;
            return scroll;
        }

        private Border CreateMiniStepBtn(string text, Action onClick)
        {
            var b = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(9),
                Background = BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = text,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            b.MouseEnter += (s, e) => b.Background = BgTileHover;
            b.MouseLeave += (s, e) => b.Background = BgTile;
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private static int ReadWorkspaceCount(string komorebiPath)
        {
            try
            {
                if (!File.Exists(komorebiPath)) return 4;
                string json = File.ReadAllText(komorebiPath, Encoding.UTF8);
                Match m = Regex.Match(json, "\"workspaces\"\\s*:\\s*\\[([\\s\\S]*?)\\]");
                if (m.Success)
                {
                    int c = Regex.Matches(m.Groups[1].Value, "\"name\"\\s*:").Count;
                    if (c >= 2 && c <= 9) return c;
                }
            }
            catch { }
            return 4;
        }

        private static string RepoFile(string rel)
        {
            try
            {
                string f = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia", "repo-path.txt");
                if (File.Exists(f))
                {
                    string root = File.ReadAllText(f).Trim().TrimStart('\uFEFF');
                    if (Directory.Exists(root)) return System.IO.Path.Combine(root, rel);
                }
            }
            catch { }
            return "";
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static bool ApplyWorkspaceCount(string komorebiPath, string whkdPath, int count)
        {
            try
            {
                if (!File.Exists(komorebiPath)) return false;
                string json = File.ReadAllText(komorebiPath, Utf8NoBom);

                string[] defaultLayouts = new string[] { "Columns", "Columns", "BSP", "UltrawideVerticalStack" };
                var sb = new StringBuilder();
                sb.AppendLine("\"workspaces\": [");
                for (int i = 0; i < count; i++)
                {
                    string layout = (i < defaultLayouts.Length) ? defaultLayouts[i] : "Columns";
                    sb.AppendLine("        {");
                    sb.AppendLine("          \"name\": \"" + (i + 1).ToString() + "\",");
                    sb.AppendLine("          \"layout\": \"" + layout + "\"");
                    sb.Append("        }");
                    if (i < count - 1) sb.Append(",");
                    sb.AppendLine();
                }
                sb.Append("      ]");

                string updated = Regex.Replace(json, "\"workspaces\"\\s*:\\s*\\[[\\s\\S]*?\\]", sb.ToString(), RegexOptions.None);
                File.WriteAllText(komorebiPath, updated, Utf8NoBom);

                string repoKom = RepoFile("komorebi\\komorebi.json");
                if (File.Exists(repoKom)) { try { File.WriteAllText(repoKom, updated, Utf8NoBom); } catch { } }

                // Update win+1..N and win+ctrl+1..N in whkdrc (UTF-8 WITHOUT BOM so whkd parses .shell cmd cleanly!)
                if (File.Exists(whkdPath))
                {
                    var lines = new List<string>(File.ReadAllLines(whkdPath, Utf8NoBom));
                    var cleaned = new List<string>();
                    foreach (string l in lines)
                    {
                        string t = l.Trim().TrimStart('\uFEFF').ToLowerInvariant();
                        if (Regex.IsMatch(t, @"^win\s*\+\s*[1-9]\s*:")) continue;
                        if (Regex.IsMatch(t, @"^win\s*\+\s*ctrl\s*\+\s*[1-9]\s*:")) continue;
                        cleaned.Add(l.TrimStart('\uFEFF'));
                    }
                    // Trim trailing blank lines
                    while (cleaned.Count > 0 && string.IsNullOrWhiteSpace(cleaned[cleaned.Count - 1]))
                    {
                        cleaned.RemoveAt(cleaned.Count - 1);
                    }
                    cleaned.Add("");
                    for (int i = 0; i < count; i++)
                    {
                        cleaned.Add("win + " + (i + 1) + "                 : \"%USERPROFILE%\\.config\\noctalia\\NiriWorkspaceAnimator.exe\" switch " + i);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        cleaned.Add("win + ctrl + " + (i + 1) + "          : komorebic move-to-workspace " + i);
                    }
                    File.WriteAllLines(whkdPath, cleaned.ToArray(), Utf8NoBom);
                    string repoWhkd = RepoFile("komorebi\\whkdrc");
                    if (File.Exists(repoWhkd)) { try { File.WriteAllLines(repoWhkd, cleaned.ToArray(), Utf8NoBom); } catch { } }
                }

                // Live-create workspaces on Komorebi for all monitors (so YASB top bar pills update on every monitor!)
                try
                {
                    for (int monIdx = 0; monIdx < 3; monIdx++)
                    {
                        var pEnsure = Process.Start(new ProcessStartInfo("komorebic", "ensure-workspaces " + monIdx + " " + count) { UseShellExecute = false, CreateNoWindow = true });
                        if (pEnsure != null) pEnsure.WaitForExit(600);
                    }
                    Process.Start(new ProcessStartInfo("komorebic", "reload-configuration") { UseShellExecute = false, CreateNoWindow = true });
                }
                catch { }
                RestartWhkd();
                return true;
            }
            catch { return false; }
        }

        private static List<KeybindEntry> ParseEditableKeybinds(List<string> lines)
        {
            var result = new List<KeybindEntry>();
            for (int i = 0; i < lines.Count; i++)
            {
                string raw = lines[i].Trim();
                if (string.IsNullOrEmpty(raw) || raw.StartsWith("#") || raw.StartsWith(".shell")) continue;
                int colon = raw.IndexOf(':');
                if (colon <= 0) continue;

                string key = raw.Substring(0, colon).Trim();
                string cmd = raw.Substring(colon + 1).Trim();
                string lowerKey = key.ToLowerInvariant();

                // Skip workspace number rows (managed by the Workspaces stepper above)
                if (Regex.IsMatch(lowerKey, @"^win\s*\+\s*(ctrl\s*\+\s*)?[1-9]$")) continue;

                string label = FriendlyActionName(cmd);
                if (label == null) continue;

                result.Add(new KeybindEntry
                {
                    LineIndex = i,
                    Label = label,
                    KeyCombo = key,
                    Command = cmd
                });
            }
            return result;
        }

        private static string FriendlyActionName(string cmd)
        {
            string c = (cmd ?? "").ToLowerInvariant();
            if (c.Contains("noctalia frosted")) return "Open Terminal";
            if (c.Contains("noctaliapanel.exe")) return "Control Center";
            if (c.Contains("noctaliashot.exe")) return "Screenshot Studio";
            if (c.Contains("wallpaperselector.exe")) return "Wallpaper Selector";
            if (c.Contains("random-konachan")) return "Random Konachan Wall";
            if (c.Contains("overview")) return "Workspace Overview";
            if (c.Contains("niriworkspaceanimator.exe") && c.Contains("prev")) return "Previous Workspace";
            if (c.Contains("niriworkspaceanimator.exe") && c.Contains("next")) return "Next Workspace";
            if (c == "komorebic close") return "Close Window";
            if (c == "komorebic minimize") return "Minimize Window";
            if (c == "komorebic toggle-float") return "Toggle Float";
            if (c == "komorebic toggle-monocle") return "Toggle Monocle";
            if (c == "komorebic toggle-maximize") return "Toggle Maximize";
            if (c == "komorebic stack left") return "Stack Window";
            if (c == "komorebic unstack") return "Unstack Window";
            if (c == "komorebic retile") return "Retile Windows";
            if (c == "komorebic toggle-pause") return "Pause Tiling";
            return null;
        }

        private static bool SaveKeybindsAndReload(string whkdPath, List<string> lines, List<KeybindEntry> entries)
        {
            try
            {
                foreach (var entry in entries)
                {
                    if (entry.InputBox == null) continue;
                    string newKey = (entry.InputBox.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(newKey)) continue;
                    string padded = newKey.Length < 23 ? newKey.PadRight(23) : newKey + " ";
                    lines[entry.LineIndex] = padded + " : " + entry.Command;
                }
                for (int i = 0; i < lines.Count; i++) lines[i] = lines[i].TrimStart('\uFEFF');
                File.WriteAllLines(whkdPath, lines.ToArray(), Utf8NoBom);
                string repoWhkd = RepoFile("komorebi\\whkdrc");
                if (File.Exists(repoWhkd)) { try { File.WriteAllLines(repoWhkd, lines.ToArray(), Utf8NoBom); } catch { } }
                RestartWhkd();
                return true;
            }
            catch { return false; }
        }

        private static void RestartWhkd()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("whkd")) { try { p.Kill(); } catch { } }
                Thread.Sleep(120);
                Process.Start(new ProcessStartInfo("whkd") { UseShellExecute = false, CreateNoWindow = true });
            }
            catch { }
        }

        // ==================== AUDIO & MIXER PAGE ====================
        private UIElement BuildAudioPage()
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var stack = new StackPanel();

            // Output Device Switcher Card
            var devices = CoreAudioHelper.GetPlaybackDevices();
            if (devices.Count > 0)
            {
                var devItems = new List<UIElement>();
                foreach (var dev in devices)
                {
                    var capturedDev = dev;
                    bool active = capturedDev.IsDefault;
                    var rowGrid = new Grid();
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var iconTb = new TextBlock
                    {
                        Text = active ? "\uE73E" : "\uE7F5",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 13,
                        Foreground = active ? TextDark : AccentPeach,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 10, 0)
                    };
                    var nameTb = new TextBlock
                    {
                        Text = capturedDev.Name,
                        FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                        FontSize = 11.5,
                        FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = active ? TextDark : Brushes.White,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var badgeTb = new TextBlock
                    {
                        Text = active ? "Active" : "",
                        FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Foreground = TextDark,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0)
                    };

                    Grid.SetColumn(iconTb, 0);
                    Grid.SetColumn(nameTb, 1);
                    Grid.SetColumn(badgeTb, 2);
                    rowGrid.Children.Add(iconTb);
                    rowGrid.Children.Add(nameTb);
                    rowGrid.Children.Add(badgeTb);

                    var pill = new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Background = active ? AccentPeach : BgTile,
                        BorderBrush = active ? AccentPeach : BorderSubtle,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 8, 12, 8),
                        Margin = new Thickness(0, 0, 0, 6),
                        Cursor = Cursors.Hand,
                        Child = rowGrid
                    };
                    if (!active)
                    {
                        pill.MouseEnter += (s, e) => pill.Background = BgTileHover;
                        pill.MouseLeave += (s, e) => pill.Background = BgTile;
                    }
                    pill.MouseLeftButtonUp += (s, e) =>
                    {
                        CoreAudioHelper.SetDefaultPlaybackDevice(capturedDev.Id);
                        SwitchPage("Audio");
                    };
                    devItems.Add(pill);
                }
                var outCard = CreateSectionCard("Output Device", devItems.ToArray());
                outCard.Margin = new Thickness(0, 0, 0, 10);
                stack.Children.Add(outCard);
            }

            // Master Volume Card
            float masterVol;
            bool masterMuted;
            CoreAudioHelper.GetMasterVolume(out masterVol, out masterMuted);

            var masterItems = new List<UIElement>();
            masterItems.Add(CreateVolumeSliderRow("Master Volume", masterVol, masterMuted,
                (val) => CoreAudioHelper.SetMasterVolume((float)val),
                (muted) => CoreAudioHelper.SetMasterMute(muted)));
            stack.Children.Add(CreateSectionCard("Master Audio", masterItems.ToArray()));

            // Per-App Volume Mixer Card
            var appItems = new List<UIElement>();
            var sessions = CoreAudioHelper.GetAppSessions();
            if (sessions.Count == 0)
            {
                appItems.Add(new TextBlock
                {
                    Text = "No active audio apps right now.",
                    FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                    FontSize = 11.5,
                    Foreground = TextMuted,
                    Margin = new Thickness(4, 2, 4, 8)
                });
            }
            else
            {
                foreach (var sess in sessions)
                {
                    var captured = sess;
                    appItems.Add(CreateVolumeSliderRow(captured.Name, captured.Volume, captured.Muted,
                        (val) => captured.SetVolume((float)val),
                        (muted) => captured.SetMute(muted)));
                }
            }

            appItems.Add(CreateActionRow("\uE72C", "Refresh Active Apps", () => SwitchPage("Audio")));

            var mixerCard = CreateSectionCard("App Volume Mixer", appItems.ToArray());
            mixerCard.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(mixerCard);

            scroll.Content = stack;
            return scroll;
        }

        private Border CreateVolumeSliderRow(string name, float initialVol, bool initialMuted, Action<double> onVolume, Action<bool> onMute)
        {
            bool isMuted = initialMuted;

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

            var muteIcon = new TextBlock
            {
                Text = isMuted ? "\uE74F" : "\uE767",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                Foreground = isMuted ? TextMuted : AccentPeach,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var muteBtn = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Background = BgCard,
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                ToolTip = "Mute / Unmute",
                Child = muteIcon
            };
            Grid.SetRowSpan(muteBtn, 2);
            Grid.SetColumn(muteBtn, 0);

            var nameTb = new TextBlock
            {
                Text = name,
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(nameTb, 0);
            Grid.SetColumn(nameTb, 1);

            var pctTb = new TextBlock
            {
                Text = Math.Round(initialVol * 100) + "%",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11,
                Foreground = AccentCyan,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetRow(pctTb, 0);
            Grid.SetColumn(pctTb, 2);

            var slider = new Slider
            {
                Minimum = 0.0,
                Maximum = 1.0,
                Value = initialVol,
                IsMoveToPointEnabled = true,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = AccentPeach
            };
            Grid.SetRow(slider, 1);
            Grid.SetColumn(slider, 1);
            Grid.SetColumnSpan(slider, 2);

            slider.ValueChanged += (s, e) =>
            {
                pctTb.Text = Math.Round(e.NewValue * 100) + "%";
                onVolume(e.NewValue);
            };

            muteBtn.MouseLeftButtonUp += (s, e) =>
            {
                isMuted = !isMuted;
                muteIcon.Text = isMuted ? "\uE74F" : "\uE767";
                muteIcon.Foreground = isMuted ? TextMuted : AccentPeach;
                onMute(isMuted);
            };

            grid.Children.Add(muteBtn);
            grid.Children.Add(nameTb);
            grid.Children.Add(pctTb);
            grid.Children.Add(slider);

            return new Border
            {
                Background = BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = grid
            };
        }

        // ==================== DISPLAY & NIGHT LIGHT PAGE ====================
        private UIElement BuildDisplayPage()
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var stack = new StackPanel();

            // 1. Night Light Card (real hardware gamma warmth)
            _nightLightOn = DisplayHelper.IsNightLightActive();
            var nlItems = new List<UIElement>();

            var nlHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            nlHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nlHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nlStatusTb = new TextBlock
            {
                Text = _nightLightOn ? "Night Light: ON (Warm)" : "Night Light: OFF (Neutral)",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 12,
                Foreground = _nightLightOn ? AccentPeach : TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };

            var nlToggleText = new TextBlock
            {
                Text = _nightLightOn ? "Turn Off" : "Turn On",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = _nightLightOn ? TextDark : TextPrimary
            };

            var nlToggleBtn = new Border
            {
                Background = _nightLightOn ? AccentPeach : BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 5, 12, 5),
                Cursor = Cursors.Hand,
                Child = nlToggleText
            };

            var warmthLabel = new TextBlock
            {
                Text = "Warmth: " + Math.Round(_nightLightWarmth * 100) + "%",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11,
                Foreground = TextMuted,
                Margin = new Thickness(0, 2, 0, 4)
            };

            var warmthSlider = new Slider
            {
                Minimum = 0.15,
                Maximum = 1.0,
                Value = _nightLightWarmth,
                IsMoveToPointEnabled = true
            };

            nlToggleBtn.MouseLeftButtonUp += (s, e) =>
            {
                _nightLightOn = !_nightLightOn;
                DisplayHelper.SetNightLight(_nightLightOn, _nightLightWarmth);
                nlStatusTb.Text = _nightLightOn ? "Night Light: ON (Warm)" : "Night Light: OFF (Neutral)";
                nlStatusTb.Foreground = _nightLightOn ? AccentPeach : TextPrimary;
                nlToggleBtn.Background = _nightLightOn ? AccentPeach : BgTile;
                nlToggleText.Text = _nightLightOn ? "Turn Off" : "Turn On";
                nlToggleText.Foreground = _nightLightOn ? TextDark : TextPrimary;
            };

            warmthSlider.ValueChanged += (s, e) =>
            {
                _nightLightWarmth = e.NewValue;
                warmthLabel.Text = "Warmth: " + Math.Round(_nightLightWarmth * 100) + "%";
                if (_nightLightOn)
                {
                    DisplayHelper.SetNightLight(true, _nightLightWarmth);
                }
            };

            Grid.SetColumn(nlStatusTb, 0);
            Grid.SetColumn(nlToggleBtn, 1);
            nlHeader.Children.Add(nlStatusTb);
            nlHeader.Children.Add(nlToggleBtn);

            nlItems.Add(nlHeader);
            nlItems.Add(warmthLabel);
            nlItems.Add(warmthSlider);

            stack.Children.Add(CreateSectionCard("Night Light (Hardware Gamma)", nlItems.ToArray()));

            // 2. Display & Refresh Rate Card
            int curW, curH, curHz;
            DisplayHelper.GetCurrentMode(out curW, out curH, out curHz);
            var rates = DisplayHelper.GetSupportedRefreshRates(curW, curH);

            var dispItems = new List<UIElement>();
            var statusInfo = new TextBlock
            {
                Text = string.Format("Current: {0} x {1} @ {2} Hz", curW, curH, curHz),
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 12,
                Foreground = AccentCyan,
                Margin = new Thickness(0, 0, 0, 10)
            };
            dispItems.Add(statusInfo);

            var hzWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (int hz in rates)
            {
                int targetHz = hz;
                bool isCurrent = (hz == curHz);
                var pill = new Border
                {
                    Background = isCurrent ? AccentPeach : BgTile,
                    BorderBrush = BorderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 7, 12, 7),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = hz + " Hz",
                        FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                        FontSize = 11.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = isCurrent ? TextDark : TextPrimary
                    }
                };
                pill.MouseLeftButtonUp += (s, e) =>
                {
                    if (DisplayHelper.SetRefreshRate(curW, curH, targetHz))
                    {
                        SwitchPage("Display");
                    }
                };
                hzWrap.Children.Add(pill);
            }
            dispItems.Add(hzWrap);

            var dispCard = CreateSectionCard("Display & Refresh Rate", dispItems.ToArray());
            dispCard.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(dispCard);

            scroll.Content = stack;
            return scroll;
        }

        // ==================== SYSTEM PAGE ====================
        private UIElement BuildSystemPage()
        {
            var stack = new StackPanel();

            _ramText = new TextBlock
            {
                Text = "Memory: calculating...",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Consolas"),
                FontSize = 12,
                Foreground = TextPrimary,
                Margin = new Thickness(0, 0, 0, 10)
            };

            stack.Children.Add(CreateSectionCard("System & Rice Controls", new UIElement[]
            {
                _ramText,
                CreateActionRow("\uE72C", "Reload Komorebi Config", () => RunHidden("komorebic", "reload-configuration")),
                CreateActionRow("\uE777", "Restart YASB Top Bar", () => RunHidden("yasbc", "reload")),
                CreateActionRow("\uE756", "Launch Noctalia Frosted Terminal", () => RunHidden("wt", "-p \"Noctalia Frosted\""))
            }));
            return stack;
        }

        // ==================== POWER PAGE ====================
        private UIElement BuildPowerPage()
        {
            var stack = new StackPanel();
            stack.Children.Add(CreateSectionCard("Power Actions", new UIElement[]
            {
                CreateActionRow("\uE72E", "Lock Workstation", () => RunHidden("rundll32.exe", "user32.dll,LockWorkStation")),
                CreateActionRow("\uE708", "Sleep", () => RunHidden("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0")),
                CreateActionRow("\uE777", "Restart PC", () => RunHidden("shutdown", "/r /t 0")),
                CreateActionRow("\uE7E8", "Shut Down PC", () => RunHidden("shutdown", "/s /t 0"))
            }));
            return stack;
        }

        private Border CreateSectionCard(string title, UIElement[] items)
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16)
            };

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentPeach,
                Margin = new Thickness(0, 0, 0, 12)
            });

            foreach (var item in items) sp.Children.Add(item);
            card.Child = sp;
            return card;
        }

        private Border CreateActionRow(string glyph, string text, Action onClick)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 15,
                Foreground = AccentPeach,
                Width = 28,
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 12.5,
                Foreground = TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var row = new Border
            {
                Background = BgTile,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand,
                Child = sp
            };

            row.MouseEnter += (s, e) => row.Background = BgTileHover;
            row.MouseLeave += (s, e) => row.Background = BgTile;
            row.MouseLeftButtonUp += (s, e) => onClick();
            return row;
        }

        // ==================== LIVE DATA & ACTIONS ====================
        private void StartLiveUpdates()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => RefreshClockAndUptime();
            // Timer starts in ShowPanel() and stops in SafeClose() so idle CPU is 0%
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(400); TrimWorkingSet(); });
        }

        private void RefreshClockAndUptime()
        {
            if (_clockTimeText != null) _clockTimeText.Text = DateTime.Now.ToString("HH:mm");
            if (_clockDateText != null) _clockDateText.Text = DateTime.Now.ToString("ddd, dd/MM/yyyy");

            if (_uptimeText != null)
            {
                var up = TimeSpan.FromMilliseconds(Environment.TickCount & Int32.MaxValue);
                _uptimeText.Text = string.Format("Uptime  {0}h {1}m", (int)up.TotalHours, up.Minutes);
            }

            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref mem))
            {
                double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                if (_clockSubText != null)
                {
                    _clockSubText.Text = string.Format("RAM {0:F1}/{1:F0}G ({2}%)", usedGb, totalGb, mem.dwMemoryLoad);
                }
                if (_ramText != null && _activePage == "System")
                {
                    _ramText.Text = string.Format("Memory: {0:F1} / {1:F1} GB ({2}%)", usedGb, totalGb, mem.dwMemoryLoad);
                }
            }
        }

        private void RefreshDynamicData()
        {
            RefreshClockAndUptime();
        }

        private void SendMediaKey(byte vk, string status)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (status != null && _mediaStatusText != null) _mediaStatusText.Text = status;
        }

        private string FindAsset(string baseName)
        {
            string[] exts = { ".jpg", ".jpeg", ".png", ".webp" };
            foreach (var ext in exts)
            {
                string path = System.IO.Path.Combine(_configDir, baseName + ext);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch { }
        }

        private static void RunHidden(string file, string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(file, args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            catch { }
        }

        private static string RunCapture(string file, string args)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };
            using (var p = Process.Start(psi))
            {
                string outStr = p.StandardOutput.ReadToEnd();
                p.WaitForExit(1500);
                return outStr;
            }
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }

    // ==================== NATIVE CORE AUDIO MIXER (WIN32 COM) ====================
    internal class AppAudioSession
    {
        public string Name;
        public float Volume;
        public bool Muted;
        private readonly CoreAudioHelper.ISimpleAudioVolume _simpleVol;

        public AppAudioSession(string name, float vol, bool muted, CoreAudioHelper.ISimpleAudioVolume simpleVol)
        {
            Name = name;
            Volume = vol;
            Muted = muted;
            _simpleVol = simpleVol;
        }

        public void SetVolume(float level)
        {
            try
            {
                if (level < 0f) level = 0f;
                if (level > 1f) level = 1f;
                Guid ctx = Guid.Empty;
                _simpleVol.SetMasterVolume(level, ref ctx);
                Volume = level;
            }
            catch { }
        }

        public void SetMute(bool muted)
        {
            try
            {
                Guid ctx = Guid.Empty;
                _simpleVol.SetMute(muted, ref ctx);
                Muted = muted;
            }
            catch { }
        }
    }

    internal class AudioOutputDevice
    {
        public string Id;
        public string Name;
        public bool IsDefault;
    }

    internal static class CoreAudioHelper
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClient { }

        [Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
            int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
            int ResetDeviceFormat(string pszDeviceName);
            int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
            int GetShareMode(string pszDeviceName, IntPtr pMode);
            int SetShareMode(string pszDeviceName, IntPtr mode);
            int GetPropertyValue(string pszDeviceName, ref PROPERTYKEY key, IntPtr pv);
            int SetPropertyValue(string pszDeviceName, ref PROPERTYKEY key, IntPtr pv);
            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int eRole);
            int SetEndpointVisibility(string pszDeviceName, int bVisible);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr p;
            public int p2;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT propvar);
            [PreserveSig] int Commit();
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig]
            int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        }

        public static List<AudioOutputDevice> GetPlaybackDevices()
        {
            var list = new List<AudioOutputDevice>();
            try
            {
                var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                string defaultId = null;
                IMMDevice defDev;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out defDev) == 0 && defDev != null)
                {
                    defDev.GetId(out defaultId);
                }

                IMMDeviceCollection col;
                // eRender = 0, DEVICE_STATE_ACTIVE = 1
                if (enumerator.EnumAudioEndpoints(0, 1, out col) != 0 || col == null) return list;

                uint count;
                col.GetCount(out count);
                var pkeyFriendly = new PROPERTYKEY
                {
                    fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                    pid = 14
                };

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    string id;
                    if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;

                    string name = "Audio Device";
                    IPropertyStore store;
                    if (dev.OpenPropertyStore(0, out store) == 0 && store != null)
                    {
                        PROPVARIANT pv;
                        if (store.GetValue(ref pkeyFriendly, out pv) == 0)
                        {
                            if (pv.vt == 31 && pv.p != IntPtr.Zero) // VT_LPWSTR
                            {
                                name = Marshal.PtrToStringUni(pv.p);
                            }
                            PropVariantClear(ref pv);
                        }
                    }

                    list.Add(new AudioOutputDevice
                    {
                        Id = id,
                        Name = name,
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
            catch { }
            return list;
        }

        public static void SetDefaultPlaybackDevice(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            try
            {
                var policy = (IPolicyConfig)(new PolicyConfigClient());
                policy.SetDefaultEndpoint(deviceId, 0); // eConsole
                policy.SetDefaultEndpoint(deviceId, 1); // eMultimedia
                policy.SetDefaultEndpoint(deviceId, 2); // eCommunications
            }
            catch { }
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int NotImpl1();
            int NotImpl2();
            int NotImpl3();
            int NotImpl4();
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            int NotImpl5();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            int NotImpl6();
            int NotImpl7();
            int NotImpl8();
            int NotImpl9();
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int NotImpl1();
            int NotImpl2();
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int SessionCount);
            [PreserveSig] int GetSession(int SessionCount, out IAudioSessionControl2 Session);
        }

        [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int NotImpl1();
            int NotImpl2();
            int NotImpl3();
            int NotImpl4();
            int NotImpl5();
            int NotImpl6();
            int NotImpl7();
            int NotImpl8();
            int NotImpl9();
            [PreserveSig] int GetProcessId(out uint pRetVal);
            [PreserveSig] int IsSystemSoundsSession();
        }

        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
            [PreserveSig] int GetMasterVolume(out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static IMMDevice GetDefaultPlaybackDevice()
        {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            IMMDevice dev;
            // eRender = 0, eMultimedia = 1
            int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out dev);
            return hr == 0 ? dev : null;
        }

        private static IAudioEndpointVolume GetEndpointVolume()
        {
            var dev = GetDefaultPlaybackDevice();
            if (dev == null) return null;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object obj;
            int hr = dev.Activate(ref iid, 23, IntPtr.Zero, out obj);
            return hr == 0 ? (IAudioEndpointVolume)obj : null;
        }

        public static void GetMasterVolume(out float vol, out bool muted)
        {
            vol = 0.5f;
            muted = false;
            try
            {
                var ep = GetEndpointVolume();
                if (ep != null)
                {
                    ep.GetMasterVolumeLevelScalar(out vol);
                    ep.GetMute(out muted);
                }
            }
            catch { }
        }

        public static void SetMasterVolume(float vol)
        {
            try
            {
                if (vol < 0f) vol = 0f;
                if (vol > 1f) vol = 1f;
                var ep = GetEndpointVolume();
                if (ep != null) ep.SetMasterVolumeLevelScalar(vol, Guid.Empty);
            }
            catch { }
        }

        public static void SetMasterMute(bool muted)
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep != null) ep.SetMute(muted, Guid.Empty);
            }
            catch { }
        }

        public static List<AppAudioSession> GetAppSessions()
        {
            var list = new List<AppAudioSession>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var dev = GetDefaultPlaybackDevice();
                if (dev == null) return list;

                Guid iid = typeof(IAudioSessionManager2).GUID;
                object mgrObj;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj) != 0) return list;

                var mgr = (IAudioSessionManager2)mgrObj;
                IAudioSessionEnumerator enumerator;
                if (mgr.GetSessionEnumerator(out enumerator) != 0) return list;

                int count;
                enumerator.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl2 ctl;
                    if (enumerator.GetSession(i, out ctl) != 0 || ctl == null) continue;

                    int state;
                    ctl.GetState(out state);
                    // 2 = AudioSessionStateExpired
                    if (state == 2) continue;

                    var simpleVol = ctl as ISimpleAudioVolume;
                    if (simpleVol == null) continue;

                    string name = null;
                    if (ctl.IsSystemSoundsSession() == 0)
                    {
                        name = "System Sounds";
                    }
                    else
                    {
                        uint pid;
                        ctl.GetProcessId(out pid);
                        if (pid != 0)
                        {
                            try
                            {
                                var p = Process.GetProcessById((int)pid);
                                name = p.ProcessName;
                                if (!string.IsNullOrEmpty(name))
                                {
                                    name = char.ToUpper(name[0]) + name.Substring(1);
                                }
                            }
                            catch { }
                        }
                        if (string.IsNullOrEmpty(name))
                        {
                            string disp;
                            ctl.GetDisplayName(out disp);
                            if (!string.IsNullOrEmpty(disp) && !disp.StartsWith("@"))
                            {
                                name = disp;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(name) || seenNames.Contains(name)) continue;
                    seenNames.Add(name);

                    float vol;
                    bool muted;
                    simpleVol.GetMasterVolume(out vol);
                    simpleVol.GetMute(out muted);
                    list.Add(new AppAudioSession(name, vol, muted, simpleVol));
                }
            }
            catch { }
            return list;
        }
    }

    // ==================== NATIVE DISPLAY, REFRESH RATE & GAMMA NIGHT LIGHT ====================
    internal static class DisplayHelper
    {
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int CDS_UPDATEREGISTRY = 0x00000001;
        private const int DISP_CHANGE_SUCCESSFUL = 0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAMP
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Red;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Green;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Blue;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool SetDeviceGammaRamp(IntPtr hDC, ref RAMP lpRamp);

        [DllImport("gdi32.dll")]
        private static extern bool GetDeviceGammaRamp(IntPtr hDC, ref RAMP lpRamp);

        public static void GetCurrentMode(out int width, out int height, out int hz)
        {
            width = 1920; height = 1080; hz = 60;
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm))
            {
                width = dm.dmPelsWidth;
                height = dm.dmPelsHeight;
                hz = dm.dmDisplayFrequency;
            }
        }

        public static List<int> GetSupportedRefreshRates(int width, int height)
        {
            var set = new SortedSet<int>();
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            int i = 0;
            while (EnumDisplaySettings(null, i++, ref dm))
            {
                if (dm.dmPelsWidth == width && dm.dmPelsHeight == height && dm.dmDisplayFrequency > 0)
                {
                    set.Add(dm.dmDisplayFrequency);
                }
            }
            var list = new List<int>(set);
            list.Sort();
            return list;
        }

        public static bool SetRefreshRate(int width, int height, int targetHz)
        {
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm)) return false;

            dm.dmPelsWidth = width;
            dm.dmPelsHeight = height;
            dm.dmDisplayFrequency = targetHz;
            dm.dmFields = 0x00080000 | 0x00100000 | 0x00400000; // PELSWIDTH | PELSHEIGHT | DISPLAYFREQUENCY

            int res = ChangeDisplaySettings(ref dm, CDS_UPDATEREGISTRY);
            return res == DISP_CHANGE_SUCCESSFUL;
        }

        public static bool IsNightLightActive()
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                var ramp = new RAMP
                {
                    Red = new ushort[256],
                    Green = new ushort[256],
                    Blue = new ushort[256]
                };
                if (GetDeviceGammaRamp(hdc, ref ramp))
                {
                    // If blue channel at top end is noticeably lower than red, Night Light is active
                    return ramp.Blue[255] + 2000 < ramp.Red[255];
                }
            }
            catch { }
            finally { ReleaseDC(IntPtr.Zero, hdc); }
            return false;
        }

        public static void SetNightLight(bool enabled, double warmth)
        {
            if (warmth < 0.0) warmth = 0.0;
            if (warmth > 1.0) warmth = 1.0;

            double gScale = enabled ? (1.0 - 0.22 * warmth) : 1.0;
            double bScale = enabled ? (1.0 - 0.52 * warmth) : 1.0;

            var ramp = new RAMP
            {
                Red = new ushort[256],
                Green = new ushort[256],
                Blue = new ushort[256]
            };

            for (int i = 0; i < 256; i++)
            {
                int val = i * 257;
                ramp.Red[i] = (ushort)Math.Min(65535, val);
                ramp.Green[i] = (ushort)Math.Min(65535, (int)(val * gScale));
                ramp.Blue[i] = (ushort)Math.Min(65535, (int)(val * bScale));
            }

            IntPtr hdc = GetDC(IntPtr.Zero);
            try { SetDeviceGammaRamp(hdc, ref ramp); }
            finally { ReleaseDC(IntPtr.Zero, hdc); }
        }
    }
}
