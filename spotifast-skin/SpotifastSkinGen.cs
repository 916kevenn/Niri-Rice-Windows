using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SpotifastSkinGen
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var palette = ThemePalette.Load();
            byte[] wszBytes = WinampSkinBuilder.BuildWsz(palette);
            byte[] wmzBytes = WmpSkinBuilder.BuildWmz(palette);

            var wszTargets = new List<string>();
            var wmzTargets = new List<string>();

            if (args != null && args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
            {
                if (args[0].EndsWith(".wmz", StringComparison.OrdinalIgnoreCase))
                    wmzTargets.Add(args[0]);
                else
                    wszTargets.Add(args[0]);
            }

            // Standard Spotifast installer skins folder (live-reloads when modified!)
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string spotifastSkinsDir = Path.Combine(appData, "paolino", "spotifast", "config", "skins");
            if (Directory.Exists(Path.Combine(appData, "paolino", "spotifast")) || (wszTargets.Count == 0 && wmzTargets.Count == 0))
            {
                wszTargets.Add(Path.Combine(spotifastSkinsDir, "Noctalia-Dynamic.wsz"));
                wmzTargets.Add(Path.Combine(spotifastSkinsDir, "Noctalia-Wide.wmz"));
            }

            // Also keep copies inside ~/.config/noctalia for easy drag-and-drop
            string noctaliaDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "noctalia");
            wszTargets.Add(Path.Combine(noctaliaDir, "Noctalia-Dynamic.wsz"));
            wmzTargets.Add(Path.Combine(noctaliaDir, "Noctalia-Wide.wmz"));

            WriteAll(wszTargets, wszBytes);
            WriteAll(wmzTargets, wmzBytes);
        }

        private static void WriteAll(List<string> targets, byte[] bytes)
        {
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dest in targets)
            {
                try
                {
                    string full = Path.GetFullPath(dest);
                    if (!written.Add(full)) continue;
                    string dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(full, bytes);
                }
                catch { }
            }
        }
    }

    internal class ThemePalette
    {
        public Color BgBase = FromHex("#181622");
        public Color BgDeep = FromHex("#111018");
        public Color BgSurface = FromHex("#242032");
        public Color BgHover = FromHex("#343047");
        public Color Border = FromHex("#3a354d");
        public Color AccentPrimary = FromHex("#f3c3be");
        public Color AccentSecondary = FromHex("#9ad4d6");
        public Color TextPrimary = FromHex("#ece8f4");
        public Color TextMuted = FromHex("#9d96b0");
        public Color TextDark = FromHex("#181622");

        public static ThemePalette Load()
        {
            var p = new ThemePalette();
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
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = line.Substring(eq + 1).Trim();
                        if (!v.StartsWith("#") || v.Length != 7) continue;

                        if (k == "bg_base") { p.BgBase = FromHex(v); p.BgDeep = Darken(p.BgBase, 0.72); }
                        else if (k == "bg_surface") p.BgSurface = FromHex(v);
                        else if (k == "bg_hover") p.BgHover = FromHex(v);
                        else if (k == "border_unfocused") p.Border = FromHex(v);
                        else if (k == "accent_primary") p.AccentPrimary = FromHex(v);
                        else if (k == "accent_secondary") p.AccentSecondary = FromHex(v);
                        else if (k == "text_primary") p.TextPrimary = FromHex(v);
                        else if (k == "text_muted") p.TextMuted = FromHex(v);
                        else if (k == "text_dark") p.TextDark = FromHex(v);
                    }
                }
            }
            catch { }
            return p;
        }

        public static Color FromHex(string hex)
        {
            return Color.FromArgb(255,
                Convert.ToByte(hex.Substring(1, 2), 16),
                Convert.ToByte(hex.Substring(3, 2), 16),
                Convert.ToByte(hex.Substring(5, 2), 16));
        }

        public static string ToHex(Color c)
        {
            return string.Format("#{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B);
        }

        public static Color Darken(Color c, double factor)
        {
            return Color.FromArgb(255,
                (int)Math.Max(0, c.R * factor),
                (int)Math.Max(0, c.G * factor),
                (int)Math.Max(0, c.B * factor));
        }

        public static Color Lerp(Color a, Color b, double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return Color.FromArgb(255,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }
    }

    internal static class WinampSkinBuilder
    {
        public static byte[] BuildWsz(ThemePalette p)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    AddBmp(zip, "MAIN.BMP", BuildMain(p));
                    AddBmp(zip, "TITLEBAR.BMP", BuildTitlebar(p));
                    AddBmp(zip, "CBUTTONS.BMP", BuildCButtons(p));
                    AddBmp(zip, "SHUFREP.BMP", BuildShufRep(p));
                    AddBmp(zip, "VOLUME.BMP", BuildVolume(p));
                    AddBmp(zip, "BALANCE.BMP", BuildBalance(p));
                    AddBmp(zip, "POSBAR.BMP", BuildPosBar(p));
                    AddBmp(zip, "MONOSTER.BMP", BuildMonoSter(p));
                    AddBmp(zip, "PLAYPAUS.BMP", BuildPlayPaus(p));
                    AddBmp(zip, "NUMBERS.BMP", BuildNumbers(p));
                    AddText(zip, "VISCOLOR.TXT", BuildVisColor(p));
                    AddText(zip, "PLEDIT.TXT", BuildPlEdit(p));
                }
                return ms.ToArray();
            }
        }

        private static void AddBmp(ZipArchive zip, string name, Bitmap bmp)
        {
            using (bmp)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using (var s = entry.Open())
                {
                    bmp.Save(s, ImageFormat.Bmp);
                }
            }
        }

        private static void AddText(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), Encoding.ASCII))
            {
                sw.Write(content);
            }
        }

        private static Bitmap NewBmp(int w, int h, Color bg)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(bg);
            }
            return bmp;
        }

        private static void DrawBox(Graphics g, int x, int y, int w, int h, Color fill, Color border)
        {
            using (var br = new SolidBrush(fill))
                g.FillRectangle(br, x, y, w, h);
            using (var pen = new Pen(border, 1))
                g.DrawRectangle(pen, x, y, w - 1, h - 1);
        }

        private static Bitmap BuildMain(ThemePalette p)
        {
            var bmp = NewBmp(275, 116, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                // Outer subtle border
                using (var pen = new Pen(p.Border, 1))
                    g.DrawRectangle(pen, 0, 0, 274, 115);

                // Top-left recessed visualizer + clock well
                DrawBox(g, 10, 22, 92, 42, p.BgDeep, p.Border);

                // Top-right recessed track title + bitrate well
                DrawBox(g, 108, 22, 157, 30, p.BgDeep, p.Border);

                // Clean subtle labels for KBPS / KHZ
                using (var f = new Font("Consolas", 6.5f, FontStyle.Bold))
                using (var br = new SolidBrush(p.TextMuted))
                {
                    g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                    g.DrawString("KBPS", f, br, 126, 40);
                    g.DrawString("KHZ", f, br, 174, 40);
                }

                // Clean subtle divider above transport row
                using (var pen = new Pen(p.BgSurface, 1))
                    g.DrawLine(pen, 10, 84, 264, 84);

                // Bottom-right clean minimalist accent emblem (replaces chunky green pixel icon!)
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(p.BgSurface))
                    g.FillEllipse(br, 246, 90, 18, 18);
                using (var pen = new Pen(p.AccentPrimary, 1.5f))
                    g.DrawEllipse(pen, 246, 90, 18, 18);
                using (var br = new SolidBrush(p.AccentPrimary))
                {
                    g.FillPolygon(br, new[] { new PointF(253, 95), new PointF(253, 103), new PointF(260, 99) });
                }
            }
            return bmp;
        }

        private static Bitmap BuildTitlebar(ThemePalette p)
        {
            var bmp = NewBmp(344, 87, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;

                // Active titlebar (27, 0, 275x14) & Inactive (27, 15, 275x14)
                DrawTitleStrip(g, 27, 0, p, true);
                DrawTitleStrip(g, 27, 15, p, false);

                // Windowshade active (27, 29) & inactive (27, 42)
                DrawTitleStrip(g, 27, 29, p, true);
                DrawTitleStrip(g, 27, 42, p, false);

                // Window control buttons (9x9):
                // Menu (0,0 normal / 0,9 pressed), Minimize (9,0 / 9,9), Close (18,0 / 18,9), Shade (0,18 / 9,18)
                DrawCtrlBtn(g, 0, 0, p.BgBase, p.AccentPrimary, "dot");
                DrawCtrlBtn(g, 0, 9, p.BgHover, p.AccentPrimary, "dot");

                DrawCtrlBtn(g, 9, 0, p.BgBase, p.TextMuted, "min");
                DrawCtrlBtn(g, 9, 9, p.BgHover, p.AccentPrimary, "min");

                DrawCtrlBtn(g, 18, 0, p.BgBase, p.TextMuted, "close");
                DrawCtrlBtn(g, 18, 9, p.BgHover, p.AccentPrimary, "close");

                DrawCtrlBtn(g, 0, 18, p.BgBase, p.TextMuted, "shade");
                DrawCtrlBtn(g, 9, 18, p.BgHover, p.AccentPrimary, "shade");
            }
            return bmp;
        }

        private static void DrawTitleStrip(Graphics g, int ox, int oy, ThemePalette p, bool active)
        {
            using (var br = new SolidBrush(p.BgBase))
                g.FillRectangle(br, ox, oy, 275, 14);

            // Minimalist thin accent lines flanking "NOCTALIA"
            Color lineCol = active ? ThemePalette.Lerp(p.Border, p.AccentPrimary, 0.35) : p.BgSurface;
            using (var pen = new Pen(lineCol, 1))
            {
                g.DrawLine(pen, ox + 16, oy + 7, ox + 104, oy + 7);
                g.DrawLine(pen, ox + 170, oy + 7, ox + 242, oy + 7);
            }

            using (var f = new Font("Consolas", 7f, FontStyle.Bold))
            using (var br = new SolidBrush(active ? p.AccentPrimary : p.TextMuted))
            {
                g.DrawString("NOCTALIA", f, br, ox + 112, oy + 2);
            }
        }

        private static void DrawCtrlBtn(Graphics g, int x, int y, Color bg, Color fg, string kind)
        {
            using (var br = new SolidBrush(bg))
                g.FillRectangle(br, x, y, 9, 9);

            using (var pen = new Pen(fg, 1.2f))
            using (var br = new SolidBrush(fg))
            {
                if (kind == "dot")
                {
                    g.FillEllipse(br, x + 2, y + 2, 5, 5);
                }
                else if (kind == "min")
                {
                    g.DrawLine(pen, x + 2, y + 6, x + 6, y + 6);
                }
                else if (kind == "shade")
                {
                    g.DrawLine(pen, x + 2, y + 3, x + 6, y + 3);
                    g.DrawLine(pen, x + 2, y + 6, x + 6, y + 6);
                }
                else if (kind == "close")
                {
                    g.DrawLine(pen, x + 2, y + 2, x + 6, y + 6);
                    g.DrawLine(pen, x + 6, y + 2, x + 2, y + 6);
                }
            }
        }

        private static Bitmap BuildCButtons(ThemePalette p)
        {
            var bmp = NewBmp(136, 36, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int[] xs = { 0, 23, 46, 69, 92, 114 };
                int[] ws = { 23, 23, 23, 23, 22, 22 };
                string[] kinds = { "prev", "play", "pause", "stop", "next", "eject" };

                for (int row = 0; row < 2; row++)
                {
                    bool pressed = (row == 1);
                    int y = row * 18;
                    for (int i = 0; i < 6; i++)
                    {
                        int h = (i == 5) ? 16 : 18;
                        Color fill = pressed ? p.BgHover : p.BgSurface;
                        Color border = pressed ? p.AccentPrimary : p.Border;
                        Color fg = pressed ? p.AccentPrimary : (i == 1 ? p.AccentPrimary : p.TextPrimary);

                        DrawBox(g, xs[i] + 1, y + 1, ws[i] - 2, h - 2, fill, border);
                        DrawTransportGlyph(g, xs[i] + ws[i] / 2, y + h / 2, fg, kinds[i]);
                    }
                }
            }
            return bmp;
        }

        private static void DrawTransportGlyph(Graphics g, int cx, int cy, Color fg, string kind)
        {
            using (var br = new SolidBrush(fg))
            {
                if (kind == "prev")
                {
                    g.FillRectangle(br, cx - 4, cy - 3, 2, 7);
                    g.FillPolygon(br, new[] { new Point(cx + 4, cy - 3), new Point(cx + 4, cy + 4), new Point(cx - 2, cy) });
                }
                else if (kind == "play")
                {
                    g.FillPolygon(br, new[] { new Point(cx - 3, cy - 4), new Point(cx - 3, cy + 4), new Point(cx + 4, cy) });
                }
                else if (kind == "pause")
                {
                    g.FillRectangle(br, cx - 3, cy - 3, 2, 7);
                    g.FillRectangle(br, cx + 1, cy - 3, 2, 7);
                }
                else if (kind == "stop")
                {
                    g.FillRectangle(br, cx - 3, cy - 3, 6, 6);
                }
                else if (kind == "next")
                {
                    g.FillPolygon(br, new[] { new Point(cx - 4, cy - 3), new Point(cx - 4, cy + 4), new Point(cx + 2, cy) });
                    g.FillRectangle(br, cx + 2, cy - 3, 2, 7);
                }
                else if (kind == "eject")
                {
                    g.FillPolygon(br, new[] { new Point(cx, cy - 3), new Point(cx - 4, cy + 1), new Point(cx + 4, cy + 1) });
                    g.FillRectangle(br, cx - 4, cy + 2, 8, 2);
                }
            }
        }

        private static Bitmap BuildShufRep(ThemePalette p)
        {
            var bmp = NewBmp(92, 85, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                using (var f = new Font("Consolas", 6.5f, FontStyle.Bold))
                {
                    // Repeat (x=0, w=28, h=15): y=0 off, y=15 off-down, y=30 on, y=45 on-down
                    DrawToggle(g, 0, 0, 28, 15, "REP", f, p.BgSurface, p.Border, p.TextMuted);
                    DrawToggle(g, 0, 15, 28, 15, "REP", f, p.BgHover, p.AccentPrimary, p.TextPrimary);
                    DrawToggle(g, 0, 30, 28, 15, "REP", f, p.BgHover, p.AccentPrimary, p.AccentPrimary);
                    DrawToggle(g, 0, 45, 28, 15, "REP", f, p.AccentPrimary, p.AccentPrimary, p.TextDark);

                    // Shuffle (x=28, w=47, h=15): y=0 off, y=15 off-down, y=30 on, y=45 on-down
                    DrawToggle(g, 28, 0, 47, 15, "SHUFFLE", f, p.BgSurface, p.Border, p.TextMuted);
                    DrawToggle(g, 28, 15, 47, 15, "SHUFFLE", f, p.BgHover, p.AccentPrimary, p.TextPrimary);
                    DrawToggle(g, 28, 30, 47, 15, "SHUFFLE", f, p.BgHover, p.AccentPrimary, p.AccentPrimary);
                    DrawToggle(g, 28, 45, 47, 15, "SHUFFLE", f, p.AccentPrimary, p.AccentPrimary, p.TextDark);

                    // EQ (0,61) & PL (23,61), 23x12: y=61 off, y=73 on
                    DrawToggle(g, 0, 61, 23, 12, "EQ", f, p.BgSurface, p.Border, p.TextMuted);
                    DrawToggle(g, 0, 73, 23, 12, "EQ", f, p.BgHover, p.AccentSecondary, p.AccentSecondary);
                    DrawToggle(g, 23, 61, 23, 12, "PL", f, p.BgSurface, p.Border, p.TextMuted);
                    DrawToggle(g, 23, 73, 23, 12, "PL", f, p.BgHover, p.AccentSecondary, p.AccentSecondary);
                }
            }
            return bmp;
        }

        private static void DrawToggle(Graphics g, int x, int y, int w, int h, string text, Font f, Color fill, Color border, Color fg)
        {
            DrawBox(g, x + 1, y + 1, w - 2, h - 2, fill, border);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var br = new SolidBrush(fg))
                g.DrawString(text, f, br, new RectangleF(x, y, w, h), sf);
        }

        private static Bitmap BuildVolume(ThemePalette p)
        {
            var bmp = NewBmp(68, 433, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                // 28 frames (68x13, every 15px)
                for (int i = 0; i < 28; i++)
                {
                    int y = i * 15;
                    using (var br = new SolidBrush(p.BgDeep))
                        g.FillRectangle(br, 0, y + 4, 68, 5);

                    int fillW = (int)Math.Round((i / 27.0) * 68.0);
                    if (fillW > 0)
                    {
                        Color col = ThemePalette.Lerp(p.AccentSecondary, p.AccentPrimary, i / 27.0);
                        using (var br = new SolidBrush(col))
                            g.FillRectangle(br, 0, y + 4, fillW, 5);
                    }
                }

                // Thumb at y=422: pressed (0,422, 14x11), normal (15,422, 14x11)
                DrawBox(g, 0, 422, 14, 11, p.AccentPrimary, p.AccentPrimary);
                DrawBox(g, 15, 422, 14, 11, p.BgHover, p.AccentPrimary);
                using (var br = new SolidBrush(p.AccentPrimary))
                    g.FillRectangle(br, 21, 425, 2, 5);
            }
            return bmp;
        }

        private static Bitmap BuildBalance(ThemePalette p)
        {
            var bmp = NewBmp(68, 433, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                for (int i = 0; i < 28; i++)
                {
                    int y = i * 15;
                    using (var br = new SolidBrush(p.BgDeep))
                        g.FillRectangle(br, 9, y + 4, 38, 5);
                    using (var br = new SolidBrush(p.Border))
                        g.FillRectangle(br, 27, y + 4, 2, 5);
                }
                DrawBox(g, 0, 422, 14, 11, p.AccentPrimary, p.AccentPrimary);
                DrawBox(g, 15, 422, 14, 11, p.BgHover, p.AccentSecondary);
            }
            return bmp;
        }

        private static Bitmap BuildPosBar(ThemePalette p)
        {
            var bmp = NewBmp(307, 10, p.BgBase);
            using (var g = Graphics.FromImage(bmp))
            {
                // Sleek thin seek track (0..248)
                using (var br = new SolidBrush(p.BgDeep))
                    g.FillRectangle(br, 0, 3, 248, 4);
                using (var pen = new Pen(p.Border, 1))
                    g.DrawRectangle(pen, 0, 3, 247, 3);

                // Seek thumb normal (248, 0, 29x10) & pressed (278, 0, 29x10)
                DrawBox(g, 248, 1, 29, 8, p.BgHover, p.AccentPrimary);
                using (var br = new SolidBrush(p.AccentPrimary))
                    g.FillRectangle(br, 258, 3, 9, 4);

                DrawBox(g, 278, 1, 29, 8, p.AccentPrimary, p.AccentPrimary);
            }
            return bmp;
        }

        private static Bitmap BuildMonoSter(ThemePalette p)
        {
            var bmp = NewBmp(56, 24, p.BgDeep);
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                using (var f = new Font("Consolas", 6f, FontStyle.Bold))
                {
                    using (var brOn = new SolidBrush(p.AccentPrimary))
                    using (var brOff = new SolidBrush(p.Border))
                    {
                        g.DrawString("STEREO", f, brOn, 0, 1);
                        g.DrawString("STEREO", f, brOff, 0, 13);
                        g.DrawString("MONO", f, brOn, 30, 1);
                        g.DrawString("MONO", f, brOff, 30, 13);
                    }
                }
            }
            return bmp;
        }

        private static Bitmap BuildPlayPaus(ThemePalette p)
        {
            var bmp = NewBmp(42, 9, p.BgDeep);
            using (var g = Graphics.FromImage(bmp))
            using (var br = new SolidBrush(p.AccentPrimary))
            using (var brSec = new SolidBrush(p.AccentSecondary))
            {
                // Play (0..9)
                g.FillPolygon(br, new[] { new Point(2, 1), new Point(2, 8), new Point(8, 4) });
                // Pause (9..18)
                g.FillRectangle(brSec, 11, 1, 2, 7);
                g.FillRectangle(brSec, 15, 1, 2, 7);
                // Stop (18..27)
                g.FillRectangle(br, 20, 2, 5, 5);
            }
            return bmp;
        }

        private static Bitmap BuildNumbers(ThemePalette p)
        {
            var bmp = NewBmp(99, 13, p.BgDeep);
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                using (var f = new Font("Consolas", 9.5f, FontStyle.Bold))
                using (var br = new SolidBrush(p.AccentPrimary))
                {
                    for (int i = 0; i < 10; i++)
                    {
                        g.DrawString(i.ToString(), f, br, i * 9, 0);
                    }
                }
            }
            return bmp;
        }

        private static string BuildVisColor(ThemePalette p)
        {
            var sb = new StringBuilder();
            sb.AppendLine(RgbLine(p.BgDeep));    // 0: background
            sb.AppendLine(RgbLine(p.BgSurface)); // 1: background dots

            // 2..17: 16-step spectrum gradient from AccentPrimary (top) -> AccentSecondary (mid) -> Border (bottom)
            for (int i = 0; i < 16; i++)
            {
                double t = i / 15.0;
                Color c = (t < 0.5)
                    ? ThemePalette.Lerp(p.AccentPrimary, p.AccentSecondary, t * 2.0)
                    : ThemePalette.Lerp(p.AccentSecondary, p.Border, (t - 0.5) * 2.0);
                sb.AppendLine(RgbLine(c));
            }

            // 18..22: oscilloscope colors
            for (int i = 0; i < 5; i++)
            {
                sb.AppendLine(RgbLine(ThemePalette.Lerp(p.AccentPrimary, p.AccentSecondary, i / 4.0)));
            }

            // 23: peak dots
            sb.AppendLine(RgbLine(p.TextPrimary));
            return sb.ToString();
        }

        private static string RgbLine(Color c)
        {
            return string.Format("{0},{1},{2}", c.R, c.G, c.B);
        }

        private static string BuildPlEdit(ThemePalette p)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[Text]");
            sb.AppendLine("Normal=" + ThemePalette.ToHex(p.TextPrimary));
            sb.AppendLine("Current=" + ThemePalette.ToHex(p.AccentPrimary));
            sb.AppendLine("NormalBG=" + ThemePalette.ToHex(p.BgBase));
            sb.AppendLine("SelectedBG=" + ThemePalette.ToHex(p.BgHover));
            sb.AppendLine("Font=JetBrainsMono NFP");
            return sb.ToString();
        }
    }

    // ==================== MODERN ROUNDED WMP .WMZ SKIN BUILDER (NOCTALIA WIDE) ====================
    internal static class WmpSkinBuilder
    {
        public static byte[] BuildWmz(ThemePalette p)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    AddPng(zip, "bg.png", BuildBackground(p));
                    // Track PNGs are exact 12px height (matching 12px thumb) with a centered 4px pill rail
                    AddPng(zip, "seek_bg.png", BuildTrack(268, 12, 4, p.BgDeep, p.Border, false));
                    AddPng(zip, "seek_fg.png", BuildTrack(268, 12, 4, p.AccentPrimary, p.AccentSecondary, true));
                    AddPng(zip, "vol_bg.png", BuildTrack(82, 12, 4, p.BgDeep, p.Border, false));
                    AddPng(zip, "vol_fg.png", BuildTrack(82, 12, 4, p.AccentSecondary, p.AccentPrimary, true));
                    AddPng(zip, "thumb.png", BuildThumb(12, 12, p.TextPrimary, p.AccentPrimary));
                    AddPng(zip, "prev.png", BuildIconBtn(28, 28, p.BgSurface, p.TextPrimary, "prev", false));
                    AddPng(zip, "prev_h.png", BuildIconBtn(28, 28, p.BgHover, p.AccentPrimary, "prev", false));
                    AddPng(zip, "play.png", BuildIconBtn(32, 32, p.AccentPrimary, p.TextDark, "play", true));
                    AddPng(zip, "play_h.png", BuildIconBtn(32, 32, p.AccentSecondary, p.TextDark, "play", true));
                    AddPng(zip, "pause.png", BuildIconBtn(32, 32, p.AccentPrimary, p.TextDark, "pause", true));
                    AddPng(zip, "pause_h.png", BuildIconBtn(32, 32, p.AccentSecondary, p.TextDark, "pause", true));
                    AddPng(zip, "next.png", BuildIconBtn(28, 28, p.BgSurface, p.TextPrimary, "next", false));
                    AddPng(zip, "next_h.png", BuildIconBtn(28, 28, p.BgHover, p.AccentPrimary, "next", false));
                    AddPng(zip, "close.png", BuildIconBtn(18, 18, Color.Transparent, p.TextMuted, "close", false));
                    AddPng(zip, "close_h.png", BuildIconBtn(18, 18, p.BgHover, p.AccentPrimary, "close", false));

                    AddText(zip, "Noctalia-Wide.wms", BuildWmsXml(p));
                }
                return ms.ToArray();
            }
        }

        private static void AddPng(ZipArchive zip, string name, Bitmap bmp)
        {
            using (bmp)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using (var s = entry.Open())
                {
                    bmp.Save(s, ImageFormat.Png);
                }
            }
        }

        private static void AddText(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), Encoding.UTF8))
            {
                sw.Write(content);
            }
        }

        private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Bitmap BuildBackground(ThemePalette p)
        {
            // Pure PNG alpha transparency (no #FF00FF magenta corner fringe!) + vibrant dynamic theme tint
            var bmp = new Bitmap(420, 126, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;

                Color bgTintA = ThemePalette.Lerp(p.BgBase, p.AccentPrimary, 0.14);
                Color bgTintB = ThemePalette.Lerp(p.BgBase, p.AccentSecondary, 0.10);

                using (var cardPath = RoundedRect(new RectangleF(1, 1, 417, 123), 18))
                using (var fill = new LinearGradientBrush(new PointF(0, 0), new PointF(420, 126), bgTintA, bgTintB))
                using (var borderBrush = new LinearGradientBrush(new PointF(0, 0), new PointF(420, 126),
                    ThemePalette.Lerp(p.Border, p.AccentPrimary, 0.65),
                    ThemePalette.Lerp(p.Border, p.AccentSecondary, 0.55)))
                using (var border = new Pen(borderBrush, 1.8f))
                {
                    g.FillPath(fill, cardPath);
                    g.DrawPath(border, cardPath);
                }

                // Dynamic accent frame around album art slot (14, 14, 98x98)
                using (var artPath = RoundedRect(new RectangleF(13, 13, 100, 100), 10))
                using (var fill = new SolidBrush(p.BgDeep))
                using (var border = new Pen(ThemePalette.Lerp(p.Border, p.AccentPrimary, 0.45), 1.5f))
                {
                    g.FillPath(fill, artPath);
                    g.DrawPath(border, artPath);
                }
            }
            return bmp;
        }

        private static Bitmap BuildTrack(int w, int h, int railH, Color colA, Color colB, bool gradient)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float y = (h - railH) * 0.5f;
                var rect = new RectangleF(0, y, w - 1, railH);
                using (var path = RoundedRect(rect, railH * 0.5f))
                {
                    if (gradient)
                    {
                        using (var br = new LinearGradientBrush(new PointF(0, y), new PointF(w, y), colA, colB))
                            g.FillPath(br, path);
                    }
                    else
                    {
                        using (var br = new SolidBrush(colA))
                            g.FillPath(br, path);
                    }
                }
            }
            return bmp;
        }

        private static Bitmap BuildThumb(int w, int h, Color fill, Color border)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(fill))
                using (var pen = new Pen(border, 2f))
                {
                    g.FillEllipse(br, 1.5f, 1.5f, w - 3f, h - 3f);
                    g.DrawEllipse(pen, 1.5f, 1.5f, w - 3f, h - 3f);
                }
            }
            return bmp;
        }

        private static Bitmap BuildIconBtn(int w, int h, Color bg, Color fg, string kind, bool circle)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;

                if (bg.A > 0)
                {
                    using (var br = new SolidBrush(bg))
                    {
                        if (circle)
                        {
                            g.FillEllipse(br, 1, 1, w - 2, h - 2);
                        }
                        else
                        {
                            using (var path = RoundedRect(new RectangleF(1, 1, w - 2, h - 2), 8))
                                g.FillPath(br, path);
                        }
                    }
                }

                float cx = w * 0.5f;
                float cy = h * 0.5f;
                using (var br = new SolidBrush(fg))
                using (var pen = new Pen(fg, 1.8f))
                {
                    if (kind == "prev")
                    {
                        g.FillRectangle(br, cx - 5, cy - 4, 2, 9);
                        g.FillPolygon(br, new[] { new PointF(cx + 5, cy - 4), new PointF(cx + 5, cy + 5), new PointF(cx - 2, cy + 0.5f) });
                    }
                    else if (kind == "next")
                    {
                        g.FillPolygon(br, new[] { new PointF(cx - 5, cy - 4), new PointF(cx - 5, cy + 5), new PointF(cx + 2, cy + 0.5f) });
                        g.FillRectangle(br, cx + 3, cy - 4, 2, 9);
                    }
                    else if (kind == "play")
                    {
                        g.FillPolygon(br, new[] { new PointF(cx - 4, cy - 6), new PointF(cx - 4, cy + 6), new PointF(cx + 6, cy) });
                    }
                    else if (kind == "pause")
                    {
                        g.FillRectangle(br, cx - 4.5f, cy - 5, 3, 10);
                        g.FillRectangle(br, cx + 1.5f, cy - 5, 3, 10);
                    }
                    else if (kind == "close")
                    {
                        g.DrawLine(pen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
                        g.DrawLine(pen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);
                    }
                }
            }
            return bmp;
        }

        private static string BuildWmsXml(ThemePalette p)
        {
            string fgPrimary = ThemePalette.ToHex(p.TextPrimary);
            string fgSecondary = ThemePalette.ToHex(p.AccentSecondary);
            string fgMuted = ThemePalette.ToHex(p.TextMuted);
            string fgAccent = ThemePalette.ToHex(p.AccentPrimary);

            var sb = new StringBuilder();
            sb.AppendLine("<THEME>");
            sb.AppendLine("  <VIEW id=\"main\" titleBar=\"false\" width=\"420\" height=\"126\" backgroundImage=\"bg.png\">");
            sb.AppendLine("    <VIDEO id=\"art\" left=\"15\" top=\"15\" width=\"96\" height=\"96\" stretchToFit=\"true\" />");
            sb.AppendLine("    <BUTTON left=\"392\" top=\"10\" image=\"close.png\" hoverImage=\"close_h.png\" onClick=\"jscript:view.close();\" toolTip=\"Close\" />");
            sb.AppendLine("    <TEXT left=\"128\" top=\"16\" width=\"256\" height=\"22\" fontFace=\"JetBrainsMono NFP\" fontSize=\"11\" fontStyle=\"Bold\" foregroundColor=\"" + fgPrimary + "\" value=\"wmpprop:player.currentMedia.name\" scrolling=\"true\" />");
            sb.AppendLine("    <TEXT left=\"128\" top=\"38\" width=\"256\" height=\"18\" fontFace=\"JetBrainsMono NFP\" fontSize=\"9\" foregroundColor=\"" + fgSecondary + "\" value=\"wmpprop:player.currentMedia.getItemInfo('Author')\" />");
            sb.AppendLine("    <SLIDER left=\"128\" top=\"58\" width=\"268\" height=\"12\" backgroundImage=\"seek_bg.png\" foregroundImage=\"seek_fg.png\" thumbImage=\"thumb.png\" min=\"0\" max=\"wmpprop:player.currentMedia.duration\" value=\"wmpprop:player.controls.currentPosition\" value_onchange=\"player.controls.currentPosition = value\" />");
            sb.AppendLine("    <TEXT left=\"128\" top=\"72\" width=\"60\" height=\"14\" fontFace=\"JetBrainsMono NFP\" fontSize=\"8\" foregroundColor=\"" + fgAccent + "\" value=\"wmpprop:player.controls.currentPositionString\" />");
            sb.AppendLine("    <TEXT left=\"336\" top=\"72\" width=\"60\" height=\"14\" justification=\"right\" fontFace=\"JetBrainsMono NFP\" fontSize=\"8\" foregroundColor=\"" + fgMuted + "\" value=\"wmpprop:player.currentMedia.durationString\" />");
            sb.AppendLine("    <BUTTON left=\"128\" top=\"88\" image=\"prev.png\" hoverImage=\"prev_h.png\" onClick=\"jscript:player.controls.previous();\" toolTip=\"Previous\" />");
            sb.AppendLine("    <BUTTON left=\"162\" top=\"86\" image=\"play.png\" hoverImage=\"play_h.png\" visible=\"wmpprop:player.playState != 3\" onClick=\"jscript:player.controls.play();\" toolTip=\"Play\" />");
            sb.AppendLine("    <BUTTON left=\"162\" top=\"86\" image=\"pause.png\" hoverImage=\"pause_h.png\" visible=\"wmpprop:player.playState == 3\" onClick=\"jscript:player.controls.pause();\" toolTip=\"Pause\" />");
            sb.AppendLine("    <BUTTON left=\"200\" top=\"88\" image=\"next.png\" hoverImage=\"next_h.png\" onClick=\"jscript:player.controls.next();\" toolTip=\"Next\" />");
            sb.AppendLine("    <SLIDER left=\"314\" top=\"96\" width=\"82\" height=\"12\" backgroundImage=\"vol_bg.png\" foregroundImage=\"vol_fg.png\" thumbImage=\"thumb.png\" min=\"0\" max=\"100\" value=\"wmpprop:player.settings.volume\" value_onchange=\"player.settings.volume = value\" toolTip=\"Volume\" />");
            sb.AppendLine("  </VIEW>");
            sb.AppendLine("</THEME>");
            return sb.ToString();
        }
    }
}
