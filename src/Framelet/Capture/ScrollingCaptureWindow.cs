using System.Runtime.InteropServices;

namespace Framelet;

internal sealed class ScrollingCaptureWindow : Form
{
    private readonly Func<Bitmap> capture;
    private readonly Func<string?> prepare;
    private readonly Func<string?> scroll;
    private readonly ScrollTarget? target;
    private readonly PictureBox preview;
    private readonly Button manualButton;
    private readonly Button stepButton;
    private readonly Button undoButton;
    private readonly CheckBox trimBar;
    private Rectangle movingArea;
    private Rectangle priorArea;
    private bool manual;
    private bool singleStep;
    private bool disposePending;
    private int steps = 1;
    private int lastDistance;
    internal Rectangle MovingArea => movingArea;
    internal event Action<Bitmap>? StableFrameObserved;
    private readonly Func<bool>? endEvidence;
    private readonly ScrollCaptureSession session = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Label status;
    private readonly Label shortcuts;
    private readonly Button pauseButton;
    private readonly Button finishButton;
    private readonly int sampleDelay;
    private readonly bool nativeControls;
    private readonly Point scrollPoint;
    private readonly Rectangle region;
    private Bitmap? result;
    private bool running;
    private bool pauseRequested;
    private bool finishRequested;
    private bool captureExcluded;
    private bool canShowDuringCapture;
    private readonly List<int> registeredHotkeys = [];
    protected override bool ShowWithoutActivation => true;
    internal bool IsRunning => running;
    internal int AcceptedFrames => session.FrameCount;
    internal string StatusText => status.Text;

    protected override CreateParams CreateParams
    {
        get { var parameters = base.CreateParams; parameters.ExStyle |= 0x08000000; return parameters; }
    }

    public ScrollingCaptureWindow(Rectangle region, bool includeCursor, Point? targetPoint = null, bool startManual = false)
        : this(region, ScrollTarget.FromRegion(region, targetPoint))
    {
        manual = startManual;
        if (manual) manualButton.Text = "自动 (F7)";
    }

    private ScrollingCaptureWindow(Rectangle region, ScrollTarget target)
        : this(region, () => CaptureEngine.CaptureScreen(region),
            () => target.Prepare(out var error) ? null : error,
            () => target.ScrollDown(out var error) ? null : error, 62, true, target.Position)
    {
        this.target = target;
        endEvidence = () => target.AtScrollEnd() || session.ScrollbarAtEnd;
    }

