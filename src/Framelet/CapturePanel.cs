using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Framelet;

public sealed partial class CapturePanel : Form
{
    private readonly AppSettings settings;
    private readonly NotifyIcon tray;
    private readonly System.Windows.Forms.Timer intervalTimer = new();
    private readonly ToolStrip strip;
    private readonly ActionToolStrip launchStrip;
    private readonly Button minimize;
    private Bitmap brandMark = BrandTheme.CreateMark(24);
    private readonly ToolStripDropDownButton output;
    private EditorForm? editor;
    private RecorderForm? recorder;
    private bool restoreAfterRecorder;
    private bool busy;
    private readonly List<int> hotkeys = [];
    private readonly List<string> conflicts = [];
    private int intervalCount;
    private Point dragOrigin;
    private Point dragPosition;
    private bool dragging;
    private bool dragMoved;
    private bool collapsed;
    private PanelEdge dockEdge;
    private Point expandedLocation;
    private long? idleSince;
    private long? hoverSince;
    private readonly System.Windows.Forms.Timer dockTimer = new() { Interval = 100 };
    private readonly ToolTip panelTip = new();
    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);
    private const int PanelHeight = 40, GripWidth = 36, ActionWidth = 28, MenuWidth = 32;
    private const int UtilitiesWidth = MenuWidth * 2 + 2;
    private int ActionsWidth => (settings.ToolbarItems.Length + 1) * ActionWidth + 2;
    private int UtilitiesLeft => GripWidth + ActionsWidth + 6;
    private int PanelWidth => UtilitiesLeft + UtilitiesWidth + 24;
    private Size ExpandedSize => new(Px(PanelWidth), Px(PanelHeight));
    public static readonly (CaptureMode Mode, string Name, string Icon, string Shortcut, uint Modifiers)[] Captures =
    [
        (CaptureMode.ActiveWindow, "点选窗口截图", "active", "Alt+PrtSc", 1),
        (CaptureMode.WindowObject, "捕捉窗口或对象", "window", "Shift+PrtSc", 4),
        (CaptureMode.Rectangle, "捕捉矩形区域", "rect", "Ctrl+PrtSc", 2),
        (CaptureMode.Freehand, "捕捉手绘区域", "free", "Ctrl+Shift+PrtSc", 6),
        (CaptureMode.FullScreen, "点选屏幕截图", "full", "PrtSc", 0),
        (CaptureMode.Scrolling, "捕捉滚动窗口", "scroll", "Ctrl+Alt+PrtSc", 3),
        (CaptureMode.FixedRegion, "捕捉固定大小区域", "fixed", "Ctrl+Alt+Shift+PrtSc", 7),
        (CaptureMode.RepeatLast, "重复上次捕捉", "repeat", "", 0)
    ];

    public CapturePanel(AppSettings settings)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        this.settings = settings;
        settings.ToolbarItems = ToolbarLayout.Normalize(settings.ToolbarItems);
        BrandTheme.Apply(this);
        Text = BrandTheme.Name;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = true;
        TopMost = settings.TopMost;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(PanelWidth, PanelHeight);
        DoubleBuffered = true;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        AccessibleName = "一框截图与录屏工具栏";
        launchStrip = new ActionToolStrip();
        ConfigureToolbar(launchStrip, new Point(GripWidth, 4), new Size(ActionsWidth, 32));
        launchStrip.AccessibleName = "截图方式与录屏";
        PopulateActions();
        launchStrip.Dropped += (source, slot) =>
            ApplyToolbar(ToolbarLayout.Move(settings.ToolbarItems, source, slot));
        ScaleItemsWithStrip(launchStrip, ActionWidth);
        Controls.Add(launchStrip);
        strip = new ToolStrip();
        ConfigureToolbar(strip, new Point(UtilitiesLeft, 4), new Size(UtilitiesWidth, 32));
        output = CreateIconMenu("输出目标", "editor", "输出目标与捕捉选项");
        output.DropDownOpening += (_, _) => BuildOutputMenu();
        strip.Items.Add(output);
        var options = CreateIconMenu("设置和辅助工具", "settings", "更多操作与设置");
        options.DropDownOpening += (_, _) => { ClearMenu(options.DropDownItems); foreach (var item in BuildOptionsItems()) options.DropDownItems.Add(item); };
        strip.Items.Add(options);
        ScaleItemsWithStrip(strip, MenuWidth);
        Controls.Add(strip);
        minimize = new Button { Text = "−", AccessibleName = "收起为图标", Bounds = new Rectangle(PanelWidth - 24, 6, 22, 28),
            FlatStyle = FlatStyle.Flat, BackColor = BrandTheme.Background, ForeColor = BrandTheme.Muted, Cursor = Cursors.Hand };
        minimize.FlatAppearance.BorderSize = 0;
        minimize.FlatAppearance.MouseOverBackColor = BrandTheme.AccentPale;
        minimize.Click += (_, _) => CollapsePanel();
        Controls.Add(minimize);
        panelTip.SetToolTip(minimize, "收起为图标");
        transition.Tick += (_, _) =>
        {
            double t = Math.Clamp((Environment.TickCount64 - transitionStart) / 120d, 0, 1);
            Opacity = 1 - .22 * (1 - t) * (1 - t);
            if (t >= 1) transition.Stop();
        };
        tray = new NotifyIcon { Icon = Icon, Text = BrandTheme.Name + " — 双击打开", Visible = true };
        tray.DoubleClick += (_, _) => ShowPanel();
        var trayMenu = new ContextMenuStrip { Renderer = BrandTheme.CreateToolStripRenderer() };
        trayMenu.Opening += (_, e) =>
        {
            bool modesOnly = trayMenu.SourceControl == launchStrip;
            ClearMenu(trayMenu.Items);
            if (!modesOnly)
            {
                trayMenu.Items.Add("显示捕捉工具栏", null, (_, _) => ShowPanel());
                trayMenu.Items.Add(new ToolStripSeparator());
            }
            else
            {
                var hit = launchStrip.GetItemAt(launchStrip.PointToClient(Cursor.Position));
                int index = hit is ToolStripButton ? launchStrip.Items.IndexOf(hit) : -1;
                if (index >= 0)
                    trayMenu.Items.Add($"将「{hit!.AccessibleName}」收进更多", null, (_, _) =>
                        ApplyToolbar(ToolbarLayout.Move(settings.ToolbarItems, index, -1)));
                trayMenu.Items.Add(CustomizeItem());
                trayMenu.Items.Add(new ToolStripSeparator());
            }
            foreach (var entry in Captures)
            {
                var mode = entry.Mode;
                trayMenu.Items.Add(new ToolStripMenuItem(entry.Name, PanelIcons.Create(entry.Icon),
                    async (_, _) => await CaptureAsync(mode)) { Tag = mode, ShortcutKeyDisplayString = CaptureShortcut(mode) });
            }
            if (!modesOnly)
            {
                trayMenu.Items.Add(new ToolStripSeparator());
                foreach (var item in BuildOptionsItems()) trayMenu.Items.Add(item);
            }
            // The first Opening starts with an empty menu, so WinForms preselects cancellation.
            e.Cancel = false;
        };
        tray.ContextMenuStrip = trayMenu;
        launchStrip.ContextMenuStrip = trayMenu;
        RefreshShortcutLabels();
        intervalTimer.Tick += async (_, _) => { if (!busy) { intervalCount++; await CaptureAsync(CaptureMode.FullScreen, true); } };
        Load += (_, _) => RegisterShortcuts();
        Shown += (_, _) => {
            if (dockEdge != PanelEdge.None) CollapsePanel();
            if (AppSettings.LoadWarning != null) Notify("配置无法读取，已使用默认设置。原文件未删除。", ToolTipIcon.Warning);
        };
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) { trayMenu.Show(this, e.Location); return; }
            if (e.Button != MouseButtons.Left || (!collapsed && e.X >= Px(GripWidth))) return;
            // Use the event position: queued input may already have moved the global cursor.
            dragging = true; dragMoved = false; dragOrigin = PointToScreen(e.Location); dragPosition = Location; Capture = true;
        };
        MouseMove += (_, _) => {
            if (!dragging) return;
            Point delta = new(Cursor.Position.X - dragOrigin.X, Cursor.Position.Y - dragOrigin.Y);
            if (!dragMoved && Math.Abs(delta.X) < Px(4) && Math.Abs(delta.Y) < Px(4)) return;
            if (collapsed) { ExpandPanel(); dragPosition = Location; }
            dragMoved = true;
            Location = new Point(dragPosition.X + delta.X, dragPosition.Y + delta.Y);
        };
        MouseUp += (_, e) => {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false; Capture = false;
            if (dragMoved) SnapToEdge();
            else if (collapsed) ExpandPanel();
        };
        MouseCaptureChanged += (_, _) => { if (dragging && !Capture) { dragging = false; if (dragMoved) SnapToEdge(); } };
        dockTimer.Tick += (_, _) => UpdateDockState();
        VisibleChanged += (_, _) => { idleSince = hoverSince = null; if (Visible) dockTimer.Start(); else dockTimer.Stop(); };
        DpiChanged += (_, _) => BeginInvoke(() => {
            if (IsDisposed || WindowState != FormWindowState.Normal) return;
            ClientSize = collapsed ? new Size(Px(48), Px(48)) : ExpandedSize;
            if (dragging) { dragOrigin = Cursor.Position; dragPosition = Location; }
            else Location = PanelDocking.Anchor(Location, Size, Screen.FromRectangle(Bounds).WorkingArea, dockEdge);
            if (!collapsed) expandedLocation = Location;
            Invalidate();
        });
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) foreach (var file in files) OpenFile(file); };
        ResumeLayout(true);
        var workArea = Screen.PrimaryScreen!.WorkingArea;
        Point saved = new(settings.PanelX, settings.PanelY);
        bool hasSaved = saved != new Point(-1, -1) && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(saved, ExpandedSize)));
        if (Enum.TryParse<PanelEdge>(settings.PanelDockEdge, out var edge) && Enum.IsDefined(edge) && hasSaved) dockEdge = edge;
        Location = hasSaved ? PanelDocking.Anchor(saved, ExpandedSize, Screen.FromRectangle(new Rectangle(saved, ExpandedSize)).WorkingArea, dockEdge)
            : PanelDocking.Anchor(new Point(workArea.Right - Width - Px(45), workArea.Top + Px(45)), ExpandedSize, workArea, PanelEdge.None);
        expandedLocation = Location;
        panelTip.SetToolTip(this, "拖动左侧图标贴边自动收起，移入或点击图标展开");
    }

    private void SnapToEdge()
    {
        var snapped = PanelDocking.Snap(Location, ExpandedSize, Screen.FromRectangle(Bounds).WorkingArea, Px(20));
        dockEdge = snapped.Edge; Location = snapped.Location; expandedLocation = Location;
        idleSince = hoverSince = null; Persist();
    }
    private void CollapsePanel()
    {
        if (collapsed || dragging || launchStrip.GestureActive || busy || WindowState != FormWindowState.Normal) return;
        expandedLocation = Location;
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        collapsed = true;
        SuspendLayout();
        foreach (Control child in Controls) child.Visible = false;
        ClientSize = new Size(Px(48), Px(48));
        Location = PanelDocking.Anchor(expandedLocation, Size, area, dockEdge);
        ResumeLayout(true);
        AccessibleName = "展开一框工具栏";
        idleSince = hoverSince = null;
        Invalidate();
    }
    private void ExpandPanel()
    {
        if (!collapsed) return;
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        collapsed = false;
        SuspendLayout();
        ClientSize = ExpandedSize;
        Location = PanelDocking.Anchor(expandedLocation, Size, area, dockEdge);
        foreach (Control child in Controls) child.Visible = true;
        ResumeLayout(true);
        AnimateReveal();
        expandedLocation = Location; AccessibleName = "一框截图与录屏工具栏";
        idleSince = hoverSince = null; Invalidate();
    }
    private void UpdateDockState()
    {
        if (!Visible || !Enabled || WindowState != FormWindowState.Normal || dragging || launchStrip.GestureActive || busy || IsDisposed) { idleSince = hoverSince = null; return; }
        bool inside = Bounds.Contains(Cursor.Position);
        long now = Environment.TickCount64;
        if (collapsed)
        {
            if (!inside) { hoverSince = null; return; }
            hoverSince ??= now;
            if (now - hoverSince.Value >= 250) ExpandPanel();
            return;
        }
        bool menuOpen = tray.ContextMenuStrip?.Visible == true || AnyDropDownOpen(strip) || AnyDropDownOpen(launchStrip);
        if (dockEdge == PanelEdge.None || inside || menuOpen) { idleSince = null; return; }
        idleSince ??= now;
        if (now - idleSince.Value >= 700) CollapsePanel();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
        if (m.Msg == 0x7E && !IsDisposed && IsHandleCreated) BeginInvoke(RestoreToMonitor);
        if (m.Msg == 0x312)
        {
            if (!Enabled || launchStrip.GestureActive) return;
            int id = m.WParam.ToInt32();
            if (id >= 100 && id < 108) { _ = CaptureAsync(Captures[id - 100].Mode); return; }
            if (id == 200) { ShowPanel(); return; }
            if (id == 201) { OpenRecorder(); return; }
        }
        base.WndProc(ref m);
    }
    // Live edits and painting must use the same scale as the controls already
    // on screen, including while the panel is collapsed.
    private int Unit(int value) => ClientSize.Height > 0 && WindowState == FormWindowState.Normal
        ? (int)Math.Round(value * ClientSize.Height / (collapsed ? 48d : PanelHeight))
        : Px(value);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BrandTheme.Background);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(BrandTheme.Border);
        using var frame = BrandTheme.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Unit(collapsed ? 12 : 5));
        e.Graphics.DrawPath(line, frame);
        int markSize = Math.Max(1, Unit(collapsed ? 32 : 24));
        if (brandMark.Width != markSize)
        {
            var old = brandMark;
            brandMark = BrandTheme.CreateMark(markSize);
            old.Dispose();
        }
        e.Graphics.DrawImageUnscaled(brandMark, Unit(collapsed ? 8 : 6), Unit(8));
        if (collapsed) return;
        int divider = strip.Left - Unit(4);
        e.Graphics.DrawLine(line, divider, Unit(10), divider, Unit(30));
    }
    private static void ConfigureToolbar(ToolStrip toolbar, Point location, Size size)
    {
        toolbar.Dock = DockStyle.None;
        toolbar.Location = location;
        toolbar.AutoSize = false;
        toolbar.Size = size;
        toolbar.GripStyle = ToolStripGripStyle.Hidden;
        toolbar.CanOverflow = false;
        toolbar.ImageScalingSize = new Size(20, 20);
        toolbar.Padding = toolbar.Margin = Padding.Empty;
        toolbar.BackColor = BrandTheme.Background;
        toolbar.Renderer = BrandTheme.CreateToolStripRenderer();
        toolbar.ShowItemToolTips = true;
    }

    private static void ScaleItemsWithStrip(ToolStrip toolbar, int width)
    {
        void ResizeItems(object? sender, EventArgs args) => ResizeButtons(toolbar, width);
        toolbar.SizeChanged += ResizeItems;
        toolbar.DpiChangedAfterParent += ResizeItems;
    }

    private static void ResizeButtons(ToolStrip toolbar, int width)
    {
        if (toolbar.Width <= 0 || toolbar.IsDisposed || toolbar.Disposing) return;
        int originalWidth = toolbar.Items.Count * width + 2;
        int Scale(int px) => (int)Math.Round((double)px * toolbar.Width / originalWidth);
        toolbar.SuspendLayout();
        try
        {
            int iconSize = Math.Max(1, Scale(20)), x = 0;
            toolbar.ImageScalingSize = new Size(iconSize, iconSize);
            foreach (ToolStripItem item in toolbar.Items)
            {
                // Round edges cumulatively so the last button still fits at fractional DPI.
                item.Size = new Size(Scale(x + width) - Scale(x), Scale(30));
                x += width;
                if (item.Image?.Width == iconSize) continue;
                var old = item.Image;
                item.Image = PanelIcons.Create(item.Name!, iconSize, item.ForeColor);
                old?.Dispose();
            }
        }
        finally { toolbar.ResumeLayout(true); }
    }
    private static ToolStripDropDownButton CreateIconMenu(string label, string icon, string hint) => new()
    {
        Name = icon, Image = PanelIcons.Create(icon, 20), Text = label, DisplayStyle = ToolStripItemDisplayStyle.Image,
        ToolTipText = hint, AccessibleName = label, AutoToolTip = false, AutoSize = false,
        Size = new Size(MenuWidth, 30), Padding = Padding.Empty, Margin = Padding.Empty, ForeColor = BrandTheme.Ink
    };
    private static bool AnyDropDownOpen(ToolStrip toolbar) => toolbar.Items.OfType<ToolStripDropDownItem>().Any(item => item.DropDown.Visible);
    private static ToolStripButton AddButton(ToolStrip toolbar, string label, string icon, object tag, Color color, Action action)
    {
        var button = new ToolStripButton
        {
            Name = icon, Tag = tag, Text = label, AccessibleName = label, ToolTipText = label, AutoToolTip = false,
            Image = PanelIcons.Create(icon, 20, color), ForeColor = color, DisplayStyle = ToolStripItemDisplayStyle.Image,
            AutoSize = false, Size = new Size(ActionWidth, 30), Padding = Padding.Empty, Margin = Padding.Empty
        };
        button.Click += (_, _) => action(); toolbar.Items.Add(button); return button;
    }
    private string CaptureShortcut(CaptureMode mode)
    {
        if (!settings.EnableHotkeys) return string.Empty;
        int index = Array.FindIndex(Captures, entry => entry.Mode == mode);
        if (index < 0) return string.Empty;
        return conflicts.Contains(Captures[index].Name) ? "已占用" :
            CaptureKeys.Label(CaptureKeys.Resolve(index, settings.AlternateHotkeys, settings.ShortcutOverrides));
    }
    private string RecorderShortcut() => !settings.EnableHotkeys ? string.Empty :
        conflicts.Contains(CaptureKeys.Name(9)) ? "已占用" :
        CaptureKeys.Label(CaptureKeys.Resolve(9, settings.AlternateHotkeys, settings.ShortcutOverrides));

    private void RefreshShortcutLabels()
    {
        Invalidate();
        BuildMoreMenu((ToolStripDropDownButton)launchStrip.Items["more"]!);
        foreach (var button in launchStrip.Items.OfType<ToolStripButton>())
        {
            if (button.Tag is string command && command == "recorder")
            {
                string key = RecorderShortcut();
                button.ToolTipText = "屏幕录像机" + (key != "" ? $" ({key})" : "");
                continue;
            }
            if (button.Tag is not CaptureMode mode) continue;
            string shortcut = CaptureShortcut(mode);
            button.ToolTipText = button.AccessibleName + (shortcut.Length > 0 ? " (" + shortcut + ")" : "");
        }
        if (tray.ContextMenuStrip == null) return;
        foreach (var item in tray.ContextMenuStrip.Items.OfType<ToolStripMenuItem>())
            if (item.Tag is CaptureMode mode) item.ShortcutKeyDisplayString = CaptureShortcut(mode);
    }
    private IEnumerable<ToolStripItem> BuildOptionsItems()
    {
        yield return CustomizeItem();
        yield return new ToolStripSeparator();
        if (settings.RememberCaptures) yield return HistoryMenu();
        if (pins.Count > 0)
            yield return new ToolStripMenuItem($"关闭全部贴图 ({pins.Count})", null, (_, _) => { foreach (var pin in pins.ToArray()) pin.Close(); });
        yield return new ToolStripMenuItem("打开文件到编辑器…", PanelIcons.Create("open"), (_, _) => OpenFiles());
        yield return new ToolStripMenuItem("从剪贴板打开", PanelIcons.Create("clipboard"), (_, _) => PasteImage());
        yield return new ToolStripMenuItem("新建图像…", null, (_, _) => OpenBlank());
        yield return new ToolStripSeparator();
        yield return new ToolStripMenuItem("屏幕录像机…", PanelIcons.Create("record"), (_, _) => OpenRecorder());
        yield return new ToolStripMenuItem("屏幕取色器", PanelIcons.Create("color"), async (_, _) => await OpenUtility(UtilityMode.ColorPicker));
        yield return new ToolStripMenuItem("屏幕放大镜", PanelIcons.Create("magnifier"), async (_, _) => await OpenUtility(UtilityMode.Magnifier));
        yield return new ToolStripMenuItem("屏幕十字线", PanelIcons.Create("crosshair"), async (_, _) => await OpenUtility(UtilityMode.Crosshair));
        yield return new ToolStripMenuItem("屏幕聚光灯", null, async (_, _) => await OpenUtility(UtilityMode.Focus));
        yield return new ToolStripMenuItem("屏幕标尺", PanelIcons.Create("ruler"), (_, _) => new RulerForm().Show());
        yield return new ToolStripMenuItem(intervalTimer.Enabled ? $"停止自动捕捉（已捕捉 {intervalCount} 次）" : "自动捕捉…", null, (_, _) => ToggleInterval());
        yield return new ToolStripSeparator();
        yield return new ToolStripMenuItem("设置…", PanelIcons.Create("settings"), (_, _) => ShowSettings());
        yield return new ToolStripMenuItem("关于一框…", null, (_, _) => ShowAbout());
        yield return new ToolStripMenuItem("退出", null, (_, _) => RequestExit());
    }
    private void BuildOutputMenu()
    {
        ClearMenu(output.DropDownItems);
        var names = new[] { "到编辑器", "到剪贴板", "到文件…", "到文件（自动保存）", "到编辑器和剪贴板", "到打印机…" };
        for (int i = 0; i < names.Length; i++)
        {
            var target = (OutputTarget)i;
            output.DropDownItems.Add(new ToolStripMenuItem(names[i], null, (_, _) => { settings.Output = target; Persist(); }) { Checked = settings.Output == target });
        }
        output.DropDownItems.Add(new ToolStripSeparator());
        output.DropDownItems.Add(new ToolStripMenuItem("包含鼠标指针", null, (_, _) => { settings.IncludeCursor = !settings.IncludeCursor; Persist(); }) { Checked = settings.IncludeCursor });
        output.DropDownItems.Add(new ToolStripMenuItem("自动复制到剪贴板", null, (_, _) => { settings.CopyAfterCapture = !settings.CopyAfterCapture; Persist(); }) { Checked = settings.CopyAfterCapture });
        output.DropDownItems.Add(new ToolStripMenuItem("自动添加日期时间戳", null, (_, _) => { settings.Timestamp = !settings.Timestamp; Persist(); }) { Checked = settings.Timestamp });
        var delay = new ToolStripMenuItem("捕捉前延迟");
        foreach (int seconds in new[] { 0, 1, 3, 5, 10 }) delay.DropDownItems.Add(new ToolStripMenuItem(seconds == 0 ? "不延迟" : seconds + " 秒", null, (_, _) => { settings.DelaySeconds = seconds; Persist(); }) { Checked = settings.DelaySeconds == seconds });
        output.DropDownItems.Add(delay);
    }
    public async Task CaptureAsync(CaptureMode mode, bool interval = false)
    {
        if (busy) return;
        busy = true;
        bool visible = Visible;
        bool editorVisible = editor?.Visible == true;
        try
        {
            await HideForCaptureAsync(settings.HideOnCapture || mode == CaptureMode.Scrolling, editorVisible);
            var action = CaptureAction.Default;
            using Bitmap? bitmap = interval
                ? CaptureEngine.CaptureScreen(SystemInformation.VirtualScreen, settings.IncludeCursor)
                : CaptureEngine.SelectCapture(mode, new Size(settings.FixedWidth, settings.FixedHeight), settings.IncludeCursor, settings.ReviewSelection, out action);
            if (bitmap == null) return;
            if (settings.Timestamp)
            {
                using var graphics = Graphics.FromImage(bitmap);
                using var font = new Font("Segoe UI", 11);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var size = graphics.MeasureString(stamp, font);
                using var fill = new SolidBrush(Color.FromArgb(185, Color.Black));
                var box = new RectangleF(Math.Max(0, bitmap.Width - size.Width - 12), Math.Max(0, bitmap.Height - size.Height - 10), size.Width + 12, size.Height + 10);
                graphics.FillRectangle(fill, box); graphics.DrawString(stamp, font, Brushes.White, box.X + 6, box.Y + 5);
            }
            if (interval) { var path = AutoSave(bitmap); Notify("已保存：" + Path.GetFileName(path)); }
            else await RouteImageAsync(bitmap, action);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "捕捉未完成", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally
        {
            busy = false;
            if (editorVisible && editor is { IsDisposed: false }) editor.Show();
            if (visible && editor?.Visible != true) Show();
        }
    }
    public static void SaveBitmap(Bitmap image, string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        var format = ext switch { ".jpg" or ".jpeg" => ImageFormat.Jpeg, ".bmp" => ImageFormat.Bmp, ".gif" => ImageFormat.Gif, ".tif" or ".tiff" => ImageFormat.Tiff, _ => ImageFormat.Png };
        string full = Path.GetFullPath(path);
        string staging = Path.Combine(Path.GetDirectoryName(full)!, $".framelet-{Guid.NewGuid():N}.tmp");
        try
        {
            image.Save(staging, format);
            File.Move(staging, full, overwrite: true);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
    private string AutoSave(Bitmap image)
    {
        Directory.CreateDirectory(settings.OutputFolder);
        string stem = DateTime.Now.ToString("yyyy-MM-dd_HHmmss_fff");
        string path = Path.Combine(settings.OutputFolder, stem + "." + settings.OutputFormat);
        for (int n = 1; File.Exists(path); n++) path = Path.Combine(settings.OutputFolder, stem + "_" + n + "." + settings.OutputFormat);
        SaveBitmap(image, path); return path;
    }
    public void OpenImage(Bitmap bitmap, string? path = null, bool captured = false)
    {
        if (editor is null || editor.IsDisposed)
        {
            editor = new EditorForm(bitmap, path);
            editor.CaptureRequested += async mode => await CaptureAsync(mode);
            editor.SettingsRequested += ShowSettings;
            editor.RecorderRequested += OpenRecorder;
            editor.FormClosed += (_, _) => { editor = null; if (!IsDisposed) Show(); };
        }
        else editor.AddImage(bitmap, path);
        if (captured) PlaceEditor(CaptureEngine.LastRegion);
        Hide(); editor.Show(); if (editor.WindowState == FormWindowState.Minimized) editor.WindowState = FormWindowState.Normal; editor.Activate();
    }
    public void OpenFile(string path)
    {
        try { using var source = Image.FromFile(path); using var image = new Bitmap(source); OpenImage(image, path); }
        catch (Exception ex) { AppDiagnostics.Error(ex); MessageBox.Show("无法打开图像：" + ex.Message, "打开文件"); }
    }
    public void OpenBlank() { using var image = new Bitmap(960, 600); using (var g = Graphics.FromImage(image)) g.Clear(Color.White); OpenImage(image); }
    private void OpenFiles() { using var dialog = new OpenFileDialog { Filter = "图像|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*", Multiselect = true }; if (dialog.ShowDialog() == DialogResult.OK) foreach (string file in dialog.FileNames) OpenFile(file); }
    private void PasteImage() { if (!Clipboard.ContainsImage()) { MessageBox.Show("剪贴板中没有图像。", "从剪贴板打开"); return; } using var image = Clipboard.GetImage(); if (image != null) { using var bitmap = new Bitmap(image); OpenImage(bitmap); } }
    public void OpenRecorder()
    {
        restoreAfterRecorder |= Visible;
        if (recorder is null || recorder.IsDisposed)
        {
            recorder = new RecorderForm();
            recorder.FormClosed += (_, _) =>
            {
                recorder = null;
                if (restoreAfterRecorder && !IsDisposed && !Disposing) Show();
                restoreAfterRecorder = false;
            };
        }
        Hide(); recorder.Show();
        if (recorder.WindowState == FormWindowState.Minimized) recorder.WindowState = FormWindowState.Normal;
        recorder.Activate();
    }
    private async Task OpenUtility(UtilityMode mode)
    { if (busy) return; busy = true; bool wasVisible = Visible; Hide(); try { await Task.Delay(160); using var utility = new ScreenUtilityForm(mode); utility.ShowDialog(); } catch (Exception ex) { MessageBox.Show(ex.Message, "辅助工具"); } finally { busy = false; if (wasVisible && !IsDisposed) Show(); } }
    private void ShowPanel()
    {
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        if (busy) return;
        ExpandPanel();
        var monitor = Screen.FromPoint(Cursor.Position);
        if (settings.FollowPointer && monitor.DeviceName != Screen.FromControl(this).DeviceName)
        {
            dockEdge = PanelEdge.None;
            Location = PanelDocking.Anchor(new Point(Cursor.Position.X + Px(16), Cursor.Position.Y + Px(12)), ExpandedSize, monitor.WorkingArea, dockEdge);
            expandedLocation = Location;
        }
        Show(); TopMost = settings.TopMost;
        AnimateReveal();
        idleSince = hoverSince = null; Invalidate();
    }
    internal void ReceiveLaunch(LaunchRequest request)
    {
        if (IsDisposed) return;
        if (request.FilePath != null && File.Exists(request.FilePath)) OpenFile(request.FilePath);
        else if (request.Recorder) OpenRecorder();
        else if (request.Editor) OpenBlank();
        else ShowPanel();
    }
    private void ToggleInterval()
    {
        if (intervalTimer.Enabled) { intervalTimer.Stop(); Notify("自动捕捉已停止。"); return; }
        using var dialog = new Form { Text = "自动捕捉", Size = new Size(405, 210), StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var seconds = new NumericUpDown { Minimum = 1, Maximum = 3600, Value = 10, Location = new Point(135, 28), Width = 100 };
        dialog.Controls.Add(new Label { Text = "捕捉间隔（秒）", AutoSize = true, Location = new Point(20, 32) }); dialog.Controls.Add(seconds);
        dialog.Controls.Add(new Label { Text = "将截取所有显示器，并自动保存到输出文件夹。\n再次选择此菜单可停止自动捕捉。", AutoSize = true, Location = new Point(20, 70) });
        var ok = new Button { Text = "开始", Location = new Point(274, 125), DialogResult = DialogResult.OK }; dialog.Controls.Add(ok); dialog.AcceptButton = ok;
        if (dialog.ShowDialog() == DialogResult.OK) { intervalCount = 0; intervalTimer.Interval = (int)seconds.Value * 1000; intervalTimer.Start(); }
    }
    private void ShowSettings()
    {
        bool restorePanel = Visible;
        Hide();
        // Let the key picker receive combinations already registered to this process.
        foreach (int id in hotkeys) Native.UnregisterHotKey(Handle, id);
        hotkeys.Clear();
        try
        {
            using var dialog = new SettingsForm(settings, conflicts);
            if (dialog.ShowDialog() != DialogResult.OK) return;
            TopMost = settings.TopMost;
            if (!settings.RememberCaptures) history.Dispose();
            ApplyToolbar(dialog.ToolbarItems, save: false);
            Persist();
        }
        finally
        {
            if (!IsDisposed)
            {
                RegisterShortcuts();
                if (restorePanel) Show();
            }
        }
    }
    private void ShowAbout() => MessageBox.Show(BrandTheme.Name + " " + Application.ProductVersion.Split('+')[0] + "\n\n从一行，到一整页。\n\n快速截图、清晰标注、轻松录屏。\n为日常沟通而做的轻量桌面工具。\n\n使用说明和功能范围可在程序目录的 README 与 docs 中查看。", "关于一框", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private void RegisterShortcuts()
    {
        foreach (int id in hotkeys) Native.UnregisterHotKey(Handle, id); hotkeys.Clear(); conflicts.Clear();
        if (settings.EnableHotkeys)
        {
            for (int i = 0; i < CaptureKeys.Count; i++)
            {
                Keys key = CaptureKeys.Resolve(i, settings.AlternateHotkeys, settings.ShortcutOverrides);
                if (key == Keys.None) continue;
                int id = i < 8 ? 100 + i : 200 + i - 8;
                if (Native.RegisterHotKey(Handle, id, CaptureKeys.Modifiers(key), (uint)(key & Keys.KeyCode))) hotkeys.Add(id);
                else conflicts.Add(CaptureKeys.Name(i));
            }
        }
        RefreshShortcutLabels();
        if (conflicts.Count > 0) Notify($"快捷键被占用：{string.Join("、", conflicts)}。请在设置中单独修改。", ToolTipIcon.Warning);
    }
    private void Notify(string message, ToolTipIcon kind = ToolTipIcon.Info) => tray.ShowBalloonTip(3500, BrandTheme.Name, message, kind);
    private void Persist()
    { Point location = collapsed ? expandedLocation : WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location; settings.PanelX = location.X; settings.PanelY = location.Y; settings.PanelDockEdge = dockEdge.ToString(); try { settings.Save(); } catch (Exception ex) { Notify("设置无法保存：" + ex.Message, ToolTipIcon.Warning); } }
    private void RequestExit() { Close(); }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (editor is { IsDisposed: false } openEditor) { openEditor.Close(); if (!openEditor.IsDisposed) { e.Cancel = true; return; } }
        if (recorder is { IsDisposed: false } openRecorder) { openRecorder.Close(); if (!openRecorder.IsDisposed) { e.Cancel = true; return; } }
        Persist(); base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { foreach (int id in hotkeys) Native.UnregisterHotKey(Handle, id); transition.Dispose(); history.Dispose(); foreach (var pin in pins.ToArray()) pin.Close(); intervalTimer.Dispose(); dockTimer.Dispose(); panelTip.Dispose(); if (tray.ContextMenuStrip != null) { ClearMenu(tray.ContextMenuStrip.Items); tray.ContextMenuStrip.Dispose(); } tray.Dispose(); ClearMenu(strip.Items); ClearMenu(launchStrip.Items); brandMark.Dispose(); }
        base.Dispose(disposing);
    }
    private static void ClearMenu(ToolStripItemCollection items)
    {
        while (items.Count > 0) { var item = items[0]; items.RemoveAt(0); if (item is ToolStripDropDownItem child) ClearMenu(child.DropDownItems); item.Image?.Dispose(); item.Dispose(); }
    }
}
