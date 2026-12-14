using System.Drawing.Drawing2D;

namespace Framelet;

internal sealed partial class CaptureSelection
{
    // HUD contrast must not change over unknown desktop content in dark mode.
    private static readonly Color Hud = Color.FromArgb(17, 24, 39);
    private readonly Panel actions = new()
    {
        Name = "CaptureActions", AccessibleName = "选区操作", BackColor = Hud,
        Visible = false, TabStop = false, Cursor = Cursors.Default
    };
    private readonly Dictionary<int, Font> fonts = [];
    private CaptureTarget? monitor;
    private Rectangle helpBounds, magnifierBounds, lastSelection, wheelBounds, layerBounds;
    private int lastLayer = -1;
    private bool lastReviewing;
    private int ScalePixels(int px) => (int)Math.Round(px * (monitor?.Dpi ?? 96) / 96d);
    private Font ScreenFont(CaptureTarget screen)
    {
        if (!fonts.TryGetValue(screen.Dpi, out var font))
            fonts.Add(screen.Dpi, font = new Font("Microsoft YaHei UI", 13 * screen.Dpi / 96f, GraphicsUnit.Pixel));
        return font;
    }

    private static Cursor DragCursor(SelectionHandle handle) => handle switch
    {
        SelectionHandle.Left or SelectionHandle.Right => Cursors.SizeWE,
        SelectionHandle.Top or SelectionHandle.Bottom => Cursors.SizeNS,
        SelectionHandle.Top | SelectionHandle.Left or SelectionHandle.Bottom | SelectionHandle.Right => Cursors.SizeNWSE,
        SelectionHandle.Top | SelectionHandle.Right or SelectionHandle.Bottom | SelectionHandle.Left => Cursors.SizeNESW,
        SelectionHandle.Move => Cursors.SizeAll,
        _ => Cursors.Cross
    };

    private void ConfigureActions()
    {
        actions.SuspendLayout();
        while (actions.Controls.Count > 0) actions.Controls[0].Dispose();
        if (actions.Parent == null) Controls.Add(actions);

        void Add(string label, string hint, Action run, bool primary = false)
        {
            var button = new Button
            {
                Text = label, AccessibleName = label, AccessibleDescription = hint,
                Cursor = Cursors.Hand, TabIndex = actions.Controls.Count
            };
            BrandTheme.StyleButton(button, primary);
            button.Padding = Padding.Empty;
            button.Click += (_, _) => run();
            actions.Controls.Add(button);
        }
        if (!Scrolling)
        {
            Add("复制", "复制到剪贴板 Ctrl+C", () => AcceptSelection(CaptureAction.Copy));
            Add("保存", "另存为 Ctrl+S", () => AcceptSelection(CaptureAction.Save));
            Add("编辑", "在编辑器中标注 E", () => AcceptSelection(CaptureAction.Edit));
            Add("贴图", "贴到桌面 P", () => AcceptSelection(CaptureAction.Pin));
            Add("提字", "识别文字 O", () => AcceptSelection(CaptureAction.Ocr));
            Add("长截图", "指定滚动位置 L", StartLongCapture);
        }
        Add("重选", "重新框选 R", ResetRegion);
        Add("取消", "取消截图 Esc", CancelSelection);
        Add(Scrolling ? "开始" : "完成", Scrolling ? "开始长截图 Enter" : "按默认设置输出 Enter", () => AcceptSelection(), true);
        actions.ResumeLayout(false);
    }

