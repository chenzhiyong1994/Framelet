using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace Framelet;

public enum CaptureMode
{
    ActiveWindow,
    WindowObject,
    Rectangle,
    Freehand,
    FullScreen,
    Scrolling,
    FixedRegion,
    RepeatLast
}

public enum CaptureAction { Default, Copy, Save, Edit, Pin, Ocr }

public static class CaptureEngine
{
    public static Rectangle LastRegion { get; private set; }
    private static CaptureTarget[] lastScreens = [];
    private static Point[]? lastMask;

    private static Bitmap Remember(Bitmap image, Rectangle region, CaptureTarget[] screens, Point[]? mask = null)
    {
        LastRegion = region;
        lastScreens = screens;
        lastMask = mask;
        return image;
    }

    public static Bitmap CaptureScreen(Rectangle bounds, bool includeCursor = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(bounds), "截图区域必须具有非零宽度和高度。");
        if (bounds.Width > 64000 || bounds.Height > 64000 || (long)bounds.Width * bounds.Height > 80_000_000)
            throw new ArgumentOutOfRangeException(nameof(bounds), "截图区域过大，请缩小到 8000 万像素以内。");
        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            // The virtual desktop is a bounding box, not a display. Never read from
            // missing corners of an L-shaped arrangement, even on a repeated capture.
            bool copied = false;
            foreach (var screen in Screen.AllScreens)
            {
                var part = Rectangle.Intersect(bounds, screen.Bounds);
                if (part.Width <= 0 || part.Height <= 0) continue;
                graphics.CopyFromScreen(part.Location, new Point(part.X - bounds.X, part.Y - bounds.Y),
                    part.Size, CopyPixelOperation.SourceCopy);
                copied = true;
            }
            if (!copied) throw new InvalidOperationException("选区不在可用屏幕上，请重新框选。");
            if (includeCursor) NativeCapture.DrawCursor(graphics, bounds.Location);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public static Bitmap? CaptureActiveWindow(IntPtr handle, bool includeCursor = false)
    {
        if (handle == IntPtr.Zero || !NativeCapture.IsWindow(handle) || NativeCapture.IsIconic(handle)) return null;
        var bounds = Rectangle.Intersect(NativeCapture.WindowBounds(handle), SystemInformation.VirtualScreen);
        if (bounds.IsEmpty) return null;
        return Remember(CaptureScreen(bounds, includeCursor), bounds, CaptureTargets.Screens());
    }

    public static Bitmap? SelectCapture(CaptureMode mode, Size fixedSize, bool includeCursor = false)
        => SelectCapture(mode, fixedSize, includeCursor, false, out _);

