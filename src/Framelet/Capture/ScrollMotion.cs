using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Framelet;

// HWNDs do not distinguish independent scroll panes within one web view. Sample
// changed columns (not browser semantics) before allowing the session to commit.
internal static class ScrollMotion
{
    internal static Rectangle Measure(Bitmap before, Bitmap after, ScrollFrameMatch match)
    {
        int w = before.Width, h = before.Height;
        var bounds = new Rectangle(0, 0, w, h);
        int dx = Math.Max(1, w / 240), dy = Math.Max(1, h / 140);
        int bins = (w + dx - 1) / dx;
        var counts = new int[bins];
        int first = h, last = 0;
        var a = before.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var b = after.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = match.FixedTop; y < h - match.FixedBottom; y += dy)
                {
                    int rowHits = 0;
                    for (int x = dx / 2; x < w; x += dx)
                    {
                        int left = Marshal.ReadInt32(a.Scan0, y * a.Stride + x * 4);
                        int right = Marshal.ReadInt32(b.Scan0, y * b.Stride + x * 4);
                        if (Math.Abs((left & 255) - (right & 255)) < 24 &&
                            Math.Abs((left >> 8 & 255) - (right >> 8 & 255)) < 24 &&
                            Math.Abs((left >> 16 & 255) - (right >> 16 & 255)) < 24) continue;
                        counts[x / dx]++;
                        rowHits++;
                    }
                    if (rowHits >= 3) { first = Math.Min(first, y); last = y; }
                }
            }
            finally { after.UnlockBits(b); }
        }
        finally { before.UnlockBits(a); }
        // Isolated blinking cursors, scroll thumbs and hover borders must not
        // extend a column all the way to the opposite edge of the screenshot.
        int threshold = Math.Max(2, counts.Max() / 20);
        bool Active(int index) => counts[index] >= threshold &&
            ((index > 0 && counts[index - 1] >= threshold) ||
             (index + 1 < bins && counts[index + 1] >= threshold));
        int start = 0, end = bins - 1;
        while (start < bins && !Active(start)) start++;
        while (end > start && !Active(end)) end--;
        if (first >= last || end - start < 2) return Rectangle.Empty;
        return Rectangle.FromLTRB(start * dx, first, Math.Min(w, (end + 1) * dx), Math.Min(h, last + dy));
    }

    internal static bool IsSamePane(Rectangle previous, Rectangle current, Point anchor, Size size)
    {
        if (current.IsEmpty) return false;
        int tolerance = Math.Clamp(size.Width / 14, 10, 96);
        if (anchor.X < current.Left - tolerance || anchor.X > current.Right + tolerance) return false;
        int vertical = Math.Clamp(size.Height / 6, 24, 140);
        if (anchor.Y < current.Top - vertical || anchor.Y > current.Bottom + vertical) return false;
        if (previous.IsEmpty) return true;
        var common = Rectangle.Intersect(current, previous);
        if (common.Width * 2 < Math.Min(previous.Width, current.Width) ||
            common.Height * 2 < Math.Min(previous.Height, current.Height)) return false;
        // An inner pane reaching its end can redirect the wheel to its parent.
        if (current.Height > previous.Height * 1.7 + vertical) return false;
        return current.Width <= previous.Width * 1.65 + tolerance ||
            (previous.Width > size.Width * .55 && current.Height <= previous.Height * 1.3);
    }
}
