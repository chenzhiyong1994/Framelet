using System.Drawing.Imaging;

namespace Framelet;

public sealed class ScrollCaptureSession : IDisposable
{
    private List<Bitmap> strips = [];
    private Bitmap? previous;
    private UndoState? undo;
    private ScrollChrome.Scrollbar scrollbar;
    private bool disposed;

    // Keep only the last transaction. The two lists share all untouched strips.
    private sealed record UndoState(Bitmap Frame, List<Bitmap> Strips, List<Bitmap> Replaced,
        int Added, int Height, ScrollChrome.Scrollbar Scrollbar) : IDisposable
    {
        public void Dispose()
        {
            Frame.Dispose();
            foreach (var strip in Replaced) strip.Dispose();
        }
    }

    public int FrameCount { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int SuggestedRightTrim => scrollbar.Width;
    internal bool ScrollbarAtEnd => scrollbar.AtEnd;
    public bool CanUndo => undo != null;
    internal Bitmap? LastFrame => previous;

    public ScrollFrameMatch Append(Bitmap frame) => Append(frame, null);

    internal ScrollFrameMatch Append(Bitmap frame, Func<ScrollFrameMatch, bool>? accept)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(frame);
        ScrollChrome.Scrollbar nextScrollbar = default;
        var match = previous == null ? new ScrollFrameMatch(ScrollMatchStatus.Matched)
            : ImageStitcher.Analyze(previous, frame, out nextScrollbar);
        if (match.Status != ScrollMatchStatus.Matched) return match;
        if (previous != null && accept != null && !accept(match)) return new(ScrollMatchStatus.Unmatched);
        long newHeight = previous == null ? frame.Height : (long)Height + match.VerticalShift;
        if (newHeight > 64000 || newHeight * frame.Width > 80_000_000)
            throw new ArgumentException("拼接图像已达到尺寸上限，请完成当前截图。", nameof(frame));
        var retained = new List<Bitmap>(strips);
        var replaced = new List<Bitmap>();
        var created = new List<Bitmap>();
        Bitmap? newPrevious = null;
        try
        {
            int trim = match.FixedBottom;
            while (trim > 0)
            {
                var last = retained[^1];
                retained.RemoveAt(retained.Count - 1);
                replaced.Add(last);
                if (trim < last.Height)
                {
                    var shortened = CopyRows(last, 0, last.Height - trim);
                    created.Add(shortened);
                    retained.Add(shortened);
                    trim = 0;
                }
                else trim -= last.Height;
            }
            int start = previous == null ? 0 : frame.Height - match.FixedBottom - match.VerticalShift;
            var tail = CopyRows(frame, start, frame.Height - start);
            created.Add(tail);
            retained.Add(tail);
            newPrevious = CopyRows(frame, 0, frame.Height);
        }
        catch
        {
            foreach (var bitmap in created) bitmap.Dispose();
            newPrevious?.Dispose();
            throw;
        }
        undo?.Dispose();
        undo = previous == null ? null : new UndoState(previous, strips, replaced, created.Count, Height, scrollbar);
        strips = retained;
        // Only infer the end if we also observed this same track at the top.
        if (nextScrollbar.Width > 0 && scrollbar.Width == nextScrollbar.Width)
            nextScrollbar = nextScrollbar with { StartGap = scrollbar.StartGap };
        scrollbar = nextScrollbar;
        previous = newPrevious;
        Width = frame.Width;
        Height = checked((int)newHeight);
        FrameCount++;
        return match;
    }

    public bool UndoLast()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (undo == null) return false;
        for (int index = 1; index <= undo.Added; index++) strips[^index].Dispose();
        previous!.Dispose();
        previous = undo.Frame;
        strips = undo.Strips;
        Height = undo.Height;
        scrollbar = undo.Scrollbar;
        FrameCount--;
        undo = null;
        return true;
    }

    public Bitmap CreatePreview(int width, int height)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (previous == null) throw new InvalidOperationException("尚未采集任何图像。");
        double scale = Math.Min(1.0, Math.Min((double)width / Width, (double)height / Height));
        var preview = new Bitmap(Math.Max(1, (int)Math.Round(Width * scale)),
            Math.Max(1, (int)Math.Round(Height * scale)), PixelFormat.Format32bppArgb);
        try
        {
            // Round cumulative edges, not individual strip heights, so short steps never leave gaps.
            using var graphics = Graphics.FromImage(preview);
            graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            int top = 0, sourceBottom = 0;
            foreach (var strip in strips)
            {
                sourceBottom += strip.Height;
                int bottom = (int)Math.Round((double)sourceBottom * preview.Height / Height);
                if (bottom > top)
                    graphics.DrawImage(strip, new Rectangle(0, top, preview.Width, bottom - top),
                        0, 0, strip.Width, strip.Height, GraphicsUnit.Pixel);
                top = bottom;
            }
            return preview;
        }
        catch { preview.Dispose(); throw; }
    }

    public Bitmap ToBitmap() => ToBitmap(0);

    internal Bitmap ToBitmap(int rightTrim)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (previous == null) throw new InvalidOperationException("尚未采集任何图像。");
        if (rightTrim < 0 || rightTrim >= Width) throw new ArgumentOutOfRangeException(nameof(rightTrim));
        // Drawing unscaled clips each strip at the requested edge, avoiding a second long bitmap.
        var result = new Bitmap(Width - rightTrim, Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(result);
            graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            int top = 0;
            foreach (var strip in strips)
            {
                graphics.DrawImageUnscaled(strip, 0, top);
                top += strip.Height;
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        undo?.Dispose();
        undo = null;
        foreach (var strip in strips) strip.Dispose();
        strips.Clear();
        previous?.Dispose();
        previous = null;
    }

    private static Bitmap CopyRows(Bitmap source, int top, int height)
        => source.Clone(new Rectangle(0, top, source.Width, height), PixelFormat.Format32bppArgb);
}
