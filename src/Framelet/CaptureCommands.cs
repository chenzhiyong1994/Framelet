using System.Runtime.InteropServices;

namespace Framelet;

internal static class CaptureKeys
{
    internal const int Count = 10;
    internal static string Name(int i) => i switch
    {
        8 => "显示工具栏",
        9 => "打开录像机",
        _ => CapturePanel.Captures[i].Name
    };

    internal static Keys Resolve(int i, bool numeric, IReadOnlyDictionary<int, Keys> custom)
    {
        if (custom.TryGetValue(i, out var value) && (value == Keys.None || Valid(value))) return value;
        if (i == 8) return Keys.Control | Keys.Shift | Keys.F12;
        if (i == 9) return Keys.Control | Keys.Shift | Keys.F9;
        if (i == 7) return Keys.None;
        if (numeric) return Keys.Control | Keys.Shift | (Keys)((int)Keys.D1 + i);
        var flags = CapturePanel.Captures[i].Modifiers;
        return Keys.PrintScreen | ((flags & 1) == 0 ? Keys.None : Keys.Alt)
            | ((flags & 2) == 0 ? Keys.None : Keys.Control) | ((flags & 4) == 0 ? Keys.None : Keys.Shift);
    }

    internal static bool Valid(Keys value)
    {
        Keys key = value & Keys.KeyCode;
        if (key == Keys.PrintScreen || key is >= Keys.F1 and <= Keys.F24) return true;
        return (value & (Keys.Alt | Keys.Control)) != Keys.None &&
            (key is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.NumPad0 and <= Keys.NumPad9);
    }

    internal static string Label(Keys value)
    {
        if (value == Keys.None) return "";
        Keys key = value & Keys.KeyCode;
        string name = key == Keys.PrintScreen ? "PrtSc" : key is >= Keys.D0 and <= Keys.D9
            ? ((int)key - (int)Keys.D0).ToString() : key.ToString();
        return ((value & Keys.Control) != 0 ? "Ctrl+" : "") +
            ((value & Keys.Alt) != 0 ? "Alt+" : "") + ((value & Keys.Shift) != 0 ? "Shift+" : "") + name;
    }

    internal static uint Modifiers(Keys keys) => 0x4000u | ((keys & Keys.Alt) != 0 ? 1u : 0) |
        ((keys & Keys.Control) != 0 ? 2u : 0) | ((keys & Keys.Shift) != 0 ? 4u : 0);
}

public sealed partial class CapturePanel
{
    private readonly CaptureHistory history = new();
    private readonly System.Windows.Forms.Timer transition = new() { Interval = 15 };
    private long transitionStart;
    private readonly List<PinnedImage> pins = [];

    private void AnimateReveal()
    {
        if (!SystemInformation.IsMenuAnimationEnabled || SystemInformation.HighContrast || !Visible) return;
        transitionStart = Environment.TickCount64;
        Opacity = .78;
        transition.Start();
    }

    private void RestoreToMonitor()
    {
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        expandedLocation = PanelDocking.Anchor(expandedLocation, ExpandedSize, area, dockEdge);
        Location = PanelDocking.Anchor(Location, Size, area, dockEdge);
    }

    private void PlaceEditor(Rectangle region)
    {
        if (editor is null || region.IsEmpty) return;
        var work = Screen.FromRectangle(region).WorkingArea;
        if (editor.Visible && Screen.FromControl(editor).WorkingArea == work) return;
        bool maximize = editor.WindowState == FormWindowState.Maximized;
        if (maximize && Screen.FromControl(editor).WorkingArea == work) return;
        if (editor.WindowState != FormWindowState.Normal) editor.WindowState = FormWindowState.Normal;
        editor.StartPosition = FormStartPosition.Manual;
        editor.Size = new Size(Math.Min(editor.Width, work.Width), Math.Min(editor.Height, work.Height));
        editor.Location = new Point(work.X + Math.Max(0, work.Width - editor.Width) / 2, work.Y + Math.Max(0, work.Height - editor.Height) / 2);
        if (maximize) editor.WindowState = FormWindowState.Maximized;
    }

