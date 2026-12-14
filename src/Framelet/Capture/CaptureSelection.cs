namespace Framelet;

internal sealed partial class CaptureSelection : Form
{
    private readonly CaptureMode mode;
    private readonly Size fixedSize;
    private readonly Rectangle desktop;
    private readonly Bitmap background;
    private readonly CaptureTarget[] screens, windows;
    private readonly bool reviewSelection, live;
    private readonly List<Point> points = [];
    private List<CaptureTarget> layers = [];
    private int layer;
    private bool layerChosen;
    private Point anchor, current, dragOrigin;
    private Point? wheelPoint;
    private CaptureTarget? wheelTarget;
    private CaptureTarget? pressedTarget, selectedTarget;
    private Rectangle selection, dragStart;
    private SelectionHandle drag;
    private bool anchored, secondClick, mouseDown, adjustAnchor, reviewing;
    private bool showHelp = true;
    private string? selectionHint;
    private bool PointMode => mode is CaptureMode.ActiveWindow or CaptureMode.WindowObject or CaptureMode.FullScreen;
    private bool LayerMode => mode is CaptureMode.ActiveWindow or CaptureMode.WindowObject ||
        mode == CaptureMode.Rectangle && !anchored && !reviewing && reviewSelection;

    public Rectangle SelectedBounds => selection.IsEmpty ? Rectangle.Empty :
        new Rectangle(selection.X + desktop.X, selection.Y + desktop.Y, selection.Width, selection.Height);
    internal Point SelectedPoint => wheelPoint ?? ToDesktop(current);
    internal IntPtr ScrollWindow => wheelTarget?.Handle ?? IntPtr.Zero;
    internal CaptureTarget? ScrollLayer { get; private set; }
    internal bool ScrollLayerUnchanged() => ScrollLayer != null &&
        NativeCapture.Layers(wheelTarget, SelectedPoint).LastOrDefault() == ScrollLayer;
    internal CaptureTarget[] Monitors => screens;
    internal CaptureAction Action { get; private set; }
    internal bool Scrolling { get; private set; }
    internal Point[]? RelativeMask => mode == CaptureMode.Freehand
        ? points.Select(p => new Point(p.X - selection.X, p.Y - selection.Y)).ToArray() : null;

    public CaptureSelection(CaptureMode mode, Size fixedSize, bool includeCursor, bool reviewSelection = false, bool scrolling = false)
        : this(mode, fixedSize, SystemInformation.VirtualScreen, null, CaptureTargets.Screens(),
            scrolling || mode is CaptureMode.ActiveWindow or CaptureMode.WindowObject ||
            (reviewSelection && mode == CaptureMode.Rectangle) ? NativeCapture.SnapshotWindows() : [],
            includeCursor, reviewSelection, scrolling) { }

