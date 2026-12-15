namespace Framelet;

internal sealed record ToolbarAction(string Id, string Label, string Icon)
{
    internal CaptureMode? Mode => Id == "recorder" ? null : Enum.Parse<CaptureMode>(Id);
}

internal static class ToolbarLayout
{
    // Persist stable command IDs, independent of the order used by global hotkeys.
    internal static IReadOnlyList<ToolbarAction> Actions { get; } = CapturePanel.Captures
        .Select(c => new ToolbarAction(c.Mode.ToString(), c.Name, c.Icon))
        .Append(new ToolbarAction("recorder", "屏幕录像机", "record")).ToArray();

    internal static string[] DefaultIds => [nameof(CaptureMode.Rectangle), nameof(CaptureMode.ActiveWindow),
        nameof(CaptureMode.FullScreen), nameof(CaptureMode.Scrolling), "recorder"];

    internal static string[] Normalize(IEnumerable<string>? ids)
    {
        if (ids == null) return DefaultIds;
        var requested = ids.ToArray();
        var known = Actions.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var pinned = requested.Where(known.Contains).Distinct(StringComparer.Ordinal).ToArray();
        // An explicitly empty toolbar is valid. An unknown legacy list gets usable defaults.
        return requested.Length > 0 && pinned.Length == 0 ? DefaultIds : pinned;
    }

    internal static IEnumerable<ToolbarAction> Hidden(string[] pinned) =>
        Actions.Where(action => !pinned.Contains(action.Id));

    // Both surfaces use the same drop targets. Aim at the centre of an adjacent
    // icon to swap with it, with a little tolerance in either direction.
    internal static int? DropSlot(Point point, Rectangle row, Rectangle more, IEnumerable<Rectangle> buttons, int source)
    {
        if (!row.Contains(point)) return null;
        if (more.Contains(point)) return -1;
        int gap = 0;
        foreach (var bounds in buttons)
        {
            int threshold = bounds.Left + bounds.Width / 2 + Math.Sign(source - gap) * (bounds.Width / 8);
            if (point.X < threshold) break;
            gap++;
        }
        return gap;
    }

    // slot is the gap in the original row, or -1 for dropping on More.
    internal static string[] Move(string[] pinned, int source, int slot)
    {
        if (source < 0 || source >= pinned.Length || slot < -1 || slot > pinned.Length) return pinned;
        var next = pinned.ToList();
        next.RemoveAt(source);
        if (slot >= 0) next.Insert(slot > source ? slot - 1 : slot, pinned[source]);
        return next.ToArray();
    }
}
