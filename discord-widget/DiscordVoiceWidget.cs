using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DiscordVoiceWidget
{
    public class Program
    {
        private const string MutexName = "Global\\NoctaliaDiscordVoiceWidget_v1";

        [STAThread]
        public static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2

            bool forceSetup = (args != null && args.Length > 0 &&
                               string.Equals(args[0], "--setup", StringComparison.OrdinalIgnoreCase));

            if (forceSetup)
            {
                var setupApp = new Application();
                var dlg = new SetupWindow();
                setupApp.Run(dlg);
                // After saving credentials, restart daemon
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                GetProcessesAndKillOther();
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true });
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew) return;

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    try
                    {
                        string logPath = System.IO.Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                            ".config", "noctalia", "discord-widget.log");
                        File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss ") + "UI_ERR: " + e.Exception.Message + Environment.NewLine);
                    }
                    catch { }
                    e.Handled = true;
                };

                var win = new VoiceOverlayWindow();
                win.StartDaemon();

                app.Run();
            }
        }

        private static void GetProcessesAndKillOther()
        {
            try
            {
                int myId = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("DiscordVoiceWidget"))
                {
                    if (p.Id != myId)
                    {
                        try { p.Kill(); } catch { }
                    }
                }
                Thread.Sleep(200);
            }
            catch { }
        }
    }

    internal class VoiceMember
    {
        public string UserId;
        public string Name;
        public string AvatarHash;
        public bool IsMuted;
        public bool IsDeafened;
        public bool IsSpeaking;
    }

    internal class RpcConfig
    {
        public string ClientId = "";
        public string ClientSecret = "";
        public string AccessToken = "";
        public string RefreshToken = "";

        public static string ConfigPath
        {
            get
            {
                return System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "noctalia", "discord-rpc.ini");
            }
        }

        public static RpcConfig Load()
        {
            var cfg = new RpcConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                foreach (string line in File.ReadAllLines(ConfigPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "client_id") cfg.ClientId = v;
                    else if (k == "client_secret") cfg.ClientSecret = v;
                    else if (k == "access_token") cfg.AccessToken = v;
                    else if (k == "refresh_token") cfg.RefreshToken = v;
                }
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(ConfigPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine("client_id=" + (ClientId ?? "").Trim());
                sb.AppendLine("client_secret=" + (ClientSecret ?? "").Trim());
                sb.AppendLine("access_token=" + (AccessToken ?? "").Trim());
                sb.AppendLine("refresh_token=" + (RefreshToken ?? "").Trim());
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    // ==================== ONE-TIME SETUP DIALOG ====================
    public class SetupWindow : Window
    {
        private TextBox _clientIdBox;
        private TextBox _clientSecretBox;
        private TextBlock _statusText;

        public SetupWindow()
        {
            Title = "Noctalia Discord Voice Widget Setup";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(24, 22, 34));
            Foreground = new SolidColorBrush(Color.FromRgb(236, 232, 244));

            var cfg = RpcConfig.Load();
            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock
            {
                Text = "Discord Voice Widget Setup (1-Time)",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(243, 195, 190)),
                Margin = new Thickness(0, 0, 0, 10)
            });

            root.Children.Add(new TextBlock
            {
                Text = "1. Open Discord Developer Portal -> New Application (e.g. 'Noctalia')\n" +
                       "2. Go to OAuth2 -> Add Redirect: http://127.0.0.1 -> Save\n" +
                       "3. Copy Client ID & Client Secret below, then click Save & Connect\n" +
                       "   (Discord will ask you to click Authorize once).",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(185, 178, 204)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            var openPortalBtn = new Button
            {
                Content = "Open Discord Developer Portal",
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 0, 14),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromRgb(41, 38, 56)),
                Foreground = new SolidColorBrush(Color.FromRgb(154, 212, 214)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(74, 68, 99)),
                Cursor = Cursors.Hand
            };
            openPortalBtn.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("https://discord.com/developers/applications") { UseShellExecute = true }); } catch { }
            };
            root.Children.Add(openPortalBtn);

            root.Children.Add(new TextBlock { Text = "Client ID", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
            _clientIdBox = new TextBox
            {
                Text = cfg.ClientId,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Background = new SolidColorBrush(Color.FromRgb(34, 31, 46)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(74, 68, 99))
            };
            root.Children.Add(_clientIdBox);

            root.Children.Add(new TextBlock { Text = "Client Secret", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
            _clientSecretBox = new TextBox
            {
                Text = cfg.ClientSecret,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 14),
                Background = new SolidColorBrush(Color.FromRgb(34, 31, 46)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(74, 68, 99))
            };
            root.Children.Add(_clientSecretBox);

            _statusText = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(243, 195, 190)),
                Margin = new Thickness(0, 0, 0, 10)
            };
            root.Children.Add(_statusText);

            var saveBtn = new Button
            {
                Content = "Save & Connect to Discord",
                Padding = new Thickness(14, 8, 14, 8),
                Background = new SolidColorBrush(Color.FromRgb(243, 195, 190)),
                Foreground = new SolidColorBrush(Color.FromRgb(24, 22, 34)),
                FontWeight = FontWeights.Bold,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            saveBtn.Click += (s, e) =>
            {
                string id = (_clientIdBox.Text ?? "").Trim();
                string sec = (_clientSecretBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(sec))
                {
                    _statusText.Text = "Please enter both Client ID and Client Secret.";
                    return;
                }
                var newCfg = new RpcConfig
                {
                    ClientId = id,
                    ClientSecret = sec,
                    AccessToken = "",
                    RefreshToken = ""
                };
                newCfg.Save();
                Close();
            };
            root.Children.Add(saveBtn);

            Content = root;
        }
    }

    // ==================== FLOATING DISCORD VOICE CALL OVERLAY ====================
    public class VoiceOverlayWindow : Window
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

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int WM_WINDOWPOSCHANGING = 0x0046;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        // Dynamic Noctalia Palette
        private SolidColorBrush _bgBase = BrushFromHex("#E2181622");
        private SolidColorBrush _bgSurface = BrushFromHex("#EC242032");
        private SolidColorBrush _bgHover = BrushFromHex("#FF343047");
        private SolidColorBrush _borderSubtle = BrushFromHex("#664A4463");
        private SolidColorBrush _accentPrimary = BrushFromHex("#FFF3C3BE");
        private SolidColorBrush _accentSecondary = BrushFromHex("#FF9AD4D6");
        private SolidColorBrush _textPrimary = BrushFromHex("#FFECE8F4");
        private SolidColorBrush _textMuted = BrushFromHex("#FF9D96B0");
        private SolidColorBrush _textDark = BrushFromHex("#FF181622");
        private SolidColorBrush _dangerBrush = BrushFromHex("#FFF38BA8");
        private SolidColorBrush _speakingGreen = BrushFromHex("#FF5EE38D");

        private readonly string _configDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia");

        private readonly Dictionary<string, BitmapImage> _avatarCache = new Dictionary<string, BitmapImage>();
        private readonly HashSet<string> _avatarPending = new HashSet<string>();
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        private Border _outerBorder;
        private TextBlock _channelTitleText;
        private TextBlock _memberCountText;
        private StackPanel _membersPanel;
        private Border _muteBtn;
        private TextBlock _muteIcon;
        private Border _deafBtn;
        private TextBlock _deafIcon;
        private Border _leaveBtn;

        private FileSystemWatcher _themeWatcher;
        private NamedPipeClientStream _ipcPipe;
        private readonly object _pipeWriteLock = new object();

        private string _currentChannelId = null;
        private string _currentChannelName = "";
        private readonly List<VoiceMember> _members = new List<VoiceMember>();
        private bool _selfMuted = false;
        private bool _selfDeafened = false;
        private volatile bool _running = true;

        public VoiceOverlayWindow()
        {
            Title = "Noctalia Discord Voice";
            Width = 284;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            // Pin strictly to the desktop layer (HWND_BOTTOM) so it only appears on your desktop
            // wallpaper and NEVER covers open apps on other workspaces!
            Topmost = false;

            double screenW = SystemParameters.PrimaryScreenWidth;
            Left = Math.Max(16, screenW - Width - 22);
            Top = 58;

            LoadDynamicTheme();
            BuildUi();
            SetupThemeWatcher();

            SourceInitialized += OnSourceInitialized;
            Closed += (s, e) => { _running = false; };
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
            {
                src.AddHook(DesktopPinWndProc);
            }
            SendToDesktopLayer();
            // Pure WPF per-pixel alpha rounding (AllowsTransparency=true) so CornerRadius(12)
            // renders cleanly without a rectangular DWM Acrylic backdrop box.
        }

        private IntPtr DesktopPinWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
            {
                // Keep widget pinned to HWND_BOTTOM (desktop layer) even when clicked/dragged
                var wp = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                wp.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(wp, lParam, true);
            }
            return IntPtr.Zero;
        }

        private void SendToDesktopLayer()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        public void StartDaemon()
        {
            // Keep hidden until user actually joins a Discord voice call
            Hide();

            var rpcThread = new Thread(RpcLoop);
            rpcThread.IsBackground = true;
            rpcThread.Start();
        }

        private void SetupThemeWatcher()
        {
            try
            {
                if (!Directory.Exists(_configDir)) Directory.CreateDirectory(_configDir);
                _themeWatcher = new FileSystemWatcher(_configDir, "theme.ini");
                _themeWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Size;
                FileSystemEventHandler onChanged = (s, e) =>
                {
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        LoadDynamicTheme();
                        ApplyTheme();
                        RenderMembers();
                    }));
                };
                _themeWatcher.Changed += onChanged;
                _themeWatcher.Created += onChanged;
                _themeWatcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private void LoadDynamicTheme()
        {
            try
            {
                string ini = System.IO.Path.Combine(_configDir, "theme.ini");
                if (!File.Exists(ini)) return;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadAllLines(ini))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (v.StartsWith("#") && v.Length == 7) map[k] = v;
                }
                string hex;
                if (map.TryGetValue("bg_base", out hex)) _bgBase = BrushFromHex("#E6" + hex.Substring(1));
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

        private void ApplyTheme()
        {
            if (_outerBorder != null)
            {
                _outerBorder.Background = _bgBase;
                _outerBorder.BorderBrush = _borderSubtle;
            }
            if (_channelTitleText != null) _channelTitleText.Foreground = _accentPrimary;
            if (_memberCountText != null) _memberCountText.Foreground = _textMuted;
            UpdateVoiceButtonStates();
        }

        private void BuildUi()
        {
            // Flush Margin(0) with DWM rounded corners so there is ZERO ugly double-box Acrylic halo!
            _outerBorder = new Border
            {
                Background = _bgBase,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0)
            };

            var root = new StackPanel();

            // Draggable Header (Glowing Dot + Channel Name + Member Count Badge)
            var header = new Grid { Cursor = Cursors.SizeAll, Background = Brushes.Transparent };
            header.MouseLeftButtonDown += (s, e) => { try { DragMove(); } catch { } };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var liveDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = _speakingGreen,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(94, 227, 141),
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.85
                }
            };
            Grid.SetColumn(liveDot, 0);

            _channelTitleText = new TextBlock
            {
                Text = "Voice Connected",
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Segoe UI"),
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = _textPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_channelTitleText, 2);

            _memberCountText = new TextBlock
            {
                Text = "0 online",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = _accentPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            var countBadge = new Border
            {
                Background = _bgSurface,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                Child = _memberCountText
            };
            Grid.SetColumn(countBadge, 3);

            header.Children.Add(liveDot);
            header.Children.Add(_channelTitleText);
            header.Children.Add(countBadge);
            root.Children.Add(header);

            // Subtle hairline divider
            root.Children.Add(new Border
            {
                Height = 1,
                Background = _borderSubtle,
                Opacity = 0.45,
                Margin = new Thickness(0, 10, 0, 8)
            });

            // Members List
            _membersPanel = new StackPanel();
            root.Children.Add(_membersPanel);

            // Controls Row: Mute | Deafen | Leave Voice Chat
            var controls = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _muteBtn = CreateControlButton("\uE720", "Toggle Mute", out _muteIcon, () => SendToggleMute());
            Grid.SetColumn(_muteBtn, 0);

            _deafBtn = CreateControlButton("\uE7F6", "Toggle Deafen", out _deafIcon, () => SendToggleDeafen());
            Grid.SetColumn(_deafBtn, 2);

            var leaveStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            leaveStack.Children.Add(new TextBlock
            {
                Text = "\uE778",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Foreground = _dangerBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            leaveStack.Children.Add(new TextBlock
            {
                Text = "Disconnect",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _dangerBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var leaveNormalBg = new SolidColorBrush(Color.FromArgb(46, 243, 139, 168));
            var leaveHoverBg = new SolidColorBrush(Color.FromArgb(90, 243, 139, 168));
            _leaveBtn = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(10),
                Background = leaveNormalBg,
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 243, 139, 168)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = "Disconnect from Voice Chat",
                Child = leaveStack
            };
            _leaveBtn.MouseEnter += (s, e) => _leaveBtn.Background = leaveHoverBg;
            _leaveBtn.MouseLeave += (s, e) => _leaveBtn.Background = leaveNormalBg;
            _leaveBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; SendLeaveVoice(); };
            Grid.SetColumn(_leaveBtn, 4);

            controls.Children.Add(_muteBtn);
            controls.Children.Add(_deafBtn);
            controls.Children.Add(_leaveBtn);
            root.Children.Add(controls);

            _outerBorder.Child = root;
            Content = _outerBorder;
        }

        private Border CreateControlButton(string glyph, string tip, out TextBlock iconTb, Action onClick)
        {
            iconTb = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 13.5,
                Foreground = _textPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(10),
                Background = _bgSurface,
                BorderBrush = _borderSubtle,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Child = iconTb
            };
            b.MouseEnter += (s, e) => { if (b.Background != _dangerBrush) b.Background = _bgHover; };
            b.MouseLeave += (s, e) => { UpdateVoiceButtonStates(); };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; onClick(); };
            return b;
        }

        private void UpdateVoiceButtonStates()
        {
            if (_muteBtn != null)
            {
                _muteBtn.Background = _selfMuted ? _dangerBrush : _bgSurface;
                _muteIcon.Foreground = _selfMuted ? _textDark : _textPrimary;
            }
            if (_deafBtn != null)
            {
                _deafBtn.Background = _selfDeafened ? _dangerBrush : _bgSurface;
                _deafIcon.Foreground = _selfDeafened ? _textDark : _textPrimary;
            }
        }

        private void RenderMembers()
        {
            _membersPanel.Children.Clear();
            _channelTitleText.Text = string.IsNullOrEmpty(_currentChannelName) ? "Voice Connected" : _currentChannelName;
            _memberCountText.Text = _members.Count + (_members.Count == 1 ? " member" : " members");
            UpdateVoiceButtonStates();

            foreach (var m in _members)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var avatarBorder = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    BorderThickness = new Thickness(m.IsSpeaking ? 2.0 : 1.0),
                    BorderBrush = m.IsSpeaking ? _speakingGreen : _borderSubtle,
                    Background = _bgBase
                };

                BitmapImage av = GetAvatarImage(m.UserId, m.AvatarHash);
                if (av != null)
                {
                    avatarBorder.Background = new ImageBrush(av) { Stretch = Stretch.UniformToFill };
                }
                else
                {
                    string initial = (!string.IsNullOrEmpty(m.Name)) ? m.Name.Substring(0, 1).ToUpper() : "?";
                    avatarBorder.Child = new TextBlock
                    {
                        Text = initial,
                        FontSize = 12,
                        FontWeight = FontWeights.Bold,
                        Foreground = _accentPrimary,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                Grid.SetColumn(avatarBorder, 0);

                var nameTb = new TextBlock
                {
                    Text = m.Name,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 12,
                    FontWeight = m.IsSpeaking ? FontWeights.Bold : FontWeights.Medium,
                    Foreground = m.IsSpeaking ? _textPrimary : _textMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(nameTb, 2);

                var statusStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (m.IsMuted)
                {
                    statusStack.Children.Add(new TextBlock
                    {
                        Text = "\uE720",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 11,
                        Foreground = _dangerBrush,
                        Margin = new Thickness(4, 0, 0, 0)
                    });
                }
                if (m.IsDeafened)
                {
                    statusStack.Children.Add(new TextBlock
                    {
                        Text = "\uE7F6",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 11,
                        Foreground = _dangerBrush,
                        Margin = new Thickness(4, 0, 0, 0)
                    });
                }
                Grid.SetColumn(statusStack, 3);

                row.Children.Add(avatarBorder);
                row.Children.Add(nameTb);
                row.Children.Add(statusStack);

                var pillCard = new Border
                {
                    Background = m.IsSpeaking ? _bgHover : _bgSurface,
                    BorderBrush = m.IsSpeaking ? new SolidColorBrush(Color.FromArgb(140, 94, 227, 141)) : _borderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 5, 10, 5),
                    Margin = new Thickness(0, 3, 0, 3),
                    Child = row
                };
                _membersPanel.Children.Add(pillCard);
            }
        }

        private BitmapImage GetAvatarImage(string userId, string hash)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(hash)) return null;
            string key = userId + "_" + hash;
            lock (_avatarCache)
            {
                BitmapImage cached;
                if (_avatarCache.TryGetValue(key, out cached)) return cached;
                if (_avatarPending.Contains(key)) return null;
                _avatarPending.Add(key);
            }

            // Download avatar safely on a background thread so UI never blocks or crashes
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                try
                {
                    string url = string.Format("https://cdn.discordapp.com/avatars/{0}/{1}.png?size=64", userId, hash);
                    using (var wc = new WebClient())
                    {
                        byte[] bytes = wc.DownloadData(url);
                        if (bytes != null && bytes.Length > 0)
                        {
                            using (var ms = new MemoryStream(bytes))
                            {
                                var bmp = new BitmapImage();
                                bmp.BeginInit();
                                bmp.CacheOption = BitmapCacheOption.OnLoad;
                                bmp.StreamSource = ms;
                                bmp.EndInit();
                                bmp.Freeze();
                                lock (_avatarCache) { _avatarCache[key] = bmp; }
                                Dispatcher.BeginInvoke(new Action(RenderMembers));
                            }
                        }
                    }
                }
                catch { }
            });
            return null;
        }

        // ==================== DISCORD LOCAL RPC IPC CLIENT ====================
        private void RpcLoop()
        {
            while (_running)
            {
                try
                {
                    var cfg = RpcConfig.Load();
                    if (string.IsNullOrEmpty(cfg.ClientId) || string.IsNullOrEmpty(cfg.ClientSecret))
                    {
                        Thread.Sleep(4000);
                        continue;
                    }

                    _ipcPipe = ConnectDiscordPipe();
                    if (_ipcPipe == null)
                    {
                        SetVoiceDisconnected();
                        Thread.Sleep(3000);
                        continue;
                    }

                    // 1. Handshake (Opcode 0)
                    SendFrame(0, _json.Serialize(new Dictionary<string, object>
                    {
                        { "v", 1 },
                        { "client_id", cfg.ClientId }
                    }));

                    string readyFrame = ReadFrame();
                    if (readyFrame == null) { ClosePipe(); Thread.Sleep(2000); continue; }

                    // 2. Authenticate with cached token (or Authorize once if needed)
                    bool authed = false;
                    if (!string.IsNullOrEmpty(cfg.AccessToken))
                    {
                        authed = TryAuthenticate(cfg.AccessToken);
                        if (!authed && !string.IsNullOrEmpty(cfg.RefreshToken))
                        {
                            if (RefreshAccessToken(cfg))
                            {
                                authed = TryAuthenticate(cfg.AccessToken);
                            }
                        }
                    }

                    if (!authed)
                    {
                        if (AuthorizeAndExchangeToken(cfg))
                        {
                            authed = TryAuthenticate(cfg.AccessToken);
                        }
                    }

                    if (!authed)
                    {
                        ClosePipe();
                        Thread.Sleep(5000);
                        continue;
                    }

                    // 3. Subscribe to voice channel changes + fetch initial state
                    SendCommand("SUBSCRIBE", new Dictionary<string, object>(), "VOICE_CHANNEL_SELECT");
                    SendCommand("SUBSCRIBE", new Dictionary<string, object>(), "VOICE_SETTINGS_UPDATE");
                    SendCommand("GET_SELECTED_VOICE_CHANNEL", new Dictionary<string, object>(), null);
                    SendCommand("GET_VOICE_SETTINGS", new Dictionary<string, object>(), null);

                    // 4. Event read loop
                    while (_running && _ipcPipe != null && _ipcPipe.IsConnected)
                    {
                        string payload = ReadFrame();
                        if (payload == null) break;
                        HandleRpcMessage(payload);
                    }
                }
                catch { }
                finally
                {
                    ClosePipe();
                    SetVoiceDisconnected();
                }

                Thread.Sleep(2500);
            }
        }

        private NamedPipeClientStream ConnectDiscordPipe()
        {
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    // PipeOptions.Asynchronous enables true full-duplex overlapped I/O so Write (Mute/Deafen/Leave)
                    // NEVER blocks waiting on the background Read loop!
                    var pipe = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                    pipe.Connect(300);
                    return pipe;
                }
                catch { }
            }
            return null;
        }

        private void ClosePipe()
        {
            try
            {
                if (_ipcPipe != null)
                {
                    _ipcPipe.Dispose();
                    _ipcPipe = null;
                }
            }
            catch { }
        }

        private void SendFrame(int opcode, string jsonStr)
        {
            lock (_pipeWriteLock)
            {
                try
                {
                    if (_ipcPipe == null || !_ipcPipe.IsConnected) return;
                    byte[] body = Encoding.UTF8.GetBytes(jsonStr);
                    byte[] packet = new byte[8 + body.Length];
                    Buffer.BlockCopy(BitConverter.GetBytes(opcode), 0, packet, 0, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, packet, 4, 4);
                    Buffer.BlockCopy(body, 0, packet, 8, body.Length);
                    _ipcPipe.Write(packet, 0, packet.Length);
                    _ipcPipe.Flush();
                }
                catch { }
            }
        }

        private string ReadFrame()
        {
            if (_ipcPipe == null || !_ipcPipe.IsConnected) return null;
            byte[] header = ReadExact(_ipcPipe, 8);
            if (header == null) return null;
            int len = BitConverter.ToInt32(header, 4);
            if (len <= 0 || len > 1024 * 1024) return null;
            byte[] body = ReadExact(_ipcPipe, len);
            if (body == null) return null;
            return Encoding.UTF8.GetString(body);
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int r = s.Read(buf, offset, count - offset);
                if (r <= 0) return null;
                offset += r;
            }
            return buf;
        }

        private void SendCommand(string cmd, Dictionary<string, object> args, string evt)
        {
            var obj = new Dictionary<string, object>
            {
                { "cmd", cmd },
                { "args", args ?? new Dictionary<string, object>() },
                { "nonce", Guid.NewGuid().ToString("N") }
            };
            if (!string.IsNullOrEmpty(evt)) obj["evt"] = evt;
            SendFrame(1, _json.Serialize(obj));
        }

        private bool TryAuthenticate(string accessToken)
        {
            SendCommand("AUTHENTICATE", new Dictionary<string, object> { { "access_token", accessToken } }, null);
            string resp = ReadFrame();
            if (resp == null) return false;
            var d = _json.Deserialize<Dictionary<string, object>>(resp);
            return d != null && (!d.ContainsKey("evt") || !string.Equals(Convert.ToString(d["evt"]), "ERROR", StringComparison.OrdinalIgnoreCase));
        }

        private bool AuthorizeAndExchangeToken(RpcConfig cfg)
        {
            SendCommand("AUTHORIZE", new Dictionary<string, object>
            {
                { "client_id", cfg.ClientId },
                { "scopes", new[] { "rpc", "rpc.voice.read", "identify" } }
            }, null);

            string resp = ReadFrame();
            Log("AUTHORIZE resp: " + (resp ?? "null"));
            if (resp == null) return false;
            var d = _json.Deserialize<Dictionary<string, object>>(resp);
            if (d == null || !d.ContainsKey("data")) return false;
            var data = d["data"] as Dictionary<string, object>;
            if (data == null || !data.ContainsKey("code")) return false;
            string code = Convert.ToString(data["code"]);

            return ExchangeOAuthToken(cfg, "grant_type=authorization_code&code=" + Uri.EscapeDataString(code) + "&redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1"));
        }

        private void Log(string msg)
        {
            try
            {
                string logPath = System.IO.Path.Combine(_configDir, "discord-widget.log");
                File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss ") + msg + Environment.NewLine);
            }
            catch { }
        }

        private bool RefreshAccessToken(RpcConfig cfg)
        {
            return ExchangeOAuthToken(cfg, "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(cfg.RefreshToken));
        }

        private bool ExchangeOAuthToken(RpcConfig cfg, string extraForm)
        {
            try
            {
                string form = "client_id=" + Uri.EscapeDataString(cfg.ClientId) +
                              "&client_secret=" + Uri.EscapeDataString(cfg.ClientSecret) +
                              "&" + extraForm;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                    string jsonResp = wc.UploadString("https://discord.com/api/oauth2/token", "POST", form);
                    var tok = _json.Deserialize<Dictionary<string, object>>(jsonResp);
                    if (tok != null && tok.ContainsKey("access_token"))
                    {
                        cfg.AccessToken = Convert.ToString(tok["access_token"]);
                        if (tok.ContainsKey("refresh_token")) cfg.RefreshToken = Convert.ToString(tok["refresh_token"]);
                        cfg.Save();
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void HandleRpcMessage(string payload)
        {
            try
            {
                var root = _json.Deserialize<Dictionary<string, object>>(payload);
                if (root == null) return;
                string cmd = root.ContainsKey("cmd") ? Convert.ToString(root["cmd"]) : "";
                string evt = root.ContainsKey("evt") ? Convert.ToString(root["evt"]) : "";
                var data = root.ContainsKey("data") ? (root["data"] as Dictionary<string, object>) : null;

                if (cmd == "GET_SELECTED_VOICE_CHANNEL")
                {
                    ApplyVoiceChannelData(data);
                }
                else if (evt == "VOICE_CHANNEL_SELECT")
                {
                    string chId = (data != null && data.ContainsKey("channel_id") && data["channel_id"] != null)
                        ? Convert.ToString(data["channel_id"]) : null;
                    if (string.IsNullOrEmpty(chId))
                    {
                        SetVoiceDisconnected();
                    }
                    else
                    {
                        SendCommand("GET_SELECTED_VOICE_CHANNEL", new Dictionary<string, object>(), null);
                    }
                }
                else if (evt == "VOICE_STATE_CREATE" || evt == "VOICE_STATE_UPDATE" || evt == "VOICE_STATE_DELETE")
                {
                    SendCommand("GET_SELECTED_VOICE_CHANNEL", new Dictionary<string, object>(), null);
                }
                else if (evt == "SPEAKING_START" || evt == "SPEAKING_STOP")
                {
                    if (data != null && data.ContainsKey("user_id"))
                    {
                        string uid = Convert.ToString(data["user_id"]);
                        bool speaking = (evt == "SPEAKING_START");
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            foreach (var m in _members)
                            {
                                if (m.UserId == uid) { m.IsSpeaking = speaking; break; }
                            }
                            RenderMembers();
                        }));
                    }
                }
                else if (cmd == "GET_VOICE_SETTINGS" || cmd == "SET_VOICE_SETTINGS" || evt == "VOICE_SETTINGS_UPDATE")
                {
                    if (data != null)
                    {
                        bool m = data.ContainsKey("mute") && Convert.ToBoolean(data["mute"]);
                        bool d = data.ContainsKey("deaf") && Convert.ToBoolean(data["deaf"]);
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            _selfMuted = m;
                            _selfDeafened = d;
                            UpdateVoiceButtonStates();
                        }));
                    }
                }
            }
            catch { }
        }

        private void ApplyVoiceChannelData(Dictionary<string, object> data)
        {
            if (data == null || !data.ContainsKey("id") || data["id"] == null)
            {
                SetVoiceDisconnected();
                return;
            }

            string chId = Convert.ToString(data["id"]);
            string chName = data.ContainsKey("name") ? Convert.ToString(data["name"]) : "Voice Channel";

            if (_currentChannelId != chId)
            {
                _currentChannelId = chId;
                var chArgs = new Dictionary<string, object> { { "channel_id", chId } };
                SendCommand("SUBSCRIBE", chArgs, "VOICE_STATE_CREATE");
                SendCommand("SUBSCRIBE", chArgs, "VOICE_STATE_UPDATE");
                SendCommand("SUBSCRIBE", chArgs, "VOICE_STATE_DELETE");
                SendCommand("SUBSCRIBE", chArgs, "SPEAKING_START");
                SendCommand("SUBSCRIBE", chArgs, "SPEAKING_STOP");
            }

            var parsedMembers = new List<VoiceMember>();
            if (data.ContainsKey("voice_states") && data["voice_states"] is System.Collections.IEnumerable)
            {
                foreach (object item in (System.Collections.IEnumerable)data["voice_states"])
                {
                    var vs = item as Dictionary<string, object>;
                    if (vs == null) continue;
                    var user = vs.ContainsKey("user") ? (vs["user"] as Dictionary<string, object>) : null;
                    var state = vs.ContainsKey("voice_state") ? (vs["voice_state"] as Dictionary<string, object>) : null;

                    string uid = (user != null && user.ContainsKey("id")) ? Convert.ToString(user["id"]) : "";
                    string nick = (vs.ContainsKey("nick") && vs["nick"] != null) ? Convert.ToString(vs["nick"]) : "";
                    string uname = (user != null && user.ContainsKey("username")) ? Convert.ToString(user["username"]) : "User";
                    string avatar = (user != null && user.ContainsKey("avatar") && user["avatar"] != null) ? Convert.ToString(user["avatar"]) : "";

                    bool muted = state != null && ((state.ContainsKey("self_mute") && Convert.ToBoolean(state["self_mute"])) ||
                                                   (state.ContainsKey("mute") && Convert.ToBoolean(state["mute"])));
                    bool deaf = state != null && ((state.ContainsKey("self_deaf") && Convert.ToBoolean(state["self_deaf"])) ||
                                                  (state.ContainsKey("deaf") && Convert.ToBoolean(state["deaf"])));

                    parsedMembers.Add(new VoiceMember
                    {
                        UserId = uid,
                        Name = !string.IsNullOrEmpty(nick) ? nick : uname,
                        AvatarHash = avatar,
                        IsMuted = muted,
                        IsDeafened = deaf
                    });
                }
            }

            Dispatcher.BeginInvoke(new Action(delegate()
            {
                _currentChannelName = chName;
                _members.Clear();
                _members.AddRange(parsedMembers);
                RenderMembers();
                if (!IsVisible)
                {
                    Show();
                    SendToDesktopLayer();
                }
            }));
        }

        private void SetVoiceDisconnected()
        {
            _currentChannelId = null;
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                _members.Clear();
                if (IsVisible) Hide();
            }));
        }

        private void SendToggleMute()
        {
            _selfMuted = !_selfMuted;
            bool m = _selfMuted;
            UpdateVoiceButtonStates();
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                SendCommand("SET_VOICE_SETTINGS", new Dictionary<string, object> { { "mute", m } }, null);
            });
        }

        private void SendToggleDeafen()
        {
            _selfDeafened = !_selfDeafened;
            bool d = _selfDeafened;
            UpdateVoiceButtonStates();
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                SendCommand("SET_VOICE_SETTINGS", new Dictionary<string, object> { { "deaf", d } }, null);
            });
        }

        private void SendLeaveVoice()
        {
            SetVoiceDisconnected();
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                SendCommand("SELECT_VOICE_CHANNEL", new Dictionary<string, object> { { "channel_id", null } }, null);
            });
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }
}