    internal CaptureSelection(CaptureMode mode, Size fixedSize, Rectangle desktop, Bitmap? frozen,
        CaptureTarget[] screens, CaptureTarget[] windows, bool includeCursor = false, bool reviewSelection = false, bool scrolling = false)
    {
        this.mode = mode;
        this.desktop = desktop;
        this.screens = screens;
        this.windows = windows;
        this.reviewSelection = reviewSelection || scrolling;
        Scrolling = scrolling;
        live = frozen == null;
        this.fixedSize = new Size(Math.Clamp(fixedSize.Width, 1, desktop.Width), Math.Clamp(fixedSize.Height, 1, desktop.Height));
        background = frozen == null ? CaptureEngine.CaptureScreen(desktop, includeCursor) : new Bitmap(frozen);
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = desktop;
        TopMost = true;
        Text = BrandTheme.Name + " · 截图选区";
        ShowInTaskbar = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        current = ToLocal(CaptureTargets.Nearest(screens, Cursor.Position));
        UpdateSelection();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = desktop;
        Activate();
        Focus();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // The frozen image must stay 1:1. Scale only the on-screen UI, per monitor.
        e.Cancel = true;
        base.OnDpiChanged(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int DisplayChange = 0x007E;
        if (m.Msg == DisplayChange && live && Visible) { CancelSelection(); return; }
        base.WndProc(ref m);
    }

    private Point ToLocal(Point p) => new(p.X - desktop.X, p.Y - desktop.Y);
    private Point ToDesktop(Point p) => new(p.X + desktop.X, p.Y + desktop.Y);
    private Rectangle ToLocal(Rectangle bounds) => new(ToLocal(bounds.Location), bounds.Size);
    private Point Constrain(Point point) => CaptureLayout.Clamp(point, new Rectangle(Point.Empty, desktop.Size));

    private static Rectangle Between(Point a, Point b) => Rectangle.FromLTRB(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);

    private void UpdateSelection()
    {
        if (reviewing)
        {
            if (drag != SelectionHandle.None)
            {
                selection = CaptureLayout.Drag(dragStart, drag,
                    new Point(current.X - dragOrigin.X, current.Y - dragOrigin.Y), desktop.Size);
                if (selection != dragStart) selectedTarget = null;
                if (Scrolling && (!wheelPoint.HasValue || !SelectedBounds.Contains(wheelPoint.Value)))
                    SetWheelPoint(CaptureTargets.WheelAnchor(screens, SelectedBounds));
            }
            Cursor = DragCursor(drag == SelectionHandle.None ? HitHandle() : drag);
        }
        else if (LayerMode || mode == CaptureMode.FullScreen)
        {
            Point pixel = ToDesktop(current);
            var screen = CaptureTargets.AtPoint(screens, pixel);
            CaptureTarget? target = screen;
            if (LayerMode)
            {
                var previous = layerChosen ? layers.ElementAtOrDefault(layer) : null;
                layers = NativeCapture.Layers(screen == null ? null : CaptureTargets.AtPoint(windows, pixel), pixel);
                layer = previous != null ? layers.IndexOf(previous) : -1;
                if (layer < 0)
                {
                    layerChosen = false;
                    layer = mode == CaptureMode.WindowObject ? Math.Max(0, layers.Count - 1) : 0;
                }
                target = layers.ElementAtOrDefault(layer);
            }
            selection = target == null ? Rectangle.Empty : ToLocal(Rectangle.Intersect(target.Bounds, desktop));
        }
        else if (mode == CaptureMode.FixedRegion)
        {
            selection = CaptureLayout.Fit(new Rectangle(Point.Empty, desktop.Size), fixedSize,
                new Point(current.X - fixedSize.Width / 2, current.Y - fixedSize.Height / 2));
        }
        else if (mode == CaptureMode.Freehand && points.Count > 0)
        {
            selection = Rectangle.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) + 1, points.Max(p => p.Y) + 1);
        }
        else if (anchored) selection = Between(anchor, current);
        RefreshOverlay();
    }

    private void SetWheelPoint(Point? point)
    {
        wheelPoint = point;
        wheelTarget = point.HasValue ? CaptureTargets.AtPoint(windows, point.Value) : null;
        ScrollLayer = point.HasValue ? NativeCapture.Layers(wheelTarget, point.Value).LastOrDefault() : null;
    }

    private SelectionHandle HitHandle() => CaptureLayout.Hit(selection, current, ScalePixels(6));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        current = Constrain(e.Location);
        selectionHint = null;
        if (pressedTarget != null && Distance(anchor, current) > 4) pressedTarget = null;
        if (mode == CaptureMode.Freehand && mouseDown &&
            (points.Count == 0 || Distance(points[^1], current) > 3)) points.Add(current);
        UpdateSelection();
    }

    private static int Distance(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) { CancelSelection(); return; }
        if (e.Button != MouseButtons.Left) return;
        current = Constrain(e.Location);
        selectionHint = null;
        if (reviewing)
        {
            drag = HitHandle();
            if (drag != SelectionHandle.None)
            {
                dragOrigin = current;
                dragStart = selection;
                mouseDown = true;
                RefreshOverlay();
                return;
            }
            ResetRegion();
        }
        if (mode == CaptureMode.FixedRegion || PointMode)
        {
            UpdateSelection();
            if (Scrolling) SetWheelPoint(ToDesktop(current));
            AcceptSelection();
            return;
        }
        mouseDown = true;
        if (mode == CaptureMode.Freehand)
        {
            if (points.Count == 0 || points[^1] != current) points.Add(current);
        }
        else
        {
            // Only a click on the highlighted target selects it. Space always
            // starts a two-corner rectangle, as does a click in quick mode.
            if (LayerMode)
            {
                UpdateSelection();
                pressedTarget = layers.ElementAtOrDefault(layer);
            }
            secondClick = anchored;
            if (!anchored) { anchor = current; anchored = true; }
        }
        UpdateSelection();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !mouseDown) return;
        mouseDown = false;
        // Windows may coalesce moves during a fast drag across displays.
        current = Constrain(e.Location);
        if (mode == CaptureMode.Freehand) return;
        UpdateSelection();
        if (reviewing)
        {
            if (Scrolling && drag == SelectionHandle.Move && Distance(current, dragOrigin) <= 3)
            {
                selection = dragStart;
                SetWheelPoint(ToDesktop(current));
            }
            drag = SelectionHandle.None;
            PositionActions();
            RefreshOverlay();
            return;
        }
        if (!secondClick && pressedTarget is { } target && Distance(anchor, current) <= 4 &&
            target.Bounds.Contains(ToDesktop(current)))
        {
            selectedTarget = target;
            selection = ToLocal(target.Bounds);
            CompleteRectangle();
        }
        else if (anchored && (secondClick || Distance(anchor, current) > 4)) CompleteRectangle();
        pressedTarget = null;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (mode == CaptureMode.Freehand || (reviewing && !Scrolling && selection.Contains(e.Location))) AcceptSelection();
    }

    private void ResetRegion()
    {
        reviewing = anchored = secondClick = adjustAnchor = mouseDown = layerChosen = false;
        drag = SelectionHandle.None;
        selection = Rectangle.Empty;
        selectedTarget = pressedTarget = null;
        selectionHint = null;
        Cursor = Cursors.Cross;
        SetWheelPoint(null);
        actions.Visible = false;
        Focus();
        UpdateSelection();
    }

    private void CompleteRectangle()
    {
        if (!reviewSelection) { AcceptSelection(); return; }
        if (!ValidRegion()) return;
        reviewing = true;
        anchored = mouseDown = false;
        if (Scrolling) SetWheelPoint(CaptureTargets.WheelAnchor(screens, SelectedBounds));
        ConfigureActions();
        PositionActions();
        RefreshOverlay();
    }

    private void StartLongCapture()
    {
        Scrolling = true;
        CompleteRectangle();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key == Keys.Escape) { CancelSelection(); return true; }
        if (key == Keys.F1) { showHelp = !showHelp; RefreshOverlay(); Invalidate(); return true; }
        if (reviewing && !mouseDown)
        {
            if (keyData == Keys.R) { ResetRegion(); return true; }
            if (!Scrolling)
            {
                if (keyData == Keys.L) { StartLongCapture(); return true; }
                CaptureAction? command = keyData switch
                {
                    Keys.Control | Keys.C => CaptureAction.Copy,
                    Keys.Control | Keys.S => CaptureAction.Save,
                    Keys.E => CaptureAction.Edit, Keys.P => CaptureAction.Pin, Keys.O => CaptureAction.Ocr,
                    _ => null
                };
                if (command.HasValue) { AcceptSelection(command.Value); return true; }
            }
            if (key == Keys.Tab || actions.ContainsFocus) return base.ProcessCmdKey(ref msg, keyData);
        }
        if (key == Keys.Tab)
        {
            int direction = (keyData & Keys.Shift) != 0 ? -1 : 1;
            if (mode == CaptureMode.FullScreen && screens.Length > 0)
            {
                int index = Array.FindIndex(screens, screen => screen.Bounds == SelectedBounds);
                var next = screens[(index + direction + screens.Length) % screens.Length].Bounds;
                current = ToLocal(new Point(next.Left + next.Width / 2, next.Top + next.Height / 2));
                SetWheelPoint(null);
                UpdateSelection();
            }
            else if (LayerMode && layers.Count > 0)
            {
                layer = (layer + direction + layers.Count) % layers.Count;
                layerChosen = true;
                selection = ToLocal(layers[layer].Bounds);
                RefreshOverlay();
            }
            else { adjustAnchor = !adjustAnchor; RefreshOverlay(); }
            return true;
        }
        if (key is Keys.Enter or Keys.Space)
        {
            if (mode == CaptureMode.Freehand)
            {
                if (key == Keys.Space) { points.Add(current); UpdateSelection(); }
                else AcceptSelection();
            }
            else if (reviewing) AcceptSelection();
            else if (mode == CaptureMode.Rectangle)
            {
                if (anchored) CompleteRectangle();
                else if (LayerMode && key == Keys.Enter && !selection.IsEmpty)
                {
                    selectedTarget = layers.ElementAtOrDefault(layer);
                    CompleteRectangle();
                }
                else { anchor = current; anchored = true; UpdateSelection(); }
            }
            else
            {
                if (Scrolling) SetWheelPoint(ToDesktop(current));
                AcceptSelection();
            }
            return true;
        }
        if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
        {
            int step = (keyData & Keys.Shift) != 0 ? 10 : 1;
            var delta = key switch
            {
                Keys.Left => new Point(-step, 0), Keys.Right => new Point(step, 0),
                Keys.Up => new Point(0, -step), _ => new Point(0, step)
            };
            if (reviewing)
            {
                if ((keyData & Keys.Control) != 0 && wheelPoint is Point wheel)
                {
                    var next = new Point(wheel.X + delta.X, wheel.Y + delta.Y);
                    if (SelectedBounds.Contains(next) && CaptureTargets.AtPoint(screens, next) != null) SetWheelPoint(next);
                }
                else
                {
                    selection = CaptureLayout.Drag(selection, SelectionHandle.Move, delta, desktop.Size);
                    selectedTarget = null;
                    if (Scrolling && (!wheelPoint.HasValue || !SelectedBounds.Contains(wheelPoint.Value)))
                        SetWheelPoint(CaptureTargets.WheelAnchor(screens, SelectedBounds));
                    PositionActions();
                }
            }
            else if (anchored && adjustAnchor) anchor = Constrain(new Point(anchor.X + delta.X, anchor.Y + delta.Y));
            else current = Constrain(new Point(current.X + delta.X, current.Y + delta.Y));
            UpdateSelection();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool ValidRegion()
    {
        if (selection.Width <= 0 || selection.Height <= 0 || !screens.Any(s => s.Bounds.IntersectsWith(SelectedBounds)))
        {
            selectionHint = "此处没有可捕捉的目标，请移动到可见屏幕或窗口。";
            showHelp = true;
            RefreshOverlay();
            return false;
        }
        return true;
    }

    private void AcceptSelection(CaptureAction action = CaptureAction.Default)
    {
        if (!ValidRegion()) return;
        if (mode == CaptureMode.Freehand && !CaptureGeometry.HasArea(points))
        {
            selectionHint = "请画出有面积的封闭区域，至少需要 3 个不共线的点。";
            showHelp = true;
            RefreshOverlay();
            return;
        }
        if (Scrolling && (wheelPoint == null || wheelTarget == null ||
            !SelectedBounds.Contains(SelectedPoint) || CaptureTargets.AtPoint(screens, SelectedPoint) == null))
        {
            showHelp = true;
            selectionHint = "此位置没有可滚动的窗口，请在选区内单击正文。";
            RefreshOverlay();
            return;
        }
        if (Scrolling && !ScrollLayerUnchanged())
        {
            showHelp = true;
            selectionHint = "滚动位置下的控件已变化，请重新单击正文确认。";
            RefreshOverlay();
            return;
        }
        if (live && !CaptureTargets.SameLayout(screens, CaptureTargets.Screens()))
        {
            CancelSelection();
            return;
        }
        Action = action;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelSelection()
    {
        DialogResult = DialogResult.Cancel;
        Close();
    }

    public Bitmap CreateSelectionBitmap()
        => CaptureGeometry.CropSelection(background, selection, mode == CaptureMode.Freehand ? points : null);
}