    public static Bitmap? SelectCapture(CaptureMode mode, Size fixedSize, bool includeCursor,
        bool reviewSelection, out CaptureAction action)
    {
        action = CaptureAction.Default;
        if (mode == CaptureMode.RepeatLast && !LastRegion.IsEmpty &&
            CaptureTargets.SameLayout(lastScreens, CaptureTargets.Screens()))
        {
            if (lastMask == null) return CaptureScreen(LastRegion, includeCursor);
            using var source = CaptureScreen(LastRegion, includeCursor);
            return CaptureGeometry.CropSelection(source, new Rectangle(Point.Empty, source.Size), lastMask);
        }

        var selectionMode = mode == CaptureMode.RepeatLast ? CaptureMode.Rectangle : mode;
        bool startManual = false;
        if (mode == CaptureMode.Scrolling)
        {
            using var options = new ScrollingCaptureOptions();
            if (options.ShowDialog() != DialogResult.OK) return null;
            selectionMode = options.SelectionMode;
            startManual = options.StartManual;
            DwmFlush();
        }

        Rectangle region;
        CaptureTarget[] monitors;
        Point targetPoint;
        IntPtr expectedWindow;
        CaptureTarget? expectedLayer;
        using (var overlay = new CaptureSelection(selectionMode, fixedSize, includeCursor && mode != CaptureMode.Scrolling,
            reviewSelection, mode == CaptureMode.Scrolling))
        {
            if (overlay.ShowDialog() != DialogResult.OK) return null;
            region = overlay.SelectedBounds;
            monitors = overlay.Monitors;
            if (!overlay.Scrolling)
            {
                action = overlay.Action;
                return Remember(overlay.CreateSelectionBitmap(), region, monitors, overlay.RelativeMask);
            }
            targetPoint = overlay.SelectedPoint;
            expectedWindow = overlay.ScrollWindow;
            expectedLayer = overlay.ScrollLayer;
        }
        DwmFlush();
        if (!CaptureTargets.SameLayout(monitors, CaptureTargets.Screens()) ||
            !NativeCapture.SameWindowAt(expectedWindow, targetPoint))
            throw new InvalidOperationException("滚动位置对应的窗口或屏幕已变化，请重新框选。");
        var root = new CaptureTarget(Rectangle.Intersect(NativeCapture.WindowBounds(expectedWindow),
            SystemInformation.VirtualScreen), "", expectedWindow);
        var currentLayer = NativeCapture.Layers(root, targetPoint).LastOrDefault();
        if (expectedLayer == null || currentLayer?.Handle != expectedLayer.Handle || currentLayer.Bounds != expectedLayer.Bounds)
            throw new InvalidOperationException("滚动位置对应的控件已变化，请重新选择正文。");
        using var scroller = new ScrollingCaptureWindow(region, false, targetPoint, startManual);
        if (scroller.ShowDialog() != DialogResult.OK || scroller.TakeResult() is not { } image) return null;
        return Remember(image, region, monitors);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    public static Rectangle? SelectScreenBounds()
    {
        using var overlay = new CaptureSelection(CaptureMode.FullScreen, Size.Empty, false);
        return overlay.ShowDialog() == DialogResult.OK ? overlay.SelectedBounds : null;
    }
}

internal static class CaptureGeometry
{
    internal static bool HasArea(IReadOnlyList<Point> points)
    {
        if (points.Count < 3) return false;
        // Find a non-collinear triangle; signed polygon area can be zero for
        // a valid self-intersecting freehand shape.
        Point origin = points[0];
        for (int i = 1; i < points.Count - 1; i++)
        {
            long cross = (long)(points[i].X - origin.X) * (points[i + 1].Y - origin.Y)
                - (long)(points[i].Y - origin.Y) * (points[i + 1].X - origin.X);
            if (cross != 0) return true;
        }
        return false;
    }