    private void PositionActions()
    {
        if (!reviewing || drag != SelectionHandle.None) return;
        // Keep the action row stable while moving the pointer towards a button.
        // Prefer the monitor on which the drag ended, provided it intersects the crop.
        var screen = CaptureTargets.AtPoint(screens, ToDesktop(current));
        if (screen == null || !screen.Bounds.IntersectsWith(SelectedBounds))
            screen = screens.MaxBy(s => { var part = Rectangle.Intersect(s.Bounds, SelectedBounds); return (long)part.Width * part.Height; })!;
        var area = ToLocal(screen.Bounds);
        int Px(int value) => (int)Math.Round(value * screen.Dpi / 96d);
        int pad = Px(4), w = Px(60), h = Px(34);
        int columns = Math.Clamp((area.Width - pad) / (w + pad), 1, actions.Controls.Count);
        int rows = (actions.Controls.Count + columns - 1) / columns;
        var size = new Size(columns * (w + pad) + pad, rows * (h + pad) + pad);
        int y = selection.Bottom + Px(12);
        if (y + size.Height > area.Bottom) y = selection.Top - size.Height - Px(12);
        if (y < area.Top) y = Math.Min(area.Bottom, selection.Bottom) - size.Height - Px(14);
        actions.SuspendLayout();
        actions.Font = ScreenFont(screen);
        actions.Bounds = CaptureLayout.Fit(area, size, new Point(Math.Min(selection.Right, area.Right) - size.Width, y));
        for (int i = 0; i < actions.Controls.Count; i++)
            actions.Controls[i].SetBounds(pad + i % columns * (w + pad), pad + i / columns * (h + pad), w, h);
        actions.ResumeLayout(false);
        actions.Visible = true;
    }

