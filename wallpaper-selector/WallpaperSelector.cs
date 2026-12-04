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
using Microsoft.Win32;

namespace WallpaperSelector
{
    internal static class RiceRepo
    {
        private static string _root;
        public static string NoctaliaDir()
        {
            return System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".config", "noctalia");
        }
        public static string Root()
        {
            if (_root != null) return _root;
            _root = "";
            try
            {
                string f = System.IO.Path.Combine(NoctaliaDir(), "repo-path.txt");
                if (System.IO.File.Exists(f))
                {
                    string p = System.IO.File.ReadAllText(f).Trim().TrimStart('\uFEFF');
                    if (System.IO.Directory.Exists(p)) _root = p;
                }
            }
            catch { }
            return _root;
        }
        // Returns repo sub-path, or the ~/.config/noctalia equivalent when the repo location is unknown
        public static string Sub(string name)
        {
            string r = Root();
            return string.IsNullOrEmpty(r) ? System.IO.Path.Combine(NoctaliaDir(), name) : System.IO.Path.Combine(r, name);
        }
        public static string WallpapersDir()
        {
            string r = Root();
            if (!string.IsNullOrEmpty(r))
            {
                string d = System.IO.Path.Combine(r, "wallpaper-selector");
                if (System.IO.Directory.Exists(d)) return d;
            }
            return System.IO.Path.Combine(NoctaliaDir(), "wallpapers");
        }
    }
}
namespace WallpaperSelector
{
    public class Program
    {
        private const string PipeName = "NoctaliaWallpaperSelector_Pipe_v1";
        private const string MutexName = "Global\\NoctaliaWallpaperSelector_Daemon_v1";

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

