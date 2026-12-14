using static Framelet.ImageStitcher;

namespace Framelet;

// Detect narrow, self-contained changes in stationary UI. Never erase or repaint source pixels.
internal static class ScrollChrome
{
    internal static Rectangle? FindBadge(int[] before, int[] after, int width, int height, bool fromBottom)
    {
        if (height < 180 || width < 200) return null;
        int limit = Math.Min(128, height / 6);
        int left = width, right = -1, start = -1, end = -1;
        int row = 0;
        for (; row < limit; row++)
        {
            int offset = (fromBottom ? height - 1 - row : row) * width;
            // Match the horizontal inset used by ActiveColumns, excluding the scrollbar thumb.
            for (int x = 12; x < width - 12; x++)
            {
                if (!Different(before[offset + x], after[offset + x])) continue;
                if (start < 0) start = row;
                end = row;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                if (right - left >= Math.Min(64, width / 10) || end - start >= 32) return null;
            }
            if (end >= 0 && row - end >= 6) break;
        }
        if (start < 4 || row == limit || end - start < 3 || right - left < 3) return null;
        int top = fromBottom ? height - 1 - end : start;
        var patch = new Rectangle(left, top, right - left + 1, end - start + 1);
        // A changing number, even on a colored background, is not a solid indicator.
        // Both appearances must be flat, isolated, with stationary features on the same rows.
        int sample = top * width + left;
        int featureRows = 0;
        for (int y = patch.Top; y < patch.Bottom; y++)
        {
            int offset = y * width;
            int features = 0;
            for (int x = left; x <= right; x++)
                if (Different(before[sample], before[offset + x]) || Different(after[sample], after[offset + x]))
                    return null;
            for (int x = 12; x < width - 12; x++)
            {
                if (x >= left && x <= right + 1) continue;
                int index = offset + x;
                if (!Different(before[index], before[index - 1])) continue;
                if (x >= left - 10 && x <= right + 10) return null;
                features++;
            }
            if (features >= 8) featureRows++;
        }
        return featureRows >= 4 ? patch : null;
    }

    // Conservative suggestion for full-height, right-aligned scrollbars only. A plain border,
    // fixed sidebar, isolated arrow or moving strip without matching end buttons is insufficient.
    internal readonly record struct Scrollbar(int Width, int StartGap, int RemainingGap)
    {
        internal bool AtEnd => Width > 0 && StartGap == RemainingGap;
    }

    internal static Scrollbar DetectRightScrollbar(int[] before, int[] after, int width, int height, int shift)
    {
        if (width < 160 || height < 120) return default;
        int track = before[width - 1];
        for (int thickness = 10; thickness <= Math.Min(32, width / 8); thickness++)
        {
            int left = width - thickness;
            int center = left + thickness / 2;
            if (!HasTrack(before, after, width, height, left, track)
                || !HasArrow(before, after, width, height, center, thickness, track, false)
                || !HasArrow(before, after, width, height, center, thickness, track, true)) continue;
            var first = Thumb(before, width, height, center, thickness, track);
            var next = Thumb(after, width, height, center, thickness, track);
            if (first.Length < thickness || next.Start <= first.Start || Math.Abs(next.Length - first.Length) > 2) continue;
            // Require both movements to agree. An independent sidebar scrollbar is not page progress.
            double expected = (double)shift * first.Length / height;
            if (Math.Abs(next.Start - first.Start - expected) > Math.Max(2, expected * 0.15)) continue;
            int margin = 0, middle = (first.Start + first.Length / 2) * width + left;
            while (margin < thickness && !Different(before[middle + margin], track)) margin++;
            int startGap = first.Start - thickness;
            bool atTop = startGap == margin && margin <= thickness / 4;
            return new(thickness, atTop ? startGap : -1, height - thickness - next.Start - next.Length);
        }
        return default;
    }

    private static bool HasTrack(int[] before, int[] after, int width, int height, int left, int track)
    {
        int boundary = 0;
        for (int row = 0; row < height; row++)
        {
            int first = row * width + left, last = row * width + width - 1;
            if (Different(track, before[first]) || Different(track, before[last])
                || Different(track, after[first]) || Different(track, after[last])) return false;
            if (Different(track, before[first - 1]) && Different(track, after[first - 1])) boundary++;
        }
        return boundary >= height / 2;
    }

    private static bool HasArrow(int[] before, int[] after, int width, int height, int center,
        int thickness, int track, bool fromBottom)
    {
        int narrowest = thickness, widest = 0, rows = 0;
        for (int y = 0; y < thickness; y++)
        {
            int index = (fromBottom ? height - 1 - y : y) * width + center;
            if (!Different(track, before[index])) continue;
            if (Different(before[index], after[index])) return false;
            int span = 1;
            for (int dx = 1; dx < thickness / 2; dx++)
            {
                if (!Different(track, before[index - dx]) || !Different(track, before[index + dx])) break;
                span += 2;
            }
            narrowest = Math.Min(narrowest, span);
            widest = Math.Max(widest, span);
            rows++;
        }
        return rows >= 3 && rows < thickness && widest - narrowest >= 2;
    }

    private static (int Start, int Length) Thumb(int[] pixels, int width, int height, int center, int thickness, int track)
    {
        int start = -1, length = 0;
        for (int y = thickness; y < height - thickness; y++)
        {
            if (!Different(track, pixels[y * width + center])) continue;
            if (start < 0) start = y;
            if (y != start + length) return default;
            length++;
        }
        return (start, length);
    }
}
