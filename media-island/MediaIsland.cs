using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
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
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NoctaliaMediaIsland
{
    public class LyricLine
    {
        public double TimeSec;
        public string Text;
    }

    public class LyricsResult
    {
        public bool IsSynced;
        public List<LyricLine> Lines;
        public string Status;
    }

    public class MediaSnapshot
    {
        public bool HasSession;
        public string Title;
        public string Artist;
        public string Album;
        public string SourceApp;
        public bool IsPlaying;
        public double PositionSec;
        public double DurationSec;
        public DateTimeOffset LastUpdatedUtc;
        public byte[] ThumbnailBytes;
    }

    public static class Program
    {
        public const string PipeName = "NoctaliaMediaIsland_Pipe_v1";

        [STAThread]
        public static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2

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
                // Daemon not running yet -> start ourselves directly and show
                isDaemon = true;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\NoctaliaMediaIsland_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    if (cmd != "quit") TrySendPipeCommand(cmd);
                    return;
                }

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                MediaIslandWindow win = new MediaIslandWindow();
                win.StartPipeServer();

                if (args == null || args.Length == 0 || (args.Length == 1 && args[0].ToLowerInvariant() != "--daemon"))
                {
                    win.ShowIsland();
                }

                app.Run();
            }
        }

        private static bool TrySendPipeCommand(string cmd)
        {
            try
            {
                using (NamedPipeClientStream client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(220);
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

    public class MediaIslandWindow : Window
    {
        // ---- Win32 Interop (Acrylic, Rounded Corners, Click-Outside Hook, Media Keys Fallback) ----
        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        // ---- State ----
        private IntPtr _mouseHook = IntPtr.Zero;
        private LowLevelMouseProc _mouseHookProc;
        private DateTime _lastShowUtc = DateTime.MinValue;
        private bool _isVisibleState = false;

        // Theme & Album Tint
        private System.Windows.Media.Color _themeAccent = System.Windows.Media.Color.FromRgb(0x38, 0xD3, 0x9F);
        private System.Windows.Media.Color _themeAccent2 = System.Windows.Media.Color.FromRgb(0x63, 0xB3, 0xED);
        private System.Windows.Media.Color _themeSurface = System.Windows.Media.Color.FromRgb(0x16, 0x18, 0x22);
        private System.Windows.Media.Color _albumTint = System.Windows.Media.Color.FromRgb(0x1E, 0x6F, 0x5C);

        // UI Elements
        private Border _rootBorder;
        private System.Windows.Media.LinearGradientBrush _bgGradient;
        private GradientStop _bgStop0;
        private GradientStop _bgStop1;
        private GradientStop _bgStop2;
        private ScaleTransform _windowScale;
        private TranslateTransform _windowTranslate;

        private TextBlock _sourcePillText;
        private Ellipse _sourceDot;
        private TextBlock _lyricsBadgeText;

        private System.Windows.Controls.Image _albumArtImage;
        private Border _albumArtPlaceholder;
        private Border _sourceAppBadge;
        private TextBlock _sourceAppBadgeIcon;

        private TextBlock _titleText;
        private TextBlock _artistText;
        private TextBlock _statusDotsText;

        private TextBlock _elapsedText;
        private TextBlock _remainingText;
        private Border _progressTrack;
        private Border _progressFill;

        private Button _lyricsActionBtn;
        private Button _prevBtn;
        private Button _playPauseBtn;
        private TextBlock _playPauseIcon;
        private Button _nextBtn;
        private Button _muteBtn;

        private TextBlock[] _lyricBlocks = new TextBlock[5];
        private TranslateTransform[] _lyricTransforms = new TranslateTransform[5];
        private TextBlock _lyricsEmptyText;

        // Media & Lyrics state
        private GlobalSystemMediaTransportControlsSessionManager _smtcManager;
        private DispatcherTimer _uiTimer;
        private DispatcherTimer _pollTimer;
        private MediaSnapshot _currentMedia = new MediaSnapshot();
        private string _currentTrackKey = "";
        private string _currentArtTrackKey = "";
        private Dictionary<string, LyricsResult> _lyricsCache = new Dictionary<string, LyricsResult>();
        private LyricsResult _activeLyrics = null;
        private int _lastActiveLyricIndex = -999;
        private int _fetchGeneration = 0;
        private bool _isFetchingSession = false;

        public MediaIslandWindow()
        {
            Title = "NoctaliaMediaIsland";
            Width = 688;
            Height = 196;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = true;

            _mouseHookProc = MouseHookCallback;

            LoadNoctaliaTheme();
            BuildUI();

            this.KeyDown += OnWindowKeyDown;
            this.SourceInitialized += OnSourceInitialized;

            _uiTimer = new DispatcherTimer();
            _uiTimer.Interval = TimeSpan.FromMilliseconds(90);
            _uiTimer.Tick += OnUiTick;

            _pollTimer = new DispatcherTimer();
            _pollTimer.Interval = TimeSpan.FromMilliseconds(650);
            _pollTimer.Tick += OnPollTick;

            // Pre-initialize SMTC manager on background thread
            ThreadPool.QueueUserWorkItem(delegate { EnsureSmtcManager(); });
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            ApplyAcrylicAndRounding();
        }

        private void ApplyAcrylicAndRounding()
        {
            // Pure WPF per-pixel alpha rounding (AllowsTransparency=true) so CornerRadius(24)
            // renders with razor-sharp, anti-aliased rounded corners and zero rectangular Acrylic bleed.
        }

        private void LoadNoctaliaTheme()
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "noctalia", "theme.ini");
                if (!File.Exists(path)) return;

                string[] lines = File.ReadAllLines(path);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    System.Windows.Media.Color parsed;
                    if (!TryParseHexColor(v, out parsed)) continue;

                    if (k == "accent") _themeAccent = parsed;
                    else if (k == "accent2") _themeAccent2 = parsed;
                    else if (k == "surface") _themeSurface = parsed;
                }
                _albumTint = _themeAccent;
            }
            catch { }
        }

        private static bool TryParseHexColor(string hex, out System.Windows.Media.Color color)
        {
            color = Colors.Transparent;
            try
            {
                if (string.IsNullOrEmpty(hex)) return false;
                if (!hex.StartsWith("#")) hex = "#" + hex;
                object obj = System.Windows.Media.ColorConverter.ConvertFromString(hex);
                if (obj is System.Windows.Media.Color)
                {
                    color = (System.Windows.Media.Color)obj;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private void BuildUI()
        {
            _bgStop0 = new GradientStop(System.Windows.Media.Color.FromArgb(228, 16, 20, 28), 0.0);
            _bgStop1 = new GradientStop(System.Windows.Media.Color.FromArgb(220, 22, 34, 40), 0.55);
            _bgStop2 = new GradientStop(System.Windows.Media.Color.FromArgb(226, 24, 62, 54), 1.0);

            _bgGradient = new System.Windows.Media.LinearGradientBrush();
            _bgGradient.StartPoint = new System.Windows.Point(0, 0);
            _bgGradient.EndPoint = new System.Windows.Point(1, 0.85);
            _bgGradient.GradientStops.Add(_bgStop0);
            _bgGradient.GradientStops.Add(_bgStop1);
            _bgGradient.GradientStops.Add(_bgStop2);

            _windowScale = new ScaleTransform(1.0, 1.0);
            _windowTranslate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_windowScale);
            tg.Children.Add(_windowTranslate);

            _rootBorder = new Border();
            _rootBorder.Margin = new Thickness(0); // Flush Margin(0) for clean DWM Acrylic
            _rootBorder.CornerRadius = new CornerRadius(24);
            _rootBorder.Background = _bgGradient;
            _rootBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(52, 255, 255, 255));
            _rootBorder.BorderThickness = new Thickness(1);
            _rootBorder.Padding = new Thickness(18, 12, 20, 14);
            _rootBorder.RenderTransformOrigin = new System.Windows.Point(0.5, 0.0);
            _rootBorder.RenderTransform = tg;

            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Top mini bar
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Main 2-col body

            // ---- Row 0: Sleek Island Header Strip ----
            Grid topStrip = new Grid();
            topStrip.Margin = new Thickness(0, 0, 0, 10);
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border musicPill = new Border();
            musicPill.CornerRadius = new CornerRadius(11);
            musicPill.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(34, 255, 255, 255));
            musicPill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(26, 255, 255, 255));
            musicPill.BorderThickness = new Thickness(1);
            musicPill.Padding = new Thickness(10, 3, 10, 3);

            StackPanel pillRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _sourceDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(_themeAccent),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _sourcePillText = new TextBlock
            {
                Text = "\uf001  Music",
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(240, 245, 248, 252)),
                VerticalAlignment = VerticalAlignment.Center
            };
            pillRow.Children.Add(_sourceDot);
            pillRow.Children.Add(_sourcePillText);
            musicPill.Child = pillRow;
            Grid.SetColumn(musicPill, 0);
            topStrip.Children.Add(musicPill);

            StackPanel rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lyricsBadgeText = new TextBlock
            {
                Text = "Synced Lyrics",
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 11,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(165, 230, 238, 246)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Button closeBtn = CreateIconButton("\uf00d", 11, 22, 22, false);
            closeBtn.ToolTip = "Close (Esc)";
            closeBtn.Click += delegate { HideIsland(); };
            rightHeader.Children.Add(_lyricsBadgeText);
            rightHeader.Children.Add(closeBtn);
            Grid.SetColumn(rightHeader, 2);
            topStrip.Children.Add(rightHeader);

            Grid.SetRow(topStrip, 0);
            rootGrid.Children.Add(topStrip);

            // ---- Row 1: Two-Column Body (Left Player, Right Synced Lyrics) ----
            Grid bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // === LEFT COLUMN ===
            Grid leftCol = new Grid();
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Art + Title
            leftCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer + Progress
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Controls

            // Art + Title/Artist
            Grid infoRow = new Grid();
            infoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            infoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            infoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid artContainer = new Grid { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

            _albumArtPlaceholder = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(55, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = "\uf001",
                    FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP"),
                    FontSize = 24,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(180, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            Border artClipBorder = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true
            };
            // Rounded clip geometry for smooth cover art corners
            artClipBorder.Clip = new RectangleGeometry(new Rect(0, 0, 64, 64), 12, 12);

            _albumArtImage = new System.Windows.Controls.Image
            {
                Width = 64,
                Height = 64,
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(_albumArtImage, BitmapScalingMode.HighQuality);
            artClipBorder.Child = _albumArtImage;

            _sourceAppBadge = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1D, 0xB9, 0x54)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 14, 18, 24)),
                BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -3, -3)
            };
            _sourceAppBadgeIcon = new TextBlock
            {
                Text = "\uf001",
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP"),
                FontSize = 9,
                Foreground = System.Windows.Media.Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sourceAppBadge.Child = _sourceAppBadgeIcon;

            artContainer.Children.Add(_albumArtPlaceholder);
            artContainer.Children.Add(artClipBorder);
            artContainer.Children.Add(_sourceAppBadge);
            Grid.SetColumn(artContainer, 0);
            infoRow.Children.Add(artContainer);

            StackPanel metaStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _titleText = new TextBlock
            {
                Text = "Nothing Playing",
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = System.Windows.Media.Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _artistText = new TextBlock
            {
                Text = "Play music to see live lyrics",
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 12.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 224, 232, 240)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 3)
            };
            _statusDotsText = new TextBlock
            {
                Text = "•••",
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 11,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(170, 255, 255, 255))
            };
            metaStack.Children.Add(_titleText);
            metaStack.Children.Add(_artistText);
            metaStack.Children.Add(_statusDotsText);
            Grid.SetColumn(metaStack, 2);
            infoRow.Children.Add(metaStack);

            Grid.SetRow(infoRow, 0);
            leftCol.Children.Add(infoRow);

            // Progress Bar Row
            Grid progressRow = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 6) };
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

            _elapsedText = new TextBlock
            {
                Text = "0:00",
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, Consolas"),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(195, 230, 238, 246)),
                VerticalAlignment = VerticalAlignment.Center
            };

            _progressTrack = new Border
            {
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(52, 255, 255, 255)),
                Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            _progressTrack.MouseLeftButtonDown += OnProgressTrackClick;

            _progressFill = new Border
            {
                Height = 5,
                Width = 0,
                CornerRadius = new CornerRadius(2.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(_themeAccent2)
            };
            _progressTrack.Child = _progressFill;

            _remainingText = new TextBlock
            {
                Text = "-0:00",
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, Consolas"),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(165, 220, 230, 240)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(_elapsedText, 0);
            Grid.SetColumn(_progressTrack, 1);
            Grid.SetColumn(_remainingText, 2);
            progressRow.Children.Add(_elapsedText);
            progressRow.Children.Add(_progressTrack);
            progressRow.Children.Add(_remainingText);

            Grid.SetRow(progressRow, 1);
            leftCol.Children.Add(progressRow);

            // Playback Controls Row
            Grid controlsRow = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
            controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lyricsActionBtn = CreateIconButton("\uf075", 13, 30, 30, true);
            _lyricsActionBtn.ToolTip = "Refresh Lyrics";
            _lyricsActionBtn.Click += delegate { ForceRefreshLyrics(); };
            Grid.SetColumn(_lyricsActionBtn, 0);
            controlsRow.Children.Add(_lyricsActionBtn);

            StackPanel transportStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _prevBtn = CreateIconButton("\uf048", 13, 32, 32, false);
            _prevBtn.Margin = new Thickness(4, 0, 4, 0);
            _prevBtn.Click += delegate { SendMediaAction("prev"); };

            _playPauseBtn = CreateIconButton("\uf04c", 15, 36, 36, false);
            _playPauseBtn.Margin = new Thickness(6, 0, 6, 0);
            _playPauseIcon = (TextBlock)_playPauseBtn.Content;
            _playPauseBtn.Click += delegate { SendMediaAction("playpause"); };

            _nextBtn = CreateIconButton("\uf051", 13, 32, 32, false);
            _nextBtn.Margin = new Thickness(4, 0, 4, 0);
            _nextBtn.Click += delegate { SendMediaAction("next"); };

            transportStack.Children.Add(_prevBtn);
            transportStack.Children.Add(_playPauseBtn);
            transportStack.Children.Add(_nextBtn);
            Grid.SetColumn(transportStack, 1);
            controlsRow.Children.Add(transportStack);

            _muteBtn = CreateIconButton("\uf028", 13, 30, 30, false);
            _muteBtn.ToolTip = "Mute / Unmute";
            _muteBtn.Click += delegate { SendVolumeMuteKey(); };
            Grid.SetColumn(_muteBtn, 2);
            controlsRow.Children.Add(_muteBtn);

            Grid.SetRow(controlsRow, 2);
            leftCol.Children.Add(controlsRow);

            Grid.SetColumn(leftCol, 0);
            bodyGrid.Children.Add(leftCol);

            // === RIGHT COLUMN: 5-Line Live Synced Lyrics ===
            Grid lyricsContainer = new Grid { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };

            StackPanel lyricsStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            double[] fontSizes = new double[] { 13.0, 14.5, 16.5, 14.5, 13.0 };
            double[] opacities = new double[] { 0.22, 0.56, 1.00, 0.56, 0.22 };
            FontWeight[] weights = new FontWeight[]
            {
                FontWeights.Normal,
                FontWeights.SemiBold,
                FontWeights.Bold,
                FontWeights.SemiBold,
                FontWeights.Normal
            };

            for (int i = 0; i < 5; i++)
            {
                TranslateTransform tt = new TranslateTransform(0, 0);
                _lyricTransforms[i] = tt;

                TextBlock tb = new TextBlock
                {
                    Text = "",
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
                    FontSize = fontSizes[i],
                    FontWeight = weights[i],
                    Foreground = System.Windows.Media.Brushes.White,
                    Opacity = opacities[i],
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, i == 2 ? 4 : 2, 0, i == 2 ? 4 : 2),
                    RenderTransform = tt
                };

                if (i == 2)
                {
                    tb.Effect = new DropShadowEffect
                    {
                        Color = System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF),
                        BlurRadius = 10,
                        ShadowDepth = 0,
                        Opacity = 0.22
                    };
                }

                _lyricBlocks[i] = tb;
                lyricsStack.Children.Add(tb);
            }

            _lyricsEmptyText = new TextBlock
            {
                Text = "Waiting for music...",
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 235, 242, 250)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Visible
            };

            lyricsContainer.Children.Add(lyricsStack);
            lyricsContainer.Children.Add(_lyricsEmptyText);

            Grid.SetColumn(lyricsContainer, 2);
            bodyGrid.Children.Add(lyricsContainer);

            Grid.SetRow(bodyGrid, 1);
            rootGrid.Children.Add(bodyGrid);

            _rootBorder.Child = rootGrid;
            this.Content = _rootBorder;

            UpdateDynamicBackdrop(_albumTint);
        }

        private Button CreateIconButton(string glyph, double fontSize, double w, double h, bool accentFilled)
        {
            Button btn = new Button();
            btn.Width = w;
            btn.Height = h;
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;
            btn.Background = accentFilled
                ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, _themeAccent2.R, _themeAccent2.G, _themeAccent2.B))
                : System.Windows.Media.Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);

            TextBlock tb = new TextBlock
            {
                Text = glyph,
                FontFamily = new System.Windows.Media.FontFamily("JetBrainsMono NFP, Segoe UI Symbol"),
                FontSize = fontSize,
                Foreground = System.Windows.Media.Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            btn.Content = tb;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(w / 2.0));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty,
                accentFilled
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, _themeAccent2.R, _themeAccent2.G, _themeAccent2.B))
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb(42, 255, 255, 255)),
                "bd"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private void UpdateDynamicBackdrop(System.Windows.Media.Color tint)
        {
            // Blend dark obsidian base on the left into rich album/theme glow on the right (matching reference)
            byte r0 = (byte)(14 + (tint.R * 0.08));
            byte g0 = (byte)(18 + (tint.G * 0.08));
            byte b0 = (byte)(24 + (tint.B * 0.08));

            byte r1 = (byte)(16 + (tint.R * 0.24));
            byte g1 = (byte)(22 + (tint.G * 0.24));
            byte b1 = (byte)(28 + (tint.B * 0.24));

            byte r2 = (byte)(18 + (tint.R * 0.44));
            byte g2 = (byte)(24 + (tint.G * 0.44));
            byte b2 = (byte)(30 + (tint.B * 0.44));

            _bgStop0.Color = System.Windows.Media.Color.FromArgb(230, r0, g0, b0);
            _bgStop1.Color = System.Windows.Media.Color.FromArgb(224, r1, g1, b1);
            _bgStop2.Color = System.Windows.Media.Color.FromArgb(228, r2, g2, b2);

            _progressFill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(
                (byte)Math.Min(255, tint.R + 40),
                (byte)Math.Min(255, tint.G + 40),
                (byte)Math.Min(255, tint.B + 40)));
            _sourceDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(
                (byte)Math.Min(255, tint.R + 50),
                (byte)Math.Min(255, tint.G + 50),
                (byte)Math.Min(255, tint.B + 50)));
        }

        // ---- Named Pipe Server ----
        public void StartPipeServer()
        {
            Thread t = new Thread(PipeServerLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void PipeServerLoop()
        {
            while (true)
            {
                try
                {
                    using (NamedPipeServerStream server = new NamedPipeServerStream(Program.PipeName, PipeDirection.In, 4))
                    {
                        server.WaitForConnection();
                        byte[] buf = new byte[128];
                        int n = server.Read(buf, 0, buf.Length);
                        string cmd = Encoding.UTF8.GetString(buf, 0, n).Trim().ToLowerInvariant();

                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (cmd == "show") ShowIsland();
                            else if (cmd == "hide") HideIsland();
                            else if (cmd == "quit") Application.Current.Shutdown();
                            else ToggleIsland();
                        }));
                    }
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
        }

        public void ToggleIsland()
        {
            if (_isVisibleState) HideIsland();
            else ShowIsland();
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
                    IntPtr hMon = MonitorFromPoint(pt, 2); // MONITOR_DEFAULTTONEAREST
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

        public void ShowIsland()
        {
            LoadNoctaliaTheme();

            Rect mon = GetCursorMonitorDipRect();
            this.Left = Math.Round(mon.Left + (mon.Width - this.Width) / 2.0);
            this.Top = Math.Round(mon.Top + 50.0);

            _isVisibleState = true;
            _lastShowUtc = DateTime.UtcNow;

            if (!this.IsVisible)
            {
                this.Opacity = 0;
                this.Show();
            }

            this.Activate();
            InstallMouseHook();

            // Crisp Dynamic Island drop-in animation
            Duration dur = new Duration(TimeSpan.FromMilliseconds(210));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            this.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _windowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            _windowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease });
            _windowTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10.0, 0.0, dur) { EasingFunction = ease });

            PollMediaAsync();
            _uiTimer.Start();
            _pollTimer.Start();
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

        public void HideIsland()
        {
            if (!_isVisibleState) return;
            _isVisibleState = false;

            RemoveMouseHook();
            _uiTimer.Stop();
            _pollTimer.Stop();

            Duration dur = new Duration(TimeSpan.FromMilliseconds(140));
            DoubleAnimation fade = new DoubleAnimation(this.Opacity, 0.0, dur);
            fade.Completed += delegate
            {
                if (!_isVisibleState)
                {
                    this.Hide();
                    ThreadPool.QueueUserWorkItem(delegate { TrimWorkingSet(); });
                }
            };
            this.BeginAnimation(UIElement.OpacityProperty, fade);
            _windowTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, -8.0, dur));
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                HideIsland();
                e.Handled = true;
            }
            else if (e.Key == Key.Space)
            {
                SendMediaAction("playpause");
                e.Handled = true;
            }
        }

        // ---- Click-Outside-To-Close Global Mouse Hook ----
        private void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            try
            {
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, GetModuleHandle(curModule.ModuleName), 0);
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
            if (nCode >= 0 && _isVisibleState)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN)
                {
                    if ((DateTime.UtcNow - _lastShowUtc).TotalMilliseconds > 220)
                    {
                        MSLLHOOKSTRUCT hs = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                        IntPtr hwnd = new WindowInteropHelper(this).Handle;
                        RECT r;
                        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out r))
                        {
                            bool inside = hs.pt.X >= r.Left && hs.pt.X <= r.Right && hs.pt.Y >= r.Top && hs.pt.Y <= r.Bottom;
                            if (!inside)
                            {
                                Dispatcher.BeginInvoke(new Action(delegate { HideIsland(); }));
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        // ---- WinRT SMTC Integration ----
        private static T AwaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op, int timeoutMs)
        {
            if (op == null) return default(T);
            if (op.Status == Windows.Foundation.AsyncStatus.Started)
            {
                using (ManualResetEvent ev = new ManualResetEvent(false))
                {
                    op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> info, Windows.Foundation.AsyncStatus status)
                    {
                        try { ev.Set(); } catch { }
                    };
                    if (op.Status == Windows.Foundation.AsyncStatus.Started)
                    {
                        ev.WaitOne(timeoutMs);
                    }
                }
            }
            if (op.Status == Windows.Foundation.AsyncStatus.Completed)
            {
                return op.GetResults();
            }
            return default(T);
        }

        private void EnsureSmtcManager()
        {
            if (_smtcManager != null) return;
            try
            {
                _smtcManager = AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 2500);
            }
            catch { }
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (_isVisibleState) PollMediaAsync();
        }

        private void PollMediaAsync()
        {
            if (_isFetchingSession) return;
            _isFetchingSession = true;

            ThreadPool.QueueUserWorkItem(delegate
            {
                MediaSnapshot snap = new MediaSnapshot();
                try
                {
                    EnsureSmtcManager();
                    if (_smtcManager != null)
                    {
                        GlobalSystemMediaTransportControlsSession session = _smtcManager.GetCurrentSession();
                        if (session != null)
                        {
                            snap.HasSession = true;
                            snap.SourceApp = CleanSourceAppName(session.SourceAppUserModelId);

                            GlobalSystemMediaTransportControlsSessionPlaybackInfo pb = session.GetPlaybackInfo();
                            if (pb != null)
                            {
                                snap.IsPlaying = (pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                            }

                            GlobalSystemMediaTransportControlsSessionTimelineProperties tl = session.GetTimelineProperties();
                            if (tl != null)
                            {
                                snap.PositionSec = tl.Position.TotalSeconds;
                                snap.DurationSec = tl.EndTime.TotalSeconds;
                                snap.LastUpdatedUtc = tl.LastUpdatedTime.ToUniversalTime();
                            }

                            GlobalSystemMediaTransportControlsSessionMediaProperties props =
                                AwaitWinRt(session.TryGetMediaPropertiesAsync(), 2000);
                            if (props != null)
                            {
                                snap.Title = (props.Title ?? "").Trim();
                                snap.Artist = (props.Artist ?? "").Trim();
                                snap.Album = (props.AlbumTitle ?? "").Trim();

                                string key = (snap.Title + "|" + snap.Artist).ToLowerInvariant();
                                if (key != _currentArtTrackKey && props.Thumbnail != null)
                                {
                                    snap.ThumbnailBytes = ReadThumbnailBytes(props.Thumbnail);
                                }
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    _isFetchingSession = false;
                }

                Dispatcher.BeginInvoke(new Action(delegate { ApplyMediaSnapshot(snap); }));
            });
        }

        private static byte[] ReadThumbnailBytes(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                using (IRandomAccessStreamWithContentType stream = AwaitWinRt(thumbRef.OpenReadAsync(), 2000))
                {
                    if (stream == null || stream.Size == 0 || stream.Size > 8 * 1024 * 1024) return null;
                    uint len = (uint)stream.Size;
                    using (DataReader reader = new DataReader(stream))
                    {
                        uint loaded = AwaitWinRt((Windows.Foundation.IAsyncOperation<uint>)reader.LoadAsync(len), 2000);
                        if (loaded > 0)
                        {
                            byte[] outBytes = new byte[loaded];
                            reader.ReadBytes(outBytes);
                            return outBytes;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string CleanSourceAppName(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return "Music";
            string lower = appId.ToLowerInvariant();
            if (lower.Contains("spotify")) return "Spotify";
            if (lower.Contains("spotifast")) return "Spotifast";
            if (lower.Contains("helium") || lower.Contains("chrome") || lower.Contains("msedge") || lower.Contains("firefox") || lower.Contains("brave"))
                return "Browser";
            if (lower.Contains("applemusic") || lower.Contains("itunes")) return "Apple Music";
            if (lower.Contains("tidal")) return "TIDAL";
            if (lower.Contains("foobar")) return "foobar2000";
            if (lower.Contains("vlc")) return "VLC";
            int bang = appId.IndexOf('!');
            string name = bang > 0 ? appId.Substring(0, bang) : appId;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            if (name.Length > 14) name = name.Substring(0, 14);
            return string.IsNullOrEmpty(name) ? "Music" : name;
        }

        private void ApplyMediaSnapshot(MediaSnapshot snap)
        {
            _currentMedia = snap;

            if (!snap.HasSession || string.IsNullOrEmpty(snap.Title))
            {
                _sourcePillText.Text = "\uf001  Music";
                _titleText.Text = "Nothing Playing";
                _artistText.Text = "Start Spotify, Spotifast, or YouTube";
                _statusDotsText.Text = "Idle";
                _playPauseIcon.Text = "\uf04b";
                _albumArtImage.Source = null;
                _albumArtPlaceholder.Visibility = Visibility.Visible;
                _lyricsBadgeText.Text = "No Media";
                ShowLyricsPlaceholder("Play a song to see live synced lyrics");
                return;
            }

            _sourcePillText.Text = "\uf001  " + snap.SourceApp;
            _titleText.Text = snap.Title;
            _artistText.Text = string.IsNullOrEmpty(snap.Artist) ? snap.SourceApp : snap.Artist;
            _statusDotsText.Text = snap.IsPlaying ? "• • •" : "Paused";
            _playPauseIcon.Text = snap.IsPlaying ? "\uf04c" : "\uf04b";

            // Source app badge color
            string srcLower = (snap.SourceApp ?? "").ToLowerInvariant();
            if (srcLower.Contains("spotify") || srcLower.Contains("spotifast"))
                _sourceAppBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1D, 0xB9, 0x54));
            else if (srcLower.Contains("browser"))
                _sourceAppBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x5C));
            else
                _sourceAppBadge.Background = new SolidColorBrush(_themeAccent);

            string trackKey = (snap.Title + "|" + snap.Artist).ToLowerInvariant();

            if (snap.ThumbnailBytes != null && snap.ThumbnailBytes.Length > 0)
            {
                _currentArtTrackKey = trackKey;
                ApplyAlbumArt(snap.ThumbnailBytes);
            }
            else if (trackKey != _currentArtTrackKey)
            {
                _albumArtImage.Source = null;
                _albumArtPlaceholder.Visibility = Visibility.Visible;
            }

            if (trackKey != _currentTrackKey)
            {
                _currentTrackKey = trackKey;
                _lastActiveLyricIndex = -999;
                LoadLyricsForTrack(snap.Title, snap.Artist, snap.Album, snap.DurationSec, trackKey, false);
            }

            UpdateTimelineAndLyrics();
        }

        private void ApplyAlbumArt(byte[] bytes)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 140;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();

                    _albumArtImage.Source = bmp;
                    _albumArtPlaceholder.Visibility = Visibility.Collapsed;
                }

                // Extract dominant vibrant color from album art for the sleek glass glow
                System.Windows.Media.Color dominant = ExtractDominantColor(bytes);
                _albumTint = dominant;
                UpdateDynamicBackdrop(dominant);
            }
            catch { }
        }

        private System.Windows.Media.Color ExtractDominantColor(byte[] bytes)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Bitmap bmp = new Bitmap(ms))
                using (Bitmap small = new Bitmap(bmp, new System.Drawing.Size(24, 24)))
                {
                    double rSum = 0, gSum = 0, bSum = 0, wSum = 0;
                    for (int y = 0; y < 24; y++)
                    {
                        for (int x = 0; x < 24; x++)
                        {
                            System.Drawing.Color px = small.GetPixel(x, y);
                            int max = Math.Max(px.R, Math.Max(px.G, px.B));
                            int min = Math.Min(px.R, Math.Min(px.G, px.B));
                            double sat = max == 0 ? 0 : (double)(max - min) / max;
                            double lum = (0.299 * px.R + 0.587 * px.G + 0.114 * px.B) / 255.0;
                            if (lum < 0.10 || lum > 0.92) continue;

                            double w = 0.25 + (sat * sat * 2.2);
                            rSum += px.R * w;
                            gSum += px.G * w;
                            bSum += px.B * w;
                            wSum += w;
                        }
                    }
                    if (wSum > 0.1)
                    {
                        byte r = (byte)Math.Max(0, Math.Min(255, (int)(rSum / wSum)));
                        byte g = (byte)Math.Max(0, Math.Min(255, (int)(gSum / wSum)));
                        byte b = (byte)Math.Max(0, Math.Min(255, (int)(bSum / wSum)));
                        return System.Windows.Media.Color.FromRgb(r, g, b);
                    }
                }
            }
            catch { }
            return _themeAccent;
        }

        // ---- Live Progress & Lyric Sync Tick (100ms) ----
        private void OnUiTick(object sender, EventArgs e)
        {
            if (!_isVisibleState) return;
            UpdateTimelineAndLyrics();
        }

        private double GetLivePositionSeconds()
        {
            if (_currentMedia == null || !_currentMedia.HasSession) return 0;
            double pos = _currentMedia.PositionSec;
            if (_currentMedia.IsPlaying && _currentMedia.LastUpdatedUtc > DateTimeOffset.MinValue)
            {
                double delta = (DateTimeOffset.UtcNow - _currentMedia.LastUpdatedUtc).TotalSeconds;
                if (delta > 0 && delta < 3600) pos += delta;
            }
            if (_currentMedia.DurationSec > 0 && pos > _currentMedia.DurationSec) pos = _currentMedia.DurationSec;
            if (pos < 0) pos = 0;
            return pos;
        }

        private void UpdateTimelineAndLyrics()
        {
            double pos = GetLivePositionSeconds();
            double dur = _currentMedia != null ? _currentMedia.DurationSec : 0;

            _elapsedText.Text = FormatTime(pos);
            if (dur > 0)
            {
                double rem = Math.Max(0, dur - pos);
                _remainingText.Text = "-" + FormatTime(rem);
                double ratio = Math.Max(0.0, Math.Min(1.0, pos / dur));
                double trackW = _progressTrack.ActualWidth;
                if (trackW > 0) _progressFill.Width = trackW * ratio;
            }
            else
            {
                _remainingText.Text = "--:--";
                _progressFill.Width = 0;
            }

            if (_activeLyrics == null || _activeLyrics.Lines == null || _activeLyrics.Lines.Count == 0)
                return;

            int activeIdx = 0;
            if (_activeLyrics.IsSynced)
            {
                // Slight +0.25s lookahead feels crisp and on-beat
                double syncPos = pos + 0.25;
                activeIdx = -1;
                for (int i = 0; i < _activeLyrics.Lines.Count; i++)
                {
                    if (_activeLyrics.Lines[i].TimeSec <= syncPos) activeIdx = i;
                    else break;
                }
                if (activeIdx < 0) activeIdx = 0;
            }
            else if (dur > 0)
            {
                double ratio = Math.Max(0.0, Math.Min(0.999, pos / dur));
                activeIdx = (int)(ratio * _activeLyrics.Lines.Count);
            }

            if (activeIdx != _lastActiveLyricIndex)
            {
                bool animate = (_lastActiveLyricIndex != -999);
                _lastActiveLyricIndex = activeIdx;
                RenderLyricsWindow(activeIdx, animate);
            }
        }

        private void RenderLyricsWindow(int centerIdx, bool animate)
        {
            _lyricsEmptyText.Visibility = Visibility.Collapsed;
            List<LyricLine> lines = _activeLyrics.Lines;

            for (int slot = 0; slot < 5; slot++)
            {
                int idx = centerIdx + (slot - 2);
                if (idx >= 0 && idx < lines.Count)
                {
                    _lyricBlocks[slot].Text = lines[idx].Text;
                }
                else
                {
                    _lyricBlocks[slot].Text = "";
                }

                if (animate)
                {
                    DoubleAnimation slide = new DoubleAnimation(8.0, 0.0, new Duration(TimeSpan.FromMilliseconds(220)));
                    slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                    _lyricTransforms[slot].BeginAnimation(TranslateTransform.YProperty, slide);
                }
            }
        }

        private void ShowLyricsPlaceholder(string message)
        {
            for (int i = 0; i < 5; i++) _lyricBlocks[i].Text = "";
            _lyricsEmptyText.Text = message;
            _lyricsEmptyText.Visibility = Visibility.Visible;
        }

        private static string FormatTime(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) sec = 0;
            int total = (int)Math.Floor(sec);
            int m = total / 60;
            int s = total % 60;
            return m.ToString() + ":" + (s < 10 ? "0" : "") + s.ToString();
        }

        // ---- Playback Control Actions ----
        private void SendMediaAction(string action)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                try
                {
                    EnsureSmtcManager();
                    if (_smtcManager != null)
                    {
                        GlobalSystemMediaTransportControlsSession session = _smtcManager.GetCurrentSession();
                        if (session != null)
                        {
                            if (action == "playpause")
                                ok = AwaitWinRt(session.TryTogglePlayPauseAsync(), 1200);
                            else if (action == "next")
                                ok = AwaitWinRt(session.TrySkipNextAsync(), 1200);
                            else if (action == "prev")
                                ok = AwaitWinRt(session.TrySkipPreviousAsync(), 1200);
                        }
                    }
                }
                catch { }

                if (!ok)
                {
                    byte vk = 0xB3; // VK_MEDIA_PLAY_PAUSE
                    if (action == "next") vk = 0xB0;
                    else if (action == "prev") vk = 0xB1;
                    keybd_event(vk, 0, 0, UIntPtr.Zero);
                    keybd_event(vk, 0, 2, UIntPtr.Zero);
                }

                Thread.Sleep(120);
                Dispatcher.BeginInvoke(new Action(delegate { PollMediaAsync(); }));
            });
        }

        private void OnProgressTrackClick(object sender, MouseButtonEventArgs e)
        {
            if (_currentMedia == null || !_currentMedia.HasSession || _currentMedia.DurationSec <= 0) return;
            double w = _progressTrack.ActualWidth;
            if (w <= 0) return;
            double x = e.GetPosition(_progressTrack).X;
            double ratio = Math.Max(0.0, Math.Min(1.0, x / w));
            long targetTicks = (long)(ratio * _currentMedia.DurationSec * TimeSpan.TicksPerSecond);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    EnsureSmtcManager();
                    if (_smtcManager != null)
                    {
                        GlobalSystemMediaTransportControlsSession session = _smtcManager.GetCurrentSession();
                        if (session != null)
                        {
                            AwaitWinRt(session.TryChangePlaybackPositionAsync(targetTicks), 1200);
                        }
                    }
                }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate { PollMediaAsync(); }));
            });
        }

        private static void SendVolumeMuteKey()
        {
            const byte VK_VOLUME_MUTE = 0xAD;
            keybd_event(VK_VOLUME_MUTE, 0, 0, UIntPtr.Zero);
            keybd_event(VK_VOLUME_MUTE, 0, 2, UIntPtr.Zero);
        }

        // ---- LRCLIB Live Synced Lyrics Fetcher ----
        private void ForceRefreshLyrics()
        {
            if (_currentMedia == null || !_currentMedia.HasSession || string.IsNullOrEmpty(_currentMedia.Title)) return;
            string key = (_currentMedia.Title + "|" + _currentMedia.Artist).ToLowerInvariant();
            if (_lyricsCache.ContainsKey(key)) _lyricsCache.Remove(key);
            _lastActiveLyricIndex = -999;
            LoadLyricsForTrack(_currentMedia.Title, _currentMedia.Artist, _currentMedia.Album, _currentMedia.DurationSec, key, true);
        }

        private void LoadLyricsForTrack(string title, string artist, string album, double durationSec, string cacheKey, bool force)
        {
            if (!force && _lyricsCache.ContainsKey(cacheKey))
            {
                _activeLyrics = _lyricsCache[cacheKey];
                ApplyLyricsResult(_activeLyrics);
                return;
            }

            _activeLyrics = null;
            _lyricsBadgeText.Text = "Searching…";
            ShowLyricsPlaceholder("Searching synced lyrics…");

            int gen = Interlocked.Increment(ref _fetchGeneration);
            ThreadPool.QueueUserWorkItem(delegate
            {
                LyricsResult result = FetchLyricsFromLrclib(title, artist, album, durationSec);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (gen != _fetchGeneration) return;
                    _lyricsCache[cacheKey] = result;
                    _activeLyrics = result;
                    _lastActiveLyricIndex = -999;
                    ApplyLyricsResult(result);
                    UpdateTimelineAndLyrics();
                }));
            });
        }

        private void ApplyLyricsResult(LyricsResult res)
        {
            if (res == null || res.Lines == null || res.Lines.Count == 0)
            {
                _lyricsBadgeText.Text = "No Lyrics";
                ShowLyricsPlaceholder("No synced lyrics found for this track");
                return;
            }
            _lyricsBadgeText.Text = res.IsSynced ? "Synced Lyrics" : "Plain Lyrics";
            _lyricsEmptyText.Visibility = Visibility.Collapsed;
        }

        private static LyricsResult FetchLyricsFromLrclib(string rawTitle, string rawArtist, string rawAlbum, double durationSec)
        {
            string cleanTitle = CleanTrackTitle(rawTitle);
            string cleanArtist = CleanArtistName(rawArtist);

            // Handle "Artist - Title" format common on YouTube
            if (string.IsNullOrEmpty(cleanArtist) || cleanArtist.ToLowerInvariant().Contains("youtube"))
            {
                int dash = cleanTitle.IndexOf(" - ");
                if (dash > 1 && dash < cleanTitle.Length - 3)
                {
                    cleanArtist = cleanTitle.Substring(0, dash).Trim();
                    cleanTitle = cleanTitle.Substring(dash + 3).Trim();
                }
            }

            // 1. Exact /api/get lookup
            if (!string.IsNullOrEmpty(cleanTitle) && !string.IsNullOrEmpty(cleanArtist))
            {
                string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(cleanTitle)
                    + "&artist_name=" + Uri.EscapeDataString(cleanArtist);
                if (durationSec > 10) url += "&duration=" + ((int)Math.Round(durationSec)).ToString(CultureInfo.InvariantCulture);

                LyricsResult exact = TryParseSingleLrclibJson(HttpGetText(url));
                if (exact != null && exact.Lines != null && exact.Lines.Count > 0) return exact;
            }

            // 2. Fuzzy /api/search lookup
            string query = (cleanTitle + " " + cleanArtist).Trim();
            if (!string.IsNullOrEmpty(query))
            {
                string searchUrl = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(query);
                LyricsResult searched = TryParseSearchLrclibJson(HttpGetText(searchUrl), durationSec);
                if (searched != null && searched.Lines != null && searched.Lines.Count > 0) return searched;
            }

            // 3. Title-only fallback (helpful when YouTube channel name != artist name)
            if (!string.IsNullOrEmpty(cleanTitle) && !string.IsNullOrEmpty(cleanArtist))
            {
                string titleUrl = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(cleanTitle);
                LyricsResult byTitle = TryParseSearchLrclibJson(HttpGetText(titleUrl), durationSec);
                if (byTitle != null && byTitle.Lines != null && byTitle.Lines.Count > 0) return byTitle;
            }

            return new LyricsResult { IsSynced = false, Lines = new List<LyricLine>(), Status = "Not Found" };
        }

        private static string HttpGetText(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "NoctaliaMediaIsland/1.0 (https://github.com/noctalia)";
                req.Timeout = 4500;
                req.ReadWriteTimeout = 4500;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
        }

        private static LyricsResult TryParseSingleLrclibJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> obj = js.DeserializeObject(json) as Dictionary<string, object>;
                if (obj == null) return null;
                return BuildLyricsFromDict(obj);
            }
            catch { return null; }
        }

        private static LyricsResult TryParseSearchLrclibJson(string json, double durationSec)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                object parsed = js.DeserializeObject(json);
                IEnumerable list = parsed as IEnumerable;
                if (list == null) return null;

                Dictionary<string, object> bestSynced = null;
                double bestSyncedDiff = double.MaxValue;
                Dictionary<string, object> bestPlain = null;

                foreach (object item in list)
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d == null) continue;

                    string synced = d.ContainsKey("syncedLyrics") ? (d["syncedLyrics"] as string) : null;
                    string plain = d.ContainsKey("plainLyrics") ? (d["plainLyrics"] as string) : null;

                    double itemDur = 0;
                    if (d.ContainsKey("duration") && d["duration"] != null)
                        double.TryParse(d["duration"].ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out itemDur);

                    double diff = durationSec > 10 && itemDur > 0 ? Math.Abs(itemDur - durationSec) : 0;

                    if (!string.IsNullOrWhiteSpace(synced))
                    {
                        if (bestSynced == null || diff < bestSyncedDiff)
                        {
                            bestSynced = d;
                            bestSyncedDiff = diff;
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(plain) && bestPlain == null)
                    {
                        bestPlain = d;
                    }
                }

                if (bestSynced != null) return BuildLyricsFromDict(bestSynced);
                if (bestPlain != null) return BuildLyricsFromDict(bestPlain);
            }
            catch { }
            return null;
        }

        private static LyricsResult BuildLyricsFromDict(Dictionary<string, object> d)
        {
            string synced = d.ContainsKey("syncedLyrics") ? (d["syncedLyrics"] as string) : null;
            if (!string.IsNullOrWhiteSpace(synced))
            {
                List<LyricLine> lines = ParseLrc(synced);
                if (lines.Count > 0)
                {
                    return new LyricsResult { IsSynced = true, Lines = lines, Status = "Synced" };
                }
            }

            string plain = d.ContainsKey("plainLyrics") ? (d["plainLyrics"] as string) : null;
            if (!string.IsNullOrWhiteSpace(plain))
            {
                List<LyricLine> lines = new List<LyricLine>();
                string[] raw = plain.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < raw.Length; i++)
                {
                    string t = raw[i].Trim();
                    if (!string.IsNullOrEmpty(t)) lines.Add(new LyricLine { TimeSec = i, Text = t });
                }
                if (lines.Count > 0)
                {
                    return new LyricsResult { IsSynced = false, Lines = lines, Status = "Plain" };
                }
            }
            return null;
        }

        private static List<LyricLine> ParseLrc(string lrc)
        {
            List<LyricLine> result = new List<LyricLine>();
            Regex tagRegex = new Regex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]");
            string[] rawLines = lrc.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string line in rawLines)
            {
                MatchCollection matches = tagRegex.Matches(line);
                if (matches.Count == 0) continue;

                string text = tagRegex.Replace(line, "").Trim();
                if (string.IsNullOrEmpty(text)) text = "♪  •  •  •";

                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    double frac = 0;
                    if (m.Groups[3].Success)
                    {
                        string fStr = m.Groups[3].Value;
                        if (fStr.Length == 1) frac = int.Parse(fStr) / 10.0;
                        else if (fStr.Length == 2) frac = int.Parse(fStr) / 100.0;
                        else frac = int.Parse(fStr) / 1000.0;
                    }
                    result.Add(new LyricLine { TimeSec = min * 60.0 + sec + frac, Text = text });
                }
            }

            result.Sort(delegate(LyricLine a, LyricLine b) { return a.TimeSec.CompareTo(b.TimeSec); });
            return result;
        }

        private static string CleanTrackTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"【[^】]*】", " ");
            s = Regex.Replace(s, @"\[[^\]]*(MV|Official|Video|Audio|Lyrics?|HD|4K|Visualizer|Remaster|Live)[^\]]*\]", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\([^\)]*(Official|Video|Audio|Lyrics?|HD|4K|Visualizer|Remaster|feat\.?|ft\.?)[^\)]*\)", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        private static string CleanArtistName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*VEVO$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*Official$", "", RegexOptions.IgnoreCase);
            int comma = s.IndexOf(',');
            if (comma > 0) s = s.Substring(0, comma);
            return s.Trim();
        }
    }
}