            string cmdToSend = "toggle";
            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "apply", StringComparison.OrdinalIgnoreCase))
            {
                cmdToSend = "apply " + string.Join(" ", args, 1, args.Length - 1).Trim();
            }

            // Client mode: wake up already-running resident daemon instantaneously
            if (TrySendCommand(cmdToSend, 250))
            {
                return;
            }

            // If "apply <path>" was called when daemon isn't running, apply directly and exit
            if (cmdToSend.StartsWith("apply ", StringComparison.OrdinalIgnoreCase))
            {
                string directPath = cmdToSend.Substring(6).Trim();
                if (File.Exists(directPath))
                {
                    NativeWallpaper.SetWallpaper(directPath);
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.UriSource = new Uri(directPath, UriKind.Absolute);
                        bmp.EndInit();
                        bmp.Freeze();
                        DynamicThemeEngine.ApplyFromWallpaper(bmp, directPath);
                    }
                    catch { }
                }
                return;
            }

            // Daemon not running yet: become the daemon and immediately show selector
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

                Timeline.DesiredFrameRateProperty.OverrideMetadata(
                    typeof(Timeline),
                    new FrameworkPropertyMetadata { DefaultValue = 120 });

                var win = new SelectorWindow();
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
                                        string raw = line.Trim();
                                        string lower = raw.ToLowerInvariant();
                                        app.Dispatcher.BeginInvoke(new Action(delegate()
                                        {
                                            if (lower == "quit" || lower == "exit")
                                            {
                                                Application.Current.Shutdown();
                                            }
                                            else if (lower.StartsWith("apply "))
                                            {
                                                string targetPath = raw.Substring(6).Trim();
                                                win.ApplyExternalWallpaper(targetPath);
                                            }
                                            else
                                            {
                                                win.ToggleSelector();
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

    internal static class NativeWallpaper
    {
        public const int SM_CXSCREEN = 0;
        public const int SM_CYSCREEN = 1;
        public const int SRCCOPY = 0x00CC0020;

        private const int SPI_SETDESKWALLPAPER = 0x0014;
        private const int SPIF_UPDATEINIFILE = 0x01;
        private const int SPIF_SENDWININICHANGE = 0x02;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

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

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        public static IntPtr FindYasbBarHwnd()
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                var procs = Process.GetProcessesByName("yasb");
                if (procs == null || procs.Length == 0) return IntPtr.Zero;
                var pids = new HashSet<uint>();
                for (int i = 0; i < procs.Length; i++) pids.Add((uint)procs[i].Id);

                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (pids.Contains(pid))
                    {
                        RECT r;
                        if (GetWindowRect(hWnd, out r))
                        {
                            int h = r.Bottom - r.Top;
                            int w = r.Right - r.Left;
                            if (h > 10 && h < 120 && w > 200)
                            {
                                found = hWnd;
                                return false;
                            }
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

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
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        public static Int32Rect GetCursorMonitorPhysicalRect()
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

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hDC);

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
                var src = Imaging.CreateBitmapSourceFromHBitmap(hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                SelectObject(memDc, oldObj);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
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

        [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
        private class DesktopWallpaperClass { }

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopWallpaper
        {
            [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
            [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
            [PreserveSig] int GetMonitorDevicePathAt(uint monitorIndex, [MarshalAs(UnmanagedType.LPWStr)] out string monitorID);
            [PreserveSig] int GetMonitorDevicePathCount(out uint count);
            [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out RECT displayRect);
            [PreserveSig] int SetBackgroundColor(uint color);
            [PreserveSig] int GetBackgroundColor(out uint color);
            [PreserveSig] int SetPosition(int position);
            [PreserveSig] int GetPosition(out int position);
        }

        public static bool ResolveDesktopMonitor(Int32Rect targetRect, out string monitorId, out int monitorIndex)
        {
            monitorId = null;
            monitorIndex = -1;
            try
            {
                var dw = (IDesktopWallpaper)(new DesktopWallpaperClass());
                uint count;
                if (dw.GetMonitorDevicePathCount(out count) != 0 || count == 0) return false;

                for (uint i = 0; i < count; i++)
                {
                    string id;
                    if (dw.GetMonitorDevicePathAt(i, out id) != 0 || string.IsNullOrEmpty(id)) continue;
                    RECT r;
                    if (dw.GetMonitorRECT(id, out r) != 0) continue;
                    if (Math.Abs(r.Left - targetRect.X) <= 16 && Math.Abs(r.Top - targetRect.Y) <= 16)
                    {
                        monitorId = id;
                        monitorIndex = (int)i;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void SetWallpaperForMonitor(string imagePath, Int32Rect targetRect)
        {
            try
            {
                string monId;
                int monIdx;
                if (ResolveDesktopMonitor(targetRect, out monId, out monIdx) && !string.IsNullOrEmpty(monId))
                {
                    var dw = (IDesktopWallpaper)(new DesktopWallpaperClass());
                    int curPos;
                    if (dw.GetPosition(out curPos) != 0 || curPos != 4)
                    {
                        dw.SetPosition(4); // DWPOS_FILL (only call if not already Fill to avoid blinking other monitors!)
                    }
                    if (dw.SetWallpaper(monId, imagePath) == 0) return;
                }
            }
            catch { }
            SetWallpaper(imagePath);
        }

        public static void SetWallpaper(string imagePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                {
                    if (key != null)
                    {
                        key.SetValue("WallpaperStyle", "10");
                        key.SetValue("TileWallpaper", "0");
                    }
                }
                SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, imagePath, SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE);
            }
            catch { }
        }
    }

    internal class WallpaperItem
    {
        public bool IsWallpaperEngine;
        public string DisplayTitle;
        public string PreviewImagePath;
        public string ProjectJsonPath;
    }

    internal static class WallpaperEngineBridge
    {
        private static string _cachedExePath = null;
        private static bool _searchedExe = false;

        public static List<string> DiscoverSteamLibraries()
        {
            var libs = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addLib = delegate(string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                string norm = p.Trim().Replace('/', '\\').TrimEnd('\\');
                if (Directory.Exists(norm) && seen.Add(norm)) libs.Add(norm);
            };

            string[] regPaths = new string[]
            {
                @"Software\Valve\Steam",
                @"SOFTWARE\WOW6432Node\Valve\Steam",
                @"SOFTWARE\Valve\Steam"
            };

            foreach (string rp in regPaths)
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(rp))
                    {
                        if (k != null)
                        {
                            addLib(k.GetValue("SteamPath") as string);
                            addLib(k.GetValue("InstallPath") as string);
                        }
                    }
                }
                catch { }
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(rp))
                    {
                        if (k != null)
                        {
                            addLib(k.GetValue("SteamPath") as string);
                            addLib(k.GetValue("InstallPath") as string);
                        }
                    }
                }
                catch { }
            }

            string[] commonRoots = new string[]
            {
                @"C:\Program Files (x86)\Steam",
                @"C:\Program Files\Steam",
                @"D:\SteamLibrary",
                @"D:\Steam",
                @"D:\Games\Steam",
                @"E:\SteamLibrary",
                @"E:\Steam",
                @"F:\SteamLibrary"
            };
            foreach (string r in commonRoots) addLib(r);

            // Parse libraryfolders.vdf from discovered Steam roots
            var initialSnapshot = new List<string>(libs);
            foreach (string root in initialSnapshot)
            {
                string vdf = System.IO.Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    string text = File.ReadAllText(vdf);
                    foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    {
                        string libPath = m.Groups[1].Value.Replace("\\\\", "\\");
                        addLib(libPath);
                    }
                }
                catch { }
            }

            return libs;
        }

        public static string FindWallpaperEngineExe()
        {
            if (_searchedExe && !string.IsNullOrEmpty(_cachedExePath) && File.Exists(_cachedExePath))
                return _cachedExePath;

            // 1. Check currently running Wallpaper Engine process first
            string[] procNames = new string[] { "wallpaper64", "wallpaper32" };
            foreach (string pn in procNames)
            {
                try
                {
                    var procs = Process.GetProcessesByName(pn);
                    if (procs != null && procs.Length > 0)
                    {
                        string exe = procs[0].MainModule.FileName;
                        if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                        {
                            _cachedExePath = exe;
                            _searchedExe = true;
                            return exe;
                        }
                    }
                }
                catch { }
            }

            // 2. Check all Steam libraries
            foreach (string lib in DiscoverSteamLibraries())
            {
                string weDir = System.IO.Path.Combine(lib, "steamapps", "common", "wallpaper_engine");
                string exe64 = System.IO.Path.Combine(weDir, "wallpaper64.exe");
                if (File.Exists(exe64)) { _cachedExePath = exe64; _searchedExe = true; return exe64; }
                string exe32 = System.IO.Path.Combine(weDir, "wallpaper32.exe");
                if (File.Exists(exe32)) { _cachedExePath = exe32; _searchedExe = true; return exe32; }
            }

            _searchedExe = true;
            return null;
        }

        public static List<WallpaperItem> ScanWallpaperEngineItems(int maxItems)
        {
            var items = new List<WallpaperItem>();
            var seenProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidateDirs = new List<string>();

            foreach (string lib in DiscoverSteamLibraries())
            {
                string workshop = System.IO.Path.Combine(lib, "steamapps", "workshop", "content", "431960");
                if (Directory.Exists(workshop)) candidateDirs.Add(workshop);
            }

            string exe = FindWallpaperEngineExe();
            if (!string.IsNullOrEmpty(exe))
            {
                string weDir = System.IO.Path.GetDirectoryName(exe);
                string myProj = System.IO.Path.Combine(weDir, "projects", "myprojects");
                if (Directory.Exists(myProj)) candidateDirs.Add(myProj);
            }

            var discoveredFolders = new List<DirectoryInfo>();
            foreach (string root in candidateDirs)
            {
                try
                {
                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        discoveredFolders.Add(new DirectoryInfo(sub));
                    }
                }
                catch { }
            }

            // Show most recently updated/subscribed wallpapers first
            discoveredFolders.Sort(delegate(DirectoryInfo a, DirectoryInfo b)
            {
                return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
            });

            foreach (DirectoryInfo dir in discoveredFolders)
            {
                if (items.Count >= maxItems) break;
                string projJson = System.IO.Path.Combine(dir.FullName, "project.json");
                if (!File.Exists(projJson) || !seenProjects.Add(projJson)) continue;

                try
                {
                    string json = File.ReadAllText(projJson, Encoding.UTF8);
                    string title = ExtractJsonString(json, "title");
                    string previewRel = ExtractJsonString(json, "preview");

                    string previewPath = null;
                    if (!string.IsNullOrWhiteSpace(previewRel))
                    {
                        string p = System.IO.Path.Combine(dir.FullName, previewRel.Replace('/', '\\'));
                        if (File.Exists(p)) previewPath = p;
                    }
                    if (previewPath == null)
                    {
                        string[] fallbacks = new string[] { "preview.jpg", "preview.png", "preview.gif", "preview.jpeg" };
                        foreach (string fb in fallbacks)
                        {
                            string p = System.IO.Path.Combine(dir.FullName, fb);
                            if (File.Exists(p)) { previewPath = p; break; }
                        }
                    }

                    if (previewPath == null) continue;
                    if (string.IsNullOrWhiteSpace(title)) title = dir.Name;

                    items.Add(new WallpaperItem
                    {
                        IsWallpaperEngine = true,
                        DisplayTitle = title.Trim(),
                        PreviewImagePath = previewPath,
                        ProjectJsonPath = projJson
                    });
                }
                catch { }
            }

            return items;
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string raw = m.Groups[1].Value;
            try { return Regex.Unescape(raw); }
            catch { return raw; }
        }

        public static bool ApplyWallpaperEngine(string projectJsonPath, int monitorIndex)
        {
            string exe = FindWallpaperEngineExe();
            if (string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(projectJsonPath) || !File.Exists(projectJsonPath))
                return false;

            try
            {
                string monArg = (monitorIndex >= 0) ? (" -monitor " + monitorIndex) : "";
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "-control openWallpaper -file \"" + projectJsonPath + "\"" + monArg,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Extracts a crisp, full-resolution (1080p/1440p/4K) image from a Wallpaper Engine project:
        /// 1. Video wallpapers (.mp4/.webm/.mkv/.mov): decodes a native-res frame via WPF MediaPlayer.
        /// 2. Folder high-res images or scene.pkg embedded PNG/JPEG textures (picks largest >= 640px wide).
        /// 3. Windows TranscodedWallpaper (when Wallpaper Engine's "Override wallpaper image" is enabled).
        /// </summary>
        public static BitmapSource ExtractHighResImage(string projectJsonPath, DateTime applyStartedUtc)
        {
            if (string.IsNullOrEmpty(projectJsonPath) || !File.Exists(projectJsonPath)) return null;
            string dir = System.IO.Path.GetDirectoryName(projectJsonPath);
            string mainFileRel = null;
            try
            {
                string json = File.ReadAllText(projectJsonPath, Encoding.UTF8);
                mainFileRel = ExtractJsonString(json, "file");
            }
            catch { }

            // 1. Video wallpaper -> extract crisp native-resolution frame via WPF MediaPlayer on an STA thread
            if (!string.IsNullOrWhiteSpace(mainFileRel))
            {
                string mainFile = System.IO.Path.Combine(dir, mainFileRel.Replace('/', '\\'));
                string ext = (System.IO.Path.GetExtension(mainFile) ?? "").ToLowerInvariant();
                if (File.Exists(mainFile) && (ext == ".mp4" || ext == ".webm" || ext == ".mkv" || ext == ".mov" || ext == ".wmv" || ext == ".avi"))
                {
                    BitmapSource videoFrame = ExtractVideoFrameSta(mainFile);
                    if (videoFrame != null && videoFrame.PixelWidth >= 640) return videoFrame;
                }
                else if (File.Exists(mainFile) && (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".bmp" || ext == ".webp"))
                {
                    BitmapSource img = TryLoadBitmapFromFile(mainFile);
                    if (img != null && img.PixelWidth >= 640) return img;
                }
            }

            // 2. Any high-res image inside the project folder (excluding small preview.* thumbnails)
            BitmapSource bestFolderImg = FindLargestImageInFolder(dir);
            if (bestFolderImg != null && bestFolderImg.PixelWidth >= 640) return bestFolderImg;

            // 3. Scene wallpaper -> scan scene.pkg / gifscene.pkg for embedded full-res PNG/JPEG textures
            string[] pkgNames = new string[] { "scene.pkg", "gifscene.pkg" };
            foreach (string pkg in pkgNames)
            {
                string pkgPath = System.IO.Path.Combine(dir, pkg);
                if (File.Exists(pkgPath))
                {
                    BitmapSource pkgImg = ExtractLargestImageFromPkg(pkgPath);
                    if (pkgImg != null && pkgImg.PixelWidth >= 640) return pkgImg;
                }
            }

            // 4. Wait briefly and check if Wallpaper Engine wrote a crisp full-res TranscodedWallpaper
            try
            {
                string transcoded = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
                for (int i = 0; i < 4; i++)
                {
                    if (File.Exists(transcoded) && File.GetLastWriteTimeUtc(transcoded) >= applyStartedUtc.AddSeconds(-2))
                    {
                        BitmapSource tc = TryLoadBitmapFromFile(transcoded);
                        if (tc != null && tc.PixelWidth >= 800) return tc;
                    }
                    Thread.Sleep(450);
                }
            }
            catch { }

            return null;
        }

        private static BitmapSource TryLoadBitmapFromFile(string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                return TryLoadBitmapFromBytes(bytes);
            }
            catch { return null; }
        }

        private static BitmapSource TryLoadBitmapFromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 128) return null;
            try
            {
                using (var ms = new MemoryStream(bytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch { return null; }
        }

        private static BitmapSource FindLargestImageInFolder(string dir)
        {
            BitmapSource best = null;
            long bestArea = 0;
            try
            {
                var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };
                foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
                {
                    string name = System.IO.Path.GetFileName(f);
                    if (name.StartsWith("preview.", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!exts.Contains(System.IO.Path.GetExtension(f))) continue;

                    BitmapSource bmp = TryLoadBitmapFromFile(f);
                    if (bmp == null) continue;
                    long area = (long)bmp.PixelWidth * bmp.PixelHeight;
                    if (area > bestArea && bmp.PixelWidth >= 640)
                    {
                        bestArea = area;
                        best = bmp;
                    }
                }
            }
            catch { }
            return best;
        }

        private static BitmapSource ExtractVideoFrameSta(string videoPath)
        {
            BitmapSource result = null;
            var done = new ManualResetEvent(false);

            Thread sta = new Thread(delegate()
            {
                try
                {
                    var player = new MediaPlayer();
                    player.IsMuted = true;
                    player.ScrubbingEnabled = true;

                    bool opened = false;
                    bool failed = false;
                    player.MediaOpened += delegate { opened = true; };
                    player.MediaFailed += delegate { failed = true; };

                    player.Open(new Uri(videoPath, UriKind.Absolute));
                    player.Pause();

                    // Pump WPF dispatcher on this STA thread until video opens (max 3.5s)
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(3500);
                    while (!opened && !failed && DateTime.UtcNow < deadline)
                    {
                        DoEvents();
                        Thread.Sleep(25);
                    }

                    if (opened && !failed && player.NaturalVideoWidth > 0 && player.NaturalVideoHeight > 0)
                    {
                        // Seek to 1.0s (or 25% of duration) so we skip any black fade-in frame
                        TimeSpan seekPos = TimeSpan.FromSeconds(1.0);
                        if (player.NaturalDuration.HasTimeSpan)
                        {
                            double totalSec = player.NaturalDuration.TimeSpan.TotalSeconds;
                            if (totalSec > 0.4 && totalSec < 2.5) seekPos = TimeSpan.FromSeconds(totalSec * 0.35);
                            else if (totalSec <= 0.4) seekPos = TimeSpan.Zero;
                        }
                        player.Position = seekPos;

                        // Wait briefly for MediaPlayer to decode the seeked frame
                        DateTime renderWait = DateTime.UtcNow.AddMilliseconds(420);
                        while (DateTime.UtcNow < renderWait)
                        {
                            DoEvents();
                            Thread.Sleep(25);
                        }

                        int vw = player.NaturalVideoWidth;
                        int vh = player.NaturalVideoHeight;
                        if (vw > 2560)
                        {
                            vh = (int)Math.Round(vh * (2560.0 / vw));
                            vw = 2560;
                        }

                        var dv = new DrawingVisual();
                        using (DrawingContext dc = dv.RenderOpen())
                        {
                            dc.DrawVideo(player, new Rect(0, 0, vw, vh));
                        }
                        var rtb = new RenderTargetBitmap(vw, vh, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(dv);
                        rtb.Freeze();

                        if (HasVisibleImageContent(rtb))
                        {
                            result = rtb;
                        }
                    }

                    player.Close();
                }
                catch { }
                finally
                {
                    done.Set();
                }
            });
            sta.SetApartmentState(ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
            done.WaitOne(5000);
            return result;
        }

        private static void DoEvents()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new DispatcherOperationCallback(delegate(object f)
                {
                    ((DispatcherFrame)f).Continue = false;
                    return null;
                }), frame);
            Dispatcher.PushFrame(frame);
        }

        private static BitmapSource ExtractLargestImageFromPkg(string pkgPath)
        {
            try
            {
                var fi = new FileInfo(pkgPath);
                if (!fi.Exists || fi.Length > 120L * 1024 * 1024) return null; // Cap at 120MB for speed

                byte[] data = File.ReadAllBytes(pkgPath);
                BitmapSource best = null;
                long bestArea = 0;

                // Scan for embedded PNGs (89 50 4E 47 0D 0A 1A 0A ... IEND)
                for (int i = 0; i < data.Length - 64; i++)
                {
                    if (data[i] == 0x89 && data[i + 1] == 0x50 && data[i + 2] == 0x4E && data[i + 3] == 0x47 &&
                        data[i + 4] == 0x0D && data[i + 5] == 0x0A && data[i + 6] == 0x1A && data[i + 7] == 0x0A)
                    {
                        // Read PNG IHDR width/height immediately (big-endian at offset +16, +20)
                        int pw = (data[i + 16] << 24) | (data[i + 17] << 16) | (data[i + 18] << 8) | data[i + 19];
                        int ph = (data[i + 20] << 24) | (data[i + 21] << 16) | (data[i + 22] << 8) | data[i + 23];
                        if (pw >= 640 && ph >= 360 && pw <= 8192 && ph <= 8192 && (long)pw * ph > bestArea)
                        {
                            // Find IEND chunk (49 45 4E 44 AE 42 60 82)
                            int endPos = -1;
                            int maxSearch = Math.Min(data.Length - 8, i + 25 * 1024 * 1024);
                            for (int j = i + 24; j < maxSearch; j++)
                            {
                                if (data[j] == 0x49 && data[j + 1] == 0x45 && data[j + 2] == 0x4E && data[j + 3] == 0x44 &&
                                    data[j + 4] == 0xAE && data[j + 5] == 0x42 && data[j + 6] == 0x60 && data[j + 7] == 0x82)
                                {
                                    endPos = j + 8;
                                    break;
                                }
                            }
                            if (endPos > i)
                            {
                                byte[] slice = new byte[endPos - i];
                                Buffer.BlockCopy(data, i, slice, 0, slice.Length);
                                BitmapSource bmp = TryLoadBitmapFromBytes(slice);
                                if (bmp != null && (long)bmp.PixelWidth * bmp.PixelHeight > bestArea)
                                {
                                    bestArea = (long)bmp.PixelWidth * bmp.PixelHeight;
                                    best = bmp;
                                }
                                i = endPos - 1;
                            }
                        }
                    }
                    // Also scan for embedded JPEGs (FF D8 FF E0/E1/DB)
                    else if (data[i] == 0xFF && data[i + 1] == 0xD8 && data[i + 2] == 0xFF &&
                             (data[i + 3] == 0xE0 || data[i + 3] == 0xE1 || data[i + 3] == 0xDB))
                    {
                        int endPos = -1;
                        int maxSearch = Math.Min(data.Length - 2, i + 12 * 1024 * 1024);
                        for (int j = i + 64; j < maxSearch; j++)
                        {
                            if (data[j] == 0xFF && data[j + 1] == 0xD9)
                            {
                                endPos = j + 2;
                                break;
                            }
                        }
                        if (endPos > i + 10000)
                        {
                            byte[] slice = new byte[endPos - i];
                            Buffer.BlockCopy(data, i, slice, 0, slice.Length);
                            BitmapSource bmp = TryLoadBitmapFromBytes(slice);
                            if (bmp != null && bmp.PixelWidth >= 640 && (long)bmp.PixelWidth * bmp.PixelHeight > bestArea)
                            {
                                bestArea = (long)bmp.PixelWidth * bmp.PixelHeight;
                                best = bmp;
                            }
                            i = endPos - 1;
                        }
                    }
                }
                return best;
            }
            catch { return null; }
        }

        public static bool HasVisibleImageContent(BitmapSource src)
        {
            try
            {
                BitmapSource bgra = (src.Format == PixelFormats.Bgra32)
                    ? src
                    : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth;
                int h = bgra.PixelHeight;
                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                bgra.CopyPixels(pixels, stride, 0);

                int nonDark = 0;
                int samples = 0;
                int stepX = Math.Max(1, w / 20);
                int stepY = Math.Max(1, h / 12);
                for (int y = stepY; y < h - stepY; y += stepY)
                {
                    int row = y * stride;
                    for (int x = stepX; x < w - stepX; x += stepX)
                    {
                        int idx = row + x * 4;
                        int lum = pixels[idx] + pixels[idx + 1] + pixels[idx + 2];
                        if (lum > 36) nonDark++;
                        samples++;
                    }
                }
                return samples > 0 && ((double)nonDark / samples) > 0.08;
            }
            catch { return true; }
        }

        public static void SyncVideoToStartPage(string projectJsonPath)
        {
            if (string.IsNullOrEmpty(projectJsonPath) || !File.Exists(projectJsonPath)) return;
            try
            {
                string dir = System.IO.Path.GetDirectoryName(projectJsonPath);
                string mainFileRel = null;
                try
                {
                    string json = File.ReadAllText(projectJsonPath, Encoding.UTF8);
                    mainFileRel = ExtractJsonString(json, "file");
                }
                catch { }

                string videoSource = null;
                var webVideoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp4", ".webm", ".mov", ".ogg" };

                if (!string.IsNullOrWhiteSpace(mainFileRel))
                {
                    string candidate = System.IO.Path.Combine(dir, mainFileRel.Replace('/', '\\'));
                    if (File.Exists(candidate) && webVideoExts.Contains(System.IO.Path.GetExtension(candidate) ?? ""))
                    {
                        videoSource = candidate;
                    }
                }

                // Fallback: look for the largest browser-playable video file inside the workshop folder
                if (videoSource == null)
                {
                    long largest = 0;
                    foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
                    {
                        if (!webVideoExts.Contains(System.IO.Path.GetExtension(f) ?? "")) continue;
                        long len = new FileInfo(f).Length;
                        if (len > largest)
                        {
                            largest = len;
                            videoSource = f;
                        }
                    }
                }

                if (videoSource == null) return;

                string ext = (System.IO.Path.GetExtension(videoSource) ?? ".mp4").ToLowerInvariant();
                if (ext == ".mov") ext = ".mp4";
                string destFileName = "wallpaper-video" + ext;

                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string[] startDirs = new string[]
                {
                    System.IO.Path.Combine(userProfile, ".config", "noctalia", "startpage"),
                    RiceRepo.Sub("startpage")
                };

                long ts = DateTime.UtcNow.Ticks;
                foreach (string startDir in startDirs)
                {
                    try
                    {
                        if (!Directory.Exists(startDir)) Directory.CreateDirectory(startDir);
                        // Clean old video extensions
                        string[] oldVideos = new string[] { "wallpaper-video.mp4", "wallpaper-video.webm", "wallpaper-video.ogg" };
                        foreach (string ov in oldVideos)
                        {
                            if (!string.Equals(ov, destFileName, StringComparison.OrdinalIgnoreCase))
                            {
                                string ovPath = System.IO.Path.Combine(startDir, ov);
                                if (File.Exists(ovPath)) { try { File.Delete(ovPath); } catch { } }
                            }
                        }

                        File.Copy(videoSource, System.IO.Path.Combine(startDir, destFileName), true);

                        string themeJsPath = System.IO.Path.Combine(startDir, "theme.js");
                        if (File.Exists(themeJsPath))
                        {
                            string js = File.ReadAllText(themeJsPath, Encoding.UTF8);
                            if (js.Contains("wallpaperVideo:"))
                            {
                                js = Regex.Replace(js, "wallpaperVideo:\\s*\"[^\"]*\"", "wallpaperVideo: \"" + destFileName + "?t=" + ts.ToString() + "\"");
                            }
                            else
                            {
                                js = js.Replace("};", "  wallpaperVideo: \"" + destFileName + "?t=" + ts.ToString() + "\"\r\n};");
                            }
                            File.WriteAllText(themeJsPath, js, Encoding.UTF8);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static void SaveCrispFrameToRice(BitmapSource bmpSrc)
        {
            if (bmpSrc == null) return;
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string noctaliaDir = System.IO.Path.Combine(userProfile, ".config", "noctalia");
                if (!Directory.Exists(noctaliaDir)) Directory.CreateDirectory(noctaliaDir);
                string currentWpPath = System.IO.Path.Combine(noctaliaDir, "current-wallpaper.jpg");

                var encoder = new JpegBitmapEncoder();
                encoder.QualityLevel = 92;
                encoder.Frames.Add(BitmapFrame.Create(bmpSrc));
                string tmp = currentWpPath + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(fs);
                }
                File.Copy(tmp, currentWpPath, true);
                try { File.Delete(tmp); } catch { }

                string[] startDirs = new string[]
                {
                    System.IO.Path.Combine(noctaliaDir, "startpage"),
                    RiceRepo.Sub("startpage")
                };
                long ts = DateTime.UtcNow.Ticks;
                foreach (string startDir in startDirs)
                {
                    try
                    {
                        if (!Directory.Exists(startDir)) Directory.CreateDirectory(startDir);
                        File.Copy(currentWpPath, System.IO.Path.Combine(startDir, "wallpaper.jpg"), true);
                        string themeJsPath = System.IO.Path.Combine(startDir, "theme.js");
                        if (File.Exists(themeJsPath))
                        {
                            string js = File.ReadAllText(themeJsPath, Encoding.UTF8);
                            js = Regex.Replace(js, @"wallpaper\.jpg\?t=\d+", "wallpaper.jpg?t=" + ts.ToString());
                            File.WriteAllText(themeJsPath, js, Encoding.UTF8);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static void CloseWallpaperEngineIfRunning(int monitorIndex)
        {
            bool running = false;
            try
            {
                if (Process.GetProcessesByName("wallpaper64").Length > 0 ||
                    Process.GetProcessesByName("wallpaper32").Length > 0)
                {
                    running = true;
                }
            }
            catch { }

            if (!running) return;

            string exe = FindWallpaperEngineExe();
            if (string.IsNullOrEmpty(exe)) return;

            try
            {
                string monArg = (monitorIndex >= 0) ? (" -monitor " + monitorIndex) : "";
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "-control closeWallpaper" + monArg,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
            }
            catch { }
        }
    }

    public class SelectorWindow : Window
    {
        private const int MaxVisibleHalf = 8;
        private const double StripGap = 7.0;
        private const double TopBarOffsetDip = 52.0;

        private readonly string _noctaliaWallpapersDir;
        private readonly object _cacheLock = new object();
        private readonly List<WallpaperItem> _allWallpapers = new List<WallpaperItem>();
        private readonly List<WallpaperItem> _wallpapers = new List<WallpaperItem>();
        private readonly Dictionary<string, BitmapImage> _thumbCache = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Point> _focalCache = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);

        private int _filterMode = 0; // 0 = All, 1 = Static, 2 = Wallpaper Engine (Live)
        private int _selectedIndex = 0;
        private bool _isOpen = false;
        private bool _isTransitioning = false;
        private bool _needsRescan = false;
        private FileSystemWatcher _watcher;

        private Grid _rootGrid;
        private Image _bgDesktopImage;
        private Border _dimOverlay;
        private Canvas _carouselCanvas;
        private TextBlock _titleText;
        private Border _footerPill;
        private Border[] _filterPills = new Border[3];

        private Image _transitionImage;
        private ScaleTransform _transitionScale;

        // 180Hz Smooth Spring Carousel state & reusable zero-GC card pool
        private double _targetPos = 0.0;
        private double _visualPos = 0.0;
        private bool _springRunning = false;
        private Stopwatch _springWatch = new Stopwatch();
        private long _lastSpringTicks = 0;

        private const int PoolSize = 19; // -9 .. +9
        private Border[] _cardPool;
        private Border[] _badgePool;
        private string[] _cardBoundPath;
        private int[] _cardBoundIdx;
        private readonly HashSet<string> _pendingDecodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Brush FallbackCardBg = CreateFrozenBrush(Color.FromRgb(26, 24, 38));
        private static readonly Brush CenterStaticBorder = CreateFrozenBrush(Color.FromRgb(243, 195, 190));
        private static readonly Brush CenterLiveBorder = CreateFrozenBrush(Color.FromRgb(116, 224, 198));
        private static readonly Brush SideCardBorder = CreateFrozenBrush(Color.FromArgb(45, 255, 255, 255));
        private static readonly DropShadowEffect CenterCardShadow = CreateFrozenShadow();

        private static Brush CreateFrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static DropShadowEffect CreateFrozenShadow()
        {
            var e = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 4, Opacity = 0.62 };
            e.Freeze();
            return e;
        }

        public SelectorWindow()
        {
            Title = "Noctalia Wallpaper Selector";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            // Topmost = true guarantees it always opens in front of all normal apps;
            // we position it right beneath the YASB bar HWND via SetWindowPos so the floating pills stay on top!
            Topmost = true;
            Background = new SolidColorBrush(Color.FromRgb(18, 17, 26));

            _noctaliaWallpapersDir = RiceRepo.WallpapersDir();
            if (!Directory.Exists(_noctaliaWallpapersDir))
            {
                try { Directory.CreateDirectory(_noctaliaWallpapersDir); } catch { }
            }

            BuildUi();
            SetupFolderWatcher();

            PreviewKeyDown += OnKeyDown;
            PreviewMouseWheel += OnMouseWheel;
        }

        public void PrewarmAndStart(bool showImmediately)
        {
            // Pre-warm HWND offscreen so first toggle has zero WPF startup latency
            Left = -10000;
            Top = -10000;
            Width = 10;
            Height = 10;
            Show();
            Hide();

            if (showImmediately)
            {
                ScanWallpapersSync();
                ShowSelector();
                PredecodeThumbnailsAsync();
            }
            else
            {
                // Background scan & pre-decode all thumbnails while sitting idle in RAM
                ThreadPool.QueueUserWorkItem(delegate(object st)
                {
                    ScanWallpapersSync();
                    PredecodeAllThumbnails();
                });
            }
        }

        private void SetupFolderWatcher()
        {
            try
            {
                _watcher = new FileSystemWatcher(_noctaliaWallpapersDir);
                _watcher.IncludeSubdirectories = true;
                _watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite;
                FileSystemEventHandler markDirty = (s, e) => { _needsRescan = true; };
                _watcher.Created += markDirty;
                _watcher.Deleted += markDirty;
                _watcher.Renamed += (s, e) => { _needsRescan = true; };
                _watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        public void ToggleSelector()
        {
            if (_isTransitioning) return;
            if (_isOpen)
            {
                HideSelector();
            }
            else
            {
                ShowSelector();
            }
        }

        private readonly HashSet<int> _liveMonitors = new HashSet<int>();
        private Int32Rect _activePhysMon = new Int32Rect(0, 0, 1920, 1080);

        private void ShowSelector()
        {
            if (_isOpen || _isTransitioning) return;

            if (_needsRescan || _wallpapers.Count == 0)
            {
                _needsRescan = false;
                ScanWallpapersSync();
                PredecodeThumbnailsAsync();
            }

            // Cover whichever monitor the cursor is on (multi-monitor aware, 1px shy of bottom so YASB stays visible)
            Int32Rect physMon = NativeWallpaper.GetCursorMonitorPhysicalRect();
            _activePhysMon = physMon;
            double dpiX = 1.0, dpiY = 1.0;
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                dpiX = src.CompositionTarget.TransformToDevice.M11;
                dpiY = src.CompositionTarget.TransformToDevice.M22;
            }
            double fullW = physMon.Width / dpiX;
            double fullH = physMon.Height / dpiY;
            Left = physMon.X / dpiX;
            Top = physMon.Y / dpiY;
            Width = fullW;
            Height = Math.Max(200.0, fullH - 1.0);

            _bgDesktopImage.Source = NativeWallpaper.CaptureRegion(physMon.X, physMon.Y, physMon.Width, Math.Max(1, physMon.Height - 1));

            _transitionImage.Width = fullW;
            _transitionImage.Height = fullH;
            _transitionImage.Margin = new Thickness(0);
            _transitionImage.VerticalAlignment = VerticalAlignment.Top;
            _transitionImage.HorizontalAlignment = HorizontalAlignment.Left;

            // Reset transition layer & UI visibility
            _transitionImage.Visibility = Visibility.Collapsed;
            _transitionImage.Source = null;
            _carouselCanvas.BeginAnimation(OpacityProperty, null);
            _footerPill.BeginAnimation(OpacityProperty, null);
            _carouselCanvas.Opacity = 1.0;
            _footerPill.Opacity = 1.0;
            _dimOverlay.Opacity = 1.0;

            _isOpen = true;
            _targetPos = _selectedIndex;
            _visualPos = _selectedIndex;
            RenderCarousel(false);

            Show();
            BringInFrontBelowYasb();
            Activate();
            Focus();

            // Smooth 160ms fade-in for the carousel & footer
            var openEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            var openDur = new Duration(TimeSpan.FromMilliseconds(160));
            _dimOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, openDur) { EasingFunction = openEase });
            _carouselCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, openDur) { EasingFunction = openEase });
            _footerPill.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, openDur) { EasingFunction = openEase });
        }

        private void BringInFrontBelowYasb()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                IntPtr yasbHwnd = NativeWallpaper.FindYasbBarHwnd();
                IntPtr insertAfter = (yasbHwnd != IntPtr.Zero) ? yasbHwnd : NativeWallpaper.HWND_TOPMOST;
                NativeWallpaper.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
                    NativeWallpaper.SWP_NOMOVE | NativeWallpaper.SWP_NOSIZE | NativeWallpaper.SWP_SHOWWINDOW);
                NativeWallpaper.SetForegroundWindow(hwnd);
            }
        }

        private void HideSelector()
        {
            StopSpringLoop();
            _isOpen = false;
            _isTransitioning = false;
            _transitionImage.Visibility = Visibility.Collapsed;
            _transitionImage.Source = null;
            _bgDesktopImage.Source = null;
            Hide();
            ThreadPool.QueueUserWorkItem(delegate { NativeWallpaper.TrimWorkingSet(); });
        }

        private void ScanWallpapersSync()
        {
            var found = new List<WallpaperItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var validExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };

            Action<string, bool> scanDir = delegate(string dir, bool recursive)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                try
                {
                    var opt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                    foreach (string f in Directory.GetFiles(dir, "*.*", opt))
                    {
                        string ext = System.IO.Path.GetExtension(f);
                        if (validExts.Contains(ext) && seen.Add(f))
                        {
                            found.Add(new WallpaperItem
                            {
                                IsWallpaperEngine = false,
                                DisplayTitle = System.IO.Path.GetFileNameWithoutExtension(f),
                                PreviewImagePath = f,
                                ProjectJsonPath = null
                            });
                            if (found.Count >= 60) return;
                        }
                    }
                }
                catch { }
            };

            scanDir(_noctaliaWallpapersDir, true);

            // Discover Wallpaper Engine Steam Workshop & local projects
            List<WallpaperItem> weItems = WallpaperEngineBridge.ScanWallpaperEngineItems(80);
            found.AddRange(weItems);

            string currentWp = NativeWallpaper.GetCurrentWallpaperPath();
            lock (_cacheLock)
            {
                _allWallpapers.Clear();
                _allWallpapers.AddRange(found);
                RebuildFilteredListLocked(currentWp);
            }
        }

        private void RebuildFilteredListLocked(string preferredPath)
        {
            _wallpapers.Clear();
            foreach (WallpaperItem item in _allWallpapers)
            {
                if (_filterMode == 1 && item.IsWallpaperEngine) continue;
                if (_filterMode == 2 && !item.IsWallpaperEngine) continue;
                _wallpapers.Add(item);
            }
            if (!string.IsNullOrEmpty(preferredPath))
            {
                int idx = _wallpapers.FindIndex(p => string.Equals(p.PreviewImagePath, preferredPath, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) _selectedIndex = idx;
            }
            if (_selectedIndex >= _wallpapers.Count) _selectedIndex = 0;
            if (_selectedIndex < 0) _selectedIndex = 0;
        }

        private void PredecodeThumbnailsAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate(object st) { PredecodeAllThumbnails(); });
        }

        private readonly Queue<string> _thumbLru = new Queue<string>();
        private const int MaxCachedThumbs = 28;

        private void PredecodeAllThumbnails()
        {
            List<WallpaperItem> snapshot;
            int startIdx;
            lock (_cacheLock)
            {
                snapshot = new List<WallpaperItem>(_wallpapers);
                startIdx = _selectedIndex;
            }
            // Only pre-decode the first 12 visible thumbnails around the current wallpaper (saves 100+ MB RAM!)
            int count = snapshot.Count;
            int toDecode = Math.Min(count, 12);
            for (int offset = 0; offset < toDecode; offset++)
            {
                int rel = (offset % 2 == 0) ? (offset / 2) : -((offset + 1) / 2);
                int idx = (((startIdx + rel) % count) + count) % count;
                WallpaperItem item = snapshot[idx];
                if (item != null && !string.IsNullOrEmpty(item.PreviewImagePath))
                {
                    GetThumbnail(item.PreviewImagePath);
                }
            }
            NativeWallpaper.TrimWorkingSet();
        }

        private BitmapImage GetThumbnail(string path)
        {
            lock (_cacheLock)
            {
                BitmapImage cached;
                if (_thumbCache.TryGetValue(path, out cached)) return cached;
            }

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelHeight = 360;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                Point focal = ComputeSmartFocalPoint(bmp);

                lock (_cacheLock)
                {
                    if (!_thumbCache.ContainsKey(path))
                    {
                        _thumbCache[path] = bmp;
                        _thumbLru.Enqueue(path);
                        while (_thumbLru.Count > MaxCachedThumbs)
                        {
                            string oldest = _thumbLru.Dequeue();
                            if (!string.Equals(oldest, path, StringComparison.OrdinalIgnoreCase))
                            {
                                _thumbCache.Remove(oldest);
                            }
                        }
                    }
                    _focalCache[path] = focal;
                }
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private Point GetFocalPoint(string path)
        {
            lock (_cacheLock)
            {
                Point pt;
                if (_focalCache.TryGetValue(path, out pt)) return pt;
            }
            return new Point(0.5, 0.35);
        }

        /// <summary>
        /// Fast (~2ms) zero-dependency anime & portrait face / subject focal-point detector.
        /// Combines upper-frame skin-tone clustering with local facial-feature edge density
        /// (eyes/eyelashes/hairline next to skin) so vertical strips lock onto character faces
        /// instead of torsos or empty backgrounds, with a general saliency fallback for landscapes.
        /// </summary>
        private static Point ComputeSmartFocalPoint(BitmapSource src)
        {
            try
            {
                int w = src.PixelWidth;
                int h = src.PixelHeight;
                if (w < 16 || h < 16) return new Point(0.5, 0.35);

                // Ensure BGRA32 pixel format for direct byte indexing
                BitmapSource bgra = (src.Format == PixelFormats.Bgra32)
                    ? src
                    : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                bgra.CopyPixels(pixels, stride, 0);

                // Sample onto a compact grid (~120 x 68) for instant analysis
                int gw = Math.Min(120, w);
                int gh = Math.Min(68, h);
                double stepX = (double)w / gw;
                double stepY = (double)h / gh;

                float[,] lum = new float[gw, gh];
                float[,] skin = new float[gw, gh];
                float[,] sat = new float[gw, gh];

                for (int gy = 0; gy < gh; gy++)
                {
                    int py = Math.Min(h - 1, (int)(gy * stepY));
                    int rowOff = py * stride;
                    for (int gx = 0; gx < gw; gx++)
                    {
                        int px = Math.Min(w - 1, (int)(gx * stepX));
                        int idx = rowOff + px * 4;
                        int b = pixels[idx];
                        int g = pixels[idx + 1];
                        int r = pixels[idx + 2];

                        lum[gx, gy] = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;

                        int maxC = Math.Max(r, Math.Max(g, b));
                        int minC = Math.Min(r, Math.Min(g, b));
                        float s = (maxC > 0) ? (float)(maxC - minC) / maxC : 0f;
                        sat[gx, gy] = s;

                        // Broad anime + realistic skin-tone detector (ivory-peach, warm-pink, tan)
                        // Rejects pure white backgrounds (s < 0.04) and oversaturated reds/oranges (s > 0.58)
                        bool isSkin = (r > 135 && g > 95 && b > 75 &&
                                       r >= g && g >= b - 8 &&
                                       (r - b) >= 10 && (r - b) <= 105 &&
                                       s >= 0.045f && s <= 0.58f);
                        skin[gx, gy] = isSkin ? 1.0f : 0.0f;
                    }
                }

                // Compute local luminance edge energy (eyes, eyelashes, eyebrows, hairline)
                float[,] edge = new float[gw, gh];
                for (int gy = 1; gy < gh - 1; gy++)
                {
                    for (int gx = 1; gx < gw - 1; gx++)
                    {
                        float dx = lum[gx + 1, gy] - lum[gx - 1, gy];
                        float dy = lum[gx, gy + 1] - lum[gx, gy - 1];
                        edge[gx, gy] = (float)Math.Sqrt(dx * dx + dy * dy);
                    }
                }

                // Score each cell: face regions have BOTH skin nearby AND strong eye/feature edges,
                // concentrated in the upper 68% of the frame (avoiding torsos/legs/midriffs).
                double[] colFace = new double[gw];
                double[] colSaliency = new double[gw];
                double totalFaceEnergy = 0.0;

                int winR = 4; // local neighborhood radius (~6% of width)
                for (int gx = winR; gx < gw - winR; gx++)
                {
                    double xNorm = (double)gx / gw;
                    // Gentle center preference so edge artifacts don't win ties
                    double xPrior = 1.0 - 0.18 * Math.Abs(xNorm - 0.5);

                    for (int gy = 2; gy < gh - 2; gy++)
                    {
                        double yNorm = (double)gy / gh;

                        // Vertical prior for faces: peaks at y = 0.12..0.52, drops off sharply in lower third
                        double yFacePrior;
                        if (yNorm < 0.06) yFacePrior = 0.25;
                        else if (yNorm <= 0.52) yFacePrior = 1.0;
                        else if (yNorm <= 0.72) yFacePrior = 1.0 - (yNorm - 0.52) * 3.5;
                        else yFacePrior = 0.12;

                        // General saliency for fallback (landscapes / non-character art)
                        colSaliency[gx] += (edge[gx, gy] * 1.4 + sat[gx, gy] * 0.35) * xPrior;

                        // Local skin density + local edge density in a small patch around (gx, gy)
                        if (yFacePrior > 0.15)
                        {
                            float localSkin = 0f;
                            float localEdge = 0f;
                            int samples = 0;
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int ny = gy + dy;
                                if (ny < 1 || ny >= gh - 1) continue;
                                for (int dx = -winR; dx <= winR; dx += 2)
                                {
                                    int nx = gx + dx;
                                    localSkin += skin[nx, ny];
                                    localEdge += edge[nx, ny];
                                    samples++;
                                }
                            }
                            if (samples > 0)
                            {
                                float skinRatio = localSkin / samples;
                                float edgeAvg = localEdge / samples;

                                // A face patch has moderate-to-high skin (15%–85%) paired with crisp eye/hair edges!
                                // Pure blank skin (torso/arm) has very low edgeAvg, so skinRatio * edgeAvg stays small.
                                if (skinRatio >= 0.14f && skinRatio <= 0.90f && edgeAvg >= 0.06f)
                                {
                                    double faceVal = skinRatio * Math.Min(edgeAvg, 0.45f) * yFacePrior * xPrior;
                                    colFace[gx] += faceVal;
                                    totalFaceEnergy += faceVal;
                                }
                            }
                        }
                    }
                }

                // Choose face-focused curve if a clear character face was detected; otherwise fallback to saliency
                double[] activeCurve = (totalFaceEnergy > 1.8) ? colFace : colSaliency;

                // Smooth horizontally with a window matching the vertical strip width (~14% of image width)
                int smoothR = Math.Max(3, gw / 14);
                double bestScore = -1.0;
                int bestX = gw / 2;

                for (int gx = smoothR; gx < gw - smoothR; gx++)
                {
                    double sum = 0.0;
                    for (int k = -smoothR; k <= smoothR; k++)
                    {
                        sum += activeCurve[gx + k];
                    }
                    if (sum > bestScore)
                    {
                        bestScore = sum;
                        bestX = gx;
                    }
                }

                double focalX = Math.Max(0.08, Math.Min(0.92, (double)bestX / gw));
                return new Point(focalX, 0.35);
            }
            catch
            {
                return new Point(0.5, 0.35);
            }
        }

        private void BuildUi()
        {
            _rootGrid = new Grid { ClipToBounds = true };

            _bgDesktopImage = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_bgDesktopImage, BitmapScalingMode.Linear);
            _rootGrid.Children.Add(_bgDesktopImage);

            _dimOverlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(115, 14, 13, 22))
            };
            _dimOverlay.MouseLeftButtonDown += (s, e) =>
            {
                if (!_isTransitioning) HideSelector();
            };
            _rootGrid.Children.Add(_dimOverlay);

            _carouselCanvas = new Canvas { Background = Brushes.Transparent };
            _rootGrid.Children.Add(_carouselCanvas);

            var footerStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Clickable ALL / STATIC / LIVE filter pills
            string[] filterNames = new string[] { "ALL", "STATIC", "LIVE" };
            var filterGroup = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var filterRow = new StackPanel { Orientation = Orientation.Horizontal };
            for (int fi = 0; fi < 3; fi++)
            {
                int capturedMode = fi;
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 3, 8, 3),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = filterNames[fi],
                        FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.Bold
                    }
                };
                pill.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    if (_isTransitioning) return;
                    SetFilterMode(capturedMode);
                };
                _filterPills[fi] = pill;
                filterRow.Children.Add(pill);
            }
            filterGroup.Child = filterRow;
            footerStack.Children.Add(filterGroup);

            _titleText = new TextBlock
            {
                Text = "Wallpapers",
                Foreground = new SolidColorBrush(Color.FromRgb(243, 195, 190)),
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            var hintText = new TextBlock
            {
                Text = "Scroll / ←→: Glide   •   Enter / Click: Apply   •   Tab: Filter   •   O: Folder   •   Esc: Close",
                Foreground = new SolidColorBrush(Color.FromRgb(198, 192, 214)),
                FontFamily = new FontFamily("JetBrainsMono NFP, JetBrainsMono NF, Cascadia Mono, Segoe UI"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            footerStack.Children.Add(_titleText);
            footerStack.Children.Add(hintText);

            _footerPill = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(228, 20, 20, 30)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 7, 16, 7),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 28),
                Child = footerStack
            };
            _rootGrid.Children.Add(_footerPill);

            InitCardPool();
            UpdateFilterPillsVisual();

            _transitionScale = new ScaleTransform(1.0, 1.0);
            // Pure GPU-composited crossfade + gentle scale settle (no CPU EllipseGeometry clip!)
            _transitionImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                Visibility = Visibility.Collapsed,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _transitionScale
            };
            RenderOptions.SetBitmapScalingMode(_transitionImage, BitmapScalingMode.Linear);
            _rootGrid.Children.Add(_transitionImage);

            Content = _rootGrid;
        }

        private void InitCardPool()
        {
            _cardPool = new Border[PoolSize];
            _badgePool = new Border[PoolSize];
            _cardBoundPath = new string[PoolSize];
            _cardBoundIdx = new int[PoolSize];

            for (int i = 0; i < PoolSize; i++)
            {
                int poolSlot = i;
                var liveBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(215, 18, 22, 32)),
                    BorderBrush = CenterLiveBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 2, 5, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(6, 6, 0, 0),
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = "LIVE",
                        Foreground = new SolidColorBrush(Color.FromRgb(130, 240, 214)),
                        FontFamily = new FontFamily("JetBrainsMono NFP, Segoe UI"),
                        FontSize = 8.5,
                        FontWeight = FontWeights.Bold
                    }
                };

                var card = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = FallbackCardBg,
                    BorderBrush = SideCardBorder,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Visibility = Visibility.Collapsed,
                    Child = liveBadge
                };

                card.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    if (_isTransitioning) return;
                    int clickedIdx = _cardBoundIdx[poolSlot];
                    int count;
                    lock (_cacheLock) { count = _wallpapers.Count; }
                    if (count == 0) return;

                    if (clickedIdx == _selectedIndex && Math.Abs(_targetPos - _visualPos) < 0.35)
                    {
                        ApplySelectedWallpaper();
                    }
                    else
                    {
                        // Shortest modular step to glide smoothly to the clicked card
                        int diff = clickedIdx - _selectedIndex;
                        if (diff > count / 2) diff -= count;
                        else if (diff < -count / 2) diff += count;
                        StepSelection(diff);
                    }
                };

                _cardPool[i] = card;
                _badgePool[i] = liveBadge;
                _carouselCanvas.Children.Add(card);
            }
        }

        private void UpdateFilterPillsVisual()
        {
            for (int i = 0; i < 3; i++)
            {
                if (_filterPills[i] == null) continue;
                bool active = (_filterMode == i);
                _filterPills[i].Background = active ? CenterStaticBorder : Brushes.Transparent;
                var tb = _filterPills[i].Child as TextBlock;
                if (tb != null)
                {
                    tb.Foreground = active
                        ? new SolidColorBrush(Color.FromRgb(20, 20, 28))
                        : new SolidColorBrush(Color.FromRgb(198, 192, 214));
                }
            }
        }

        private void SetFilterMode(int mode)
        {
            _filterMode = mode % 3;
            lock (_cacheLock) { RebuildFilteredListLocked(null); }
            _targetPos = _selectedIndex;
            _visualPos = _selectedIndex;
            UpdateFilterPillsVisual();
            RenderCarousel(false);
        }

        private BitmapImage GetThumbnailNonBlocking(string path)
        {
            lock (_cacheLock)
            {
                BitmapImage cached;
                if (_thumbCache.TryGetValue(path, out cached)) return cached;
                if (_pendingDecodes.Contains(path)) return null;
                _pendingDecodes.Add(path);
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                var bmp = GetThumbnail(path);
                lock (_cacheLock) { _pendingDecodes.Remove(path); }
                if (bmp != null)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_isOpen && !_isTransitioning) LayoutCarouselAt(_visualPos);
                    }));
                }
            });
            return null;
        }

        private void StartSpringLoop()
        {
            if (_springRunning) return;
            _springRunning = true;
            _springWatch.Restart();
            _lastSpringTicks = 0;
            CompositionTarget.Rendering += OnSpringFrame;
        }

        private void StopSpringLoop()
        {
            if (!_springRunning) return;
            _springRunning = false;
            CompositionTarget.Rendering -= OnSpringFrame;
            _springWatch.Stop();
        }

        private void OnSpringFrame(object sender, EventArgs e)
        {
            if (!_isOpen || _isTransitioning)
            {
                StopSpringLoop();
                return;
            }

            long now = _springWatch.ElapsedTicks;
            double dt = (now - _lastSpringTicks) / (double)Stopwatch.Frequency;
            _lastSpringTicks = now;
            if (dt <= 0 || dt > 0.05) dt = 0.016;

            double diff = _targetPos - _visualPos;
            if (Math.Abs(diff) < 0.0015)
            {
                _visualPos = _targetPos;
                LayoutCarouselAt(_visualPos);
                StopSpringLoop();
                return;
            }

            // Crisp, ultra-smooth exponential glide (180Hz-native)
            double factor = 1.0 - Math.Exp(-16.5 * dt);
            _visualPos += diff * factor;
            LayoutCarouselAt(_visualPos);
        }

        private void RenderCarousel(bool animate)
        {
            UpdateFilterPillsVisual();
            if (animate)
            {
                StartSpringLoop();
            }
            else
            {
                StopSpringLoop();
                _visualPos = _targetPos;
            }
            LayoutCarouselAt(_visualPos);
        }

        private void LayoutCarouselAt(double visualPos)
        {
            List<WallpaperItem> wps;
            lock (_cacheLock) { wps = new List<WallpaperItem>(_wallpapers); }

            string filterLabel = _filterMode == 0 ? "ALL" : (_filterMode == 1 ? "STATIC" : "LIVE");
            int count = wps.Count;
            if (count == 0)
            {
                for (int i = 0; i < PoolSize; i++) _cardPool[i].Visibility = Visibility.Collapsed;
                _titleText.Text = "[" + filterLabel + "] No wallpapers found — Click filter or press O";
                return;
            }

            int normSel = ((_selectedIndex % count) + count) % count;
            WallpaperItem curItem = wps[normSel];
            string livePrefix = curItem.IsWallpaperEngine ? "[LIVE] " : "";
            string shortTitle = curItem.DisplayTitle ?? "";
            if (shortTitle.Length > 30) shortTitle = shortTitle.Substring(0, 29) + "…";
            _titleText.Text = string.Format("{0}{1}  ({2}/{3})", livePrefix, shortTitle, normSel + 1, count);

            double screenW = Width > 100 ? Width : ActualWidth;
            double screenH = Height > 100 ? Height : ActualHeight;
            double centerX = screenW * 0.5;
            double centerY = screenH * 0.50;

            double maxH = Math.Min(screenH * 0.52, 540.0);
            double maxW = Math.Max(108.0, Math.Min(screenW * 0.084, 152.0));

            int baseCenter = (int)Math.Round(visualPos);
            double frac = visualPos - baseCenter; // -0.5 .. +0.5

            int halfVisible = Math.Min(MaxVisibleHalf, count / 2);
            int maxLeft = halfVisible;
            int maxRight = Math.Min(halfVisible, count - 1 - maxLeft);
            if (count > MaxVisibleHalf * 2 + 1) { maxLeft = MaxVisibleHalf; maxRight = MaxVisibleHalf; }

            // Compute continuous width & height for every visible slot relative to visualPos
            int slotCount = maxLeft + maxRight + 1;
            double[] slotD = new double[slotCount];
            double[] slotW = new double[slotCount];
            double[] slotH = new double[slotCount];
            double[] slotX = new double[slotCount];

            int zeroSlotIdx = maxLeft;
            for (int k = 0; k < slotCount; k++)
            {
                int rel = k - maxLeft;
                double d = rel - frac; // continuous distance from visual center
                double ad = Math.Abs(d);
                slotD[k] = d;
                slotH[k] = Math.Max(120.0, maxH * Math.Pow(0.865, ad));
                slotW[k] = Math.Max(42.0, maxW * Math.Pow(0.925, ad));
            }

            // Anchor slot at baseCenter shifted smoothly by frac * stepWidth
            double centerStep = maxW + StripGap;
            slotX[zeroSlotIdx] = centerX - slotW[zeroSlotIdx] * 0.5 - frac * centerStep;

            for (int k = zeroSlotIdx + 1; k < slotCount; k++)
            {
                slotX[k] = slotX[k - 1] + slotW[k - 1] + StripGap;
            }
            for (int k = zeroSlotIdx - 1; k >= 0; k--)
            {
                slotX[k] = slotX[k + 1] - StripGap - slotW[k];
            }

            for (int poolIdx = 0; poolIdx < PoolSize; poolIdx++)
            {
                Border card = _cardPool[poolIdx];
                if (poolIdx >= slotCount)
                {
                    card.Visibility = Visibility.Collapsed;
                    continue;
                }

                int rel = poolIdx - maxLeft;
                int wpIdx = (((baseCenter + rel) % count) + count) % count;
                WallpaperItem wpItem = wps[wpIdx];
                string wpPath = wpItem.PreviewImagePath;

                double w = slotW[poolIdx];
                double h = slotH[poolIdx];
                double x = slotX[poolIdx];
                double y = centerY - h * 0.5;
                double ad = Math.Abs(slotD[poolIdx]);
                bool isCenter = (ad < 0.38);

                _cardBoundIdx[poolIdx] = wpIdx;

                // Update card image brush only when path changes or thumbnail just finished async decode
                var thumb = GetThumbnailNonBlocking(wpPath);
                if (thumb != null)
                {
                    if (!string.Equals(_cardBoundPath[poolIdx], wpPath, StringComparison.OrdinalIgnoreCase) || card.Background == FallbackCardBg)
                    {
                        Point focal = GetFocalPoint(wpPath);
                        double imgAspect = (double)thumb.PixelWidth / Math.Max(1, thumb.PixelHeight);
                        double stripAspect = w / Math.Max(1.0, h);

                        var ib = new ImageBrush(thumb)
                        {
                            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                            Stretch = Stretch.Fill
                        };
                        if (imgAspect > stripAspect)
                        {
                            double visibleW = Math.Min(1.0, stripAspect / imgAspect);
                            double viewX = Math.Max(0.0, Math.Min(1.0 - visibleW, focal.X - visibleW * 0.5));
                            ib.Viewbox = new Rect(viewX, 0.0, visibleW, 1.0);
                        }
                        else
                        {
                            double visibleH = Math.Min(1.0, imgAspect / stripAspect);
                            double viewY = Math.Max(0.0, Math.Min(1.0 - visibleH, focal.Y - visibleH * 0.5));
                            ib.Viewbox = new Rect(0.0, viewY, 1.0, visibleH);
                        }
                        ib.Freeze();
                        card.Background = ib;
                        _cardBoundPath[poolIdx] = wpPath;
                    }
                }
                else
                {
                    card.Background = FallbackCardBg;
                    _cardBoundPath[poolIdx] = null;
                }

                card.Width = w;
                card.Height = h;
                card.Opacity = Math.Max(0.42, Math.Min(1.0, 1.0 - ad * 0.075));
                card.BorderBrush = isCenter ? (wpItem.IsWallpaperEngine ? CenterLiveBorder : CenterStaticBorder) : SideCardBorder;
                card.BorderThickness = new Thickness(isCenter ? 2.5 : 1.0);
                card.Effect = isCenter ? CenterCardShadow : null;
                _badgePool[poolIdx].Visibility = (wpItem.IsWallpaperEngine && w >= 66) ? Visibility.Visible : Visibility.Collapsed;

                Panel.SetZIndex(card, isCenter ? 100 : (int)(50 - ad * 5));
                Canvas.SetLeft(card, x);
                Canvas.SetTop(card, y);
                card.Visibility = Visibility.Visible;
            }
        }

        public void ApplyExternalWallpaper(string targetPath)
        {
            if (_isTransitioning || string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath)) return;

            if (!_isOpen)
            {
                double fullW = SystemParameters.PrimaryScreenWidth;
                double fullH = SystemParameters.PrimaryScreenHeight;
                Left = 0;
                Top = 0;
                Width = fullW;
                Height = Math.Max(200.0, fullH - 1.0);

                int physW = NativeWallpaper.GetSystemMetrics(NativeWallpaper.SM_CXSCREEN);
                int physH = NativeWallpaper.GetSystemMetrics(NativeWallpaper.SM_CYSCREEN);
                _bgDesktopImage.Source = NativeWallpaper.CaptureRegion(0, 0, physW, Math.Max(1, physH - 1));

                _transitionImage.Width = fullW;
                _transitionImage.Height = fullH;
                _transitionImage.Margin = new Thickness(0);
                _transitionImage.VerticalAlignment = VerticalAlignment.Top;
                _transitionImage.HorizontalAlignment = HorizontalAlignment.Left;

                _carouselCanvas.Opacity = 0.0;
                _footerPill.Opacity = 0.0;
                _dimOverlay.Opacity = 0.0;
                _isOpen = true;
                Show();
                BringInFrontBelowYasb();
            }

            _needsRescan = true;
            ApplyWallpaperItemAnimated(new WallpaperItem
            {
                IsWallpaperEngine = false,
                DisplayTitle = System.IO.Path.GetFileNameWithoutExtension(targetPath),
                PreviewImagePath = targetPath,
                ProjectJsonPath = null
            });
        }

        private void ApplySelectedWallpaper()
        {
            if (_isTransitioning) return;
            WallpaperItem targetItem;
            lock (_cacheLock)
            {
                if (_wallpapers.Count == 0) return;
                targetItem = _wallpapers[_selectedIndex];
            }

            ApplyWallpaperItemAnimated(targetItem);
        }

        private void ApplyWallpaperItemAnimated(WallpaperItem item)
        {
            if (_isTransitioning || item == null || string.IsNullOrEmpty(item.PreviewImagePath)) return;
            _isTransitioning = true;

            string previewPath = item.PreviewImagePath;
            bool isLive = item.IsWallpaperEngine;
            string projectJson = item.ProjectJsonPath;

            int physW = NativeWallpaper.GetSystemMetrics(NativeWallpaper.SM_CXSCREEN);

            // Fade out carousel UI immediately while decoding wallpaper off the UI thread
            var uiFade = new DoubleAnimation(0.0, new Duration(TimeSpan.FromMilliseconds(140)))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            _carouselCanvas.BeginAnimation(OpacityProperty, uiFade);
            _footerPill.BeginAnimation(OpacityProperty, uiFade);
            _dimOverlay.BeginAnimation(OpacityProperty, uiFade);

            // Decode exact screen-width bitmap on background thread (zero UI stall!)
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                BitmapImage fullImg = null;
                try
                {
                    fullImg = new BitmapImage();
                    fullImg.BeginInit();
                    fullImg.CacheOption = BitmapCacheOption.OnLoad;
                    fullImg.DecodePixelWidth = Math.Max(1280, physW);
                    fullImg.UriSource = new Uri(previewPath, UriKind.Absolute);
                    fullImg.EndInit();
                    fullImg.Freeze();
                }
                catch { }

                Int32Rect targetMon = _activePhysMon;
                string targetMonId;
                int targetMonIdx;
                NativeWallpaper.ResolveDesktopMonitor(targetMon, out targetMonId, out targetMonIdx);

                bool isPrimaryMon = (targetMon.X == 0 && targetMon.Y == 0);

                if (fullImg == null)
                {
                    if (isLive)
                    {
                        _liveMonitors.Add(targetMonIdx);
                        WallpaperEngineBridge.ApplyWallpaperEngine(projectJson, targetMonIdx);
                    }
                    else
                    {
                        if (_liveMonitors.Remove(targetMonIdx)) WallpaperEngineBridge.CloseWallpaperEngineIfRunning(targetMonIdx);
                        NativeWallpaper.SetWallpaperForMonitor(previewPath, targetMon);
                    }
                    Dispatcher.BeginInvoke(new Action(HideSelector));
                    return;
                }

                // Apply real desktop wallpaper (or Wallpaper Engine scene) strictly on the active monitor
                bool wpDone = false;
                ThreadPool.QueueUserWorkItem(delegate(object st2)
                {
                    if (isLive)
                    {
                        _liveMonitors.Add(targetMonIdx);
                        WallpaperEngineBridge.ApplyWallpaperEngine(projectJson, targetMonIdx);
                        Thread.Sleep(220);
                    }
                    else
                    {
                        if (_liveMonitors.Remove(targetMonIdx)) WallpaperEngineBridge.CloseWallpaperEngineIfRunning(targetMonIdx);
                        NativeWallpaper.SetWallpaperForMonitor(previewPath, targetMon);
                    }
                    wpDone = true;
                });

                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _transitionImage.Source = fullImg;
                    _transitionImage.Opacity = 0.0;
                    _transitionScale.ScaleX = 1.035;
                    _transitionScale.ScaleY = 1.035;
                    _transitionImage.Visibility = Visibility.Visible;

                    // Wait 1 render tick so WPF uploads the texture to GPU before starting the clock (zero frame-1 jump!)
                    EventHandler onFirstFrame = null;
                    onFirstFrame = delegate(object s0, EventArgs e0)
                    {
                        CompositionTarget.Rendering -= onFirstFrame;

                        var ease = new PowerEase { Power = 3.5, EasingMode = EasingMode.EaseOut };
                        var dur = new Duration(TimeSpan.FromMilliseconds(380));

                        var alphaAnim = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };
                        var scaleAnim = new DoubleAnimation(1.035, 1.0, dur) { EasingFunction = ease };

                        alphaAnim.Completed += (s, e) =>
                        {
                            // Apply dynamic color theme only when changing Primary Monitor wallpaper
                            // (prevents ImmersiveColorSet + Komorebi reload from blinking the other monitor)
                            if (isPrimaryMon)
                            {
                                BitmapImage themeImg = fullImg;
                                string themeWpPath = previewPath;
                                string liveProjJson = projectJson;
                                bool captureLiveHd = isLive;
                                DateTime startedUtc = DateTime.UtcNow;

                                ThreadPool.QueueUserWorkItem(delegate(object st3)
                                {
                                    try { DynamicThemeEngine.ApplyFromWallpaper(themeImg, themeWpPath); } catch { }
                                    if (captureLiveHd)
                                    {
                                        try { WallpaperEngineBridge.SyncVideoToStartPage(liveProjJson); } catch { }
                                        try
                                        {
                                            BitmapSource hdImg = WallpaperEngineBridge.ExtractHighResImage(liveProjJson, startedUtc);
                                            if (hdImg != null)
                                            {
                                                WallpaperEngineBridge.SaveCrispFrameToRice(hdImg);
                                            }
                                        }
                                        catch { }
                                    }
                                });
                            }

                            var waitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                            int ticks = 0;
                            waitTimer.Tick += (s2, e2) =>
                            {
                                ticks++;
                                if (wpDone || ticks > 25)
                                {
                                    waitTimer.Stop();
                                    HideSelector();
                                }
                            };
                            waitTimer.Start();
                        };

                        _transitionImage.BeginAnimation(OpacityProperty, alphaAnim);
                        _transitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                        _transitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                    };
                    CompositionTarget.Rendering += onFirstFrame;
                }));
            });
        }

        private void StepSelection(int delta)
        {
            if (_isTransitioning || delta == 0) return;
            int count;
            lock (_cacheLock) { count = _wallpapers.Count; }
            if (count == 0) return;
            _targetPos += delta;
            _selectedIndex = (((int)Math.Round(_targetPos) % count) + count) % count;
            RenderCarousel(true);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (_isTransitioning) return;

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideSelector();
            }
            else if (e.Key == Key.Left || e.Key == Key.H)
            {
                e.Handled = true;
                StepSelection(-1);
            }
            else if (e.Key == Key.Right || e.Key == Key.L)
            {
                e.Handled = true;
                StepSelection(1);
            }
            else if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                ApplySelectedWallpaper();
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                SetFilterMode(_filterMode + 1);
            }
            else if (e.Key == Key.O)
            {
                e.Handled = true;
                try { Process.Start("explorer.exe", _noctaliaWallpapersDir); } catch { }
                HideSelector();
            }
        }

        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_isTransitioning) return;
            e.Handled = true;
            StepSelection(e.Delta > 0 ? -1 : 1);
        }
    }

    // ==================== MATUGEN-STYLE DYNAMIC WALLPAPER PALETTE ENGINE ====================
    internal static class DynamicThemeEngine
    {
        public static void ApplyFromWallpaper(BitmapSource src, string wallpaperPath)
        {
            if (src == null) return;

            double h1, s1, h2, s2, colorfulRatio;
            bool hasRealSecondary;
            ExtractDominantPalette(src, out h1, out s1, out h2, out s2, out colorfulRatio, out hasRealSecondary);

            Color accentPrimary, accentSecondary, accentTertiary;
            Color bgBase, bgSurface, bgHover, borderUnfocused;
            Color textPrimary, textMuted, textDark;

            if (colorfulRatio < 0.02)
            {
                // Pure Monochrome / B&W wallpaper -> sleek obsidian & silver noir palette
                accentPrimary = FromHsl(0, 0.0, 0.92);
                accentSecondary = FromHsl(0, 0.0, 0.72);
                accentTertiary = FromHsl(0, 0.0, 0.82);
                bgBase = FromHsl(0, 0.0, 0.09);
                bgSurface = FromHsl(0, 0.0, 0.14);
                bgHover = FromHsl(0, 0.0, 0.21);
                borderUnfocused = FromHsl(0, 0.0, 0.25);
                textPrimary = FromHsl(0, 0.0, 0.94);
                textMuted = FromHsl(0, 0.0, 0.64);
                textDark = FromHsl(0, 0.0, 0.08);
            }
            else if (colorfulRatio < 0.10)
            {
                // Mostly B&W / Manga with subtle color flare (e.g. orange/red glow):
                // Neutral dark charcoal base + authentic accent flare + soft neutral secondary (never invented green!)
                double sat1 = Math.Max(0.35, Math.Min(0.72, s1));
                accentPrimary = FromHsl(h1, sat1, 0.76);
                accentSecondary = hasRealSecondary
                    ? FromHsl(h2, Math.Max(0.28, Math.Min(0.58, s2)), 0.75)
                    : FromHsl(h1, 0.10, 0.78);
                accentTertiary = FromHsl(h1, sat1 * 0.65, 0.84);

                bgBase = FromHsl(h1, 0.06, 0.10);
                bgSurface = FromHsl(h1, 0.06, 0.15);
                bgHover = FromHsl(h1, 0.08, 0.22);
                borderUnfocused = FromHsl(h1, 0.08, 0.26);
                textPrimary = FromHsl(h1, 0.05, 0.94);
                textMuted = FromHsl(h1, 0.06, 0.65);
                textDark = FromHsl(h1, 0.08, 0.09);
            }
            else
            {
                // Colorful wallpaper -> faithful Matugen-style dark theme tinted to the actual dominant hues
                double sat1 = Math.Max(0.38, Math.Min(0.72, s1 * 0.90 + 0.08));
                double sat2 = hasRealSecondary
                    ? Math.Max(0.34, Math.Min(0.66, s2 * 0.88 + 0.06))
                    : Math.Max(0.24, sat1 * 0.65);

                double h3 = hasRealSecondary ? CircularMidpoint(h1, h2) : ((h1 + 24.0) % 360.0);

                accentPrimary = FromHsl(h1, sat1, 0.78);
                accentSecondary = hasRealSecondary
                    ? FromHsl(h2, sat2, 0.76)
                    : FromHsl((h1 + 20.0) % 360.0, sat2, 0.82);
                accentTertiary = FromHsl(h3, (sat1 + sat2) * 0.48, 0.79);

                double bgSat = Math.Min(0.24, sat1 * 0.36);
                bgBase = FromHsl(h1, bgSat, 0.11);
                bgSurface = FromHsl(h1, bgSat * 0.95, 0.16);
                bgHover = FromHsl(h1, bgSat, 0.23);
                borderUnfocused = FromHsl(h1, bgSat, 0.26);
                textPrimary = FromHsl(h1, 0.10, 0.93);
                textMuted = FromHsl(h1, 0.12, 0.66);
                textDark = FromHsl(h1, bgSat, 0.10);
            }

            string hexPrimary = ToHex(accentPrimary);
            string hexSecondary = ToHex(accentSecondary);
            string hexTertiary = ToHex(accentTertiary);
            string hexBgBase = ToHex(bgBase);
            string hexBgSurface = ToHex(bgSurface);
            string hexBgHover = ToHex(bgHover);
            string hexBorder = ToHex(borderUnfocused);
            string hexTextPrimary = ToHex(textPrimary);
            string hexTextMuted = ToHex(textMuted);
            string hexTextDark = ToHex(textDark);

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            // 1. Write shared theme.ini for NoctaliaPanel & NiriWorkspaceAnimator
            try
            {
                string noctaliaDir = System.IO.Path.Combine(userProfile, ".config", "noctalia");
                if (!Directory.Exists(noctaliaDir)) Directory.CreateDirectory(noctaliaDir);
                string iniPath = System.IO.Path.Combine(noctaliaDir, "theme.ini");

                var sb = new StringBuilder();
                sb.AppendLine("accent_primary=" + hexPrimary);
                sb.AppendLine("accent_secondary=" + hexSecondary);
                sb.AppendLine("accent_tertiary=" + hexTertiary);
                sb.AppendLine("bg_base=" + hexBgBase);
                sb.AppendLine("bg_surface=" + hexBgSurface);
                sb.AppendLine("bg_hover=" + hexBgHover);
                sb.AppendLine("border_unfocused=" + hexBorder);
                sb.AppendLine("text_primary=" + hexTextPrimary);
                sb.AppendLine("text_muted=" + hexTextMuted);
                sb.AppendLine("text_dark=" + hexTextDark);
                File.WriteAllText(iniPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }

            // 2. Live-update YASB styles.css (:root variables -> YASB watch_stylesheet hot-reloads instantly!)
            try
            {
                string yasbCss = System.IO.Path.Combine(userProfile, ".config", "yasb", "styles.css");
                if (File.Exists(yasbCss))
                {
                    string css = File.ReadAllText(yasbCss, Encoding.UTF8);
                    string newRoot = string.Format(
                        ":root {{\r\n" +
                        "    --bg-base: rgba({0}, {1}, {2}, 0.88);\r\n" +
                        "    --bg-pill: rgba({3}, {4}, {5}, 0.84);\r\n" +
                        "    --bg-hover: rgba({6}, {7}, {8}, 0.92);\r\n" +
                        "    --border-subtle: rgba({9}, {10}, {11}, 0.14);\r\n" +
                        "    --border-accent: rgba({12}, {13}, {14}, 0.28);\r\n" +
                        "    --accent-peach: {15};\r\n" +
                        "    --accent-cyan: {16};\r\n" +
                        "    --accent-lavender: {17};\r\n" +
                        "    --text-primary: {18};\r\n" +
                        "    --text-muted: {19};\r\n" +
                        "    --text-dark: {20};\r\n" +
                        "}}",
                        bgBase.R, bgBase.G, bgBase.B,
                        bgSurface.R, bgSurface.G, bgSurface.B,
                        bgHover.R, bgHover.G, bgHover.B,
                        textPrimary.R, textPrimary.G, textPrimary.B,
                        accentPrimary.R, accentPrimary.G, accentPrimary.B,
                        hexPrimary, hexSecondary, hexTertiary,
                        hexTextPrimary, hexTextMuted, hexTextDark);

                    string updated = Regex.Replace(css, @":root\s*\{[^}]*\}", newRoot, RegexOptions.Singleline);
                    if (updated != css)
                    {
                        File.WriteAllText(yasbCss, updated, Encoding.UTF8);
                    }
                }
            }
            catch { }

            // 3. Live-update Komorebi border_colours & stackbar in ~/komorebi.json and reload Komorebi
            try
            {
                string komorebiJson = System.IO.Path.Combine(userProfile, "komorebi.json");
                if (File.Exists(komorebiJson))
                {
                    string json = File.ReadAllText(komorebiJson, Encoding.UTF8);
                    json = ReplaceJsonHex(json, "single", hexPrimary);
                    json = ReplaceJsonHex(json, "stack", hexSecondary);
                    json = ReplaceJsonHex(json, "monocle", hexTertiary);
                    json = ReplaceJsonHex(json, "unfocused", hexBorder);
                    json = ReplaceJsonHex(json, "floating", hexPrimary);
                    json = ReplaceJsonHex(json, "focused_text", hexPrimary);
                    json = ReplaceJsonHex(json, "unfocused_text", hexTextMuted);
                    json = ReplaceJsonHex(json, "background", hexBgBase);
                    File.WriteAllText(komorebiJson, json, Encoding.UTF8);

                    var psi = new ProcessStartInfo("komorebic", "reload-configuration");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    Process.Start(psi);
                }
            }
            catch { }

            // 4. Sync Windows 11 Accent Color so File Explorer pills (Recent, selections, active tabs,
            // checkboxes) and WinUI controls dynamically adopt the wallpaper palette!
            try { ApplyWindowsAccentColor(h1, (colorfulRatio < 0.02) ? 0.0 : Math.Max(0.32, Math.Min(0.68, s1))); } catch { }

            // 5. Regenerate Spotifast dynamic Winamp .wsz / WMP .wmz skins (Spotifast live-reloads automatically!)
            try
            {
                string skinGen = System.IO.Path.Combine(userProfile, ".config", "noctalia", "SpotifastSkinGen.exe");
                if (File.Exists(skinGen))
                {
                    var psi = new ProcessStartInfo(skinGen);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    Process.Start(psi);
                }
            }
            catch { }

            // 6. Sync Helium / browser start page (theme.js + wallpaper.jpg) to both config and repo startpage folders
            try
            {
                string[] startDirs = new[]
                {
                    System.IO.Path.Combine(userProfile, ".config", "noctalia", "startpage"),
                    RiceRepo.Sub("startpage")
                };

                string curWp = (!string.IsNullOrEmpty(wallpaperPath) && File.Exists(wallpaperPath))
                    ? wallpaperPath
                    : NativeWallpaper.GetCurrentWallpaperPath();

                // Always keep a unified current-wallpaper.jpg for NoctaliaLauncher & other widgets
                try
                {
                    string noctaliaDir = System.IO.Path.Combine(userProfile, ".config", "noctalia");
                    if (!Directory.Exists(noctaliaDir)) Directory.CreateDirectory(noctaliaDir);
                    if (!string.IsNullOrEmpty(curWp) && File.Exists(curWp))
                    {
                        File.Copy(curWp, System.IO.Path.Combine(noctaliaDir, "current-wallpaper.jpg"), true);
                    }
                }
                catch { }

                long ts = DateTime.UtcNow.Ticks;
                string js = string.Format(
                    "window.NOCTALIA_THEME = {{\r\n" +
                    "  accentPrimary: \"{0}\",\r\n" +
                    "  accentSecondary: \"{1}\",\r\n" +
                    "  bgBase: \"{2}\",\r\n" +
                    "  bgSurface: \"{3}\",\r\n" +
                    "  textPrimary: \"{4}\",\r\n" +
                    "  textMuted: \"{5}\",\r\n" +
                    "  textDark: \"{6}\",\r\n" +
                    "  wallpaperUrl: \"wallpaper.jpg?t={7}\",\r\n" +
                    "  wallpaperVideo: \"\"\r\n" +
                    "}};\r\n",
                    hexPrimary, hexSecondary, hexBgBase, hexBgSurface,
                    hexTextPrimary, hexTextMuted, hexTextDark, ts);

                foreach (string startDir in startDirs)
                {
                    try
                    {
                        if (!Directory.Exists(startDir)) Directory.CreateDirectory(startDir);
                        // Clear any previous live video when applying a new wallpaper (re-copied if the new one is a video)
                        string[] staleVideos = new string[] { "wallpaper-video.mp4", "wallpaper-video.webm", "wallpaper-video.ogg" };
                        foreach (string sv in staleVideos)
                        {
                            string svPath = System.IO.Path.Combine(startDir, sv);
                            if (File.Exists(svPath)) { try { File.Delete(svPath); } catch { } }
                        }
                        if (!string.IsNullOrEmpty(curWp) && File.Exists(curWp))
                        {
                            File.Copy(curWp, System.IO.Path.Combine(startDir, "wallpaper.jpg"), true);
                        }
                        File.WriteAllText(System.IO.Path.Combine(startDir, "theme.js"), js, Encoding.UTF8);
                    }
                    catch { }
                }

                // 7. Generate Helium / Chromium Dynamic Theme extension (browser-theme/manifest.json)
                string[] themeDirs = new[]
                {
                    System.IO.Path.Combine(userProfile, ".config", "noctalia", "browser-theme"),
                    RiceRepo.Sub("browser-theme")
                };
                int verBuild = (int)(DateTime.UtcNow.Ticks % 60000);
                string themeManifest = string.Format(
                    "{{\r\n" +
                    "  \"manifest_version\": 3,\r\n" +
                    "  \"name\": \"Noctalia Dynamic Theme\",\r\n" +
                    "  \"version\": \"1.0.{0}\",\r\n" +
                    "  \"description\": \"Dynamic Chromium/Helium browser color palette synced automatically to your current Noctalia wallpaper.\",\r\n" +
                    "  \"theme\": {{\r\n" +
                    "    \"colors\": {{\r\n" +
                    "      \"frame\": [{1}, {2}, {3}],\r\n" +
                    "      \"frame_inactive\": [{4}, {5}, {6}],\r\n" +
                    "      \"toolbar\": [{7}, {8}, {9}],\r\n" +
                    "      \"tab_text\": [{10}, {11}, {12}],\r\n" +
                    "      \"tab_background_text\": [{13}, {14}, {15}],\r\n" +
                    "      \"tab_background_text_inactive\": [{13}, {14}, {15}],\r\n" +
                    "      \"bookmark_text\": [{16}, {17}, {18}],\r\n" +
                    "      \"ntp_background\": [{1}, {2}, {3}],\r\n" +
                    "      \"ntp_text\": [{16}, {17}, {18}],\r\n" +
                    "      \"omnibox_background\": [{19}, {20}, {21}],\r\n" +
                    "      \"omnibox_text\": [{16}, {17}, {18}],\r\n" +
                    "      \"toolbar_button_icon\": [{10}, {11}, {12}],\r\n" +
                    "      \"button_background\": [{19}, {20}, {21}]\r\n" +
                    "    }}\r\n" +
                    "  }}\r\n" +
                    "}}\r\n",
                    verBuild,
                    bgBase.R, bgBase.G, bgBase.B,
                    Math.Max(0, bgBase.R - 6), Math.Max(0, bgBase.G - 6), Math.Max(0, bgBase.B - 6),
                    bgSurface.R, bgSurface.G, bgSurface.B,
                    accentPrimary.R, accentPrimary.G, accentPrimary.B,
                    textMuted.R, textMuted.G, textMuted.B,
                    textPrimary.R, textPrimary.G, textPrimary.B,
                    bgHover.R, bgHover.G, bgHover.B);

                var utf8NoBom = new UTF8Encoding(false);
                foreach (string td in themeDirs)
                {
                    try
                    {
                        if (!Directory.Exists(td)) Directory.CreateDirectory(td);
                        File.WriteAllText(System.IO.Path.Combine(td, "manifest.json"), themeManifest, utf8NoBom);
                    }
                    catch { }
                }
            }
            catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        private static void ApplyWindowsAccentColor(double hue, double sat)
        {
            // Build the 8-shade Windows 11 AccentPalette (lightest -> darkest, 4 bytes RGBA each = 32 bytes)
            double[] lightnessSteps = new double[] { 0.86, 0.76, 0.66, 0.56, 0.46, 0.36, 0.26, 0.18 };
            byte[] palette = new byte[32];
            for (int i = 0; i < 8; i++)
            {
                Color c = FromHsl(hue, sat, lightnessSteps[i]);
                palette[i * 4 + 0] = c.R;
                palette[i * 4 + 1] = c.G;
                palette[i * 4 + 2] = c.B;
                palette[i * 4 + 3] = 0xFF;
            }

            Color mainAccent = FromHsl(hue, sat, 0.56);
            int abgr = unchecked((int)((0xFFu << 24) | ((uint)mainAccent.B << 16) | ((uint)mainAccent.G << 8) | mainAccent.R));
            int argb = unchecked((int)((0xC4u << 24) | ((uint)mainAccent.R << 16) | ((uint)mainAccent.G << 8) | mainAccent.B));

            using (var dwmKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", true))
            {
                if (dwmKey != null)
                {
                    dwmKey.SetValue("AccentColor", abgr, RegistryValueKind.DWord);
                    dwmKey.SetValue("ColorizationColor", argb, RegistryValueKind.DWord);
                    dwmKey.SetValue("ColorizationAfterglow", argb, RegistryValueKind.DWord);
                }
            }

            using (var accKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", true))
            {
                if (accKey != null)
                {
                    accKey.SetValue("AccentColorMenu", abgr, RegistryValueKind.DWord);
                    accKey.SetValue("StartColorMenu", abgr, RegistryValueKind.DWord);
                    accKey.SetValue("AccentPalette", palette, RegistryValueKind.Binary);
                }
            }

            // Notify Explorer & WinUI apps immediately so File Explorer pills/highlights recolor live!
            UIntPtr result;
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, UIntPtr.Zero, "ImmersiveColorSet", 0x0002, 500, out result);
        }

        private static string ReplaceJsonHex(string json, string key, string hex)
        {
            return Regex.Replace(
                json,
                "(\"" + Regex.Escape(key) + "\"\\s*:\\s*\")#[0-9a-fA-F]{6}(\")",
                "${1}" + hex + "${2}");
        }

        private static double CircularMidpoint(double degA, double degB)
        {
            double radA = degA * Math.PI / 180.0;
            double radB = degB * Math.PI / 180.0;
            double sx = Math.Cos(radA) + Math.Cos(radB);
            double sy = Math.Sin(radA) + Math.Sin(radB);
            double mid = Math.Atan2(sy, sx) * 180.0 / Math.PI;
            return (mid + 360.0) % 360.0;
        }

        private static void ExtractDominantPalette(
            BitmapSource src,
            out double h1, out double s1,
            out double h2, out double s2,
            out double colorfulRatio,
            out bool hasRealSecondary)
        {
            h1 = 6.0; s1 = 0.55; h2 = 26.0; s2 = 0.45;
            colorfulRatio = 0.0;
            hasRealSecondary = false;

            int w = src.PixelWidth;
            int h = src.PixelHeight;
            if (w < 8 || h < 8) return;

            BitmapSource bgra = (src.Format == PixelFormats.Bgra32)
                ? src
                : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);

            const int Buckets = 36; // 10-degree circular hue bins
            double[] bucketWeight = new double[Buckets];
            double[] bucketCos = new double[Buckets];
            double[] bucketSin = new double[Buckets];
            double[] bucketSatSum = new double[Buckets];

            int stepX = Math.Max(1, w / 96);
            int stepY = Math.Max(1, h / 54);
            int totalSamples = 0;
            int colorfulSamples = 0;

            for (int y = 0; y < h; y += stepY)
            {
                int rowOff = y * stride;
                for (int x = 0; x < w; x += stepX)
                {
                    totalSamples++;
                    int idx = rowOff + x * 4;
                    double b = pixels[idx] / 255.0;
                    double g = pixels[idx + 1] / 255.0;
                    double r = pixels[idx + 2] / 255.0;

                    double hue, sat, light;
                    RgbToHsl(r, g, b, out hue, out sat, out light);

                    if (sat < 0.16 || light < 0.12 || light > 0.90) continue;
                    colorfulSamples++;

                    double lightWeight = 1.0 - Math.Abs(light - 0.52) * 1.3;
                    if (lightWeight < 0.15) lightWeight = 0.15;
                    double weight = Math.Pow(sat, 1.35) * lightWeight;

                    int bi = ((int)(hue / 10.0)) % Buckets;
                    double rad = hue * Math.PI / 180.0;
                    bucketWeight[bi] += weight;
                    bucketCos[bi] += Math.Cos(rad) * weight;
                    bucketSin[bi] += Math.Sin(rad) * weight;
                    bucketSatSum[bi] += sat * weight;
                }
            }

            colorfulRatio = (totalSamples > 0) ? ((double)colorfulSamples / totalSamples) : 0.0;
            if (colorfulSamples == 0) return;

            // Smooth circularly across neighboring bins so broad real color regions win cleanly
            double[] smoothWeight = new double[Buckets];
            for (int i = 0; i < Buckets; i++)
            {
                int prev = (i - 1 + Buckets) % Buckets;
                int next = (i + 1) % Buckets;
                smoothWeight[i] = bucketWeight[prev] * 0.25 + bucketWeight[i] * 0.50 + bucketWeight[next] * 0.25;
            }

            // Pick primary dominant hue using circular mean (no 0/360 red wrap-around bug!)
            int best1 = -1;
            double max1 = 0.0;
            for (int i = 0; i < Buckets; i++)
            {
                if (smoothWeight[i] > max1)
                {
                    max1 = smoothWeight[i];
                    best1 = i;
                }
            }
            if (best1 < 0 || max1 < 0.001) return;

            h1 = ComputeClusterHue(best1, bucketCos, bucketSin);
            s1 = ComputeClusterSat(best1, bucketWeight, bucketSatSum);

            // Pick a genuine secondary hue present in the image (>= 40 degrees away and >= 18% of primary strength)
            int best2 = -1;
            double max2 = 0.0;
            for (int i = 0; i < Buckets; i++)
            {
                if (smoothWeight[i] <= 0) continue;
                double candH = ComputeClusterHue(i, bucketCos, bucketSin);
                double dist = Math.Abs(candH - h1);
                if (dist > 180.0) dist = 360.0 - dist;
                if (dist >= 40.0 && smoothWeight[i] > max2)
                {
                    max2 = smoothWeight[i];
                    best2 = i;
                }
            }

            if (best2 >= 0 && max2 >= max1 * 0.18)
            {
                hasRealSecondary = true;
                h2 = ComputeClusterHue(best2, bucketCos, bucketSin);
                s2 = ComputeClusterSat(best2, bucketWeight, bucketSatSum);
            }
            else
            {
                hasRealSecondary = false;
                h2 = (h1 + 20.0) % 360.0;
                s2 = s1 * 0.70;
            }
        }

        private static double ComputeClusterHue(int center, double[] cosArr, double[] sinArr)
        {
            const int Buckets = 36;
            int prev = (center - 1 + Buckets) % Buckets;
            int next = (center + 1) % Buckets;
            double c = cosArr[prev] * 0.5 + cosArr[center] + cosArr[next] * 0.5;
            double s = sinArr[prev] * 0.5 + sinArr[center] + sinArr[next] * 0.5;
            double deg = Math.Atan2(s, c) * 180.0 / Math.PI;
            return (deg + 360.0) % 360.0;
        }

        private static double ComputeClusterSat(int center, double[] wArr, double[] satArr)
        {
            const int Buckets = 36;
            int prev = (center - 1 + Buckets) % Buckets;
            int next = (center + 1) % Buckets;
            double w = wArr[prev] * 0.5 + wArr[center] + wArr[next] * 0.5;
            double s = satArr[prev] * 0.5 + satArr[center] + satArr[next] * 0.5;
            return (w > 1e-6) ? (s / w) : 0.45;
        }

        private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) * 0.5;
            if (Math.Abs(max - min) < 1e-6)
            {
                h = 0.0; s = 0.0;
                return;
            }
            double d = max - min;
            s = (l > 0.5) ? d / (2.0 - max - min) : d / (max + min);
            if (max == r) h = ((g - b) / d + (g < b ? 6.0 : 0.0)) * 60.0;
            else if (max == g) h = ((b - r) / d + 2.0) * 60.0;
            else h = ((r - g) / d + 4.0) * 60.0;
        }

        private static Color FromHsl(double h, double s, double l)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c * 0.5;
            double r1, g1, b1;
            if (h < 60) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }

            byte R = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((r1 + m) * 255.0)));
            byte G = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((g1 + m) * 255.0)));
            byte B = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((b1 + m) * 255.0)));
            return Color.FromRgb(R, G, B);
        }

        private static string ToHex(Color c)
        {
            return string.Format("#{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B);
        }
    }
}