    private ToolStripMenuItem HistoryMenu()
    {
        var menu = new ToolStripMenuItem($"本次截图记录 ({history.Items.Count})");
        foreach (var item in history.Items)
        {
            var image = item.Image;
            var text = $"{item.Time:HH:mm:ss}   {image.Width} × {image.Height}";
            menu.DropDownItems.Add(text, null, (_, _) => OpenImage(image));
        }
        if (history.Items.Count != 0)
        {
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add("清空本次记录", null, (_, _) => history.Dispose());
        }
        menu.DropDownItems.Add(new ToolStripMenuItem("仅在内存保留，最多 8 张") { Enabled = false });
        return menu;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int length);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private async Task HideForCaptureAsync(bool hidePanel, bool hideEditor)
    {
        var disabled = new List<IntPtr>();
        bool fallback = false;
        void HideWindow(Form window)
        {
            int off = 1;
            if (DwmSetWindowAttribute(window.Handle, 3, ref off, sizeof(int)) == 0) disabled.Add(window.Handle);
            else fallback = true;
            window.Hide();
        }
        try
        {
            if (hidePanel && Visible) HideWindow(this);
            if (hideEditor) HideWindow(editor!);
            if (settings.DelaySeconds > 0) await Task.Delay(settings.DelaySeconds * 1000);
            else if (fallback) await Task.Delay(250);
            else await Task.Yield();
            if (DwmFlush() != 0) await Task.Delay(200);
        }
        finally
        {
            int on = 0;
            foreach (var handle in disabled) DwmSetWindowAttribute(handle, 3, ref on, sizeof(int));
        }
    }

    private async Task RouteImageAsync(Bitmap image, CaptureAction action)
    {
        if (settings.RememberCaptures && !history.Remember(image))
            Notify("本张截图超过历史记录的内存限制，仍可编辑或保存。");
        if (action == CaptureAction.Pin)
        {
            var pin = new PinnedImage(image, CaptureEngine.LastRegion);
            pins.Add(pin);
            pin.FormClosed += (_, _) => pins.Remove(pin);
            pin.Show();
            return;
        }
        if (action == CaptureAction.Ocr) { await LocalOcr.ShowAsync(image); return; }
        var destination = action switch
        {
            CaptureAction.Copy => OutputTarget.Clipboard,
            CaptureAction.Save => OutputTarget.File,
            CaptureAction.Edit => OutputTarget.Editor,
            _ => settings.Output
        };
        bool copy = destination is OutputTarget.Clipboard or OutputTarget.EditorAndClipboard ||
            (action == CaptureAction.Default && settings.CopyAfterCapture);
        bool copied = false;
        Exception? clipboardFailure = null;
        if (copy)
        {
            try { Clipboard.SetImage(image); copied = true; }
            catch (Exception error) { clipboardFailure = error; }
        }
        bool editing = false;
        try
        {
            switch (destination)
            {
                case OutputTarget.Editor:
                case OutputTarget.EditorAndClipboard:
                    OpenImage(image, captured: true);
                    editing = true;
                    if (action == CaptureAction.Edit) editor!.BeginAnnotation();
                    break;
                case OutputTarget.Clipboard:
                    if (copied) Notify($"已复制 · {image.Width} × {image.Height}");
                    break;
                case OutputTarget.AutoSave:
                    string path = await Task.Run(() => AutoSave(image));
                    Notify("已保存：" + path);
                    break;
                case OutputTarget.File:
                    using (var dialog = new SaveFileDialog
                    {
                        Title = "保存截图", Filter = "PNG 图像|*.png|JPEG 图像|*.jpg|BMP 图像|*.bmp|GIF 图像|*.gif|TIFF 图像|*.tiff",
                        FileName = DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".png", AddExtension = true
                    })
                    {
                        if (dialog.ShowDialog() == DialogResult.OK)
                        {
                            string file = dialog.FileName;
                            await Task.Run(() => SaveBitmap(image, file));
                        }
                        else if (!copied) { OpenImage(image, captured: true); editing = true; }
                    }
                    break;
                case OutputTarget.Printer:
                    PrintImage(image);
                    break;
            }
        }
        catch (Exception ex)
        {
            if (!editing) { OpenImage(image, captured: true); editing = true; }
            MessageBox.Show(editor, ex.Message + "\n截图已保留在编辑器，可重新保存。", "输出未完成");
        }
        if (clipboardFailure != null)
        {
            if (!editing) OpenImage(image, captured: true);
            Notify("剪贴板暂不可用，已保留在编辑器。请用 Ctrl+C 重试。", ToolTipIcon.Warning);
        }
    }

    private static void PrintImage(Bitmap image)
    {
        using var document = new System.Drawing.Printing.PrintDocument();
        using var print = new PrintDialog { Document = document, UseEXDialog = true };
        document.PrintPage += (_, e) =>
        {
            float scale = Math.Min(e.MarginBounds.Width / (float)image.Width, e.MarginBounds.Height / (float)image.Height);
            e.Graphics!.DrawImage(image, e.MarginBounds.Left, e.MarginBounds.Top, image.Width * scale, image.Height * scale);
        };
        if (print.ShowDialog() == DialogResult.OK) document.Print();
    }
}
