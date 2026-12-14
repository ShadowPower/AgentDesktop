using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

// Use the same capture path for PNGs, pixel samples and color searches.
// Coordinates are always physical screen pixels, even inside a search region.
internal static class Pixels
{
    private static Color Parse(string rgb, int tolerance)
    {
        int value;
        if (rgb == null || rgb.Length != 6 || !int.TryParse(rgb, NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture, out value) || tolerance < 0 || tolerance > 255)
            throw new ArgumentException(Strings.ErrorColor);
        return Color.FromArgb(value);
    }

    private static bool Matches(Color expected, int tolerance, int r, int g, int b)
    {
        return Math.Abs(expected.R - r) <= tolerance && Math.Abs(expected.G - g) <= tolerance &&
               Math.Abs(expected.B - b) <= tolerance;
    }

    private static string Hex(Color color)
    {
        return (color.ToArgb() & 0xffffff).ToString("X6", CultureInfo.InvariantCulture);
    }

    public static object Sample(Rectangle screen, int x, int y, string rgb, int tolerance, int timeout, Action check)
    {
        if (!screen.Contains(x, y)) throw new ArgumentOutOfRangeException("coordinates");
        Color target = rgb == null ? Color.Empty : Parse(rgb, tolerance);
        if (timeout < 0 || timeout > 10000) throw new ArgumentOutOfRangeException("timeout");
        var timer = Stopwatch.StartNew();
        using (var sample = new Bitmap(1, 1, PixelFormat.Format24bppRgb))
        {
            while (true)
            {
                check();
                Worker.CopyPixels(sample, x, y);
                Color actual = sample.GetPixel(0, 0);
                long elapsedMs = timer.ElapsedMilliseconds;
                if (rgb == null || Matches(target, tolerance, actual.R, actual.G, actual.B))
                    return new { ok = true, session = Session.Current, x, y, rgb = Hex(actual), elapsedMs };
                if (elapsedMs >= timeout)
                    return new { ok = false, code = "timeout", error = Strings.PixelTimeout,
                        session = Session.Current, x, y, rgb = Hex(actual), elapsedMs };
                Thread.Sleep((int)Math.Min(40, timeout - elapsedMs));
            }
        }
    }

    public static object Find(Rectangle screen, string rgb, int tolerance, Rectangle region)
    {
        Color target = Parse(rgb, tolerance);
        if (region.Width <= 0 || region.Height <= 0 || region.Width > screen.Width ||
            region.Height > screen.Height || !screen.Contains(region.Location) || !screen.Contains(region))
            throw new ArgumentOutOfRangeException("region");
        using (var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb))
        {
            Worker.CopyPixels(bitmap, region.X, region.Y);
            var data = bitmap.LockBits(new Rectangle(Point.Empty, region.Size), ImageLockMode.ReadOnly, bitmap.PixelFormat);
            try
            {
                int stride = data.Stride;
                var bytes = new byte[stride * region.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                int left = region.Width, top = region.Height, right = 0, bottom = 0, count = 0;
                // Return a real matching pixel closest to the center, even for a hollow shape.
                for (int y = 0; y < region.Height; y++)
                {
                    for (int x = 0, i = y * stride; x < region.Width; x++, i += 3)
                    {
                        if (!Matches(target, tolerance, bytes[i+2], bytes[i+1], bytes[i])) continue;
                        count++;
                        left = Math.Min(left, x);
                        top = Math.Min(top, y);
                        right = Math.Max(right, x);
                        bottom = y;
                    }
                }
                if (count == 0)
                    return new { ok = true, session = Session.Current, count, x = (int?)null, y = (int?)null,
                        rgb = (string)null, bounds = (int[])null };
                int distance = int.MaxValue, px = 0, py = 0;
                for (int y = top; y <= bottom; y++)
                {
                    int dy = 2*y - top - bottom;
                    if (dy*dy >= distance) continue;
                    for (int x = left, i = y * stride + left * 3; x <= right; x++, i += 3)
                    {
                        int dx = 2*x - left - right;
                        int d = dx*dx + dy*dy;
                        if (d >= distance || !Matches(target, tolerance, bytes[i+2], bytes[i+1], bytes[i])) continue;
                        distance = d;
                        px = x;
                        py = y;
                    }
                }
                int offset = py * stride + px * 3;
                return new { ok = true, session = Session.Current, count, x = px + region.X, y = py + region.Y,
                    rgb = Hex(Color.FromArgb(bytes[offset+2], bytes[offset+1], bytes[offset])),
                    bounds = new[] { left + region.X, top + region.Y, right + region.X + 1, bottom + region.Y + 1 } };
            }
            finally { bitmap.UnlockBits(data); }
        }
    }
}