    internal ScrollingCaptureWindow(Rectangle region, Func<Bitmap> capture, Func<string?> prepare,
        Func<string?> scroll, int sampleDelay = 180, bool nativeControls = false, Point? targetPoint = null,
        Func<bool>? endEvidence = null)
    {
        this.capture = capture;
        this.endEvidence = endEvidence;
        this.region = region;
        this.prepare = prepare;
        this.scroll = scroll;
        this.sampleDelay = sampleDelay;
        this.nativeControls = nativeControls;
        scrollPoint = targetPoint ?? new Point(region.Left + region.Width / 2, region.Top + region.Height / 2);
        BrandTheme.Apply(this);
        Text = BrandTheme.Name + " · 自动滚动捕捉";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(10) };
        var summary = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        preview = new PictureBox { Size = new Size(94, 134), BackColor = BrandTheme.Canvas,
            SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "已采集长图缩略图" };
        var detail = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var screen = Screen.FromPoint(scrollPoint);
        detail.Controls.Add(new Label { Text = $"屏幕 {Array.FindIndex(Screen.AllScreens, s => s.DeviceName == screen.DeviceName) + 1}  ·  滚动点 {scrollPoint.X}, {scrollPoint.Y}",
            AutoSize = true, ForeColor = BrandTheme.AccentText });
        status = new Label { Text = "正在采集第一屏…", AutoSize = true, MinimumSize = new Size(244, 80), MaximumSize = new Size(244, 0) };
        trimBar = new CheckBox { AutoSize = true, Text = "检测到滚动条时裁去右边缘", Checked = nativeControls };
        detail.Controls.Add(status);
        detail.Controls.Add(trimBar);
        summary.Controls.AddRange([preview, detail]);
        layout.Controls.Add(summary);
        shortcuts = new Label { Text = "保持滚动点不动 · F6 采一段 · Esc 取消", AutoSize = true, MaximumSize = new Size(364, 0), ForeColor = BrandTheme.Muted };
        layout.Controls.Add(shortcuts);
        Button Command(string label, bool enabled = true, bool primary = false)
        {
            var button = new Button { Text = label, AutoSize = true, MinimumSize = new Size(108, 34), Enabled = enabled };
            BrandTheme.StyleButton(button, primary);
            return button;
        }
        pauseButton = Command("暂停 (F8)");
        finishButton = Command("完成 (F9)", false, true);
        manualButton = Command("手动 (F7)");
        stepButton = Command("采一段 (F6)");
        undoButton = Command("撤回上一段", false);
        var cancelButton = Command("取消");
        cancelButton.DialogResult = DialogResult.Cancel;
        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modes.Controls.AddRange([manualButton, stepButton, undoButton]);
        layout.Controls.Add(modes);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        actions.Controls.AddRange([pauseButton, finishButton, cancelButton]);
        layout.Controls.Add(actions);
        manualButton.Click += (_, _) => SetManual(!manual);
        stepButton.Click += (_, _) => SetManual(true, true);
        undoButton.Click += (_, _) => UndoSegment();
        Controls.Add(layout);
        CancelButton = cancelButton;
        pauseButton.Click += (_, _) => TogglePause();
        finishButton.Click += (_, _) => RequestFinish();
        Shown += (_, _) =>
        {
            var area = Screen.FromPoint(scrollPoint).WorkingArea;
            Point[] positions = [new(area.Right - Width, area.Top), new(area.Left, area.Top),
                new(area.Right - Width, area.Bottom - Height), new(area.Left, area.Bottom - Height)];
            Location = positions.OrderBy(point => new Rectangle(point, Size).Contains(scrollPoint))
                .ThenBy(point => IntersectionArea(new Rectangle(point, Size), region)).First();
        };
    }

    private static long IntersectionArea(Rectangle first, Rectangle second)
    {
        var intersection = Rectangle.Intersect(first, second);
        return (long)intersection.Width * intersection.Height;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (nativeControls)
        {
            RegisterShortcut(1804, Keys.F7);
            RegisterShortcut(1805, Keys.F6);
            RegisterShortcut(1801, Keys.F8);
            RegisterShortcut(1802, Keys.F9);
            RegisterShortcut(1803, Keys.Escape);
            captureExcluded = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
                && SetWindowDisplayAffinity(Handle, 0x11)
                && GetWindowDisplayAffinity(Handle, out uint affinity) && affinity == 0x11;
        }
        canShowDuringCapture = (captureExcluded || !Bounds.IntersectsWith(region)) && !Bounds.Contains(scrollPoint);
        BeginInvoke(StartCapture);
    }

    private void RegisterShortcut(int id, Keys key)
    {
        if (RegisterHotKey(Handle, id, 0x4000, (uint)key)) registeredHotkeys.Add(id);
        else shortcuts.Text += $"\n{key} 被占用，请使用窗口按钮。";
    }

    internal void SetManual(bool value, bool once = false)
    {
        manual = value;
        singleStep = once;
        manualButton.Text = manual ? "自动 (F7)" : "手动 (F7)";
        if (!running) StartCapture();
        else status.Text = manual ? "已停发滚轮。请在原区域慢慢向下滚动。" : "继续自动采集…";
    }

    private void UndoSegment()
    {
        if (running || !session.UndoLast()) return;
        movingArea = priorArea;
        UpdateProgress();
        status.Text = ProgressText() + "\n已撤回。请滚回预览末段，再按 F6 采一段。";
        undoButton.Enabled = session.CanUndo;
    }

    internal void TogglePause()
    {
        if (running)
        {
            pauseRequested = true;
            pauseButton.Enabled = false;
            status.Text = "正在保存当前画面，随后暂停…";
        }
        else StartCapture();
    }

    private async void StartCapture()
    {
        if (running || lifetime.IsCancellationRequested) return;
        running = true;
        pauseRequested = false;
        finishRequested = false;
        undoButton.Enabled = false;
        steps = 1;
        lastDistance = 0;
        pauseButton.Text = "暂停 (F8)";
        pauseButton.Enabled = true;
        try
        {
            Opacity = 0;
            await Task.Delay(sampleDelay, lifetime.Token);
            if (nativeControls)
            {
                while (Control.MouseButtons != MouseButtons.None || Control.ModifierKeys != Keys.None)
                    await Task.Delay(50, lifetime.Token);
            }
            string? error = manual && session.FrameCount > 0 ? null : prepare();
            if (error != null) { status.Text = error; return; }
            if (canShowDuringCapture) Opacity = 1;
            using (var initial = await CaptureStableFrame())
            {
                var match = await AppendChecked(initial);
                if (match.Status is ScrollMatchStatus.Unmatched or ScrollMatchStatus.Upward)
                {
                    status.Text = ProgressText() + "\n" + (paneError ?? "与暂停前不连续。请滚回最后一段，按 F6 重新对齐。");
                    return;
                }
            }
            UpdateProgress();
            if (singleStep) { singleStep = false; status.Text = ProgressText() + "\n已暂停。滚动后再按 F6，可逐段采集。"; return; }
            int unchanged = 0;
            while (!lifetime.IsCancellationRequested)
            {
                if (nativeControls && !canShowDuringCapture) await Task.Delay(280, lifetime.Token);
                if (finishRequested) { Complete(); return; }
                if (pauseRequested) { status.Text = ProgressText() + "\n已暂停，可继续或完成。"; return; }
                if (!manual)
                {
                    // After the first unchanged native frame, recheck passively: another
                    // wheel event at the end of an inner pane might move its parent.
                    if (endEvidence == null || (unchanged == 0 && !endEvidence()))
                    {
                        error = target == null ? scroll() : target.ScrollDown(out var warning, steps) ? null : warning;
                        if (error != null) { status.Text = ProgressText() + "\n" + error; return; }
                    }
                    else if (nativeControls) await Task.Delay(unchanged * 240, lifetime.Token);
                }
                using var next = await CaptureStableFrame();
                var match = await AppendChecked(next);
                if (match.Status == ScrollMatchStatus.Matched)
                {
                    unchanged = 0;
                    int body = region.Height - match.FixedTop - match.FixedBottom;
                    // Calibrate in single detents. Keep a large overlap on short panes.
                    int unit = Math.Max(1, match.VerticalShift / steps);
                    steps = lastDistance > 0 && Math.Abs(lastDistance - unit) <= Math.Max(2, unit / 10)
                        ? Math.Clamp(body / (3 * unit), 1, 3) : 1;
                    lastDistance = unit;
                    UpdateProgress();
                }
                else if (match.Status == ScrollMatchStatus.Duplicate)
                {
                    if (!manual && ++unchanged >= 3)
                    {
                        if (session.FrameCount > 1)
                        {
                            if (endEvidence != null && !endEvidence() && !finishRequested)
                            {
                                status.Text = ProgressText() + "\n未发现新内容，底部尚未确认。加载后按 F8 继续，或 F9 完成。";
                                return;
                            }
                            Complete(); return;
                        }
                        status.Text = "目标没有响应滚动，或已在底部。\n请确认滚动点在正文内，或按 F7 手动滚动。";
                        return;
                    }
                }
                else
                {
                    status.Text = ProgressText() + "\n" + (paneError ?? (match.Status == ScrollMatchStatus.Upward
                        ? "检测到向上滚动。请滚回预览末段，按 F6 重新对齐。"
                        : "无法可靠对齐。请滚回预览末段，按 F6 重新对齐，或 F9 完成。"));
                    return;
                }
                if (singleStep) { singleStep = false; status.Text = ProgressText() + "\n已暂停。滚动后再按 F6，可逐段采集。"; return; }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!IsDisposed) status.Text = ProgressText() + "\n" + error.Message; }
        finally
        {
            running = false;
            if (disposePending) session.Dispose();
            if (!IsDisposed && !lifetime.IsCancellationRequested)
            {
                Opacity = 1;
                pauseButton.Text = "继续 (F8)";
                pauseButton.Enabled = true;
                finishButton.Enabled = session.FrameCount > 0;
                undoButton.Enabled = session.CanUndo;
                singleStep = false;
            }
        }
    }

    private string? paneError;

    private async Task<ScrollFrameMatch> AppendChecked(Bitmap current)
    {
        paneError = null;
        if (target != null && !target.ValidateReady(out var error, manual: true)) throw new InvalidOperationException(error);
        StableFrameObserved?.Invoke(current);
        var anchor = new Point(scrollPoint.X - region.Left, scrollPoint.Y - region.Top);
        var prior = movingArea;
        var token = lifetime.Token;
        Rectangle candidate = Rectangle.Empty;
        var result = await Task.Run(() => session.Append(current, match =>
        {
            candidate = ScrollMotion.Measure(session.LastFrame!, current, match);
            return ScrollMotion.IsSamePane(prior, candidate, anchor, current.Size);
        }), token);
        token.ThrowIfCancellationRequested();
        if (result.Status == ScrollMatchStatus.Unmatched && !candidate.IsEmpty)
            paneError = "移动区域偏离滚动点，已停在上一次成功的位置。请检查所选栏或按 F7 手动接管。";
        if (result.Status == ScrollMatchStatus.Matched && !candidate.IsEmpty)
        {
            priorArea = movingArea;
            movingArea = candidate;
        }
        return result;
    }

    private async Task<Bitmap> CaptureStableFrame()
    {
        if (!canShowDuringCapture) Opacity = 0;
        await Task.Delay(sampleDelay * 2, lifetime.Token);
        Bitmap? previous = null;
        try
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                await Task.Delay(sampleDelay, lifetime.Token);
                if (target != null && !target.ValidateReady(out var error, manual: true)) throw new InvalidOperationException(error);
                var current = capture();
                try
                {
                    if (previous != null && await Task.Run(() => ImageStitcher.AreEquivalent(previous, current), lifetime.Token)) return current;
                }
                catch { current.Dispose(); throw; }
                previous?.Dispose();
                previous = current;
            }
            throw new InvalidOperationException("画面持续变化，已暂停。请停止动画或等待内容加载后继续。");
        }
        finally
        {
            previous?.Dispose();
            if (!canShowDuringCapture && !IsDisposed && !lifetime.IsCancellationRequested) Opacity = 1;
        }
    }

    private string ProgressText() => $"已采集 {session.FrameCount} 屏 · {session.Width} × {session.Height}";
    private void UpdateProgress()
    {
        var old = preview.Image;
        var image = session.CreatePreview(preview.Width, preview.Height);
        // Project the latest viewport onto the thumbnail only. The result stays clean.
        float sx = (float)image.Width / session.Width, sy = (float)image.Height / session.Height;
        int top = session.Height - region.Height;
        using (var g = Graphics.FromImage(image))
        {
            if (!movingArea.IsEmpty)
            {
                using var outline = new Pen(BrandTheme.Mint, 2);
                g.DrawRectangle(outline, movingArea.X * sx, (top + movingArea.Y) * sy,
                    Math.Max(1, movingArea.Width * sx - 1), Math.Max(1, movingArea.Height * sy - 1));
            }
            float x = (scrollPoint.X - region.X) * sx, y = (top + scrollPoint.Y - region.Y) * sy;
            using var mark = new SolidBrush(BrandTheme.Blue);
            g.FillEllipse(Brushes.White, x - 4, y - 4, 8, 8);
            g.FillEllipse(mark, x - 3, y - 3, 6, 6);
        }
        preview.Image = image;
        old?.Dispose();
        string area = movingArea.IsEmpty ? "蓝点为滚动位置，等待正文移动" : $"绿框为移动区域 {movingArea.Width} × {movingArea.Height}";
        status.Text = ProgressText() + "\n" + area + "\n" + (manual ? "手动 · 请慢慢向下滚动" : "自动 · F7 手动接管");
        trimBar.Text = session.SuggestedRightTrim > 0
            ? $"裁去右侧滚动条 {session.SuggestedRightTrim} px" : "检测到滚动条时裁去右边缘";
        finishButton.Enabled = true;
    }

    internal void RequestFinish()
    {
        if (running) { finishRequested = true; status.Text = "正在采集最后一屏…"; }
        else if (session.FrameCount > 0) Complete();
    }

    private void Complete()
    {
        int trim = trimBar.Checked ? session.SuggestedRightTrim : 0;
        result = session.ToBitmap(trim);
        DialogResult = DialogResult.OK;
        Close();
    }

    public Bitmap? TakeResult()
    {
        var bitmap = result;
        result = null;
        return bitmap;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021) { message.Result = (IntPtr)3; return; }
        if (message.Msg == 0x0312)
        {
            if (message.WParam.ToInt32() == 1804) SetManual(!manual);
            else if (message.WParam.ToInt32() == 1805) SetManual(true, true);
            else if (message.WParam.ToInt32() == 1801) TogglePause();
            else if (message.WParam.ToInt32() == 1802) RequestFinish();
            else if (message.WParam.ToInt32() == 1803) { DialogResult = DialogResult.Cancel; Close(); }
        }
        base.WndProc(ref message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        lifetime.Cancel();
        base.OnFormClosing(e);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        foreach (int hotkey in registeredHotkeys) UnregisterHotKey(Handle, hotkey);
        registeredHotkeys.Clear();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lifetime.Cancel();
            target?.Dispose();
            if (running) disposePending = true;
            else session.Dispose();
            preview.Image?.Dispose();
            result?.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr handle, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr handle, out uint affinity);
}
