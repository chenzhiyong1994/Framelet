namespace Framelet;

/// <summary>A small full-height map independent of the document's zoom level.</summary>
internal sealed class ImageNavigator : Control
{
    private readonly ImageCanvas canvas;
    private readonly EditorDocument document;
    private Bitmap? thumbnail;

    public ImageNavigator(ImageCanvas canvas, EditorDocument document)
    {
        this.canvas = canvas;
        this.document = document;
        Dock = DockStyle.Right;
        Width = 82;
        DoubleBuffered = true;
        TabStop = true;
        AccessibleName = "长图导航，单击或拖动定位，按 Home 和 End 到首尾";
        BackColor = BrandTheme.Surface;
        Cursor = Cursors.Hand;
        canvas.ViewChanged += RefreshPosition;
        document.Changed += ResetMap;
        ResetMap(this, EventArgs.Empty);
    }

    private void RefreshPosition() => Invalidate();

    private void ResetMap(object? sender, EventArgs args)
    {
        Visible = document.Image.Height >= 2L * document.Image.Width && document.Image.Height >= 1200;
        thumbnail?.Dispose();
        thumbnail = null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        if (Width < 10 || Height < 24) return;
        var graphics = args.Graphics;
        var image = document.Image;
        var width = Math.Max(2, Math.Min(Width - 12, (int)Math.Ceiling((Height - 16d) * image.Width / image.Height)));
        var height = Height - 16;
        if (thumbnail == null || thumbnail.Width != width || thumbnail.Height != height)
        {
            thumbnail?.Dispose();
            thumbnail = new Bitmap(width, height);
            using var g = Graphics.FromImage(thumbnail);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(image, new Rectangle(0, 0, width, height), new Rectangle(Point.Empty, image.Size), GraphicsUnit.Pixel);
        }
        graphics.DrawImageUnscaled(thumbnail, (Width - width) / 2, 8);
        int y = (int)Math.Floor(canvas.VisibleStart * height);
        int bottom = (int)Math.Ceiling(canvas.VisibleEnd * height);
        var rect = new Rectangle(3, 8 + y, Width - 7, Math.Max(3, bottom - y));
        using var brush = new SolidBrush(Color.FromArgb(46, BrandTheme.Accent));
        using var pen = new Pen(BrandTheme.Accent, Focused ? 2 : 1);
        graphics.FillRectangle(brush, rect);
        graphics.DrawRectangle(pen, rect);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        Capture = true;
        Seek(e.Y);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left) Seek(e.Y);
    }
    private void Seek(int y) => canvas.Seek((y - 8f) / Math.Max(1, Height - 16));
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Home) { canvas.Seek(0); return true; }
        if (keyData == Keys.End) { canvas.Seek(1); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            document.Changed -= ResetMap;
            canvas.ViewChanged -= RefreshPosition;
            thumbnail?.Dispose();
        }
        base.Dispose(disposing);
    }
}
