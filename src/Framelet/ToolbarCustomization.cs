namespace Framelet;

public sealed partial class CapturePanel
{
    private void PopulateActions()
    {
        foreach (string id in settings.ToolbarItems)
        {
            var action = ToolbarLayout.Actions.Single(a => a.Id == id);
            if (action.Mode is not { } mode)
            {
                AddButton(launchStrip, action.Label, action.Icon, action.Id, BrandTheme.Coral, OpenRecorder);
                continue;
            }
            var color = mode switch
            {
                CaptureMode.Rectangle => Color.White,
                CaptureMode.Scrolling => BrandTheme.AccentText,
                _ => BrandTheme.Ink
            };
            var button = AddButton(launchStrip, action.Label, action.Icon, mode, color, async () => await CaptureAsync(mode));
            if (mode == CaptureMode.Rectangle) button.BackColor = BrandTheme.Accent;
        }
        var more = new ToolStripDropDownButton
        {
            Name = "more", Text = "更多", AccessibleName = "更多截图方式和自定义工具栏",
            ToolTipText = "更多 · 自定义工具栏\n拖动图标调整顺序，拖到这里可收起",
            AutoToolTip = false, AutoSize = false, ShowDropDownArrow = false,
            DisplayStyle = ToolStripItemDisplayStyle.Image, Image = PanelIcons.Create("more", 20, BrandTheme.AccentText),
            Size = new Size(ActionWidth, 30), Padding = Padding.Empty, Margin = Padding.Empty,
            BackColor = BrandTheme.AccentPale, ForeColor = BrandTheme.AccentText
        };
        launchStrip.Items.Add(more);
    }

    private void BuildMoreMenu(ToolStripDropDownButton more)
    {
        ClearMenu(more.DropDownItems);
        foreach (var action in ToolbarLayout.Hidden(settings.ToolbarItems))
        {
            var item = new ToolStripMenuItem(action.Label, PanelIcons.Create(action.Icon));
            if (action.Mode is { } mode)
            {
                item.Tag = mode;
                item.ShortcutKeyDisplayString = CaptureShortcut(mode);
                item.Click += async (_, _) => await CaptureAsync(mode);
            }
            else
            {
                item.Tag = action.Id;
                item.ShortcutKeyDisplayString = RecorderShortcut();
                item.Click += (_, _) => OpenRecorder();
            }
            more.DropDownItems.Add(item);
        }
        if (more.DropDownItems.Count > 0) more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(CustomizeItem());
    }

    private ToolStripMenuItem CustomizeItem() => new("自定义工具栏…", PanelIcons.Create("settings"), (_, _) =>
    {
        // Finish closing the dropdown before rebuilding its owner or showing a modal window.
        BeginInvoke(() =>
        {
            if (IsDisposed || busy || !Enabled) return;
            using var dialog = new ToolbarCustomizeForm(settings.ToolbarItems);
            busy = true;
            try
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) ApplyToolbar(dialog.Pinned);
            }
            finally { busy = false; }
        });
    });

    internal void ApplyToolbar(string[] ids, bool save = true)
    {
        var pinned = ToolbarLayout.Normalize(ids);
        if (settings.ToolbarItems.SequenceEqual(pinned)) return;
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        settings.ToolbarItems = pinned;
        launchStrip.CancelGesture();
        SuspendLayout();
        launchStrip.SuspendLayout();
        try
        {
            ClearMenu(launchStrip.Items);
            PopulateActions();
            launchStrip.Width = Unit(ActionsWidth);
            ResizeButtons(launchStrip, ActionWidth);
            strip.Left = Unit(UtilitiesLeft);
            minimize.Left = Unit(PanelWidth - 24);
            var size = new Size(Unit(PanelWidth), Unit(PanelHeight));
            expandedLocation = PanelDocking.Anchor(collapsed ? expandedLocation : Location, size, area, dockEdge);
            if (!collapsed) Bounds = new Rectangle(expandedLocation, size);
        }
        finally
        {
            launchStrip.ResumeLayout(true);
            ResumeLayout(true);
        }
        idleSince = hoverSince = null;
        RefreshShortcutLabels();
        if (save) Persist();
    }
}
