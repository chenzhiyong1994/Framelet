namespace Framelet;

internal sealed class ToolbarCustomizeForm : Form
{
    private readonly Panel preview = new() { BackColor = BrandTheme.Surface, AccessibleName = "工具栏预览" };
    private readonly Label selection, more;
    private readonly Button left, right;
    private readonly Dictionary<string, Button> icons = [];
    private readonly Dictionary<string, CheckBox> choices = [];
    private readonly ToolTip hints = new();
    private string? selected;
    private bool syncing;
    private int source = -1;
    private int? slot;
    private Point origin;
    internal string[] Pinned { get; private set; }

    internal ToolbarCustomizeForm(IEnumerable<string> pinned)
    {
        Pinned = ToolbarLayout.Normalize(pinned);
        selected = Pinned.FirstOrDefault();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
        BrandTheme.Apply(this);
        Text = "自定义悬浮工具栏 · 一框";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(532, 374);

        Label Caption(string text, int x, int y, int width, bool heading = false)
        {
            var label = new Label
            {
                Text = text, Bounds = new Rectangle(x, y, width, 28), TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = heading ? BrandTheme.Ink : BrandTheme.Muted
            };
            if (heading) label.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
            Controls.Add(label);
            return label;
        }

        Button Command(string text, int x, int y, int width, bool primary = false)
        {
            var button = new CommandButton { Text = text, Bounds = new Rectangle(x, y, width, 34) };
            BrandTheme.StyleButton(button, primary);
            Controls.Add(button);
            return button;
        }

        Caption("工具栏预览", 20, 12, 115, true);
        Caption("拖动图标排序，或选中后按 Ctrl + ← / →", 142, 12, 370);
        preview.Bounds = new Rectangle(20, 48, 492, 56);
        preview.Paint += PaintInsertion;
        preview.MouseMove += (_, e) => UpdateDrag(e.Location);
        preview.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) EndDrag(e.Location); };
        preview.MouseCaptureChanged += (_, _) => { if (!preview.Capture) CancelDrag(); };
        Controls.Add(preview);
        more = new Label { Text = "•••", ForeColor = BrandTheme.AccentText, BackColor = BrandTheme.AccentPale, TextAlign = ContentAlignment.MiddleCenter,
            AccessibleName = "更多", Size = new Size(36, 38) };
        hints.SetToolTip(more, "拖到这里，收进「更多」");
        preview.Controls.Add(more);
        selection = Caption("", 20, 115, 298);
        left = Command("左移", 346, 112, 78);
        right = Command("右移", 434, 112, 78);
        left.Click += (_, _) => Shift(-1);
        right.Click += (_, _) => Shift(1);
        Caption("常用操作", 20, 164, 110, true);
        Caption("未勾选的操作会收进「更多」菜单", 142, 164, 370);
        int index = 0;
        foreach (var action in ToolbarLayout.Actions)
        {
            var choice = new CheckBox
            {
                Text = action.Label, Tag = action.Id, AutoSize = true,
                Location = new Point(22 + index % 3 * 166, 208 + index / 3 * 35)
            };
            choice.CheckedChanged += (_, _) =>
            {
                if (syncing) return;
                int position = Array.IndexOf(Pinned, action.Id);
                Pinned = choice.Checked ? [.. Pinned, action.Id] : ToolbarLayout.Move(Pinned, position, -1);
                if (choice.Checked) selected = action.Id;
                else if (selected == action.Id) selected = Pinned.ElementAtOrDefault(Math.Min(position, Pinned.Length - 1));
                RefreshPreview();
            };
            Controls.Add(choice);
            choices.Add(action.Id, choice);
            var icon = new Button { Tag = action.Id, AccessibleName = action.Label, AccessibleDescription = "按 Ctrl 加左右方向键排序" };
            BrandTheme.StyleButton(icon);
            icon.Padding = Padding.Empty;
            icon.GotFocus += (_, _) => SelectIcon(action.Id);
            icon.Click += (_, _) => SelectIcon(action.Id);
            icon.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                SelectIcon(action.Id);
                source = Array.IndexOf(Pinned, action.Id);
                origin = new Point(icon.Left + e.X, icon.Top + e.Y);
                preview.Capture = true;
            };
            hints.SetToolTip(icon, action.Label);
            icons.Add(action.Id, icon);
            preview.Controls.Add(icon);
            index++;
        }

        var reset = Command("恢复默认", 20, 320, 104);
        reset.Click += (_, _) =>
        {
            Pinned = ToolbarLayout.DefaultIds;
            selected = Pinned.FirstOrDefault();
            RefreshPreview();
        };
        var cancel = Command("取消", 318, 320, 88);
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        var apply = Command("保存", 416, 320, 96, true);
        apply.DialogResult = DialogResult.OK;
        AcceptButton = apply;
        // SizeChanged fires before WinForms scales the children. Position them after that pass.
        preview.Layout += (_, _) => { if (!syncing) RefreshPreview(); };
        RefreshPreview();
        ResumeLayout(true);
    }

    private int Px(int value) => (int)Math.Round(value * preview.Width / 492d);
    private int X(int index) => Px(12 + index * 46);

    private void RefreshPreview()
    {
        syncing = true;
        try
        {
            foreach (var action in ToolbarLayout.Actions)
            {
                var icon = icons[action.Id];
                int i = Array.IndexOf(Pinned, action.Id);
                choices[action.Id].Checked = icon.Visible = i >= 0;
                if (i < 0) continue;
                icon.TabIndex = i;
                icon.Bounds = new Rectangle(X(i), Px(9), Px(38), Px(38));
                int size = Math.Max(1, Px(22));
                if (icon.Image?.Width == size) continue;
                var old = icon.Image;
                icon.Image = PanelIcons.Create(action.Icon, size, action.Icon switch
                {
                    "record" => BrandTheme.Coral, "rect" or "scroll" => BrandTheme.AccentText, _ => BrandTheme.Ink
                });
                old?.Dispose();
            }
            more.Location = new Point(X(Pinned.Length), Px(9));
            SelectIcon(selected);
        }
        finally { syncing = false; }
    }

    private void SelectIcon(string? id)
    {
        selected = id;
        int index = id == null ? -1 : Array.IndexOf(Pinned, id);
        left.Enabled = index > 0;
        right.Enabled = index >= 0 && index + 1 < Pinned.Length;
        selection.Text = index < 0 ? "截图和录屏都在「更多」中" : $"{index + 1} / {Pinned.Length}    {choices[id!].Text}";
        foreach (var (key, icon) in icons)
        {
            icon.BackColor = key == id ? BrandTheme.AccentPale : BrandTheme.Surface;
            icon.FlatAppearance.BorderColor = key == id ? BrandTheme.AccentText : BrandTheme.Surface;
        }
    }

    private void Shift(int delta)
    {
        if (selected == null || source >= 0) return;
        int index = Array.IndexOf(Pinned, selected);
        if (index + delta < 0 || index + delta >= Pinned.Length) return;
        Pinned = ToolbarLayout.Move(Pinned, index, delta < 0 ? index - 1 : index + 2);
        RefreshPreview();
    }

    private void UpdateDrag(Point point)
    {
        if (source < 0) return;
        var tolerance = SystemInformation.DragSize;
        if (slot == null && Math.Abs(point.X - origin.X) < tolerance.Width && Math.Abs(point.Y - origin.Y) < tolerance.Height) return;
        slot = ToolbarLayout.DropSlot(point, preview.ClientRectangle, more.Bounds, Pinned.Select(id => icons[id].Bounds), source);
        more.BorderStyle = slot == -1 ? BorderStyle.FixedSingle : BorderStyle.None;
        preview.Cursor = slot switch { null => Cursors.No, -1 => Cursors.Hand, _ => Cursors.SizeWE };
        preview.Invalidate();
    }

    private void PaintInsertion(object? sender, PaintEventArgs e)
    {
        if (slot is not (>= 0)) return;
        using var pen = new Pen(BrandTheme.AccentText, Px(2));
        int x = X(slot.Value) - Px(4);
        e.Graphics.DrawLine(pen, x, Px(10), x, preview.Height - Px(10));
    }

    private void EndDrag(Point point)
    {
        UpdateDrag(point);
        int index = source;
        var destination = slot;
        CancelDrag();
        if (destination == -1) choices[Pinned[index]].Checked = false;
        else if (destination.HasValue)
        {
            Pinned = ToolbarLayout.Move(Pinned, index, destination.Value);
            RefreshPreview();
        }
    }

    private void CancelDrag()
    {
        if (source < 0) return;
        source = -1;
        slot = null;
        more.BorderStyle = BorderStyle.None;
        preview.Capture = false;
        preview.Cursor = Cursors.Default;
        preview.Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && source >= 0) { CancelDrag(); return true; }
        if (keyData == (Keys.Control | Keys.Left) || keyData == (Keys.Control | Keys.Right))
        {
            Shift((keyData & Keys.KeyCode) == Keys.Left ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hints.Dispose();
            foreach (var icon in icons.Values) icon.Image?.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class CommandButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || SystemInformation.HighContrast) { base.OnPaint(e); return; }
            e.Graphics.Clear(BrandTheme.Background);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, BrandTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
