using System;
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
using System.Windows.Threading;
using Microsoft.Win32;

namespace NiriWorkspaceAnimator
{
    public class Program
    {
        private const string PipeName = "NiriWorkspaceAnimator_Pipe_v1";
        private const string MutexName = "Global\\NiriWorkspaceAnimator_Daemon_v1";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            string cmd = (args != null && args.Length > 0) ? string.Join(" ", args).Trim() : "--daemon";

            if (string.Equals(cmd, "--daemon", StringComparison.OrdinalIgnoreCase))
            {
                RunDaemon();
                return;
            }

            // Client mode: send command to resident daemon (auto-start daemon if needed)
            if (!TrySendCommand(cmd, 250))
            {
                StartDaemonProcess();
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(80);
                    if (TrySendCommand(cmd, 300))
                    {
                        return;
                    }
                }
                // Fallback: execute komorebic directly if daemon couldn't be reached
                FallbackDirectSwitch(cmd);
            }
        }

        private static bool TrySendCommand(string command, int timeoutMs)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(timeoutMs);
                    byte[] data = Encoding.UTF8.GetBytes(command + "\n");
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

        private static void StartDaemonProcess()
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo(exePath, "--daemon");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }
        }

        private static void FallbackDirectSwitch(string cmd)
        {
            string[] parts = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && string.Equals(parts[0], "switch", StringComparison.OrdinalIgnoreCase))
            {
                int idx;
                if (int.TryParse(parts[1], out idx))
                {
                    KomorebiHelper.FocusWorkspace(idx);
                }
            }
        }

        private static void RunDaemon()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                // Unlock high-refresh-rate WPF composition (180Hz/240Hz monitors)
                Timeline.DesiredFrameRateProperty.OverrideMetadata(
                    typeof(Timeline),
                    new FrameworkPropertyMetadata { DefaultValue = 240 });

                var controller = new AnimatorController(app.Dispatcher);
                controller.Initialize();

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
                                        string captured = line.Trim();
                                        app.Dispatcher.BeginInvoke(new Action(delegate()
                                        {
                                            controller.HandleCommand(captured);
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

    internal static class NativeWin32
    {
        public const int SM_CXSCREEN = 0;
        public const int SM_CYSCREEN = 1;
        public const int SRCCOPY = 0x00CC0020;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const uint WDA_NONE = 0x00000000;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hGDIObj);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
            IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hDC);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        public static readonly IntPtr HWND_TOP = IntPtr.Zero;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        public static Int32Rect GetActiveMonitorInfo(out IntPtr hMonOut, out bool usedCursorFallback)
        {
            hMonOut = IntPtr.Zero;
            usedCursorFallback = false;
            try
            {
                // Prefer the FOCUSED application window's monitor so switching workspaces while focused
                // on Monitor 1 ALWAYS switches Monitor 1 (even if mouse rests on Monitor 2).
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    var sb = new StringBuilder(64);
                    string cls = (GetClassName(fg, sb, sb.Capacity) > 0) ? sb.ToString() : "";
                    bool isDesktopOrShell =
                        string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);

                    if (!isDesktopOrShell)
                    {
                        hMonOut = MonitorFromWindow(fg, 2);
                    }
                }

                // If desktop / taskbar is focused, use the monitor under the mouse cursor
                if (hMonOut == IntPtr.Zero)
                {
                    usedCursorFallback = true;
                    POINT pt;
                    if (GetCursorPos(out pt))
                    {
                        hMonOut = MonitorFromPoint(pt, 2);
                    }
                }

                if (hMonOut != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (GetMonitorInfo(hMonOut, ref mi))
                    {
                        return new Int32Rect(
                            mi.rcMonitor.Left,
                            mi.rcMonitor.Top,
                            mi.rcMonitor.Right - mi.rcMonitor.Left,
                            mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                    }
                }
            }
            catch { }
            return new Int32Rect(0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));
        }

        public static IntPtr GetWindowMonitor(IntPtr hwnd)
        {
            try { return MonitorFromWindow(hwnd, 2); }
            catch { return IntPtr.Zero; }
        }

        public const int SW_MINIMIZE = 6;
        public const int SW_RESTORE = 9;

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        private static readonly string[] GameClasses = new[]
        {
            "UnityWndClass", "UnrealWindow", "GLFW30", "RiotWindowClass", "WINDOWSCLIENT"
        };

        private static readonly string[] GameExes = new[]
        {
            "zenlesszonezero", "genshinimpact", "starrail", "robloxplayerbeta",
            "riotclientux", "leagueclientux", "valorant-win64-shipping",
            "epicgameslauncher", "battle.net", "hyp", "launcher", "spotifast"
        };

        private static bool IsGameOrLauncherWindow(IntPtr hwnd)
        {
            try
            {
                var sb = new StringBuilder(64);
                if (GetClassName(hwnd, sb, sb.Capacity) > 0)
                {
                    string cls = sb.ToString();
                    for (int i = 0; i < GameClasses.Length; i++)
                    {
                        if (string.Equals(cls, GameClasses[i], StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return false;
                var proc = Process.GetProcessById((int)pid);
                string pname = (proc.ProcessName ?? "").ToLowerInvariant();
                for (int i = 0; i < GameExes.Length; i++)
                {
                    if (pname == GameExes[i]) return true;
                }

                try
                {
                    string path = (proc.MainModule != null ? proc.MainModule.FileName : "") ?? "";
                    if (path.IndexOf("steamapps", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("HoYoPlay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("Riot Games", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("Epic Games", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
                catch { }
            }
            catch { }
            return false;
        }

        private struct GameHomeInfo
        {
            public IntPtr Monitor;
            public int Workspace;
        }

        private static readonly System.Collections.Generic.Dictionary<IntPtr, GameHomeInfo> _gameHomeWorkspace =
            new System.Collections.Generic.Dictionary<IntPtr, GameHomeInfo>();

        public static void SyncGamesForWorkspaceSwitch(IntPtr activeMonitor, int fromIdx, int toIdx)
        {
            // 1. Minimize visible game/launcher windows ONLY on the monitor whose workspace is switching
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                if (activeMonitor != IntPtr.Zero && GetWindowMonitor(hWnd) != activeMonitor) return true;
                if (IsGameOrLauncherWindow(hWnd))
                {
                    _gameHomeWorkspace[hWnd] = new GameHomeInfo { Monitor = activeMonitor, Workspace = fromIdx };
                    ShowWindow(hWnd, SW_MINIMIZE);
                }
                return true;
            }, IntPtr.Zero);

            // 2. Restore tracked game/launcher windows belonging to (activeMonitor, toIdx)
            var toRemove = new System.Collections.Generic.List<IntPtr>();
            foreach (var kv in _gameHomeWorkspace)
            {
                if (!IsWindow(kv.Key))
                {
                    toRemove.Add(kv.Key);
                }
                else if ((activeMonitor == IntPtr.Zero || kv.Value.Monitor == activeMonitor) &&
                         kv.Value.Workspace == toIdx && IsIconic(kv.Key))
                {
                    ShowWindow(kv.Key, SW_RESTORE);
                }
            }
            for (int i = 0; i < toRemove.Count; i++) _gameHomeWorkspace.Remove(toRemove[i]);
        }

        public static IntPtr FindYasbBarHwnd()
        {
            IntPtr found = IntPtr.Zero;
            int screenW = GetSystemMetrics(SM_CXSCREEN);
            try
            {
                var pids = new System.Collections.Generic.HashSet<uint>();
                string[] procNames = new[] { "yasb", "yasb_themes", "pythonw", "python" };
                for (int p = 0; p < procNames.Length; p++)
                {
                    var procs = Process.GetProcessesByName(procNames[p]);
                    if (procs != null)
                    {
                        for (int i = 0; i < procs.Length; i++) pids.Add((uint)procs[i].Id);
                    }
                }

                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (pids.Count > 0 && !pids.Contains(pid)) return true;

                    RECT r;
                    if (GetWindowRect(hWnd, out r))
                    {
                        int h = r.Bottom - r.Top;
                        int w = r.Right - r.Left;
                        // Match the wide floating top bar near the top edge of the primary monitor
                        if (r.Top >= -5 && r.Top <= 30 && h >= 20 && h <= 80 && w >= screenW / 2)
                        {
                            found = hWnd;
                            return false;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        public static string GetCurrentWallpaperPath()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    if (key != null)
                    {
                        string val = key.GetValue("WallPaper") as string;
                        if (!string.IsNullOrEmpty(val) && File.Exists(val)) return val;
                    }
                }
            }
            catch { }
            return null;
        }

        public static BitmapSource CaptureRegion(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0) return null;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            IntPtr oldObj = SelectObject(memDc, hBitmap);

            try
            {
                BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY);
                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                SelectObject(memDc, oldObj);
                DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    internal static class KomorebiHelper
    {
        public static void FocusMonitorAtCursor()
        {
            try
            {
                var psi = new ProcessStartInfo("komorebic", "focus-monitor-at-cursor");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                var proc = Process.Start(psi);
                if (proc != null) proc.WaitForExit(250);
            }
            catch { }
        }

        private static readonly System.Collections.Generic.List<Int32Rect> _komorebiMonitorRects =
            new System.Collections.Generic.List<Int32Rect>();
        private static DateTime _lastMonitorInfoFetch = DateTime.MinValue;

        public static int ResolveMonitorIndex(int physX, int physY)
        {
            try
            {
                // Refresh monitor rect table at most every 15s (or if empty)
                if (_komorebiMonitorRects.Count == 0 || (DateTime.UtcNow - _lastMonitorInfoFetch).TotalSeconds > 15)
                {
                    var psi = new ProcessStartInfo("komorebic", "monitor-information");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null)
                        {
                            string json = proc.StandardOutput.ReadToEnd();
                            proc.WaitForExit(300);
                            var matches = Regex.Matches(json, "\"size\"\\s*:\\s*\\{\\s*\"left\"\\s*:\\s*(-?\\d+)\\s*,\\s*\"top\"\\s*:\\s*(-?\\d+)\\s*,\\s*\"right\"\\s*:\\s*(-?\\d+)\\s*,\\s*\"bottom\"\\s*:\\s*(-?\\d+)");
                            if (matches.Count > 0)
                            {
                                _komorebiMonitorRects.Clear();
                                foreach (Match m in matches)
                                {
                                    int l = int.Parse(m.Groups[1].Value);
                                    int t = int.Parse(m.Groups[2].Value);
                                    int r = int.Parse(m.Groups[3].Value);
                                    int b = int.Parse(m.Groups[4].Value);
                                    _komorebiMonitorRects.Add(new Int32Rect(l, t, Math.Max(1, r - l), Math.Max(1, b - t)));
                                }
                                _lastMonitorInfoFetch = DateTime.UtcNow;
                            }
                        }
                    }
                }

                for (int i = 0; i < _komorebiMonitorRects.Count; i++)
                {
                    if (Math.Abs(_komorebiMonitorRects[i].X - physX) <= 16 &&
                        Math.Abs(_komorebiMonitorRects[i].Y - physY) <= 16)
                    {
                        return i;
                    }
                }
            }
            catch { }
            return -1;
        }

        public static void FocusMonitorWorkspace(int monitorIdx, int workspaceIdx)
        {
            try
            {
                string args = (monitorIdx >= 0)
                    ? ("focus-monitor-workspace " + monitorIdx + " " + workspaceIdx)
                    : ("focus-workspace " + workspaceIdx);
                var psi = new ProcessStartInfo("komorebic", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                var proc = Process.Start(psi);
                if (proc != null)
                {
                    proc.WaitForExit(400);
                }
            }
            catch { }
        }

        public static void FocusWorkspace(int index)
        {
            try
            {
                var psi = new ProcessStartInfo("komorebic", "focus-workspace " + index);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                var proc = Process.Start(psi);
                if (proc != null)
                {
                    proc.WaitForExit(400);
                }
            }
            catch { }
        }

        public static int QueryCurrentWorkspace(int fallback)
        {
            try
            {
                var psi = new ProcessStartInfo("komorebic", "state");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (var proc = Process.Start(psi))
                {
                    if (proc == null) return fallback;
                    string json = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(300);

                    // Find the "workspaces" object and read its OWN top-level "focused" property
                    // (skipping nested "elements": [...] which also contain container "focused" fields).
                    int wsKey = json.IndexOf("\"workspaces\"", StringComparison.Ordinal);
                    if (wsKey < 0) return fallback;

                    int objStart = json.IndexOf('{', wsKey);
                    if (objStart < 0) return fallback;

                    int depth = 0;
                    bool inString = false;
                    for (int i = objStart; i < json.Length; i++)
                    {
                        char c = json[i];
                        if (inString)
                        {
                            if (c == '\\' && i + 1 < json.Length) { i++; continue; }
                            if (c == '"') inString = false;
                            continue;
                        }

                        if (c == '"')
                        {
                            // At depth == 1 (direct child of "workspaces" object), check for "focused"
                            if (depth == 1 && i + 9 < json.Length &&
                                string.CompareOrdinal(json, i, "\"focused\"", 0, 9) == 0)
                            {
                                int colon = json.IndexOf(':', i + 9);
                                if (colon >= 0)
                                {
                                    int p = colon + 1;
                                    while (p < json.Length && (json[p] == ' ' || json[p] == '\t' || json[p] == '\r' || json[p] == '\n')) p++;
                                    int end = p;
                                    while (end < json.Length && char.IsDigit(json[end])) end++;
                                    int parsed;
                                    if (end > p && int.TryParse(json.Substring(p, end - p), out parsed))
                                    {
                                        return parsed;
                                    }
                                }
                            }
                            inString = true;
                        }
                        else if (c == '{' || c == '[')
                        {
                            depth++;
                        }
                        else if (c == '}' || c == ']')
                        {
                            depth--;
                            if (depth <= 0) break;
                        }
                    }
                }
            }
            catch { }
            return fallback;
        }
    }

    internal class AnimatorController
    {
        private const int MaxWorkspaces = 9;
        private const double TopBarOffsetDip = 42.0;
        private const double SlideGapDip = 0.0;
        private const int SlideDurationMs = 175;
        private const int OverviewZoomMs = 210;
        private const int OverviewScrollMs = 160;

        private static readonly string[] WorkspaceLabels = new[]
        {
            "1 · Columns",
            "2 · Columns",
            "3 · BSP",
            "4 · Stack",
            "5 · Columns",
            "6 · Columns",
            "7 · Columns",
            "8 · Columns",
            "9 · Columns"
        };

        private readonly Dispatcher _dispatcher;
        // Independent per-monitor workspace index & snapshot cache (fixes 2-monitor isolation!)
        private readonly System.Collections.Generic.Dictionary<IntPtr, BitmapSource[]> _monitorCaches =
            new System.Collections.Generic.Dictionary<IntPtr, BitmapSource[]>();
        private readonly System.Collections.Generic.Dictionary<IntPtr, int> _monitorWorkspaces =
            new System.Collections.Generic.Dictionary<IntPtr, int>();

        private IntPtr _activeMonitor = IntPtr.Zero;
        private bool _activeUsedCursor = false;
        private int _currentWorkspace = 0;

        private BitmapSource[] GetCacheForMonitor(IntPtr hMon)
        {
            BitmapSource[] arr;
            if (!_monitorCaches.TryGetValue(hMon, out arr))
            {
                arr = new BitmapSource[MaxWorkspaces];
                _monitorCaches[hMon] = arr;
            }
            return arr;
        }

        private int GetWorkspaceForMonitor(IntPtr hMon)
        {
            int ws;
            return _monitorWorkspaces.TryGetValue(hMon, out ws) ? ws : 0;
        }

        private void SetWorkspaceForMonitor(IntPtr hMon, int ws)
        {
            _monitorWorkspaces[hMon] = ws;
            _currentWorkspace = ws;
        }
        private bool _isSliding = false;
        private EventHandler _activeSlideHandler = null;
        private bool _isOverviewOpen = false;
        private int _overviewSelected = 0;
        private bool _overviewClosing = false;

        // Pre-warmed Direct Slide Overlay Window
        private Window _slideWindow;
        private Canvas _slideCanvas;
        private Border _frameAHost;
        private Border _frameBHost;
        private Image _frameAWpImage;
        private Image _frameBWpImage;
        private Image _frameAImage;
        private Image _frameBImage;
        private TranslateTransform _frameATransform;
        private TranslateTransform _frameBTransform;

        private string _cachedWpPath;
        private BitmapImage _cachedWpImage;

        // Overview Window
        private Window _overviewWindow;
        private Grid _overviewRoot;
        private Canvas _overviewStripCanvas;
        private ScaleTransform _overviewZoomScale;
        private TranslateTransform _overviewZoomTranslate;
        private TranslateTransform _overviewStripTranslate;
        private Border[] _overviewCards;
        private Image[] _overviewCardWpImages;
        private Image[] _overviewCardImages;
        private TextBlock[] _overviewCardPlaceholders;

        private double _fullWidthDip = 1920.0;
        private double _fullHeightDip = 1079.0;
        private int _physTopBar = 52;
        private int _physWidth = 1920;
        private int _physWorkHeight = 1027;

        public AnimatorController(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public void Initialize()
        {
            BuildSlideWindow();
            BuildOverviewWindow();
            _currentWorkspace = ClampWorkspace(KomorebiHelper.QueryCurrentWorkspace(0));
        }

        private static int GetActiveWorkspaceCount()
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "komorebi.json");
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    Match m = Regex.Match(json, "\"workspaces\"\\s*:\\s*\\[([\\s\\S]*?)\\]");
                    if (m.Success)
                    {
                        int c = Regex.Matches(m.Groups[1].Value, "\"name\"\\s*:").Count;
                        if (c >= 2 && c <= MaxWorkspaces) return c;
                    }
                }
            }
            catch { }
            return 4;
        }

        private int ClampWorkspace(int idx)
        {
            int count = GetActiveWorkspaceCount();
            if (idx < 0) return 0;
            if (idx >= count) return count - 1;
            return idx;
        }

        private DateTime _cachedWpMtime = DateTime.MinValue;

        private BitmapImage GetWallpaperImage()
        {
            string unifiedWp = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config", "noctalia", "current-wallpaper.jpg");
            string wpPath = File.Exists(unifiedWp) ? unifiedWp : NativeWin32.GetCurrentWallpaperPath();
            if (string.IsNullOrEmpty(wpPath) || !File.Exists(wpPath)) return _cachedWpImage;

            DateTime mtime = DateTime.MinValue;
            try { mtime = File.GetLastWriteTimeUtc(wpPath); } catch { }

            if (string.Equals(wpPath, _cachedWpPath, StringComparison.OrdinalIgnoreCase) &&
                mtime == _cachedWpMtime && _cachedWpImage != null)
            {
                return _cachedWpImage;
            }
            try
            {
                byte[] bytes = File.ReadAllBytes(wpPath);
                using (var ms = new MemoryStream(bytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = Math.Max(1280, _physWidth);
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();

                    // Wallpaper changed -> invalidate stale workspace snapshots on all monitors!
                    foreach (var kv in _monitorCaches)
                    {
                        for (int i = 0; i < MaxWorkspaces; i++) kv.Value[i] = null;
                    }

                    _cachedWpPath = wpPath;
                    _cachedWpMtime = mtime;
                    _cachedWpImage = bmp;
                    return bmp;
                }
            }
            catch
            {
                return _cachedWpImage;
            }
        }

        private double _monLeftDip = 0.0;
        private double _monTopDip = 0.0;
        private int _physX = 0;
        private int _physY = 0;

        private void RefreshScreenMetrics(Window refWin)
        {
            IntPtr hMon;
            bool usedCursor;
            Int32Rect mon = NativeWin32.GetActiveMonitorInfo(out hMon, out usedCursor);
            _activeMonitor = hMon;
            _activeUsedCursor = usedCursor;
            _currentWorkspace = GetWorkspaceForMonitor(hMon);
            _physX = mon.X;
            _physY = mon.Y;
            _physWidth = mon.Width;
            int physHeight = mon.Height;

            double dpiX = 1.0, dpiY = 1.0;
            var src = (refWin != null) ? PresentationSource.FromVisual(refWin) : null;
            if (src != null && src.CompositionTarget != null)
            {
                dpiX = src.CompositionTarget.TransformToDevice.M11;
                dpiY = src.CompositionTarget.TransformToDevice.M22;
            }
            else if (SystemParameters.PrimaryScreenHeight > 0)
            {
                dpiX = NativeWin32.GetSystemMetrics(NativeWin32.SM_CXSCREEN) / SystemParameters.PrimaryScreenWidth;
                dpiY = NativeWin32.GetSystemMetrics(NativeWin32.SM_CYSCREEN) / SystemParameters.PrimaryScreenHeight;
            }

            _monLeftDip = _physX / dpiX;
            _monTopDip = _physY / dpiY;
            _fullWidthDip = _physWidth / dpiX;
            double screenHeightDip = physHeight / dpiY;
            _fullHeightDip = Math.Max(200.0, screenHeightDip - 1.0);

            _physTopBar = (int)Math.Round(TopBarOffsetDip * dpiY);
            _physWorkHeight = Math.Max(1, physHeight - _physTopBar - 1);
        }

        private void BuildSlideWindow()
        {
            // Opaque WPF window (no AllowsTransparency) -> 120fps GPU acceleration.
            // Topmost = false -> sits directly BEHIND the topmost floating YASB pills,
            // while covering all normal windows edge-to-edge from y=0 with zero seam.
            _slideWindow = new Window();
            _slideWindow.WindowStyle = WindowStyle.None;
            _slideWindow.Background = new SolidColorBrush(Color.FromRgb(18, 17, 26));
            _slideWindow.ResizeMode = ResizeMode.NoResize;
            _slideWindow.ShowInTaskbar = false;
            _slideWindow.ShowActivated = false;
            _slideWindow.UseLayoutRounding = false;
            _slideWindow.SnapsToDevicePixels = false;
            // Topmost = true keeps normal windows from popping in front mid-slide;
            // we place it directly beneath the YASB bar HWND via SetWindowPos so the floating pills stay on top!
            _slideWindow.Topmost = true;
            _slideWindow.Focusable = false;
            _slideWindow.IsHitTestVisible = false;

            _slideCanvas = new Canvas();
            _slideCanvas.ClipToBounds = true;
            _slideCanvas.Background = new SolidColorBrush(Color.FromRgb(18, 17, 26));

            _frameATransform = new TranslateTransform();
            _frameBTransform = new TranslateTransform();

            // Strict work-area frames below YASB (y >= 48) -> ZERO overlap with YASB, ZERO top-bar glitches!
            _frameAWpImage = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(_frameAWpImage, BitmapScalingMode.Linear);
            _frameBWpImage = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(_frameBWpImage, BitmapScalingMode.Linear);

            _frameAImage = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_frameAImage, BitmapScalingMode.Linear);
            var gridA = new Grid();
            gridA.Children.Add(_frameAWpImage);
            gridA.Children.Add(_frameAImage);
            _frameAHost = new Border
            {
                Child = gridA,
                RenderTransform = _frameATransform
            };

            _frameBImage = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_frameBImage, BitmapScalingMode.Linear);
            var gridB = new Grid();
            gridB.Children.Add(_frameBWpImage);
            gridB.Children.Add(_frameBImage);
            _frameBHost = new Border
            {
                Child = gridB,
                RenderTransform = _frameBTransform
            };

            _slideCanvas.Children.Add(_frameAHost);
            _slideCanvas.Children.Add(_frameBHost);
            _slideWindow.Content = _slideCanvas;

            _slideWindow.SourceInitialized += delegate(object s, EventArgs e)
            {
                IntPtr hwnd = new WindowInteropHelper(_slideWindow).Handle;
                int ex = NativeWin32.GetWindowLong(hwnd, NativeWin32.GWL_EXSTYLE);
                NativeWin32.SetWindowLong(hwnd, NativeWin32.GWL_EXSTYLE,
                    ex | NativeWin32.WS_EX_TRANSPARENT | NativeWin32.WS_EX_TOOLWINDOW | NativeWin32.WS_EX_NOACTIVATE);
                NativeWin32.SetWindowDisplayAffinity(hwnd, NativeWin32.WDA_EXCLUDEFROMCAPTURE);
            };

            // Pre-warm HWND offscreen so first slide has zero WPF startup latency
            _slideWindow.Left = -10000;
            _slideWindow.Top = -10000;
            _slideWindow.Width = 10;
            _slideWindow.Height = 10;
            _slideWindow.Show();
            _slideWindow.Hide();
        }

        private void BuildOverviewWindow()
        {
            // Keep opaque (no AllowsTransparency) for 120fps GPU acceleration,
            // and Topmost = true (placed strictly below YASB via SetWindowPos) so it NEVER opens behind open apps.
            _overviewWindow = new Window();
            _overviewWindow.WindowStyle = WindowStyle.None;
            _overviewWindow.Background = new SolidColorBrush(Color.FromRgb(18, 17, 26));
            _overviewWindow.ResizeMode = ResizeMode.NoResize;
            _overviewWindow.ShowInTaskbar = false;
            _overviewWindow.Topmost = true;

            _overviewRoot = new Grid();
            _overviewRoot.Background = new SolidColorBrush(Color.FromRgb(18, 17, 26));
            _overviewRoot.ClipToBounds = true;

            _overviewStripTranslate = new TranslateTransform();
            _overviewZoomScale = new ScaleTransform(1.0, 1.0);
            _overviewZoomTranslate = new TranslateTransform(0.0, 0.0);

            var tg = new TransformGroup();
            tg.Children.Add(_overviewStripTranslate);
            tg.Children.Add(_overviewZoomScale);
            tg.Children.Add(_overviewZoomTranslate);

            _overviewStripCanvas = new Canvas();
            _overviewStripCanvas.RenderTransform = tg;
            _overviewStripCanvas.Background = Brushes.Transparent;

            _overviewCards = new Border[MaxWorkspaces];
            _overviewCardWpImages = new Image[MaxWorkspaces];
            _overviewCardImages = new Image[MaxWorkspaces];
            _overviewCardPlaceholders = new TextBlock[MaxWorkspaces];

            for (int i = 0; i < MaxWorkspaces; i++)
            {
                int idx = i;
                var cardGrid = new Grid { ClipToBounds = true };
                cardGrid.Background = new SolidColorBrush(Color.FromRgb(26, 24, 38));

                var wpImg = new Image { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(wpImg, BitmapScalingMode.Linear);
                _overviewCardWpImages[i] = wpImg;
                cardGrid.Children.Add(wpImg);

                var img = new Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                _overviewCardImages[i] = img;
                cardGrid.Children.Add(img);

                var placeholder = new TextBlock
                {
                    Text = "Workspace " + (i + 1),
                    Foreground = new SolidColorBrush(Color.FromRgb(157, 150, 176)),
                    FontFamily = new FontFamily("JetBrainsMono Nerd Font, Segoe UI"),
                    FontSize = 22,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                _overviewCardPlaceholders[i] = placeholder;
                cardGrid.Children.Add(placeholder);

                // Subtle Niri/Noctalia workspace badge in top-left of card
                var badge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(210, 24, 22, 34)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(140, 243, 195, 190)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 4, 10, 4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(14, 14, 0, 0),
                    Child = new TextBlock
                    {
                        Text = WorkspaceLabels[i],
                        Foreground = new SolidColorBrush(Color.FromRgb(243, 195, 190)),
                        FontFamily = new FontFamily("JetBrainsMono Nerd Font, Segoe UI"),
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold
                    }
                };
                cardGrid.Children.Add(badge);

                var card = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    BorderThickness = new Thickness(3),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(58, 53, 77)),
                    ClipToBounds = true,
                    Cursor = Cursors.Hand,
                    Child = cardGrid,
                    Effect = new DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 28,
                        ShadowDepth = 6,
                        Opacity = 0.55
                    }
                };

                card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _overviewSelected = idx;
                    UpdateOverviewCardSelection(true);
                    CloseOverview(true);
                };

                _overviewCards[i] = card;
                _overviewStripCanvas.Children.Add(card);
            }

            // Subtle bottom hint bar
            var hint = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(195, 24, 22, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 154, 212, 214)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 6, 14, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 18),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "↑/↓ or Scroll: Select   •   Enter / Click: Focus   •   1–4: Jump   •   Esc: Cancel",
                    Foreground = new SolidColorBrush(Color.FromRgb(198, 192, 214)),
                    FontFamily = new FontFamily("JetBrainsMono Nerd Font, Segoe UI"),
                    FontSize = 11.5
                }
            };

            _overviewRoot.Children.Add(_overviewStripCanvas);
            _overviewRoot.Children.Add(hint);
            _overviewWindow.Content = _overviewRoot;

            _overviewWindow.SourceInitialized += delegate(object s, EventArgs e)
            {
                IntPtr hwnd = new WindowInteropHelper(_overviewWindow).Handle;
                int ex = NativeWin32.GetWindowLong(hwnd, NativeWin32.GWL_EXSTYLE);
                NativeWin32.SetWindowLong(hwnd, NativeWin32.GWL_EXSTYLE, ex | NativeWin32.WS_EX_TOOLWINDOW);
                NativeWin32.SetWindowDisplayAffinity(hwnd, NativeWin32.WDA_EXCLUDEFROMCAPTURE);
            };

            _overviewWindow.PreviewKeyDown += OnOverviewKeyDown;
            _overviewWindow.PreviewMouseWheel += OnOverviewMouseWheel;
            _overviewWindow.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // Clicking empty backdrop closes overview and zooms back into selected workspace
                CloseOverview(true);
            };
            _overviewWindow.Deactivated += delegate(object s, EventArgs e)
            {
                if (_isOverviewOpen && !_overviewClosing)
                {
                    CloseOverview(false);
                }
            };

            _overviewWindow.Left = -10000;
            _overviewWindow.Top = -10000;
            _overviewWindow.Width = 10;
            _overviewWindow.Height = 10;
            _overviewWindow.Show();
            _overviewWindow.Hide();
        }

        public void HandleCommand(string command)
        {
            string[] parts = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;

            string action = parts[0].ToLowerInvariant();

            if (action == "quit" || action == "exit")
            {
                Application.Current.Shutdown();
                return;
            }

            if (action == "overview")
            {
                if (_isOverviewOpen)
                {
                    CloseOverview(true);
                }
                else
                {
                    OpenOverview();
                }
                return;
            }

            if (action == "next")
            {
                IntPtr hMon; bool uc;
                NativeWin32.GetActiveMonitorInfo(out hMon, out uc);
                int current = GetWorkspaceForMonitor(hMon);
                int wsCount = GetActiveWorkspaceCount();
                int target = (current + 1) % wsCount;
                SwitchWorkspaceAnimated(current, target);
                return;
            }

            if (action == "prev")
            {
                IntPtr hMon; bool uc;
                NativeWin32.GetActiveMonitorInfo(out hMon, out uc);
                int current = GetWorkspaceForMonitor(hMon);
                int wsCount = GetActiveWorkspaceCount();
                int target = (current - 1 + wsCount) % wsCount;
                SwitchWorkspaceAnimated(current, target);
                return;
            }

            if (action == "switch" && parts.Length >= 2)
            {
                int target;
                if (int.TryParse(parts[1], out target))
                {
                    target = ClampWorkspace(target);
                    if (_isOverviewOpen)
                    {
                        _overviewSelected = target;
                        UpdateOverviewCardSelection(true);
                        CloseOverview(true);
                        return;
                    }
                    IntPtr hMon; bool uc;
                    NativeWin32.GetActiveMonitorInfo(out hMon, out uc);
                    int current = GetWorkspaceForMonitor(hMon);
                    SwitchWorkspaceAnimated(current, target);
                }
            }
        }

        private void SwitchWorkspaceAnimated(int fromIdx, int toIdx)
        {
            if (fromIdx == toIdx)
            {
                KomorebiHelper.FocusWorkspace(toIdx);
                _currentWorkspace = toIdx;
                return;
            }

            if (_isSliding)
            {
                // Interrupt ongoing slide cleanly
                if (_activeSlideHandler != null)
                {
                    CompositionTarget.Rendering -= _activeSlideHandler;
                    _activeSlideHandler = null;
                }
                _slideWindow.Hide();
                _isSliding = false;
            }

            _isSliding = true;
            RefreshScreenMetrics(_slideWindow);
            IntPtr mon = _activeMonitor;
            bool syncCursorMon = _activeUsedCursor;
            BitmapSource[] monCache = GetCacheForMonitor(mon);
            fromIdx = GetWorkspaceForMonitor(mon);

            if (fromIdx == toIdx)
            {
                _isSliding = false;
                int monIdx0 = KomorebiHelper.ResolveMonitorIndex(_physX, _physY);
                KomorebiHelper.FocusMonitorWorkspace(monIdx0, toIdx);
                return;
            }

            // 1. Capture outgoing workspace work area strictly below YASB on the active monitor
            BitmapSource frameA = NativeWin32.CaptureRegion(_physX, _physY + _physTopBar, _physWidth, _physWorkHeight);
            if (frameA != null)
            {
                monCache[fromIdx] = frameA;
            }

            // 2. Position click-through overlay strictly below YASB on the active monitor -> zero top-bar glitches!
            double slideHeightDip = Math.Max(200.0, _fullHeightDip - TopBarOffsetDip);
            _slideWindow.Left = _monLeftDip;
            _slideWindow.Top = _monTopDip + TopBarOffsetDip;
            _slideWindow.Width = _fullWidthDip;
            _slideWindow.Height = slideHeightDip;

            _frameAHost.Width = _fullWidthDip;
            _frameAHost.Height = slideHeightDip;
            _frameBHost.Width = _fullWidthDip;
            _frameBHost.Height = slideHeightDip;

            var wpImg = GetWallpaperImage();
            _frameAWpImage.Source = wpImg;
            _frameBWpImage.Source = wpImg;

            // Use cached incoming workspace for THIS monitor immediately so animation starts at 0ms with ZERO pause!
            BitmapSource cachedB = (toIdx >= 0 && toIdx < MaxWorkspaces) ? monCache[toIdx] : null;
            _frameAImage.Source = frameA;
            _frameBImage.Source = cachedB;

            double distance = slideHeightDip + SlideGapDip;
            double aEndY = (toIdx > fromIdx) ? -distance : distance;
            double bStartY = (toIdx > fromIdx) ? distance : -distance;

            _frameATransform.Y = 0.0;
            _frameBTransform.Y = bStartY;

            // Show immediately (NO WDA_EXCLUDEFROMCAPTURE toggle -> zero DWM stall or flicker!)
            _slideWindow.Show();

            // 3. Switch Komorebi workspace ONLY on the exact target monitor in parallel WHILE the 180Hz slide is moving!
            SetWorkspaceForMonitor(mon, toIdx);
            int targetPhysX = _physX, targetPhysY = _physY;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                int monIdx = KomorebiHelper.ResolveMonitorIndex(targetPhysX, targetPhysY);
                NativeWin32.SyncGamesForWorkspaceSwitch(mon, fromIdx, toIdx);
                KomorebiHelper.FocusMonitorWorkspace(monIdx, toIdx);
            });

            // 4. Drive motion immediately on every DWM VSync tick via Stopwatch (0ms pre-animation pause!)
            Stopwatch sw = Stopwatch.StartNew();
            double durationMs = SlideDurationMs;

            EventHandler renderLoop = null;
            renderLoop = delegate(object s0, EventArgs e0)
            {
                if (!_isSliding)
                {
                    CompositionTarget.Rendering -= renderLoop;
                    _activeSlideHandler = null;
                    return;
                }

                double t = sw.Elapsed.TotalMilliseconds / durationMs;
                if (t >= 1.0)
                {
                    _frameATransform.Y = aEndY;
                    _frameBTransform.Y = 0.0;
                    CompositionTarget.Rendering -= renderLoop;
                    _activeSlideHandler = null;
                    _slideWindow.Hide();
                    _frameAImage.Source = null;
                    _frameBImage.Source = null;
                    _isSliding = false;

                    // Refresh incoming workspace cache for THIS monitor in background after reveal
                    int capturedTo = toIdx;
                    IntPtr capturedMon = mon;
                    int capX = _physX, capY = _physY + _physTopBar, capW = _physWidth, capH = _physWorkHeight;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Thread.Sleep(90);
                        if (!_isSliding && GetWorkspaceForMonitor(capturedMon) == capturedTo)
                        {
                            BitmapSource fresh = NativeWin32.CaptureRegion(capX, capY, capW, capH);
                            if (fresh != null) GetCacheForMonitor(capturedMon)[capturedTo] = fresh;
                        }
                    });
                    return;
                }

                // Snappy Niri Quintic Ease-Out: 1 - (1 - t)^5
                double inv = 1.0 - t;
                double eased = 1.0 - (inv * inv * inv * inv * inv);

                _frameATransform.Y = aEndY * eased;
                _frameBTransform.Y = bStartY * (1.0 - eased);
            };

            _activeSlideHandler = renderLoop;
            CompositionTarget.Rendering += renderLoop;
        }

        private double GetCardWidth() { return _fullWidthDip * 0.50; }
        private double GetCardHeight() { return _fullHeightDip * 0.50; }
        private double GetCardGap() { return 28.0; }

        private double GetCardTop(int idx)
        {
            double cardH = GetCardHeight();
            double gap = GetCardGap();
            return idx * (cardH + gap);
        }

        private double GetStripOffsetForSelected(int idx)
        {
            double cardH = GetCardHeight();
            double cardTop = GetCardTop(idx);
            double centerY = _fullHeightDip * 0.5;
            return centerY - (cardTop + cardH * 0.5);
        }

        private void OpenOverview()
        {
            if (_isOverviewOpen || _isSliding) return;

            _isOverviewOpen = true;
            _overviewClosing = false;
            RefreshScreenMetrics(_overviewWindow);

            _currentWorkspace = ClampWorkspace(KomorebiHelper.QueryCurrentWorkspace(_currentWorkspace));
            _overviewSelected = _currentWorkspace;

            BitmapImage wpImg = GetWallpaperImage();

            // Capture live current workspace on the active monitor
            _overviewWindow.Left = _monLeftDip;
            _overviewWindow.Top = _monTopDip;
            _overviewWindow.Width = _fullWidthDip;
            _overviewWindow.Height = _fullHeightDip;

            BitmapSource[] overviewCache = GetCacheForMonitor(_activeMonitor);
            BitmapSource live = NativeWin32.CaptureRegion(_physX, _physY + _physTopBar, _physWidth, _physWorkHeight);
            if (live != null)
            {
                overviewCache[_currentWorkspace] = live;
            }

            double cardW = GetCardWidth();
            double cardH = GetCardHeight();
            double cardLeft = (_fullWidthDip - cardW) * 0.5;
            double scaledTopMargin = TopBarOffsetDip * 0.50;

            int activeCount = GetActiveWorkspaceCount();
            for (int i = 0; i < MaxWorkspaces; i++)
            {
                if (i >= activeCount)
                {
                    _overviewCards[i].Visibility = Visibility.Collapsed;
                    continue;
                }
                _overviewCards[i].Visibility = Visibility.Visible;
                _overviewCards[i].Width = cardW;
                _overviewCards[i].Height = cardH;
                Canvas.SetLeft(_overviewCards[i], cardLeft);
                Canvas.SetTop(_overviewCards[i], GetCardTop(i));

                _overviewCardWpImages[i].Source = wpImg;
                _overviewCardImages[i].Margin = new Thickness(0, scaledTopMargin, 0, 0);

                if (overviewCache[i] != null)
                {
                    _overviewCardImages[i].Source = overviewCache[i];
                    _overviewCardPlaceholders[i].Visibility = Visibility.Collapsed;
                }
                else
                {
                    _overviewCardImages[i].Source = null;
                    _overviewCardPlaceholders[i].Visibility = Visibility.Visible;
                }
            }

            _overviewWindow.Left = 0;
            _overviewWindow.Top = 0;
            _overviewWindow.Width = _fullWidthDip;
            _overviewWindow.Height = _fullHeightDip;

            double targetStripY = GetStripOffsetForSelected(_overviewSelected);
            _overviewStripTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            _overviewStripTranslate.Y = targetStripY;

            UpdateOverviewCardSelection(false);

            // Zoom out from 2.0x (100% fullscreen match on the active card) to 1.0x (50% overview stack)
            _overviewZoomScale.CenterX = _fullWidthDip * 0.5;
            _overviewZoomScale.CenterY = _fullHeightDip * 0.5;
            _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _overviewZoomScale.ScaleX = 2.0;
            _overviewZoomScale.ScaleY = 2.0;

            _overviewWindow.Show();
            IntPtr ovHwnd = new WindowInteropHelper(_overviewWindow).Handle;
            if (ovHwnd != IntPtr.Zero)
            {
                IntPtr yasbHwnd = NativeWin32.FindYasbBarHwnd();
                IntPtr insertAfter = (yasbHwnd != IntPtr.Zero) ? yasbHwnd : NativeWin32.HWND_TOPMOST;
                NativeWin32.SetWindowPos(ovHwnd, insertAfter, 0, 0, 0, 0,
                    NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_SHOWWINDOW);
                NativeWin32.SetForegroundWindow(ovHwnd);
            }
            _overviewWindow.Activate();
            _overviewWindow.Focus();

            var ease = new ExponentialEase { Exponent = 5.0, EasingMode = EasingMode.EaseOut };
            var dur = new Duration(TimeSpan.FromMilliseconds(OverviewZoomMs));
            _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(2.0, 1.0, dur) { EasingFunction = ease });
            _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(2.0, 1.0, dur) { EasingFunction = ease });
        }

        private void UpdateOverviewCardSelection(bool animateScroll)
        {
            Color accentCol = Color.FromRgb(243, 195, 190);
            Color unfocusCol = Color.FromRgb(58, 53, 77);
            Color bgCol = Color.FromRgb(18, 17, 26);

            try
            {
                string ini = System.IO.Path.Combine(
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
                        if (string.Equals(k, "accent_primary", StringComparison.OrdinalIgnoreCase))
                            accentCol = (Color)ColorConverter.ConvertFromString(v);
                        else if (string.Equals(k, "border_unfocused", StringComparison.OrdinalIgnoreCase))
                            unfocusCol = (Color)ColorConverter.ConvertFromString(v);
                        else if (string.Equals(k, "bg_base", StringComparison.OrdinalIgnoreCase))
                            bgCol = (Color)ColorConverter.ConvertFromString(v);
                    }
                }
            }
            catch { }

            var focusedBrush = new SolidColorBrush(accentCol);
            var unfocusedBrush = new SolidColorBrush(unfocusCol);
            var bgBrush = new SolidColorBrush(bgCol);
            _overviewRoot.Background = bgBrush;
            _overviewWindow.Background = bgBrush;
            _slideCanvas.Background = bgBrush;
            _slideWindow.Background = bgBrush;

            int activeCount = GetActiveWorkspaceCount();
            for (int i = 0; i < activeCount; i++)
            {
                bool active = (i == _overviewSelected);
                _overviewCards[i].BorderBrush = active ? focusedBrush : unfocusedBrush;
                _overviewCards[i].BorderThickness = active ? new Thickness(3) : new Thickness(2);
                _overviewCards[i].Opacity = active ? 1.0 : 0.72;
            }

            double targetY = GetStripOffsetForSelected(_overviewSelected);
            if (animateScroll)
            {
                var ease = new ExponentialEase { Exponent = 5.0, EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(OverviewScrollMs));
                _overviewStripTranslate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(targetY, dur) { EasingFunction = ease });
            }
            else
            {
                _overviewStripTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                _overviewStripTranslate.Y = targetY;
            }
        }

        private void CloseOverview(bool commitSelection)
        {
            if (!_isOverviewOpen || _overviewClosing) return;
            _overviewClosing = true;

            int targetIdx = commitSelection ? _overviewSelected : _currentWorkspace;
            bool switched = (targetIdx != _currentWorkspace);

            if (switched)
            {
                int monIdx = KomorebiHelper.ResolveMonitorIndex(_physX, _physY);
                NativeWin32.SyncGamesForWorkspaceSwitch(_activeMonitor, _currentWorkspace, targetIdx);
                KomorebiHelper.FocusMonitorWorkspace(monIdx, targetIdx);
                SetWorkspaceForMonitor(_activeMonitor, targetIdx);
            }

            Action runZoomIn = delegate()
            {
                if (switched)
                {
                    BitmapSource fresh = NativeWin32.CaptureRegion(_physX, _physY + _physTopBar, _physWidth, _physWorkHeight);
                    if (fresh != null)
                    {
                        GetCacheForMonitor(_activeMonitor)[targetIdx] = fresh;
                        _overviewCardImages[targetIdx].Source = fresh;
                        _overviewCardPlaceholders[targetIdx].Visibility = Visibility.Collapsed;
                    }
                }

                double targetY = GetStripOffsetForSelected(targetIdx);
                var ease = new ExponentialEase { Exponent = 5.0, EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(OverviewZoomMs));

                _overviewStripTranslate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(targetY, dur) { EasingFunction = ease });

                _overviewZoomScale.CenterX = _fullWidthDip * 0.5;
                _overviewZoomScale.CenterY = _fullHeightDip * 0.5;

                var zoomX = new DoubleAnimation(2.0, dur) { EasingFunction = ease };
                var zoomY = new DoubleAnimation(2.0, dur) { EasingFunction = ease };
                zoomY.Completed += delegate(object s, EventArgs e)
                {
                    _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    _overviewStripTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                    _overviewWindow.Hide();
                    _isOverviewOpen = false;
                    _overviewClosing = false;
                };

                _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleXProperty, zoomX);
                _overviewZoomScale.BeginAnimation(ScaleTransform.ScaleYProperty, zoomY);
            };

            if (switched)
            {
                var settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
                settleTimer.Tick += delegate(object s, EventArgs e)
                {
                    settleTimer.Stop();
                    runZoomIn();
                };
                settleTimer.Start();
            }
            else
            {
                runZoomIn();
            }
        }

        private void OnOverviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseOverview(false);
            }
            else if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                CloseOverview(true);
            }
            else if (e.Key == Key.Up || e.Key == Key.K)
            {
                e.Handled = true;
                _overviewSelected = Math.Max(0, _overviewSelected - 1);
                UpdateOverviewCardSelection(true);
            }
            else if (e.Key == Key.Down || e.Key == Key.J)
            {
                e.Handled = true;
                _overviewSelected = Math.Min(GetActiveWorkspaceCount() - 1, _overviewSelected + 1);
                UpdateOverviewCardSelection(true);
            }
            else if (e.Key == Key.D1 || e.Key == Key.NumPad1)
            {
                e.Handled = true;
                _overviewSelected = 0;
                UpdateOverviewCardSelection(true);
                CloseOverview(true);
            }
            else if (e.Key == Key.D2 || e.Key == Key.NumPad2)
            {
                e.Handled = true;
                _overviewSelected = 1;
                UpdateOverviewCardSelection(true);
                CloseOverview(true);
            }
            else if (e.Key == Key.D3 || e.Key == Key.NumPad3)
            {
                e.Handled = true;
                _overviewSelected = 2;
                UpdateOverviewCardSelection(true);
                CloseOverview(true);
            }
            else if (e.Key == Key.D4 || e.Key == Key.NumPad4)
            {
                e.Handled = true;
                _overviewSelected = 3;
                UpdateOverviewCardSelection(true);
                CloseOverview(true);
            }
        }

        private void OnOverviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (e.Delta > 0)
            {
                _overviewSelected = Math.Max(0, _overviewSelected - 1);
            }
            else if (e.Delta < 0)
            {
                _overviewSelected = Math.Min(GetActiveWorkspaceCount() - 1, _overviewSelected + 1);
            }
            UpdateOverviewCardSelection(true);
        }
    }
}
