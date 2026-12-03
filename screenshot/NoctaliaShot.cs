using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NoctaliaShot
{
    public enum ShotTool
    {
        Select,
        Brush,
        Text,
        Rectangle,
        Ellipse,
        Arrow,
        Blur,
        Highlighter,
        Crop
    }

    public static class Program
    {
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

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnLastWindowClose;

            StartSnipFlow();
            app.Run();
        }

        public static void StartSnipFlow()
        {
            // Capture full virtual screen BEFORE showing any window so menus/animations freeze cleanly
            Int32Rect vBounds = NativeScreen.GetVirtualScreenBounds();
            BitmapSource fullCapture = NativeScreen.CaptureRegion(vBounds.X, vBounds.Y, vBounds.Width, vBounds.Height);
            if (fullCapture == null)
            {
                Application.Current.Shutdown();
                return;
            }

            SnipOverlayWindow snipWin = new SnipOverlayWindow(fullCapture, vBounds);
            snipWin.OnRegionSelected = delegate(BitmapSource cropped)
            {
                if (cropped != null)
                {
                    // Immediately copy raw capture to clipboard for instant pasting
                    try { Clipboard.SetImage(cropped); } catch { }

                    EditorWindow editor = new EditorWindow(cropped);
                    editor.Show();
                    editor.Activate();
                }
            };
            snipWin.Show();
            snipWin.Activate();
        }
    }

    internal static class ThemePalette
    {
        public static Color BgBase = Color.FromRgb(0x16, 0x17, 0x1D);
        public static Color BgSurface = Color.FromRgb(0x1E, 0x20, 0x28);
        public static Color BgCard = Color.FromRgb(0x28, 0x2B, 0x36);
        public static Color Accent = Color.FromRgb(0xD8, 0xD2, 0xF8);
        public static Color Accent2 = Color.FromRgb(0x9A, 0xD4, 0xD6);
        public static Color TextPrimary = Color.FromRgb(0xEC, 0xE8, 0xF4);
        public static Color TextMuted = Color.FromRgb(0x9D, 0x9A, 0xB0);
        public static Color TextDark = Color.FromRgb(0x14, 0x15, 0x1B);

        public static void Reload()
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
                    Color c;
                    if (!TryParseHex(v, out c)) continue;

                    if (k == "accent_primary" || k == "accent") Accent = c;
                    else if (k == "accent_secondary" || k == "accent2") Accent2 = c;
                    else if (k == "bg_base") BgBase = c;
                    else if (k == "bg_surface" || k == "surface") BgSurface = c;
                    else if (k == "bg_hover") BgCard = c;
                    else if (k == "text_primary") TextPrimary = c;
                    else if (k == "text_muted") TextMuted = c;
                    else if (k == "text_dark") TextDark = c;
                }
            }
            catch { }
        }

        private static bool TryParseHex(string hex, out Color color)
        {
            color = Colors.Transparent;
            try
            {
                if (!hex.StartsWith("#")) hex = "#" + hex;
                object o = ColorConverter.ConvertFromString(hex);
                if (o is Color) { color = (Color)o; return true; }
            }
            catch { }
            return false;
        }
    }

    internal static class NativeScreen
    {
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;
        private const int SRCCOPY = 0x00CC0020;

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hGDIObj);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
            IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hDC);

        public static Int32Rect GetVirtualScreenBounds()
        {
            return new Int32Rect(
                GetSystemMetrics(SM_XVIRTUALSCREEN),
                GetSystemMetrics(SM_YVIRTUALSCREEN),
                GetSystemMetrics(SM_CXVIRTUALSCREEN),
                GetSystemMetrics(SM_CYVIRTUALSCREEN));
        }

        public static BitmapSource CaptureRegion(int x, int y, int w, int h)
        {
            if (w <= 0 || h <= 0) return null;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = CreateCompatibleBitmap(screenDc, w, h);
            IntPtr oldObj = SelectObject(memDc, hBmp);
            try
            {
                BitBlt(memDc, 0, 0, w, h, screenDc, x, y, SRCCOPY);
                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch
            {
                return null;
            }
            finally
            {
                SelectObject(memDc, oldObj);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    // ==================== PHASE 1: FULLSCREEN REGION SNIP OVERLAY ====================
    public class SnipOverlayWindow : Window
    {
        public Action<BitmapSource> OnRegionSelected;

        private readonly BitmapSource _fullCapture;
        private readonly Int32Rect _physBounds;

        private Canvas _overlayCanvas;
        private System.Windows.Shapes.Path _dimPath;
        private Rectangle _selRect;
        private Border _sizeBadge;
        private TextBlock _sizeText;

        private bool _isDragging = false;
        private Point _startDip;
        private Point _curDip;

        public SnipOverlayWindow(BitmapSource fullCapture, Int32Rect physBounds)
        {
            ThemePalette.Reload();
            _fullCapture = fullCapture;
            _physBounds = physBounds;

            Title = "NoctaliaShot Snip";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            Background = Brushes.Black;

            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            BuildUi();

            KeyDown += OnSnipKeyDown;
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            MouseRightButtonDown += delegate { Close(); };
        }

        private void BuildUi()
        {
            Grid root = new Grid();

            Image bg = new Image
            {
                Source = _fullCapture,
                Stretch = Stretch.Fill
            };
            root.Children.Add(bg);

            _overlayCanvas = new Canvas();

            _dimPath = new System.Windows.Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(128, 10, 11, 16))
            };
            UpdateDimGeometry(new Rect(0, 0, 0, 0));
            _overlayCanvas.Children.Add(_dimPath);

            _selRect = new Rectangle
            {
                Stroke = new SolidColorBrush(ThemePalette.Accent),
                StrokeThickness = 2,
                Visibility = Visibility.Collapsed
            };
            _overlayCanvas.Children.Add(_selRect);

            _sizeText = new TextBlock
            {
                Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                FontFamily = new FontFamily("JetBrainsMono NFP, Consolas, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            _sizeBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(228, ThemePalette.BgBase.R, ThemePalette.BgBase.G, ThemePalette.BgBase.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, ThemePalette.Accent.R, ThemePalette.Accent.G, ThemePalette.Accent.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Child = _sizeText,
                Visibility = Visibility.Collapsed
            };
            _overlayCanvas.Children.Add(_sizeBadge);

            // Top center hint pill
            Border hintPill = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(225, ThemePalette.BgBase.R, ThemePalette.BgBase.G, ThemePalette.BgBase.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, ThemePalette.Accent.R, ThemePalette.Accent.G, ThemePalette.Accent.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 6, 14, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 22, 0, 0),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "Drag to capture region   •   F: Fullscreen   •   Esc / Right-click: Cancel",
                    Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                    FontSize = 11.5
                }
            };

            root.Children.Add(_overlayCanvas);
            root.Children.Add(hintPill);
            Content = root;
        }

        private void UpdateDimGeometry(Rect hole)
        {
            double fullW = Width > 0 ? Width : SystemParameters.VirtualScreenWidth;
            double fullH = Height > 0 ? Height : SystemParameters.VirtualScreenHeight;
            GeometryGroup gg = new GeometryGroup();
            gg.FillRule = FillRule.EvenOdd;
            gg.Children.Add(new RectangleGeometry(new Rect(0, 0, fullW, fullH)));
            if (hole.Width > 1 && hole.Height > 1)
            {
                gg.Children.Add(new RectangleGeometry(hole));
            }
            _dimPath.Data = gg;
        }

        private void FinishWithImage(BitmapSource img)
        {
            Hide();
            if (OnRegionSelected != null) OnRegionSelected(img);
            Close();
        }

        private void OnSnipKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
            else if (e.Key == Key.F)
            {
                FinishWithImage(_fullCapture);
            }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                FinishWithImage(_fullCapture);
                return;
            }
            _isDragging = true;
            _startDip = e.GetPosition(_overlayCanvas);
            _curDip = _startDip;
            CaptureMouse();
            _selRect.Visibility = Visibility.Visible;
            _sizeBadge.Visibility = Visibility.Visible;
            UpdateSelectionVisual();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            _curDip = e.GetPosition(_overlayCanvas);
            UpdateSelectionVisual();
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ReleaseMouseCapture();
            _curDip = e.GetPosition(_overlayCanvas);

            Rect r = GetDipSelectionRect();
            if (r.Width < 8 || r.Height < 8)
            {
                _selRect.Visibility = Visibility.Collapsed;
                _sizeBadge.Visibility = Visibility.Collapsed;
                UpdateDimGeometry(new Rect(0, 0, 0, 0));
                return;
            }

            double scaleX = (double)_fullCapture.PixelWidth / Math.Max(1.0, ActualWidth);
            double scaleY = (double)_fullCapture.PixelHeight / Math.Max(1.0, ActualHeight);

            int px = Math.Max(0, Math.Min(_fullCapture.PixelWidth - 1, (int)Math.Round(r.X * scaleX)));
            int py = Math.Max(0, Math.Min(_fullCapture.PixelHeight - 1, (int)Math.Round(r.Y * scaleY)));
            int pw = Math.Max(1, Math.Min(_fullCapture.PixelWidth - px, (int)Math.Round(r.Width * scaleX)));
            int ph = Math.Max(1, Math.Min(_fullCapture.PixelHeight - py, (int)Math.Round(r.Height * scaleY)));

            CroppedBitmap cropped = new CroppedBitmap(_fullCapture, new Int32Rect(px, py, pw, ph));
            cropped.Freeze();

            FinishWithImage(cropped);
        }

        private Rect GetDipSelectionRect()
        {
            double x = Math.Min(_startDip.X, _curDip.X);
            double y = Math.Min(_startDip.Y, _curDip.Y);
            double w = Math.Abs(_curDip.X - _startDip.X);
            double h = Math.Abs(_curDip.Y - _startDip.Y);
            return new Rect(x, y, w, h);
        }

        private void UpdateSelectionVisual()
        {
            Rect r = GetDipSelectionRect();
            UpdateDimGeometry(r);
            Canvas.SetLeft(_selRect, r.X);
            Canvas.SetTop(_selRect, r.Y);
            _selRect.Width = r.Width;
            _selRect.Height = r.Height;

            double scaleX = (double)_fullCapture.PixelWidth / Math.Max(1.0, ActualWidth);
            double scaleY = (double)_fullCapture.PixelHeight / Math.Max(1.0, ActualHeight);
            int pw = (int)Math.Round(r.Width * scaleX);
            int ph = (int)Math.Round(r.Height * scaleY);
            _sizeText.Text = pw.ToString() + " × " + ph.ToString();

            double bx = r.X;
            double by = r.Y - 30;
            if (by < 8) by = r.Bottom + 8;
            Canvas.SetLeft(_sizeBadge, bx);
            Canvas.SetTop(_sizeBadge, by);
        }
    }

    // ==================== PHASE 2: SATTY-STYLE ANNOTATION STUDIO ====================
    public class EditorWindow : Window
    {
        private BitmapSource _sourceImage;

        // Tool state
        private ShotTool _activeTool = ShotTool.Arrow;
        private Color _activeColor = Color.FromRgb(0xFF, 0x24, 0x24);
        private double _strokeSize = 5.0;
        private double _textSize = 20.0;
        private bool _fillShapes = false;
        private bool _sidebarVisible = true;

        private readonly Color[] _extraColors = new Color[]
        {
            Color.FromRgb(0xE8, 0xA8, 0x18), // Amber
            Color.FromRgb(0xFF, 0xFF, 0xFF), // White
            Color.FromRgb(0x00, 0xE5, 0xFF), // Cyan
            Color.FromRgb(0xFF, 0x4D, 0xD2), // Pink
            Color.FromRgb(0x14, 0x15, 0x1B)  // Black
        };
        private int _extraColorIdx = 0;

        // UI refs
        private Border _sidebarPanel;
        private ColumnDefinition _sidebarCol;
        private ColumnDefinition _sidebarGapCol;
        private Button _toggleSidebarBtn;
        private Button _cropTopBtn;

        private Dictionary<ShotTool, Button> _toolButtons = new Dictionary<ShotTool, Button>();
        private List<Border> _colorSwatches = new List<Border>();
        private Border _extraSwatch;
        private TextBlock _strokeValText;
        private TextBlock _textValText;
        private Border _fillToggleTrack;
        private Border _fillToggleKnob;
        private TextBlock _toastText;
        private Border _toastPill;

        // Drawing canvas
        private Grid _stageContainer;
        private Image _canvasImage;
        private Canvas _drawCanvas;

        private Stack<UIElement> _undoStack = new Stack<UIElement>();
        private Stack<UIElement> _redoStack = new Stack<UIElement>();

        private bool _isDrawing = false;
        private Point _drawStart;
        private UIElement _activeElement;
        private Polyline _activePolyline;
        private Rectangle _activeCropRect;
        private TextBox _activeTextBox;

        public EditorWindow(BitmapSource image)
        {
            ThemePalette.Reload();
            _sourceImage = image;

            Title = "NoctaliaShot Studio";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;

            double maxW = SystemParameters.WorkArea.Width * 0.86;
            double maxH = SystemParameters.WorkArea.Height * 0.84;
            double desiredW = Math.Max(780, Math.Min(maxW, image.PixelWidth + 260));
            double desiredH = Math.Max(460, Math.Min(maxH, image.PixelHeight + 110));
            Width = desiredW;
            Height = desiredH;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            BuildUi();
            PreviewKeyDown += OnEditorKeyDown;
        }

        private void BuildUi()
        {
            Border root = new Border
            {
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(245, ThemePalette.BgBase.R, ThemePalette.BgBase.G, ThemePalette.BgBase.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12)
            };

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ---- Row 0: Top Toolbar (Draggable) ----
            Grid topBar = new Grid { Background = Brushes.Transparent };
            topBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left && e.OriginalSource == topBar) DragMove();
            };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _toggleSidebarBtn = CreateTopBtn("\uf0db", "Toggle Tools Panel", true);
            _toggleSidebarBtn.Click += delegate { ToggleSidebar(); };

            _cropTopBtn = CreateTopBtn("\uf125", "Crop Image", false);
            _cropTopBtn.Click += delegate { SelectTool(ShotTool.Crop); };

            Button newSnipBtn = CreateTopBtn("\uf030", "New Screenshot", false);
            newSnipBtn.Click += delegate
            {
                Hide();
                Program.StartSnipFlow();
                Close();
            };

            Button clearBtn = CreateTopBtn("\uf1f8", "Clear Annotations", false);
            clearBtn.Click += delegate { ClearAllAnnotations(); };

            Button undoBtn = CreateTopBtn("\uf0e2", "Undo (Ctrl+Z)", false);
            undoBtn.Click += delegate { Undo(); };

            Button redoBtn = CreateTopBtn("\uf01e", "Redo (Ctrl+Y)", false);
            redoBtn.Click += delegate { Redo(); };

            leftBar.Children.Add(_toggleSidebarBtn);
            leftBar.Children.Add(_cropTopBtn);
            leftBar.Children.Add(MakeSpacer(6));
            leftBar.Children.Add(newSnipBtn);
            leftBar.Children.Add(clearBtn);
            leftBar.Children.Add(MakeSpacer(8));
            leftBar.Children.Add(undoBtn);
            leftBar.Children.Add(redoBtn);
            Grid.SetColumn(leftBar, 0);
            topBar.Children.Add(leftBar);

            // Center drag handle + toast pill
            Grid centerDrag = new Grid { Background = Brushes.Transparent };
            centerDrag.MouseLeftButtonDown += delegate { try { DragMove(); } catch { } };
            _toastText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(ThemePalette.TextDark),
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold
            };
            _toastPill = new Border
            {
                Background = new SolidColorBrush(ThemePalette.Accent),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 4, 12, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = _toastText
            };
            centerDrag.Children.Add(_toastPill);
            Grid.SetColumn(centerDrag, 1);
            topBar.Children.Add(centerDrag);

            // Right actions: Copy, Save, Close
            StackPanel rightBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Button copyBtn = CreateTopBtn("\uf0c5", "Copy to Clipboard (Ctrl+C)", false);
            copyBtn.Click += delegate { CopyAnnotatedToClipboard(); };

            Button saveBtn = CreateTopBtn("\uf0c7", "Save PNG (Ctrl+S)", true);
            saveBtn.Click += delegate { SaveAnnotatedPng(); };

            Button closeBtn = CreateTopBtn("\uf00d", "Close (Esc)", false);
            closeBtn.Click += delegate { Close(); };

            rightBar.Children.Add(copyBtn);
            rightBar.Children.Add(MakeSpacer(6));
            rightBar.Children.Add(saveBtn);
            rightBar.Children.Add(MakeSpacer(6));
            rightBar.Children.Add(closeBtn);
            Grid.SetColumn(rightBar, 2);
            topBar.Children.Add(rightBar);

            Grid.SetRow(topBar, 0);
            layout.Children.Add(topBar);

            // ---- Row 2: Main Body (Left Sidebar + Center Canvas) ----
            Grid body = new Grid();
            _sidebarCol = new ColumnDefinition { Width = new GridLength(178) };
            _sidebarGapCol = new ColumnDefinition { Width = new GridLength(12) };
            body.ColumnDefinitions.Add(_sidebarCol);
            body.ColumnDefinitions.Add(_sidebarGapCol);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _sidebarPanel = BuildSidebar();
            Grid.SetColumn(_sidebarPanel, 0);
            body.Children.Add(_sidebarPanel);

            // Center Canvas Stage
            Border stageFrame = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(140, 10, 11, 16)),
                Padding = new Thickness(12),
                ClipToBounds = true
            };

            Viewbox vb = new Viewbox
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _stageContainer = new Grid
            {
                Width = _sourceImage.PixelWidth,
                Height = _sourceImage.PixelHeight,
                ClipToBounds = true
            };

            _canvasImage = new Image
            {
                Source = _sourceImage,
                Width = _sourceImage.PixelWidth,
                Height = _sourceImage.PixelHeight,
                Stretch = Stretch.Fill
            };
            RenderOptions.SetBitmapScalingMode(_canvasImage, BitmapScalingMode.HighQuality);

            _drawCanvas = new Canvas
            {
                Width = _sourceImage.PixelWidth,
                Height = _sourceImage.PixelHeight,
                Background = Brushes.Transparent,
                Cursor = Cursors.Cross
            };
            _drawCanvas.MouseLeftButtonDown += OnCanvasMouseDown;
            _drawCanvas.MouseMove += OnCanvasMouseMove;
            _drawCanvas.MouseLeftButtonUp += OnCanvasMouseUp;

            _stageContainer.Children.Add(_canvasImage);
            _stageContainer.Children.Add(_drawCanvas);
            vb.Child = _stageContainer;
            stageFrame.Child = vb;

            Grid.SetColumn(stageFrame, 2);
            body.Children.Add(stageFrame);

            Grid.SetRow(body, 2);
            layout.Children.Add(body);

            root.Child = layout;
            Content = root;

            SelectTool(ShotTool.Arrow);
        }

        private Border BuildSidebar()
        {
            Border panel = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(225, ThemePalette.BgSurface.R, ThemePalette.BgSurface.G, ThemePalette.BgSurface.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 12, 12, 12)
            };

            StackPanel sp = new StackPanel();

            // Section: Tools (4x2 Grid matching reference)
            sp.Children.Add(MakeSectionLabel("Tools"));
            Grid toolsGrid = new Grid { Margin = new Thickness(0, 6, 0, 14) };
            for (int c = 0; c < 4; c++) toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });

            AddToolGridBtn(toolsGrid, 0, 0, ShotTool.Select, "\uf245", "Select");
            AddToolGridBtn(toolsGrid, 0, 1, ShotTool.Brush, "\uf1fc", "Freehand Brush");
            AddToolGridBtn(toolsGrid, 0, 2, ShotTool.Text, "T", "Text Annotation");
            AddToolGridBtn(toolsGrid, 0, 3, ShotTool.Rectangle, "\uf096", "Rectangle");
            AddToolGridBtn(toolsGrid, 2, 0, ShotTool.Ellipse, "\uf10c", "Circle / Ellipse");
            AddToolGridBtn(toolsGrid, 2, 1, ShotTool.Arrow, "\u2197", "Arrow");
            AddToolGridBtn(toolsGrid, 2, 2, ShotTool.Blur, "\uf00a", "Pixelate / Blur");
            AddToolGridBtn(toolsGrid, 2, 3, ShotTool.Highlighter, "\uf591", "Highlighter");
            sp.Children.Add(toolsGrid);

            // Section: Colour
            sp.Children.Add(MakeSectionLabel("Colour"));
            Grid colorGrid = new Grid { Margin = new Thickness(0, 6, 0, 14) };
            for (int c = 0; c < 4; c++) colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddColorSwatch(colorGrid, 0, Color.FromRgb(0xFF, 0x24, 0x24), false);
            AddColorSwatch(colorGrid, 1, Color.FromRgb(0x1E, 0xE8, 0x32), false);
            AddColorSwatch(colorGrid, 2, Color.FromRgb(0x1C, 0x45, 0xFF), false);
            _extraSwatch = AddColorSwatch(colorGrid, 3, _extraColors[0], true);
            sp.Children.Add(colorGrid);

            // Section: Stroke size
            sp.Children.Add(MakeSectionLabel("Stroke size"));
            sp.Children.Add(BuildStepper(
                delegate { _strokeSize = Math.Max(1, _strokeSize - 1); _strokeValText.Text = ((int)_strokeSize).ToString(); },
                delegate { _strokeSize = Math.Min(32, _strokeSize + 1); _strokeValText.Text = ((int)_strokeSize).ToString(); },
                "5", out _strokeValText));

            // Section: Text size
            sp.Children.Add(MakeSectionLabel("Text size"));
            sp.Children.Add(BuildStepper(
                delegate { _textSize = Math.Max(10, _textSize - 2); _textValText.Text = ((int)_textSize).ToString(); },
                delegate { _textSize = Math.Min(72, _textSize + 2); _textValText.Text = ((int)_textSize).ToString(); },
                "20", out _textValText));

            // Section: Fill shapes toggle
            Grid fillRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            fillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock fillLbl = new TextBlock
            {
                Text = "Fill shapes",
                Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(fillLbl, 0);
            fillRow.Children.Add(fillLbl);

            _fillToggleTrack = new Border
            {
                Width = 38,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                Cursor = Cursors.Hand,
                Padding = new Thickness(2)
            };
            _fillToggleKnob = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(ThemePalette.TextPrimary),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _fillToggleTrack.Child = _fillToggleKnob;
            _fillToggleTrack.MouseLeftButtonDown += delegate { ToggleFillShapes(); };
            Grid.SetColumn(_fillToggleTrack, 1);
            fillRow.Children.Add(_fillToggleTrack);

            sp.Children.Add(fillRow);

            panel.Child = sp;
            return panel;
        }

        private TextBlock MakeSectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(ThemePalette.TextMuted),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
        }

        private UIElement MakeSpacer(double w)
        {
            return new Border { Width = w };
        }

        private Grid BuildStepper(Action onMinus, Action onPlus, string initVal, out TextBlock valText)
        {
            Grid g = new Grid { Margin = new Thickness(0, 6, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

            Button minus = CreateCircleBtn("-", onMinus);
            Button plus = CreateCircleBtn("+", onPlus);
            valText = new TextBlock
            {
                Text = initVal,
                Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(minus, 0);
            Grid.SetColumn(valText, 1);
            Grid.SetColumn(plus, 2);
            g.Children.Add(minus);
            g.Children.Add(valText);
            g.Children.Add(plus);
            return g;
        }

        private Button CreateCircleBtn(string label, Action onClick)
        {
            Button btn = new Button
            {
                Width = 28,
                Height = 28,
                Cursor = Cursors.Hand,
                Focusable = false,
                Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = label,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Template = MakeRoundedBtnTemplate(14, Color.FromArgb(80, 255, 255, 255));
            btn.Click += delegate { onClick(); };
            return btn;
        }

        private Button CreateTopBtn(string glyph, string tooltip, bool accentFilled)
        {
            Button btn = new Button
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(2, 0, 2, 0),
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = false,
                BorderThickness = new Thickness(0),
                Background = accentFilled
                    ? new SolidColorBrush(ThemePalette.Accent)
                    : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI Symbol"),
                    FontSize = 13,
                    Foreground = accentFilled
                        ? new SolidColorBrush(ThemePalette.TextDark)
                        : new SolidColorBrush(ThemePalette.TextPrimary),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Template = MakeRoundedBtnTemplate(9, accentFilled
                ? Color.FromArgb(230, ThemePalette.Accent.R, ThemePalette.Accent.G, ThemePalette.Accent.B)
                : Color.FromArgb(65, 255, 255, 255));
            return btn;
        }

        private void AddToolGridBtn(Grid grid, int row, int col, ShotTool tool, string glyph, string tooltip)
        {
            Button btn = new Button
            {
                Margin = new Thickness(2),
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = false,
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI Symbol, Segoe UI"),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(ThemePalette.TextPrimary),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Template = MakeRoundedBtnTemplate(10, Color.FromArgb(72, 255, 255, 255));
            btn.Click += delegate { SelectTool(tool); };
            Grid.SetRow(btn, row);
            Grid.SetColumn(btn, col);
            grid.Children.Add(btn);
            _toolButtons[tool] = btn;
        }

        private Border AddColorSwatch(Grid grid, int col, Color c, bool isExtraCycle)
        {
            Border b = new Border
            {
                Height = 22,
                Margin = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(c),
                BorderBrush = (c == _activeColor) ? Brushes.White : Brushes.Transparent,
                BorderThickness = new Thickness(2),
                Cursor = Cursors.Hand,
                Tag = c
            };
            if (isExtraCycle)
            {
                b.ToolTip = "Click to cycle extra colors";
                b.Child = new TextBlock
                {
                    Text = "\uf53f",
                    FontFamily = new FontFamily("JetBrainsMono NFP"),
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            b.MouseLeftButtonDown += delegate
            {
                if (isExtraCycle)
                {
                    if (_activeColor == (Color)b.Tag)
                    {
                        _extraColorIdx = (_extraColorIdx + 1) % _extraColors.Length;
                    }
                    Color nextC = _extraColors[_extraColorIdx];
                    b.Tag = nextC;
                    b.Background = new SolidColorBrush(nextC);
                    SetActiveColor(nextC, b);
                }
                else
                {
                    SetActiveColor(c, b);
                }
            };
            Grid.SetColumn(b, col);
            grid.Children.Add(b);
            _colorSwatches.Add(b);
            return b;
        }

        private void SetActiveColor(Color c, Border selectedSwatch)
        {
            _activeColor = c;
            foreach (Border sw in _colorSwatches)
            {
                sw.BorderBrush = (sw == selectedSwatch) ? Brushes.White : Brushes.Transparent;
            }
        }

        private ControlTemplate MakeRoundedBtnTemplate(double radius, Color hoverColor)
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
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

        private void SelectTool(ShotTool tool)
        {
            CommitActiveTextBox();
            _activeTool = tool;

            foreach (KeyValuePair<ShotTool, Button> kv in _toolButtons)
            {
                bool active = (kv.Key == tool);
                kv.Value.Background = active
                    ? new SolidColorBrush(ThemePalette.Accent)
                    : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                TextBlock tb = kv.Value.Content as TextBlock;
                if (tb != null)
                {
                    tb.Foreground = active
                        ? new SolidColorBrush(ThemePalette.TextDark)
                        : new SolidColorBrush(ThemePalette.TextPrimary);
                }
            }

            if (_cropTopBtn != null)
            {
                bool isCrop = (tool == ShotTool.Crop);
                _cropTopBtn.Background = isCrop
                    ? new SolidColorBrush(ThemePalette.Accent)
                    : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
                TextBlock tb = _cropTopBtn.Content as TextBlock;
                if (tb != null) tb.Foreground = isCrop ? new SolidColorBrush(ThemePalette.TextDark) : new SolidColorBrush(ThemePalette.TextPrimary);
            }

            if (_drawCanvas != null)
            {
                if (tool == ShotTool.Select) _drawCanvas.Cursor = Cursors.Arrow;
                else if (tool == ShotTool.Text) _drawCanvas.Cursor = Cursors.IBeam;
                else _drawCanvas.Cursor = Cursors.Cross;
            }
        }

        private void ToggleSidebar()
        {
            _sidebarVisible = !_sidebarVisible;
            _sidebarPanel.Visibility = _sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
            _sidebarCol.Width = _sidebarVisible ? new GridLength(178) : new GridLength(0);
            _sidebarGapCol.Width = _sidebarVisible ? new GridLength(12) : new GridLength(0);
        }

        private void ToggleFillShapes()
        {
            _fillShapes = !_fillShapes;
            _fillToggleTrack.Background = _fillShapes
                ? new SolidColorBrush(ThemePalette.Accent)
                : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            _fillToggleKnob.HorizontalAlignment = _fillShapes ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _fillToggleKnob.Background = _fillShapes
                ? new SolidColorBrush(ThemePalette.TextDark)
                : new SolidColorBrush(ThemePalette.TextPrimary);
        }

        // ---- Annotation Drawing Engine ----
        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            CommitActiveTextBox();
            if (_activeTool == ShotTool.Select) return;

            Point pt = e.GetPosition(_drawCanvas);

            if (_activeTool == ShotTool.Text)
            {
                SpawnTextBox(pt);
                return;
            }

            _isDrawing = true;
            _drawStart = pt;
            _drawCanvas.CaptureMouse();

            if (_activeTool == ShotTool.Brush || _activeTool == ShotTool.Highlighter)
            {
                bool hi = (_activeTool == ShotTool.Highlighter);
                Color col = hi ? Color.FromArgb(115, _activeColor.R, _activeColor.G, _activeColor.B) : _activeColor;
                _activePolyline = new Polyline
                {
                    Stroke = new SolidColorBrush(col),
                    StrokeThickness = hi ? Math.Max(14, _strokeSize * 3.5) : _strokeSize,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                _activePolyline.Points.Add(pt);
                _activeElement = _activePolyline;
                _drawCanvas.Children.Add(_activePolyline);
            }
            else if (_activeTool == ShotTool.Rectangle)
            {
                Rectangle rect = new Rectangle
                {
                    Stroke = new SolidColorBrush(_activeColor),
                    StrokeThickness = _strokeSize,
                    Fill = _fillShapes ? new SolidColorBrush(Color.FromArgb(165, _activeColor.R, _activeColor.G, _activeColor.B)) : Brushes.Transparent,
                    RadiusX = 3,
                    RadiusY = 3
                };
                Canvas.SetLeft(rect, pt.X);
                Canvas.SetTop(rect, pt.Y);
                _activeElement = rect;
                _drawCanvas.Children.Add(rect);
            }
            else if (_activeTool == ShotTool.Ellipse)
            {
                Ellipse el = new Ellipse
                {
                    Stroke = new SolidColorBrush(_activeColor),
                    StrokeThickness = _strokeSize,
                    Fill = _fillShapes ? new SolidColorBrush(Color.FromArgb(165, _activeColor.R, _activeColor.G, _activeColor.B)) : Brushes.Transparent
                };
                Canvas.SetLeft(el, pt.X);
                Canvas.SetTop(el, pt.Y);
                _activeElement = el;
                _drawCanvas.Children.Add(el);
            }
            else if (_activeTool == ShotTool.Arrow)
            {
                System.Windows.Shapes.Path arrow = new System.Windows.Shapes.Path
                {
                    Stroke = new SolidColorBrush(_activeColor),
                    Fill = new SolidColorBrush(_activeColor),
                    StrokeThickness = _strokeSize,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                _activeElement = arrow;
                _drawCanvas.Children.Add(arrow);
            }
            else if (_activeTool == ShotTool.Blur || _activeTool == ShotTool.Crop)
            {
                _activeCropRect = new Rectangle
                {
                    Stroke = new SolidColorBrush(_activeTool == ShotTool.Crop ? ThemePalette.Accent : Colors.White),
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255))
                };
                Canvas.SetLeft(_activeCropRect, pt.X);
                Canvas.SetTop(_activeCropRect, pt.Y);
                _activeElement = _activeCropRect;
                _drawCanvas.Children.Add(_activeCropRect);
            }
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDrawing || _activeElement == null) return;
            Point cur = e.GetPosition(_drawCanvas);
            cur.X = Math.Max(0, Math.Min(_drawCanvas.Width, cur.X));
            cur.Y = Math.Max(0, Math.Min(_drawCanvas.Height, cur.Y));

            if (_activeTool == ShotTool.Brush || _activeTool == ShotTool.Highlighter)
            {
                _activePolyline.Points.Add(cur);
            }
            else if (_activeTool == ShotTool.Rectangle || _activeTool == ShotTool.Ellipse || _activeTool == ShotTool.Blur || _activeTool == ShotTool.Crop)
            {
                FrameworkElement fe = (FrameworkElement)_activeElement;
                double x = Math.Min(_drawStart.X, cur.X);
                double y = Math.Min(_drawStart.Y, cur.Y);
                double w = Math.Abs(cur.X - _drawStart.X);
                double h = Math.Abs(cur.Y - _drawStart.Y);
                Canvas.SetLeft(fe, x);
                Canvas.SetTop(fe, y);
                fe.Width = w;
                fe.Height = h;
            }
            else if (_activeTool == ShotTool.Arrow)
            {
                System.Windows.Shapes.Path p = (System.Windows.Shapes.Path)_activeElement;
                p.Data = BuildArrowGeometry(_drawStart, cur, Math.Max(12, _strokeSize * 3.4));
            }
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDrawing) return;
            _isDrawing = false;
            _drawCanvas.ReleaseMouseCapture();

            if (_activeElement == null) return;

            if (_activeTool == ShotTool.Crop && _activeCropRect != null)
            {
                double x = Canvas.GetLeft(_activeCropRect);
                double y = Canvas.GetTop(_activeCropRect);
                double w = _activeCropRect.Width;
                double h = _activeCropRect.Height;
                _drawCanvas.Children.Remove(_activeCropRect);
                _activeCropRect = null;
                _activeElement = null;
                if (w >= 12 && h >= 12)
                {
                    ApplyCrop(new Int32Rect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h)));
                }
                SelectTool(ShotTool.Arrow);
                return;
            }

            if (_activeTool == ShotTool.Blur && _activeCropRect != null)
            {
                double x = Canvas.GetLeft(_activeCropRect);
                double y = Canvas.GetTop(_activeCropRect);
                double w = _activeCropRect.Width;
                double h = _activeCropRect.Height;
                _drawCanvas.Children.Remove(_activeCropRect);
                _activeCropRect = null;
                _activeElement = null;

                if (w >= 8 && h >= 8)
                {
                    Image mosaic = CreatePixelatedOverlay(new Int32Rect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h)));
                    if (mosaic != null)
                    {
                        Canvas.SetLeft(mosaic, x);
                        Canvas.SetTop(mosaic, y);
                        _drawCanvas.Children.Add(mosaic);
                        PushUndo(mosaic);
                    }
                }
                return;
            }

            PushUndo(_activeElement);
            _activeElement = null;
            _activePolyline = null;
        }

        private static Geometry BuildArrowGeometry(Point start, Point end, double headLen)
        {
            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 2) return Geometry.Empty;

            double angle = Math.Atan2(dy, dx);
            double headAngle = 0.48; // ~27.5 degrees

            Point p1 = new Point(
                end.X - headLen * Math.Cos(angle - headAngle),
                end.Y - headLen * Math.Sin(angle - headAngle));
            Point p2 = new Point(
                end.X - headLen * Math.Cos(angle + headAngle),
                end.Y - headLen * Math.Sin(angle + headAngle));

            StreamGeometry sg = new StreamGeometry();
            using (StreamGeometryContext ctx = sg.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.LineTo(end, true, true);
                ctx.BeginFigure(end, true, true);
                ctx.LineTo(p1, true, true);
                ctx.LineTo(p2, true, true);
            }
            sg.Freeze();
            return sg;
        }

        private Image CreatePixelatedOverlay(Int32Rect rect)
        {
            try
            {
                int rx = Math.Max(0, Math.Min(_sourceImage.PixelWidth - 1, rect.X));
                int ry = Math.Max(0, Math.Min(_sourceImage.PixelHeight - 1, rect.Y));
                int rw = Math.Max(1, Math.Min(_sourceImage.PixelWidth - rx, rect.Width));
                int rh = Math.Max(1, Math.Min(_sourceImage.PixelHeight - ry, rect.Height));

                CroppedBitmap crop = new CroppedBitmap(_sourceImage, new Int32Rect(rx, ry, rw, rh));
                FormatConvertedBitmap bgra = new FormatConvertedBitmap(crop, PixelFormats.Bgra32, null, 0);
                int stride = rw * 4;
                byte[] pixels = new byte[stride * rh];
                bgra.CopyPixels(pixels, stride, 0);

                int block = Math.Max(8, (int)_strokeSize * 3);
                for (int by = 0; by < rh; by += block)
                {
                    for (int bx = 0; bx < rw; bx += block)
                    {
                        int bSum = 0, gSum = 0, rSum = 0, cnt = 0;
                        int maxY = Math.Min(rh, by + block);
                        int maxX = Math.Min(rw, bx + block);
                        for (int y = by; y < maxY; y++)
                        {
                            int rowOff = y * stride;
                            for (int x = bx; x < maxX; x++)
                            {
                                int idx = rowOff + x * 4;
                                bSum += pixels[idx];
                                gSum += pixels[idx + 1];
                                rSum += pixels[idx + 2];
                                cnt++;
                            }
                        }
                        if (cnt == 0) continue;
                        byte ab = (byte)(bSum / cnt);
                        byte ag = (byte)(gSum / cnt);
                        byte ar = (byte)(rSum / cnt);
                        for (int y = by; y < maxY; y++)
                        {
                            int rowOff = y * stride;
                            for (int x = bx; x < maxX; x++)
                            {
                                int idx = rowOff + x * 4;
                                pixels[idx] = ab;
                                pixels[idx + 1] = ag;
                                pixels[idx + 2] = ar;
                                pixels[idx + 3] = 255;
                            }
                        }
                    }
                }

                BitmapSource mosaicBmp = BitmapSource.Create(rw, rh, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
                mosaicBmp.Freeze();
                return new Image { Source = mosaicBmp, Width = rw, Height = rh, Stretch = Stretch.Fill };
            }
            catch { return null; }
        }

        private void SpawnTextBox(Point pt)
        {
            TextBox tb = new TextBox
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = _textSize,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(_activeColor),
                Background = new SolidColorBrush(Color.FromArgb(110, 16, 17, 24)),
                BorderBrush = new SolidColorBrush(ThemePalette.Accent),
                BorderThickness = new Thickness(1),
                CaretBrush = new SolidColorBrush(_activeColor),
                Padding = new Thickness(4, 2, 4, 2),
                MinWidth = 40,
                AcceptsReturn = false
            };
            Canvas.SetLeft(tb, pt.X);
            Canvas.SetTop(tb, pt.Y - _textSize * 0.6);
            _drawCanvas.Children.Add(tb);
            _activeTextBox = tb;

            tb.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Enter || ke.Key == Key.Escape)
                {
                    ke.Handled = true;
                    CommitActiveTextBox();
                }
            };
            tb.LostFocus += delegate { CommitActiveTextBox(); };
            Dispatcher.BeginInvoke(new Action(delegate { tb.Focus(); }));
        }

        private void CommitActiveTextBox()
        {
            if (_activeTextBox == null) return;
            TextBox tb = _activeTextBox;
            _activeTextBox = null;

            string text = (tb.Text ?? "").Trim();
            double left = Canvas.GetLeft(tb);
            double top = Canvas.GetTop(tb);
            _drawCanvas.Children.Remove(tb);

            if (string.IsNullOrEmpty(text)) return;

            TextBlock rendered = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = tb.FontSize,
                FontWeight = FontWeights.Bold,
                Foreground = tb.Foreground,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.85 }
            };
            Canvas.SetLeft(rendered, left + 4);
            Canvas.SetTop(rendered, top + 2);
            _drawCanvas.Children.Add(rendered);
            PushUndo(rendered);
        }

        private void ApplyCrop(Int32Rect rect)
        {
            // Render current annotated state first, then crop to selection
            BitmapSource flattened = RenderAnnotatedBitmap();
            if (flattened == null) return;

            int x = Math.Max(0, Math.Min(flattened.PixelWidth - 1, rect.X));
            int y = Math.Max(0, Math.Min(flattened.PixelHeight - 1, rect.Y));
            int w = Math.Max(1, Math.Min(flattened.PixelWidth - x, rect.Width));
            int h = Math.Max(1, Math.Min(flattened.PixelHeight - y, rect.Height));

            CroppedBitmap cropped = new CroppedBitmap(flattened, new Int32Rect(x, y, w, h));
            cropped.Freeze();

            _sourceImage = cropped;
            _drawCanvas.Children.Clear();
            _undoStack.Clear();
            _redoStack.Clear();

            _stageContainer.Width = cropped.PixelWidth;
            _stageContainer.Height = cropped.PixelHeight;
            _canvasImage.Source = cropped;
            _canvasImage.Width = cropped.PixelWidth;
            _canvasImage.Height = cropped.PixelHeight;
            _drawCanvas.Width = cropped.PixelWidth;
            _drawCanvas.Height = cropped.PixelHeight;
            ShowToast("Cropped " + w + " × " + h);
        }

        private void PushUndo(UIElement el)
        {
            _undoStack.Push(el);
            _redoStack.Clear();
        }

        private void Undo()
        {
            CommitActiveTextBox();
            if (_undoStack.Count == 0) return;
            UIElement el = _undoStack.Pop();
            _drawCanvas.Children.Remove(el);
            _redoStack.Push(el);
        }

        private void Redo()
        {
            CommitActiveTextBox();
            if (_redoStack.Count == 0) return;
            UIElement el = _redoStack.Pop();
            _drawCanvas.Children.Add(el);
            _undoStack.Push(el);
        }

        private void ClearAllAnnotations()
        {
            CommitActiveTextBox();
            _drawCanvas.Children.Clear();
            _undoStack.Clear();
            _redoStack.Clear();
            ShowToast("Cleared");
        }

        // ---- 1:1 Native Resolution Export (Copy & Save) ----
        private BitmapSource RenderAnnotatedBitmap()
        {
            CommitActiveTextBox();
            int w = _sourceImage.PixelWidth;
            int h = _sourceImage.PixelHeight;
            if (w <= 0 || h <= 0) return null;

            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                VisualBrush vb = new VisualBrush(_stageContainer);
                dc.DrawRectangle(vb, null, new Rect(0, 0, w, h));
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        private void CopyAnnotatedToClipboard()
        {
            try
            {
                BitmapSource bmp = RenderAnnotatedBitmap();
                if (bmp != null)
                {
                    Clipboard.SetImage(bmp);
                    ShowToast("Copied to clipboard!");
                }
            }
            catch { ShowToast("Copy failed"); }
        }

        private void SaveAnnotatedPng()
        {
            try
            {
                BitmapSource bmp = RenderAnnotatedBitmap();
                if (bmp == null) return;

                string picsDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    "Screenshots");
                if (!Directory.Exists(picsDir)) Directory.CreateDirectory(picsDir);

                string fileName = "NoctaliaShot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                string fullPath = System.IO.Path.Combine(picsDir, fileName);

                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (FileStream fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write))
                {
                    enc.Save(fs);
                }
                Clipboard.SetImage(bmp);
                ShowToast("Saved → Pictures\\Screenshots\\" + fileName);
            }
            catch { ShowToast("Save failed"); }
        }

        private DispatcherTimer _toastTimer;
        private void ShowToast(string msg)
        {
            _toastText.Text = msg;
            _toastPill.Visibility = Visibility.Visible;
            if (_toastTimer != null) _toastTimer.Stop();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastPill.Visibility = Visibility.Collapsed;
            };
            _toastTimer.Start();
        }

        private void OnEditorKeyDown(object sender, KeyEventArgs e)
        {
            if (_activeTextBox != null) return;

            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.Z) { Undo(); e.Handled = true; }
                else if (e.Key == Key.Y) { Redo(); e.Handled = true; }
                else if (e.Key == Key.C) { CopyAnnotatedToClipboard(); e.Handled = true; }
                else if (e.Key == Key.S) { SaveAnnotatedPng(); e.Handled = true; }
            }
        }
    }
}
