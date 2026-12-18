using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Win11Center
{
    internal static class IconFactory
    {
        public static Icon CreateTrayIcon(bool autoCenterActive)
        {
            const int size = 32;
            using (Bitmap bmp = new Bitmap(size, size))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color accent = autoCenterActive
                    ? Color.FromArgb(0, 120, 212)   // Windows 11 Fluent Blue
                    : Color.FromArgb(118, 118, 118); // Neutral Gray (manual-only mode)

                Color innerBg = autoCenterActive
                    ? Color.FromArgb(245, 250, 255)
                    : Color.FromArgb(240, 240, 240);

                // Outer monitor/screen rounded frame
                using (GraphicsPath outer = CreateRoundedRect(new Rectangle(2, 2, size - 4, size - 4), 6))
                using (SolidBrush outerBrush = new SolidBrush(accent))
                {
                    g.FillPath(outerBrush, outer);
                }

                // Inner work area
                using (GraphicsPath inner = CreateRoundedRect(new Rectangle(5, 5, size - 10, size - 10), 4))
                using (SolidBrush innerBrush = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.FillPath(innerBrush, inner);
                }

                // Centered window card
                Rectangle winCard = new Rectangle(9, 10, 14, 12);
                using (GraphicsPath cardPath = CreateRoundedRect(winCard, 2))
                using (SolidBrush cardBrush = new SolidBrush(innerBg))
                {
                    g.FillPath(cardBrush, cardPath);
                }

                // Tiny title bar accent inside centered window
                using (SolidBrush titleBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(titleBrush, 11, 12, 10, 2);
                }

                // Subtle alignment crosshair ticks on 4 edges
                using (Pen tickPen = new Pen(Color.FromArgb(220, 255, 255, 255), 1.6f))
                {
                    g.DrawLine(tickPen, 16, 4, 16, 7);
                    g.DrawLine(tickPen, 16, 25, 16, 28);
                    g.DrawLine(tickPen, 4, 16, 7, 16);
                    g.DrawLine(tickPen, 25, 16, 28, 16);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
