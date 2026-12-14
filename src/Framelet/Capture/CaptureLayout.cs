using System.Runtime.InteropServices;

namespace Framelet;

internal sealed record CaptureTarget(Rectangle Bounds, string Label, IntPtr Handle = default,
    int Dpi = 96, string Device = "");

internal static class CaptureTargets
{
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativeCapture.NativePoint point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    // Window targets are in front-to-back Z order. Monitor seams are half-open.
    internal static CaptureTarget? AtPoint(IReadOnlyList<CaptureTarget> targets, Point point)
        => targets.FirstOrDefault(target => target.Bounds.Contains(point));

    internal static CaptureTarget[] Screens() => Screen.AllScreens.Select((screen, index) =>
    {
        var bounds = screen.Bounds;
        var monitor = MonitorFromPoint(new() { X = bounds.Left, Y = bounds.Top }, 0);
        int dpi = monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 ? (int)x : 96;
        return new CaptureTarget(bounds, $"屏幕 {index + 1}{(screen.Primary ? " · 主屏" : "")}",
            Dpi: Math.Max(96, dpi), Device: screen.DeviceName);
    }).ToArray();

    internal static bool SameLayout(CaptureTarget[] previous, CaptureTarget[] current)
        => previous.Length == current.Length && previous.All(current.Contains);

    internal static Point Nearest(CaptureTarget[] screens, Point point)
    {
        if (AtPoint(screens, point) != null) return point;
        // Project keyboard nudges and proposed wheel anchors out of dead space.
        return screens.Select(s => CaptureLayout.Clamp(point, s.Bounds)).MinBy(p => DistanceSquared(p, point));
    }

    private static long DistanceSquared(Point a, Point b)
        => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);

    internal static Point? WheelAnchor(CaptureTarget[] screens, Rectangle region)
    {
        var center = new Point(region.Left + region.Width / 2, region.Top + region.Height / 2);
        if (AtPoint(screens, center) != null) return center;
        var largest = screens.Select(s => Rectangle.Intersect(region, s.Bounds))
            .MaxBy(r => (long)r.Width * r.Height);
        return largest.Width > 0 && largest.Height > 0
            ? new Point(largest.Left + largest.Width / 2, largest.Top + largest.Height / 2) : null;
    }
}

[Flags]
internal enum SelectionHandle { None = 0, Move = 1, Left = 2, Top = 4, Right = 8, Bottom = 16 }

internal static class CaptureLayout
{
    internal static Point Clamp(Point point, Rectangle area) =>
        new(Math.Clamp(point.X, area.Left, area.Right - 1), Math.Clamp(point.Y, area.Top, area.Bottom - 1));

    internal static Rectangle Fit(Rectangle area, Size size, Point preferred)
    {
        int w = Math.Min(size.Width, area.Width), h = Math.Min(size.Height, area.Height);
        return new Rectangle(Math.Clamp(preferred.X, area.Left, area.Right - w),
            Math.Clamp(preferred.Y, area.Top, area.Bottom - h), w, h);
    }

    internal static Rectangle Magnifier(Rectangle screen, Point cursor, Size size, int gap)
    {
        int x = cursor.X + gap, y = cursor.Y + gap;
        if (x + size.Width > screen.Right) x = cursor.X - size.Width - gap;
        if (y + size.Height > screen.Bottom) y = cursor.Y - size.Height - gap;
        return Fit(screen, size, new Point(x, y));
    }

    internal static SelectionHandle Hit(Rectangle bounds, Point point, int tolerance)
    {
        if (!Rectangle.Inflate(bounds, tolerance, tolerance).Contains(point)) return SelectionHandle.None;
        int dx = point.X - bounds.Left, dy = point.Y - bounds.Top;
        int right = bounds.Width - 1 - dx, bottom = bounds.Height - 1 - dy;
        SelectionHandle result = SelectionHandle.None;
        if (Math.Min(dx, right) <= tolerance)
            result |= dx <= right ? SelectionHandle.Left : SelectionHandle.Right;
        if (Math.Min(dy, bottom) <= tolerance)
            result |= dy <= bottom ? SelectionHandle.Top : SelectionHandle.Bottom;
        return result == SelectionHandle.None ? SelectionHandle.Move : result;
    }

    internal static Rectangle Drag(Rectangle start, SelectionHandle handle, Point delta, Size canvas)
    {
        if (handle == SelectionHandle.Move)
            return Fit(new Rectangle(Point.Empty, canvas), start.Size, new Point(start.X + delta.X, start.Y + delta.Y));
        int l = start.Left, t = start.Top, r = start.Right, b = start.Bottom;
        if (handle.HasFlag(SelectionHandle.Left)) l = Math.Clamp(l + delta.X, 0, r - 1);
        if (handle.HasFlag(SelectionHandle.Top)) t = Math.Clamp(t + delta.Y, 0, b - 1);
        if (handle.HasFlag(SelectionHandle.Right)) r = Math.Clamp(r + delta.X, l + 1, canvas.Width);
        if (handle.HasFlag(SelectionHandle.Bottom)) b = Math.Clamp(b + delta.Y, t + 1, canvas.Height);
        return Rectangle.FromLTRB(l, t, r, b);
    }
}