    private void RefreshOverlay()
    {
        // Do not invalidate the whole virtual desktop for every pointer movement.
        var previousMonitor = monitor;
        var previousHelp = helpBounds;
        var previousLoupe = magnifierBounds;
        var previousWheel = wheelBounds;
        var p = ToDesktop(current);
        monitor = CaptureTargets.AtPoint(screens, p) ?? CaptureTargets.AtPoint(screens, CaptureTargets.Nearest(screens, p))!;
        var area = ToLocal(monitor.Bounds);
        var pointer = CaptureLayout.Clamp(current, area);
        magnifierBounds = !PointMode && (!reviewing || drag != SelectionHandle.None) && area.Width >= 160 && area.Height >= 160
            ? CaptureLayout.Magnifier(area, pointer, new Size(ScalePixels(178), ScalePixels(120)), ScalePixels(24)) : Rectangle.Empty;
        int margin = Math.Min(ScalePixels(14), area.Width / 8);
        var helpSize = new Size(Math.Min(ScalePixels(610), area.Width - 2 * margin), ScalePixels(62));
        helpBounds = showHelp ? CaptureLayout.Fit(area, helpSize, new Point(area.Left + margin, area.Top + margin)) : Rectangle.Empty;
        if (showHelp && (helpBounds.Contains(pointer) || helpBounds.IntersectsWith(magnifierBounds)
            || actions.Visible && helpBounds.IntersectsWith(actions.Bounds)))
        {
            helpBounds = CaptureLayout.Fit(area, helpSize, new Point(area.Left + margin, area.Bottom - margin - helpSize.Height));
        }
        if (drag != SelectionHandle.None) actions.Visible = false;
        wheelBounds = wheelPoint is Point wheel
            ? Rectangle.Inflate(new Rectangle(ToLocal(wheel), Size.Empty), ScalePixels(18), ScalePixels(18)) : Rectangle.Empty;
        var nextLayer = ScrollLayer is { } target && target.Handle != ScrollWindow
            ? Rectangle.Intersect(selection, ToLocal(target.Bounds)) : Rectangle.Empty;
        if (nextLayer != layerBounds)
        {
            if (!layerBounds.IsEmpty) Invalidate(layerBounds);
            layerBounds = nextLayer;
            if (!layerBounds.IsEmpty) Invalidate(layerBounds);
        }
        if (previousMonitor != monitor) Invalidate();
        if (previousMonitor != monitor || lastSelection != selection || lastLayer != layer ||
            lastReviewing != reviewing || mode == CaptureMode.Freehand)
        {
            if (!lastSelection.IsEmpty) Invalidate(Rectangle.Inflate(lastSelection, 24, 24));
            if (!selection.IsEmpty) Invalidate(Rectangle.Inflate(selection, 24, 24));
        }
        foreach (var r in new[] { previousHelp, previousLoupe, previousWheel, helpBounds, magnifierBounds, wheelBounds })
            if (!r.IsEmpty) Invalidate(r);
        lastSelection = selection;
        lastLayer = layer;
        lastReviewing = reviewing;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, background.Size));
        if (clip.Width <= 0 || clip.Height <= 0 || monitor == null) return;
        g.DrawImage(background, clip, clip, GraphicsUnit.Pixel);
        using var shade = new SolidBrush(Color.FromArgb(108, 7, 16, 24));
        using var rim = new Pen(BrandTheme.Accent, ScalePixels(2));
        using var contrast = new Pen(Color.White, 1);
        using var polygon = new GraphicsPath();
        bool freehand = mode == CaptureMode.Freehand && points.Count >= 3;
        if (freehand) polygon.AddPolygon(points.ToArray());
        var saved = g.Save();
        if (freehand) g.SetClip(polygon, CombineMode.Exclude);
        else if (!selection.IsEmpty) g.ExcludeClip(selection);
        g.FillRectangle(shade, clip);
        g.Restore(saved);
        if (freehand) g.DrawPath(rim, polygon);
        else if (!selection.IsEmpty)
        {
            var outline = new Rectangle(selection.Location, new Size(selection.Width - 1, selection.Height - 1));
            g.DrawRectangle(rim, Rectangle.Inflate(outline, 1, 1));
            g.DrawRectangle(contrast, outline);
            if (reviewing)
            {
                int xMid = outline.Left + outline.Width / 2, yMid = outline.Top + outline.Height / 2;
                foreach (int x in new[] { outline.Left, xMid, outline.Right })
                foreach (int y in new[] { outline.Top, yMid, outline.Bottom })
                {
                    if (x == xMid && y == yMid) continue;
                    var handle = Rectangle.Inflate(new Rectangle(x, y, 1, 1), ScalePixels(3), ScalePixels(3));
                    g.FillRectangle(Brushes.White, handle);
                    g.DrawRectangle(rim, handle);
                }
            }
        }
        if (mode == CaptureMode.Freehand && points.Count > 1) g.DrawLines(rim, points.ToArray());
        if (wheelPoint is Point wheel)
        {
            if (layerBounds != selection && layerBounds.Width > ScalePixels(10) && layerBounds.Height > ScalePixels(10))
            {
                using var marker = new Pen(BrandTheme.Mint, ScalePixels(2)) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(marker, Rectangle.Inflate(layerBounds, -ScalePixels(4), -ScalePixels(4)));
            }
            var center = ToLocal(wheel);
            int r = ScalePixels(10);
            using var dot = new SolidBrush(BrandTheme.Mint);
            g.FillEllipse(dot, center.X - r, center.Y - r, 2 * r, 2 * r);
            g.DrawEllipse(contrast, center.X - r, center.Y - r, 2 * r, 2 * r);
            g.DrawLine(contrast, center.X, center.Y - r / 2, center.X, center.Y + r / 2);
            g.DrawLine(contrast, center.X - r / 2, center.Y, center.X + r / 2, center.Y);
        }
        var font = ScreenFont(monitor);
        if (!magnifierBounds.IsEmpty) DrawMagnifier(g, font);
        if (showHelp)
        {
            foreach (var screen in screens)
                if (screen != monitor && clip.IntersectsWith(ToLocal(screen.Bounds)))
                    DrawMonitorBadge(g, screen);
        }
        if (!helpBounds.IsEmpty) DrawHelp(g, font);
    }

    private void DrawMagnifier(Graphics g, Font font)
    {
        var box = magnifierBounds;
        using var dark = new SolidBrush(Hud);
        g.FillRectangle(dark, box);
        var src = CaptureLayout.Fit(new Rectangle(Point.Empty, background.Size), new Size(29, 15),
            new Point(current.X - 14, current.Y - 7));
        var dest = new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - ScalePixels(30));
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(background, dest, src, GraphicsUnit.Pixel);
        g.Restore(state);
        using var pen = new Pen(BrandTheme.Accent);
        float x = dest.X + (current.X - src.X + 0.5f) * dest.Width / src.Width;
        float y = dest.Y + (current.Y - src.Y + 0.5f) * dest.Height / src.Height;
        g.DrawLine(pen, x, dest.Top, x, dest.Bottom);
        g.DrawLine(pen, dest.Left, y, dest.Right, y);
        var caption = selection.IsEmpty || LayerMode
            ? $"{current.X + desktop.X}, {current.Y + desktop.Y}" : $"{selection.Width} × {selection.Height} px";
        TextRenderer.DrawText(g, caption, font, new Rectangle(box.X, dest.Bottom, box.Width, box.Bottom - dest.Bottom), Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
    }

    internal static string MonitorCaption(CaptureTarget screen) =>
        $"{screen.Label}   {screen.Bounds.Width} × {screen.Bounds.Height} · {Math.Round(screen.Dpi * 100d / 96)}%";

    private void DrawMonitorBadge(Graphics g, CaptureTarget screen)
    {
        var area = ToLocal(screen.Bounds);
        int pad = (int)Math.Round(12 * screen.Dpi / 96d);
        var caption = MonitorCaption(screen);
        var font = ScreenFont(screen);
        var text = TextRenderer.MeasureText(g, caption, font);
        var size = new Size(text.Width + 2 * pad, text.Height + pad);
        var box = CaptureLayout.Fit(area, size, new Point(area.Left + pad, area.Top + pad));
        if (box.IntersectsWith(selection) || actions.Visible && box.IntersectsWith(actions.Bounds))
            box = CaptureLayout.Fit(area, size, new Point(area.Right - size.Width - pad, area.Bottom - size.Height - pad));
        using var brush = new SolidBrush(Hud);
        g.FillRectangle(brush, box);
        TextRenderer.DrawText(g, caption, font, box, Color.White, TextFormatFlags.VerticalCenter |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private void DrawHelp(Graphics g, Font font)
    {
        var screen = monitor!;
        string title = MonitorCaption(screen);
        if (!selection.IsEmpty)
        {
            int count = screens.Count(s => s.Bounds.IntersectsWith(SelectedBounds));
            if (count > 1) title += $" · 跨 {count} 屏";
            if (mode != CaptureMode.FullScreen) title += $"    选区 {selection.Width} × {selection.Height}";
        }
        if (LayerMode && layers.Count > 0)
            title += $"    第 {layer + 1}/{layers.Count} 层 · {layers[layer].Label}";
        else if (Scrolling && wheelPoint.HasValue) title += $"    滚动位置 · {ScrollLayer?.Label ?? "请单击正文"}";
        else if (selectedTarget != null) title += $"    已选 · {selectedTarget.Label}";
        else if (LayerMode && selection.IsEmpty) title += "    未找到可见窗口";
        string detail = selectionHint ?? (reviewing
            ? Scrolling
                ? "单击正文设置滚动位置 · Ctrl + 方向键微调 · Enter 开始 · Esc 取消"
                : "拖边框调整 · 方向键移动 · Ctrl+C 复制 · Ctrl+S 保存 · L 长截图 · Enter 完成"
            : mode switch
            {
                CaptureMode.Freehand => "单击或拖动画线 · Space 加点 · Enter 或双击完成 · Esc 取消",
                CaptureMode.WindowObject or CaptureMode.ActiveWindow => "Tab / Shift+Tab 切换容器 · 单击截取边框内可见画面 · Esc 取消",
                CaptureMode.FullScreen => Scrolling ? "请单击要滚动的正文 · 截取所在屏幕 · Esc 取消"
                    : "Tab / Shift+Tab 切换屏幕 · 单击或 Enter 确认 · Esc 取消",
                CaptureMode.FixedRegion => "单击截取固定区域 · 方向键微调 · Esc 取消",
                _ when LayerMode => "单击选中高亮区域 · 拖动框选 · Tab 切换容器 · Space 定起点 · F1 隐藏 · Esc 取消",
                _ => "拖动框选或点击两个角点 · Tab 切换角点 · 方向键微调 · F1 隐藏 · Esc 取消"
            });
        var box = helpBounds;
        using var brush = new SolidBrush(Hud);
        using var path = BrandTheme.Rounded(new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1), ScalePixels(7));
        g.FillPath(brush, path);
        var text = new Rectangle(box.Left + ScalePixels(12), box.Top + ScalePixels(6), box.Width - ScalePixels(24), ScalePixels(24));
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, title, font, text, Color.White, flags);
        text.Offset(0, ScalePixels(25));
        TextRenderer.DrawText(g, detail, font, text, Color.FromArgb(217, 229, 255), flags);
        AccessibleDescription = title + "。" + detail;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            background.Dispose();
            actions.Dispose();
            foreach (var font in fonts.Values) font.Dispose();
        }
        base.Dispose(disposing);
    }
}
