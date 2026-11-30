using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SpamFilter.Outlook.Ribbon
{
    /// <summary>Vector-drawn Ribbon icons (no image files to ship), converted to IPictureDisp for Office.</summary>
    internal static class RibbonIcons
    {
        private static readonly Color Spam = Color.FromArgb(197, 15, 31);
        private static readonly Color Good = Color.FromArgb(16, 124, 16);
        private static readonly Color Accent = Color.FromArgb(15, 108, 189);
        private static readonly Color Neutral = Color.FromArgb(96, 94, 92);

        public static object For(string controlId)
        {
            using (var bitmap = Draw(controlId ?? string.Empty))
            {
                return PictureConverter.ToPicture(bitmap);
            }
        }

        private static Bitmap Draw(string id)
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                if (id.EndsWith("MarkSpam")) Shield(g, Spam, cross: true);
                else if (id.EndsWith("NotSpam")) Shield(g, Good, cross: false);
                else if (id.EndsWith("BlockSender")) Person(g, Spam, block: true);
                else if (id.EndsWith("TrustSender")) Person(g, Good, block: false);
                else if (id.EndsWith("ScanInbox")) Magnifier(g);
                else if (id.EndsWith("TrainFolder")) Folder(g);
                else if (id.EndsWith("Quarantine")) Box(g);
                else if (id.EndsWith("Settings")) Gear(g);
                else if (id.EndsWith("Statistics")) Chart(g);
                else Shield(g, Accent, cross: false);
            }
            return bmp;
        }

        private static void Shield(Graphics g, Color color, bool cross)
        {
            var points = new[] { new Point(16, 2), new Point(28, 7), new Point(26, 20), new Point(16, 30), new Point(6, 20), new Point(4, 7) };
            using (var brush = new SolidBrush(color)) g.FillPolygon(brush, points);
            using (var pen = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (cross)
                {
                    g.DrawLine(pen, 11, 11, 21, 21);
                    g.DrawLine(pen, 21, 11, 11, 21);
                }
                else
                {
                    g.DrawLines(pen, new[] { new Point(10, 16), new Point(14, 21), new Point(22, 11) });
                }
            }
        }

        private static void Person(Graphics g, Color badge, bool block)
        {
            using (var body = new SolidBrush(Neutral))
            {
                g.FillEllipse(body, 7, 3, 12, 12);
                g.FillPie(body, 2, 15, 22, 22, 180, 180);
            }
            using (var brush = new SolidBrush(badge)) g.FillEllipse(brush, 17, 17, 14, 14);
            using (var pen = new Pen(Color.White, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (block) g.DrawLine(pen, 20, 24, 28, 24);
                else g.DrawLines(pen, new[] { new Point(20, 24), new Point(23, 27), new Point(28, 21) });
            }
        }

        private static void Magnifier(Graphics g)
        {
            using (var pen = new Pen(Accent, 4f)) g.DrawEllipse(pen, 4, 4, 17, 17);
            using (var pen = new Pen(Neutral, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, 19, 19, 28, 28);
        }

        private static void Folder(Graphics g)
        {
            using (var brush = new SolidBrush(Color.FromArgb(234, 163, 0)))
            {
                g.FillRectangle(brush, 2, 9, 28, 19);
                g.FillRectangle(brush, 2, 6, 12, 5);
            }
            using (var pen = new Pen(Accent, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, 16, 13, 16, 24);
                g.DrawLines(pen, new[] { new Point(11, 19), new Point(16, 24), new Point(21, 19) });
            }
        }

        private static void Box(Graphics g)
        {
            using (var brush = new SolidBrush(Neutral)) g.FillRectangle(brush, 3, 11, 26, 18);
            using (var brush = new SolidBrush(Spam)) g.FillRectangle(brush, 2, 5, 28, 7);
            using (var pen = new Pen(Color.White, 2.5f)) g.DrawLine(pen, 11, 18, 21, 18);
        }

        private static void Gear(Graphics g)
        {
            using (var brush = new SolidBrush(Neutral))
            {
                for (var i = 0; i < 8; i++)
                {
                    var state = g.Save();
                    g.TranslateTransform(16, 16);
                    g.RotateTransform(i * 45);
                    g.FillRectangle(brush, -3, -15, 6, 8);
                    g.Restore(state);
                }
                g.FillEllipse(brush, 6, 6, 20, 20);
            }
            using (var hole = new SolidBrush(Color.White)) g.FillEllipse(hole, 12, 12, 8, 8);
        }

        private static void Chart(Graphics g)
        {
            using (var brush = new SolidBrush(Accent))
            {
                g.FillRectangle(brush, 4, 18, 6, 11);
                g.FillRectangle(brush, 13, 10, 6, 19);
            }
            using (var brush = new SolidBrush(Spam)) g.FillRectangle(brush, 22, 4, 6, 25);
        }

        /// <summary>Exposes AxHost's protected Image → IPictureDisp conversion.</summary>
        private sealed class PictureConverter : AxHost
        {
            private PictureConverter()
                : base(string.Empty)
            {
            }

            public static object ToPicture(Image image) => GetIPictureDispFromPicture(image);
        }
    }
}