    internal static Bitmap CropSelection(Bitmap background, Rectangle selection, IReadOnlyList<Point>? polygon)
    {
        if (selection.Width <= 0 || selection.Height <= 0 || !new Rectangle(Point.Empty, background.Size).Contains(selection))
            throw new ArgumentOutOfRangeException(nameof(selection), "选区必须位于图像范围内且具有非零面积。");
        if (polygon != null && !HasArea(polygon)) throw new ArgumentException("手绘路径没有可捕捉的面积。", nameof(polygon));
        var result = new Bitmap(selection.Width, selection.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(result);
            if (polygon != null)
            {
                using var path = new GraphicsPath();
                path.AddPolygon(polygon.Select(p => new Point(p.X - selection.X, p.Y - selection.Y)).ToArray());
                graphics.SetClip(path);
            }
            graphics.DrawImage(background, new Rectangle(Point.Empty, result.Size), selection, GraphicsUnit.Pixel);
            return result;
        }
        catch { result.Dispose(); throw; }
    }
}

internal static class NativeCapture
{
    internal delegate bool EnumWindowsProc(IntPtr handle, IntPtr param);
    [StructLayout(LayoutKind.Sequential)] internal struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public IntPtr Handle; public NativePoint Position; }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { [MarshalAs(UnmanagedType.Bool)] public bool Icon; public int HotspotX, HotspotY; public IntPtr Mask, Color; }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(IntPtr handle);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr64(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(IntPtr handle, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out NativeRect rect, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr handle, ref NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr ChildWindowFromPointEx(IntPtr handle, NativePoint point, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    internal static Rectangle WindowBounds(IntPtr handle)
    {
        if (DwmGetWindowAttribute(handle, 9, out NativeRect bounds, Marshal.SizeOf<NativeRect>()) != 0)
            GetWindowRect(handle, out bounds);
        return Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    internal static CaptureTarget[] SnapshotWindows()
    {
        var targets = new List<CaptureTarget>();
        EnumWindows((handle, _) =>
        {
            if (!IsSelectableWindow(handle)) return true;
            var bounds = Rectangle.Intersect(WindowBounds(handle), SystemInformation.VirtualScreen);
            if (bounds.Width <= 0 || bounds.Height <= 0) return true;
            var title = new StringBuilder(512);
            GetWindowText(handle, title, title.Capacity);
            if (title.Length == 0 && ClassName(handle) is "WorkerW" or "Progman") return true;
            targets.Add(new CaptureTarget(bounds, title.Length > 0 ? title.ToString() : "窗口", handle));
            return true;
        }, IntPtr.Zero);
        return targets.ToArray();
    }

    private static bool IsSelectableWindow(IntPtr handle)
    {
        if (!IsWindowVisible(handle) || IsIconic(handle)) return false;
        long style = IntPtr.Size == 8 ? GetWindowLongPtr64(handle, -20).ToInt64() : GetWindowLong32(handle, -20);
        // Click-through cursor/recording overlays are not the window the user is pointing at.
        if ((style & 0x20 /* WS_EX_TRANSPARENT */) != 0) return false;
        return DwmGetWindowAttribute(handle, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);

    private static string ClassName(IntPtr handle)
    {
        var name = new StringBuilder(128);
        GetClassName(handle, name, name.Capacity);
        return name.ToString();
    }

    internal static bool SameWindowAt(IntPtr root, Point point)
        => root != IntPtr.Zero && GetAncestor(WindowFromPoint(new NativePoint { X = point.X, Y = point.Y }), 2) == root;

    // Only descend through the frontmost frozen root. Cycling through obscured
    // top-level windows would promise pixels which were never in the snapshot.
    internal static List<CaptureTarget> Layers(CaptureTarget? root, Point point)
    {
        List<CaptureTarget> layers = [];
        if (root == null) return layers;
        layers.Add(root);
        var parent = root.Handle;
        for (int depth = 0; parent != IntPtr.Zero && depth < 24; depth++)
        {
            var local = new NativePoint { X = point.X, Y = point.Y };
            if (!ScreenToClient(parent, ref local)) break;
            var child = ChildWindowFromPointEx(parent, local, 1 | 2 | 4);
            if (child == IntPtr.Zero || child == parent || !GetWindowRect(child, out var rect)) break;
            var clipped = Rectangle.Intersect(layers[^1].Bounds, Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));
            if (!clipped.Contains(point)) break;
            if (clipped != layers[^1].Bounds)
                layers.Add(new CaptureTarget(clipped, $"容器 {layers.Count} · {root.Label}", child));
            parent = child;
        }
        return layers;
    }

    internal static void DrawCursor(Graphics graphics, Point origin)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || (cursor.Flags & 1) == 0 || !GetIconInfo(cursor.Handle, out var icon)) return;
        try
        {
            var dc = graphics.GetHdc();
            try { DrawIconEx(dc, cursor.Position.X - origin.X - icon.HotspotX, cursor.Position.Y - origin.Y - icon.HotspotY, cursor.Handle, 0, 0, 0, IntPtr.Zero, 3); }
            finally { graphics.ReleaseHdc(dc); }
        }
        finally
        {
            if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
        }
    }
}
