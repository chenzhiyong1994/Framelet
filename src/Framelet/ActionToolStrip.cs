using System.Drawing.Drawing2D;

namespace Framelet;

// Own the pointer gesture from press to release. A move must never fall through
// to ToolStripButton's normal click handler, even if it ends on the source.
internal sealed class ActionToolStrip : ToolStrip
{
    private ToolStripButton? source;
    private Point start;
    private bool moving;
    private int? slot;
    internal bool GestureActive => source != null;
    internal event Action<int, int>? Dropped;

    internal ActionToolStrip()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (GestureActive) { CancelGesture(); return; }
        if (e.Button != MouseButtons.Left || GetItemAt(e.Location) is not ToolStripButton { Enabled: true } button)
        {
            base.OnMouseDown(e);
            return;
        }
        start = e.Location;
        source = button;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!GestureActive) { base.OnMouseMove(e); return; }
        if ((e.Button & MouseButtons.Left) == 0) { CancelGesture(); return; }
        UpdateDrop(e.Location);
    }

    private void UpdateDrop(Point point)
    {
        if (!moving)
        {
            int threshold = Math.Max(4, Height / 8);
            if (Math.Abs(point.X - start.X) < threshold && Math.Abs(point.Y - start.Y) < threshold) return;
            moving = true;
            ShowItemToolTips = false;
        }
        slot = ToolbarLayout.DropSlot(point, ClientRectangle, Items[^1].Bounds,
            Items.OfType<ToolStripButton>().Select(button => button.Bounds), Items.IndexOf(source!));
        Cursor = slot switch { null => Cursors.No, -1 => Cursors.Hand, _ => Cursors.SizeWE };
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (source is not { } button) { base.OnMouseUp(e); return; }
        if (e.Button != MouseButtons.Left) { CancelGesture(); return; }
        UpdateDrop(e.Location);
        bool click = !moving && GetItemAt(e.Location) == button;
        var destination = slot;
        int index = Items.IndexOf(button);
        CancelGesture();
        if (click) button.PerformClick();
        else if (destination.HasValue && index >= 0) Dropped?.Invoke(index, destination.Value);
    }

    internal void CancelGesture()
    {
        if (source == null) return;
        source = null;
        slot = null;
        moving = false;
        Cursor = Cursors.Default;
        ShowItemToolTips = true;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) CancelGesture();
        base.OnMouseCaptureChanged(e);
    }

    protected override bool ProcessCmdKey(ref Message m, Keys keyData)
    {
        if (GestureActive && keyData == Keys.Escape) { CancelGesture(); return true; }
        return base.ProcessCmdKey(ref m, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (source == null) return;
        var g = e.Graphics;
        using var shade = new SolidBrush(Color.FromArgb(55, BrandTheme.AccentText));
        g.FillRectangle(shade, Rectangle.Inflate(source.Bounds, -1, -2));
        if (slot is not int gap) return;
        int stroke = Math.Max(2, Height / 16);
        using var mark = new Pen(BrandTheme.AccentText, stroke);
        if (gap == -1)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = BrandTheme.Rounded(Rectangle.Inflate(Items[^1].Bounds, -2, -3), Height / 5);
            g.DrawPath(mark, path);
        }
        else
        {
            int x = Math.Max(stroke / 2, Items[gap].Bounds.Left);
            g.DrawLine(mark, x, 2, x, Height - 3);
        }
    }
}
