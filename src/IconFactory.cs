using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Win11Center
{
    internal static class IconFactory
    {
        public static Icon CreateTrayIcon(bool autoCenterActive)
        {
            int targetSize = Math.Max(16, Math.Min(128, SystemInformation.SmallIconSize.Width));
            using (Bitmap bmp = RenderIconBitmap(targetSize, autoCenterActive))
            {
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

        public static Icon CreateWindowIcon(bool autoCenterActive)
        {
            int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 96 };
            byte[] icoBytes = BuildMultiSizeDibIco(sizes, autoCenterActive);
            using (MemoryStream ms = new MemoryStream(icoBytes))
            {
                return new Icon(ms);
            }
        }

        public static Bitmap RenderIconBitmap(int size, bool autoCenterActive)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float s = size / 32f;

                Color accent = autoCenterActive
                    ? Color.FromArgb(0, 120, 212)   // Windows 11 Fluent Blue
                    : Color.FromArgb(118, 118, 118); // Neutral Gray (manual-only mode)

                Color innerBg = autoCenterActive
                    ? Color.FromArgb(245, 250, 255)
                    : Color.FromArgb(240, 240, 240);

                // Outer monitor/screen rounded frame
                using (GraphicsPath outer = CreateRoundedRect(2f * s, 2f * s, size - 4f * s, size - 4f * s, Math.Max(2f, 6f * s)))
                using (SolidBrush outerBrush = new SolidBrush(accent))
                {
                    g.FillPath(outerBrush, outer);
                }

                // Inner work area
                using (GraphicsPath inner = CreateRoundedRect(5f * s, 5f * s, size - 10f * s, size - 10f * s, Math.Max(1.5f, 4f * s)))
                using (SolidBrush innerBrush = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.FillPath(innerBrush, inner);
                }

                // Centered window card
                using (GraphicsPath cardPath = CreateRoundedRect(9f * s, 10f * s, 14f * s, 12f * s, Math.Max(1f, 2f * s)))
                using (SolidBrush cardBrush = new SolidBrush(innerBg))
                {
                    g.FillPath(cardBrush, cardPath);
                }

                // Tiny title bar accent inside centered window
                using (SolidBrush titleBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(titleBrush, 11f * s, 12f * s, 10f * s, Math.Max(1f, 2f * s));
                }

                // Subtle alignment crosshair ticks on 4 edges
                using (Pen tickPen = new Pen(Color.FromArgb(220, 255, 255, 255), Math.Max(1f, 1.6f * s)))
                {
                    g.DrawLine(tickPen, 16f * s, 4f * s, 16f * s, 7f * s);
                    g.DrawLine(tickPen, 16f * s, 25f * s, 16f * s, 28f * s);
                    g.DrawLine(tickPen, 4f * s, 16f * s, 7f * s, 16f * s);
                    g.DrawLine(tickPen, 25f * s, 16f * s, 28f * s, 16f * s);
                }
            }
            return bmp;
        }

        private static byte[] BuildMultiSizeDibIco(int[] sizes, bool autoCenterActive)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)sizes.Length);

                int offset = 6 + 16 * sizes.Length;
                byte[][] images = new byte[sizes.Length][];
                for (int i = 0; i < sizes.Length; i++)
                {
                    int sz = sizes[i];
                    using (Bitmap bmp = RenderIconBitmap(sz, autoCenterActive))
                    {
                        images[i] = EncodeBmpDib(bmp);
                    }

                    byte dim = sz >= 256 ? (byte)0 : (byte)sz;
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)images[i].Length);
                    bw.Write((uint)offset);
                    offset += images[i].Length;
                }

                for (int i = 0; i < images.Length; i++)
                {
                    bw.Write(images[i]);
                }
                return ms.ToArray();
            }
        }

        private static byte[] EncodeBmpDib(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int xorSize = w * h * 4;
                int andStride = ((w + 31) / 32) * 4;
                int andSize = andStride * h;
                byte[] raw = new byte[40 + xorSize + andSize];

                using (MemoryStream ms = new MemoryStream(raw))
                using (BinaryWriter bw = new BinaryWriter(ms))
                {
                    bw.Write(40);
                    bw.Write(w);
                    bw.Write(h * 2);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write(0);
                    bw.Write(xorSize + andSize);
                    bw.Write(0);
                    bw.Write(0);
                    bw.Write(0);
                    bw.Write(0);

                    for (int y = h - 1; y >= 0; y--)
                    {
                        IntPtr rowPtr = new IntPtr(data.Scan0.ToInt64() + y * data.Stride);
                        Marshal.Copy(rowPtr, raw, (int)ms.Position, w * 4);
                        ms.Position += w * 4;
                    }
                }
                return raw;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
