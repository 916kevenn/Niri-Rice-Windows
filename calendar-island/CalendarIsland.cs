using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NoctaliaCalendarIsland
{
    public static class Program
    {
        public const string PipeName = "NoctaliaCalendarIsland_Pipe_v1";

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
            using (Mutex mutex = new Mutex(true, "Local\\NoctaliaCalendarIsland_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    if (cmd != "quit") TrySendPipeCommand(cmd);
                    return;
                }

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                CalendarIslandWindow win = new CalendarIslandWindow();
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

    public class CalendarIslandWindow : Window
    {
        // ---- Click-Outside Global Mouse Hook ----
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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;

        // ---- State ----
        private IntPtr _mouseHook = IntPtr.Zero;
        private LowLevelMouseProc _mouseHookProc;
        private DateTime _lastShowUtc = DateTime.MinValue;
        private bool _isVisibleState = false;

        // Theme colors (loaded dynamically from theme.ini)
        private Color _accent = Color.FromRgb(0xF3, 0xC3, 0xBE);
        private Color _accent2 = Color.FromRgb(0x9A, 0xD4, 0xD6);
        private Color _bgBase = Color.FromRgb(0x14, 0x16, 0x20);
        private Color _textDark = Color.FromRgb(0x14, 0x15, 0x1B);

        // Calendar state
        private DateTime _displayedMonth;
        private DateTime _selectedDate;
        private Dictionary<string, string> _notes = new Dictionary<string, string>();
        private string _notesPath;
        private bool _suppressNoteSave = false;

        // UI refs
        private Border _rootBorder;
        private GradientStop _bgStop0;
        private GradientStop _bgStop1;
        private GradientStop _bgStop2;
        private ScaleTransform _windowScale;
        private TranslateTransform _windowTranslate;

        private Ellipse _headerDot;
        private TextBlock _clockTimeText;
        private TextBlock _clockSecText;
        private TextBlock _dateFullText;
        private TextBlock _weekInfoText;
        private TextBlock _noteLabelText;
        private TextBox _noteBox;

        private TextBlock _monthTitleText;
        private Grid _daysGrid;
        private DispatcherTimer _clockTimer;

        public CalendarIslandWindow()
        {
            Title = "NoctaliaCalendarIsland";
            Width = 626;
            Height = 266;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = true;

            _mouseHookProc = MouseHookCallback;
            _selectedDate = DateTime.Today;
            _displayedMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);

            string noctaliaDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config", "noctalia");
            _notesPath = System.IO.Path.Combine(noctaliaDir, "calendar-notes.json");

            LoadNotes();
            LoadNoctaliaTheme();
            BuildUI();
            RenderCalendar();
            UpdateClockNow();

            this.KeyDown += OnWindowKeyDown;
            this.PreviewMouseWheel += OnCalendarWheel;

            _clockTimer = new DispatcherTimer();
            _clockTimer.Interval = TimeSpan.FromMilliseconds(500);
            _clockTimer.Tick += delegate { if (_isVisibleState) UpdateClockNow(); };
        }

        private void LoadNoctaliaTheme()
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "noctalia", "theme.ini");
                if (!File.Exists(path)) return;

                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    Color parsed;
                    if (!TryParseHexColor(v, out parsed)) continue;

                    if (k == "accent_primary" || k == "accent") _accent = parsed;
                    else if (k == "accent_secondary" || k == "accent2") _accent2 = parsed;
                    else if (k == "bg_base" || k == "surface") _bgBase = parsed;
                    else if (k == "text_dark") _textDark = parsed;
                }
            }
            catch { }
        }

        private static bool TryParseHexColor(string hex, out Color color)
        {
            color = Colors.Transparent;
            try
            {
                if (string.IsNullOrEmpty(hex)) return false;
                if (!hex.StartsWith("#")) hex = "#" + hex;
                object obj = ColorConverter.ConvertFromString(hex);
                if (obj is Color) { color = (Color)obj; return true; }
            }
            catch { }
            return false;
        }

        private void UpdateDynamicBackdrop()
        {
            Color tint = _accent;
            byte r0 = (byte)(14 + (tint.R * 0.08));
            byte g0 = (byte)(18 + (tint.G * 0.08));
            byte b0 = (byte)(24 + (tint.B * 0.08));

            byte r1 = (byte)(16 + (tint.R * 0.22));
            byte g1 = (byte)(22 + (tint.G * 0.22));
            byte b1 = (byte)(28 + (tint.B * 0.22));

            byte r2 = (byte)(18 + (tint.R * 0.38));
            byte g2 = (byte)(24 + (tint.G * 0.38));
            byte b2 = (byte)(30 + (tint.B * 0.38));

            _bgStop0.Color = Color.FromArgb(236, r0, g0, b0);
            _bgStop1.Color = Color.FromArgb(232, r1, g1, b1);
            _bgStop2.Color = Color.FromArgb(236, r2, g2, b2);

            if (_headerDot != null) _headerDot.Fill = new SolidColorBrush(_accent);
            if (_dateFullText != null) _dateFullText.Foreground = new SolidColorBrush(_accent);
        }

        private void BuildUI()
        {
            _bgStop0 = new GradientStop(Color.FromArgb(236, 16, 20, 28), 0.0);
            _bgStop1 = new GradientStop(Color.FromArgb(232, 22, 30, 40), 0.55);
            _bgStop2 = new GradientStop(Color.FromArgb(236, 26, 46, 54), 1.0);

            LinearGradientBrush bgGrad = new LinearGradientBrush();
            bgGrad.StartPoint = new Point(0, 0);
            bgGrad.EndPoint = new Point(1, 0.85);
            bgGrad.GradientStops.Add(_bgStop0);
            bgGrad.GradientStops.Add(_bgStop1);
            bgGrad.GradientStops.Add(_bgStop2);

            _windowScale = new ScaleTransform(1.0, 1.0);
            _windowTranslate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_windowScale);
            tg.Children.Add(_windowTranslate);

            // Pure WPF per-pixel alpha CornerRadius(24) matching MediaIsland (zero rectangular Acrylic bleed!)
            _rootBorder = new Border
            {
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(24),
                Background = bgGrad,
                BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 12, 18, 14),
                RenderTransformOrigin = new Point(0.5, 0.0),
                RenderTransform = tg
            };

            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ---- Row 0: Matching Island Header Strip ----
            Grid topStrip = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border calPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 3, 10, 3)
            };
            StackPanel pillRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _headerDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(_accent),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock calTitle = new TextBlock
            {
                Text = "\uf073  Calendar",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(240, 245, 248, 252)),
                VerticalAlignment = VerticalAlignment.Center
            };
            pillRow.Children.Add(_headerDot);
            pillRow.Children.Add(calTitle);
            calPill.Child = pillRow;
            Grid.SetColumn(calPill, 0);
            topStrip.Children.Add(calPill);

            StackPanel rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button todayBtn = CreatePillTextButton("Today");
            todayBtn.Margin = new Thickness(0, 0, 8, 0);
            todayBtn.Click += delegate
            {
                _selectedDate = DateTime.Today;
                _displayedMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
                RenderCalendar();
                LoadNoteForSelectedDate();
            };

            Button closeBtn = CreateIconButton("\uf00d", 11, 22, 22);
            closeBtn.ToolTip = "Close (Esc)";
            closeBtn.Click += delegate { HideIsland(); };

            rightHeader.Children.Add(todayBtn);
            rightHeader.Children.Add(closeBtn);
            Grid.SetColumn(rightHeader, 2);
            topStrip.Children.Add(rightHeader);

            Grid.SetRow(topStrip, 0);
            rootGrid.Children.Add(topStrip);

            // ---- Row 1: Two-Column Body (Left Clock + Note, Right Monthly Grid) ----
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(222) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // === LEFT COLUMN ===
            Grid leftCol = new Grid();
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel clockStack = new StackPanel { Margin = new Thickness(2, 2, 0, 10) };

            StackPanel timeRow = new StackPanel { Orientation = Orientation.Horizontal };
            _clockTimeText = new TextBlock
            {
                Text = "19:45",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 38,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            };
            _clockSecText = new TextBlock
            {
                Text = ":00",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(150, 230, 238, 246)),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(3, 0, 0, 6)
            };
            timeRow.Children.Add(_clockTimeText);
            timeRow.Children.Add(_clockSecText);

            _dateFullText = new TextBlock
            {
                Text = "Thursday, December 3",
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(_accent),
                Margin = new Thickness(0, 2, 0, 2)
            };

            _weekInfoText = new TextBlock
            {
                Text = "2026  •  Week 49",
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(165, 220, 230, 240))
            };

            clockStack.Children.Add(timeRow);
            clockStack.Children.Add(_dateFullText);
            clockStack.Children.Add(_weekInfoText);
            Grid.SetRow(clockStack, 0);
            leftCol.Children.Add(clockStack);

            // Quick Day Note card
            Border noteCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8)
            };
            Grid noteGrid = new Grid();
            noteGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            noteGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _noteLabelText = new TextBlock
            {
                Text = "Note for Dec 3",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(170, 230, 238, 246)),
                Margin = new Thickness(0, 0, 0, 4)
            };
            _noteBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _noteBox.TextChanged += OnNoteTextChanged;

            Grid.SetRow(_noteLabelText, 0);
            Grid.SetRow(_noteBox, 1);
            noteGrid.Children.Add(_noteLabelText);
            noteGrid.Children.Add(_noteBox);
            noteCard.Child = noteGrid;

            Grid.SetRow(noteCard, 1);
            leftCol.Children.Add(noteCard);

            Grid.SetColumn(leftCol, 0);
            body.Children.Add(leftCol);

            // === RIGHT COLUMN: Month Header + Weekday Row + 6x7 Grid ===
            Grid rightCol = new Grid();
            rightCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Month Nav
            rightCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Weekdays
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Days

            Grid monthNav = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            monthNav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            monthNav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            monthNav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button prevMonthBtn = CreateIconButton("\uf053", 11, 26, 26);
            prevMonthBtn.Click += delegate { StepMonth(-1); };

            _monthTitleText = new TextBlock
            {
                Text = "December 2026",
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button nextMonthBtn = CreateIconButton("\uf054", 11, 26, 26);
            nextMonthBtn.Click += delegate { StepMonth(1); };

            Grid.SetColumn(prevMonthBtn, 0);
            Grid.SetColumn(_monthTitleText, 1);
            Grid.SetColumn(nextMonthBtn, 2);
            monthNav.Children.Add(prevMonthBtn);
            monthNav.Children.Add(_monthTitleText);
            monthNav.Children.Add(nextMonthBtn);
            Grid.SetRow(monthNav, 0);
            rightCol.Children.Add(monthNav);

            // Weekday headers
            Grid weekdayRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            string[] daysOfWeek = new string[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
            for (int c = 0; c < 7; c++)
            {
                weekdayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                TextBlock wd = new TextBlock
                {
                    Text = daysOfWeek[c],
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(145, 225, 232, 242)),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetColumn(wd, c);
                weekdayRow.Children.Add(wd);
            }
            Grid.SetRow(weekdayRow, 1);
            rightCol.Children.Add(weekdayRow);

            // 6x7 Days Grid
            _daysGrid = new Grid();
            for (int c = 0; c < 7; c++) _daysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < 6; r++) _daysGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(_daysGrid, 2);
            rightCol.Children.Add(_daysGrid);

            Grid.SetColumn(rightCol, 2);
            body.Children.Add(rightCol);

            Grid.SetRow(body, 1);
            rootGrid.Children.Add(body);

            _rootBorder.Child = rootGrid;
            this.Content = _rootBorder;

            UpdateDynamicBackdrop();
            LoadNoteForSelectedDate();
        }

        private Button CreateIconButton(string glyph, double fontSize, double w, double h)
        {
            Button btn = new Button
            {
                Width = w,
                Height = h,
                Cursor = Cursors.Hand,
                Focusable = false,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI Symbol"),
                    FontSize = fontSize,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Template = MakeRoundedTemplate(w / 2.0, Color.FromArgb(44, 255, 255, 255));
            return btn;
        }

        private Button CreatePillTextButton(string label)
        {
            Button btn = new Button
            {
                Height = 22,
                Padding = new Thickness(9, 0, 9, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = label,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Template = MakeRoundedTemplate(11, Color.FromArgb(62, 255, 255, 255));
            return btn;
        }

        private ControlTemplate MakeRoundedTemplate(double radius, Color hoverColor)
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hoverColor), "bd"));
            tpl.Triggers.Add(hover);
            return tpl;
        }

        private void UpdateClockNow()
        {
            DateTime now = DateTime.Now;
            _clockTimeText.Text = now.ToString("HH:mm");
            _clockSecText.Text = ":" + now.ToString("ss");
            _dateFullText.Text = now.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);

            int weekNum = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(
                now, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
            _weekInfoText.Text = now.Year.ToString() + "  •  Week " + weekNum.ToString();
        }

        private void StepMonth(int delta)
        {
            _displayedMonth = _displayedMonth.AddMonths(delta);
            RenderCalendar();
        }

        private void RenderCalendar()
        {
            _monthTitleText.Text = _displayedMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            _daysGrid.Children.Clear();

            DateTime firstOfMonth = new DateTime(_displayedMonth.Year, _displayedMonth.Month, 1);
            int startOffset = (int)firstOfMonth.DayOfWeek; // Sunday = 0
            DateTime gridStart = firstOfMonth.AddDays(-startOffset);
            DateTime today = DateTime.Today;

            for (int cell = 0; cell < 42; cell++)
            {
                DateTime day = gridStart.AddDays(cell);
                bool inMonth = (day.Month == _displayedMonth.Month);
                bool isToday = (day.Date == today);
                bool isSelected = (day.Date == _selectedDate.Date);
                string key = day.ToString("yyyy-MM-dd");
                bool hasNote = _notes.ContainsKey(key) && !string.IsNullOrWhiteSpace(_notes[key]);

                Border cellBorder = new Border
                {
                    Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(9),
                    Cursor = Cursors.Hand,
                    Background = isToday
                        ? new SolidColorBrush(_accent)
                        : (isSelected ? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)) : Brushes.Transparent),
                    BorderBrush = (isSelected && !isToday)
                        ? new SolidColorBrush(Color.FromArgb(170, _accent.R, _accent.G, _accent.B))
                        : Brushes.Transparent,
                    BorderThickness = new Thickness(1)
                };

                Grid cellContent = new Grid();
                TextBlock num = new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 12,
                    FontWeight = (isToday || isSelected) ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = isToday
                        ? new SolidColorBrush(_textDark)
                        : new SolidColorBrush(inMonth ? Color.FromArgb(240, 245, 248, 252) : Color.FromArgb(75, 220, 228, 240)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                cellContent.Children.Add(num);

                if (hasNote)
                {
                    Ellipse dot = new Ellipse
                    {
                        Width = 4,
                        Height = 4,
                        Fill = isToday ? new SolidColorBrush(_textDark) : new SolidColorBrush(_accent2),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(0, 0, 0, 2)
                    };
                    cellContent.Children.Add(dot);
                }

                cellBorder.Child = cellContent;

                DateTime capturedDay = day;
                cellBorder.MouseEnter += delegate
                {
                    if (!isToday && !isSelected)
                        cellBorder.Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
                };
                cellBorder.MouseLeave += delegate
                {
                    if (!isToday && !isSelected)
                        cellBorder.Background = Brushes.Transparent;
                };
                cellBorder.MouseLeftButtonDown += delegate
                {
                    _selectedDate = capturedDay;
                    if (capturedDay.Month != _displayedMonth.Month || capturedDay.Year != _displayedMonth.Year)
                    {
                        _displayedMonth = new DateTime(capturedDay.Year, capturedDay.Month, 1);
                    }
                    RenderCalendar();
                    LoadNoteForSelectedDate();
                };

                Grid.SetRow(cellBorder, cell / 7);
                Grid.SetColumn(cellBorder, cell % 7);
                _daysGrid.Children.Add(cellBorder);
            }
        }

        // ---- Per-Day Notes Persistence ----
        private void LoadNotes()
        {
            try
            {
                if (!File.Exists(_notesPath)) return;
                string json = File.ReadAllText(_notesPath, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, string> loaded = js.Deserialize<Dictionary<string, string>>(json);
                if (loaded != null) _notes = loaded;
            }
            catch { }
        }

        private void SaveNotes()
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(_notesPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(_notesPath, js.Serialize(_notes), Encoding.UTF8);
            }
            catch { }
        }

        private void LoadNoteForSelectedDate()
        {
            _suppressNoteSave = true;
            try
            {
                string key = _selectedDate.ToString("yyyy-MM-dd");
                _noteLabelText.Text = "Note for " + _selectedDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                _noteBox.Text = _notes.ContainsKey(key) ? _notes[key] : "";
            }
            finally
            {
                _suppressNoteSave = false;
            }
        }

        private void OnNoteTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressNoteSave) return;
            string key = _selectedDate.ToString("yyyy-MM-dd");
            string val = (_noteBox.Text ?? "").Trim();
            bool hadBefore = _notes.ContainsKey(key) && !string.IsNullOrWhiteSpace(_notes[key]);
            if (string.IsNullOrEmpty(val))
            {
                if (_notes.ContainsKey(key)) _notes.Remove(key);
            }
            else
            {
                _notes[key] = _noteBox.Text;
            }
            SaveNotes();
            bool hasNow = !string.IsNullOrEmpty(val);
            if (hadBefore != hasNow) RenderCalendar();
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
                catch { Thread.Sleep(150); }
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

        public void ShowIsland()
        {
            LoadNoctaliaTheme();
            UpdateDynamicBackdrop();

            _selectedDate = DateTime.Today;
            _displayedMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
            RenderCalendar();
            LoadNoteForSelectedDate();
            UpdateClockNow();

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

            Duration dur = new Duration(TimeSpan.FromMilliseconds(210));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            this.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _windowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            _windowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease });
            _windowTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10.0, 0.0, dur) { EasingFunction = ease });

            _clockTimer.Start();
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
            _clockTimer.Stop();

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
        }

        private void OnCalendarWheel(object sender, MouseWheelEventArgs e)
        {
            if (_noteBox != null && _noteBox.IsFocused) return;
            StepMonth(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        }

        // ---- Click-Outside-To-Close Hook ----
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
    }
}
