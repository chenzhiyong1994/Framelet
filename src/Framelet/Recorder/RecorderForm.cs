using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Framelet;

public sealed partial class RecorderForm : Form
{
    private readonly RadioButton fullScreen = new() { Text = "全屏", Checked = true, AutoSize = true };
    private readonly RadioButton region = new() { Text = "矩形区域", AutoSize = true };
    private readonly Button selectArea = new() { Text = "选择区域…", Width = 100 };
    private readonly Button selectScreen = new() { Text = "选择屏幕…", Width = 100 };
    private readonly Label areaLabel = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly NumericUpDown frameRate = new() { Minimum = 1, Maximum = 60, Value = 15, Width = 58 };
    private readonly CheckBox includeCursor = new() { Text = "录制鼠标指针", Checked = true, AutoSize = true };
    private readonly CheckBox minimize = new() { Text = "开始时最小化录像机", Checked = true, AutoSize = true };
    private readonly ComboBox audioDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button extensionButton = new() { Text = "扩展录音…", Width = 120 };
    private readonly Button levelCheck = new() { Name = "TestAudioLevel", Enabled = false };
    private readonly ProgressBar levelMeter = new() { Maximum = 100, AccessibleName = "所选声音的实时峰值" };
    private readonly Label levelStatus = RecorderFieldLabel("不采集声音");
    private readonly FlowLayoutPanel savedActions = new() { Name = "SavedRecordingActions", AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Dock = DockStyle.Fill, Visible = false };
    private CancellationTokenSource? levelCheckCancellation;
    private readonly Button startButton = new() { Text = "●  录制", Width = 104, Height = 30 };
    private readonly Button pauseButton = new() { Text = "Ⅱ  暂停", Enabled = false, Width = 104, Height = 30 };
    private readonly Button stopButton = new() { Text = "■  结束", Enabled = false, Width = 104, Height = 30 };
    private readonly Button discardButton = new() { Text = "放弃录像", Enabled = false };
    private readonly Button closeButton = new() { Text = "关闭", Width = 74, Height = 30 };
    private readonly Button editButton = new() { Text = "扩展剪辑…", Width = 110, Height = 28 };
    private readonly Label status = new() { Text = "就绪 · 可直接录制", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label elapsed = new() { Text = "00:00:00", TextAlign = ContentAlignment.MiddleRight };
    private readonly Label hints = new() { Text = "保存为 MP4。Ctrl+F10 暂停/继续，Ctrl+F11 结束。", AutoSize = false };
    private readonly GroupBox captureGroup = new();
    private readonly GroupBox optionsGroup = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    private readonly ToolTip toolTip = new();
    private RecordingControlBar? controlBar;
    private RecordingBoundary? boundary;
    private Rectangle? selectedBounds;
    private Rectangle? selectedScreenBounds;
    private ScreenRecordingSession? session;
    private string? lastSavedVideo;
    private RecorderPreferences preferences;
    private bool busy;
    private bool checkingEngine;
    private bool selectingRegion;
    private string? resolvedEngine;
    private bool canClose;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<bool, RecordingFinishChoice>? FinishPromptOverride { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<bool, string?>? SavePathOverride { get; set; }
    private bool hotkeyPause;
    private bool hotkeyStop;
    private const int PauseHotkeyId = 0x7901, StopHotkeyId = 0x7902;
    private const int WmHotkey = 0x0312;

    public RecorderForm() : this(null) { }

    public RecorderForm(Rectangle? initialBounds)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        BrandTheme.Apply(this);
        preferences = RecorderPreferences.Load();
        frameRate.Value = Math.Clamp(preferences.FramesPerSecond, 1, 60);
        includeCursor.Checked = preferences.IncludeCursor;
        minimize.Checked = preferences.MinimizeOnStart;
        selectedBounds = initialBounds;
        if (initialBounds is not null) region.Checked = true;

        BuildRecorderLayout();
        fullScreen.CheckedChanged += (_, _) => { if (fullScreen.Checked) region.Checked = false; RefreshArea(); };
        region.CheckedChanged += (_, _) => { if (region.Checked) fullScreen.Checked = false; RefreshArea(); };
        fullScreen.Checked = !region.Checked;
        selectArea.Click += async (_, _) => await SelectRegionAsync();
        selectScreen.Click += async (_, _) => await SelectRegionAsync(chooseScreen: true);
        extensionButton.Click += async (_, _) => await ConfigureAudioAsync();
        audioDevice.SelectedIndexChanged += (_, _) => RefreshReadyStatus();
        levelCheck.Click += async (_, _) => await CheckAudioLevelAsync();
        startButton.Click += async (_, _) => await StartRecordingAsync();
        pauseButton.Click += async (_, _) => await TogglePauseAsync();
        stopButton.Click += async (_, _) => await FinishRecordingAsync();
        discardButton.Click += async (_, _) => await DiscardRecordingAsync();
        closeButton.Click += (_, _) => Close();
        editButton.Click += (_, _) =>
        {
            using var editor = new VideoTrimForm(lastSavedVideo, preferences);
            editor.ShowDialog(this);
        };
        timer.Tick += async (_, _) => await OnTimerAsync();
        FormClosing += OnClosing;
        RefreshArea();
        RefreshReadyStatus();
        SetButtons();
        ResumeLayout(true);
        Size = GetPreferredSize(Size.Empty);
    }

    private void RefreshArea()
    {
        var bounds = region.Checked ? selectedBounds : selectedScreenBounds;
        areaLabel.Text = bounds is { } rectangle
            ? $"{DescribeArea(rectangle, region.Checked)} · {rectangle.Width} × {rectangle.Height} 像素  ({rectangle.X}, {rectangle.Y})"
            : region.Checked ? "点击「选择区域」或开始后拖动框选。"
                : $"检测到 {Screen.AllScreens.Length} 台显示器，开始时点选要录制的屏幕。";
        selectArea.Enabled = region.Checked;
        selectScreen.Enabled = fullScreen.Checked;
    }

    private static string DescribeArea(Rectangle bounds, bool region)
    {
        var screens = Screen.AllScreens;
        if (region && screens.Count(screen => screen.Bounds.IntersectsWith(bounds)) > 1) return "跨屏区域";
        var screen = Array.FindIndex(screens, display => display.Bounds.IntersectsWith(bounds));
        if (screen < 0) return "区域不在当前屏幕内";
        var name = screens[screen].DeviceName.Split('\\').Last();
        var number = name.StartsWith("DISPLAY", StringComparison.OrdinalIgnoreCase) && name.Length > 7 ? name[7..] : (screen + 1).ToString();
        return $"屏幕 {number}{(screens[screen].Primary ? "（主屏）" : "")}{(region ? "局部" : "全屏")}";
    }

    private async Task SelectRegionAsync(bool chooseScreen = false)
    {
        if (busy || checkingEngine || selectingRegion || levelCheckCancellation != null || IsDisposed || Disposing) return;
        selectingRegion = true;
        SetButtons();
        Exception? failure = null;
        var disableTransitions = 1;
        bool transitionsDisabled = false;
        try
        {
            // Do not photograph the recorder's DWM fade-out animation in the frozen selection preview.
            transitionsDisabled = DwmSetWindowAttribute(Handle, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */,
                ref disableTransitions, sizeof(int)) == 0;
            Hide();
            await Task.Delay(transitionsDisabled ? 80 : 350);
            if (IsDisposed || Disposing) return;
            DwmFlush();
            if (chooseScreen)
            {
                if (CaptureEngine.SelectScreenBounds() is { } screenBounds)
                {
                    selectedScreenBounds = screenBounds;
                    fullScreen.Checked = true;
                }
            }
            else
            {
                using var picker = new RecordingRegionPicker();
                if (picker.ShowDialog() == DialogResult.OK)
                {
                    if (IsDisposed || Disposing) return;
                    selectedBounds = picker.SelectedBounds;
                    region.Checked = true;
                }
            }
        }
        catch (Exception ex) { failure = ex; }
        finally
        {
            selectingRegion = false;
            if (!IsDisposed && !Disposing)
            {
                if (transitionsDisabled)
                {
                    disableTransitions = 0;
                    DwmSetWindowAttribute(Handle, 3, ref disableTransitions, sizeof(int));
                }
                Show(); Activate(); RefreshArea(); SetButtons();
            }
        }
        if (failure is not null && !IsDisposed && !Disposing)
            MessageBox.Show(this, "无法选择录像区域：\n" + failure.Message, "选择录像区域", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void RefreshReadyStatus()
    {
        if (busy || checkingEngine || session?.State is RecordingState.Recording or RecordingState.Paused or RecordingState.Saving) return;
        var withAudio = audioDevice.SelectedIndex > 0;
        status.Text = withAudio ? "就绪 · 将使用所选声音设备" : "就绪 · 无声 MP4";
        levelCheck.Enabled = withAudio && resolvedEngine != null;
        levelMeter.Value = 0;
        levelStatus.Text = withAudio ? "点击试音查看电平" : "不采集声音";
        audioDevice.DropDownWidth = Math.Min(Screen.FromControl(this).WorkingArea.Width,
            Math.Max(audioDevice.Width, TextRenderer.MeasureText(audioDevice.SelectedItem?.ToString(), audioDevice.Font).Width + 36));
        toolTip.SetToolTip(audioDevice, withAudio ? audioDevice.SelectedItem?.ToString() : "无声录屏。通过录音设置查找麦克风等声音设备。");
        toolTip.SetToolTip(status, withAudio ? "声音设备：" + audioDevice.SelectedItem : "录制无声 MP4 视频，无需配置额外工具。");
        hints.Text = "Ctrl+F10 暂停/继续  ·  Ctrl+F11 结束  ·  保存为 " + (withAudio ? "MP4 / WMV" : "MP4");
    }

    private async Task CheckAudioLevelAsync()
    {
        if (levelCheckCancellation != null) { levelCheckCancellation.Cancel(); return; }
        if (busy || checkingEngine || selectingRegion || !optionsGroup.Enabled || resolvedEngine == null ||
            audioDevice.SelectedIndex <= 0 || audioDevice.SelectedItem is not string source) return;
        using var stop = new CancellationTokenSource();
        levelCheckCancellation = stop;
        SetButtons();
        levelCheck.Text = "停止试音";
        levelStatus.Text = "准备试音…";
        levelMeter.Value = 0;
        try
        {
            var progress = new Progress<int>(db =>
            {
                if (IsDisposed || levelCheckCancellation != stop || stop.IsCancellationRequested) return;
                levelMeter.Value = Math.Clamp((db + 60) * 100 / 60, 0, 100);
                levelStatus.Text = db <= -60 ? "试音中 · 很轻" : $"试音中 · {db} dB";
            });
            var peak = await AudioLevelProbe.MeasureAsync(resolvedEngine, source, progress, stop.Token);
            if (!IsDisposed) levelStatus.Text = peak <= -60 ? "未检测到明显声音" : $"峰值 {peak} dB";
        }
        catch (OperationCanceledException) { if (!IsDisposed) levelStatus.Text = "已停止试音"; }
        catch (Exception ex)
        {
            if (IsDisposed || stop.IsCancellationRequested) return;
            levelStatus.Text = "试音未完成";
            MessageBox.Show(this, ex.Message, "试音未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            levelCheckCancellation = null;
            if (!IsDisposed)
            {
                levelMeter.Value = 0;
                levelCheck.Text = "试音 5 秒";
                SetButtons();
            }
        }
    }

    private async Task ConfigureAudioAsync()
    {
        if (checkingEngine) return;
        checkingEngine = true;
        SetButtons();
        try
        {
            using var dialog = new RecordingEngineForm(preferences);
            dialog.ShowDialog(this);
            if (!dialog.EngineReady || dialog.ResolvedEnginePath is null) return;
            resolvedEngine = dialog.ResolvedEnginePath;
            var previous = audioDevice.SelectedItem?.ToString();
            status.Text = "正在查找声音设备…";
            var devices = await FFmpegLocator.GetAudioDevicesAsync(resolvedEngine);
            if (IsDisposed) return;
            audioDevice.Items.Clear();
            audioDevice.Items.Add("不录制声音");
            foreach (var device in devices) audioDevice.Items.Add(device);
            audioDevice.SelectedIndex = Math.Max(0, audioDevice.Items.IndexOf(previous ?? ""));
            toolTip.SetToolTip(audioDevice, devices.Count == 0
                ? "未找到可用的声音设备，仍可直接录制无声视频。"
                : "选择设备后才会采集声音。选择“不录制声音”可恢复无声录屏。");
            if (devices.Count == 0)
                MessageBox.Show(this, "未找到可用的声音设备。你仍然可以直接录制无声视频。", "扩展录音", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            resolvedEngine = null;
            MessageBox.Show(this, "声音设备未准备好。选择“不录制声音”仍可直接录屏。\n\n" + ex.Message,
                "扩展录音", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            checkingEngine = false;
            if (!IsDisposed) { SetButtons(); RefreshReadyStatus(); }
        }
    }

    private async Task StartRecordingAsync()
    {
        if (busy || checkingEngine || selectingRegion || levelCheckCancellation != null || IsDisposed || Disposing) return;
        if (region.Checked && selectedBounds is null)
        {
            await SelectRegionAsync();
            if (selectedBounds is null || IsDisposed || Disposing) return;
        }
        if (fullScreen.Checked && (selectedScreenBounds is null || !Screen.AllScreens.Any(screen => screen.Bounds == selectedScreenBounds)))
        {
            selectedScreenBounds = null;
            await SelectRegionAsync(chooseScreen: true);
            if (selectedScreenBounds is null || IsDisposed || Disposing) return;
        }
        busy = true;
        SetButtons();
        try
        {
            if (session is not null) await session.DisposeAsync();
            session = null;
            var selectedAudio = audioDevice.SelectedIndex > 0 ? audioDevice.SelectedItem?.ToString() : null;
            if (selectedAudio is not null)
                resolvedEngine = await FFmpegLocator.CheckAvailableAsync(preferences.FFmpegPath);
            var bounds = region.Checked ? selectedBounds!.Value : selectedScreenBounds!.Value;
            preferences.FramesPerSecond = (int)frameRate.Value;
            preferences.IncludeCursor = includeCursor.Checked;
            preferences.MinimizeOnStart = minimize.Checked;
            preferences.Save();
            Hide();
            using (var countdown = new RecordingCountdown(bounds, (int)frameRate.Value, includeCursor.Checked, selectedAudio is not null,
                DescribeArea(bounds, region.Checked), selectedAudio))
            {
                if (countdown.ShowDialog() != DialogResult.OK)
                {
                    ShowSettings();
                    return;
                }
            }
            // Wait for the countdown's closing animation before taking the first frame.
            await Task.Delay(250);
            DwmFlush();
            RecordingOverlayProtection.Exclude(this);
            session = new ScreenRecordingSession(new RecordingOptions(bounds, (int)frameRate.Value,
                includeCursor.Checked, selectedAudio, selectedAudio is null ? null : resolvedEngine));
            status.Text = "正在准备录像…";
            RegisterRecordingHotkeys();
            ShowRecordingOverlays(bounds);
            await session.StartAsync();
            status.Text = "●  正在录像";
            timer.Start();
            if (!minimize.Checked) ShowSettings();
        }
        catch (Exception ex) { await ReportFailureAsync(ex); }
        finally { busy = false; SetButtons(); }
    }

    private async Task TogglePauseAsync()
    {
        if (busy || session is null) return;
        busy = true;
        SetButtons();
        try
        {
            if (session.State == RecordingState.Recording)
            {
                status.Text = "正在暂停…";
                await session.PauseAsync();
                RestoreOverlayCapture();
                status.Text = "Ⅱ  已暂停";
            }
            else if (session.State == RecordingState.Paused && session.CanResume)
            {
                status.Text = "正在继续…";
                ProtectOverlayCapture();
                await session.ResumeAsync();
                status.Text = "●  正在录像";
                timer.Start();
            }
        }
        catch (Exception ex) { await ReportFailureAsync(ex); }
        finally { busy = false; SetButtons(); }
    }

    internal async Task FinishRecordingAsync(bool closeAfter = false)
    {
        if (busy || session is null || session.State is not (RecordingState.Recording or RecordingState.Paused)) return;
        bool saving = false;
        busy = true;
        SetButtons();
        try
        {
            if (session.State == RecordingState.Recording) await session.PauseAsync();
            RestoreOverlayCapture();
            UpdateRecordingOverlays();
            controlBar?.Hide();
            boundary?.Hide();
            ShowSettings();
            status.Text = "Ⅱ  已暂停 · 可保存、放弃或返回录制";
            var choice = FinishPromptOverride?.Invoke(closeAfter) ?? RecordingFinishDialog.Ask(this, closeAfter);
            if (choice == RecordingFinishChoice.Cancel) return;
            if (choice == RecordingFinishChoice.Discard)
            {
                await DiscardSessionAsync();
                if (closeAfter) { canClose = true; Close(); }
                return;
            }
            status.Text = "Ⅱ  已暂停 · 请选择保存位置";
            string? outputPath = SavePathOverride is { } pickPath ? pickPath(session.UsesNativeBackend) : SelectRecordingPath();
            if (outputPath is null)
            {
                status.Text = session.CanResume
                    ? "Ⅱ  已暂停 · 可继续、放弃录像，或再次选择保存"
                    : "录像已保留 · 可放弃录像，或再次选择保存";
                return;
            }
            status.Text = "正在保存视频，请稍候…";
            UnregisterRecordingHotkeys();
            saving = true;
            var output = await session.FinishAsync(outputPath);
            lastSavedVideo = output;
            preferences.LastDirectory = Path.GetDirectoryName(output);
            preferences.Save();
            timer.Stop();
            CloseRecordingOverlays();
            status.Text = "已保存：" + Path.GetFileName(output);
            toolTip.SetToolTip(status, output);
            if (closeAfter)
            {
                await session.DisposeAsync();
                session = null;
                canClose = true;
                Close();
            }
            else ShowSavedActions(output);
        }
        catch (Exception ex) { await ReportFailureAsync(ex, retrySaving: saving); }
        finally
        {
            busy = false;
            if (!IsDisposed && session?.State == RecordingState.Paused && controlBar is not null)
            {
                boundary?.Show();
                controlBar.Show();
                controlBar.Activate();
            }
            SetButtons();
        }
    }

    internal void ShowSavedActions(string output)
    {
        while (savedActions.Controls.Count > 0) savedActions.Controls[0].Dispose();
        void AddAction(string text, Action action)
        {
            var button = new Button { Margin = new Padding(0, 4, 6, 4), AccessibleName = text };
            ConfigureRecorderButton(button, text);
            toolTip.SetToolTip(button, output);
            button.Click += (_, _) =>
            {
                try
                {
                    if (!File.Exists(output)) throw new FileNotFoundException("录像已移动或无法访问。\n" + output);
                    action();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
            };
            savedActions.Controls.Add(button);
        }
        AddAction("播放", () => Process.Start(new ProcessStartInfo(output) { UseShellExecute = true })?.Dispose());
        AddAction("定位文件", () => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            $"/select,\"{output}\"") { UseShellExecute = false })?.Dispose());
        AddAction("裁剪录像…", () =>
        {
            using var editor = new VideoTrimForm(output, preferences);
            editor.ShowDialog(this);
        });
        savedActions.Visible = true;
    }

    private string? SelectRecordingPath()
    {
        if (session is null) return null;
        using var dialog = new SaveFileDialog
        {
            Title = "保存录像", Filter = session.UsesNativeBackend
                ? "MP4 视频 (*.mp4)|*.mp4"
                : "MP4 视频 (*.mp4)|*.mp4|Windows Media 视频 (*.wmv)|*.wmv",
            DefaultExt = "mp4", AddExtension = true, OverwritePrompt = true,
            InitialDirectory = Directory.Exists(preferences.LastDirectory) ? preferences.LastDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            FileName = "录像_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".mp4"
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private void ShowRecordingOverlays(Rectangle bounds)
    {
        CloseRecordingOverlays();
        boundary = new RecordingBoundary(bounds);
        controlBar = new RecordingControlBar(bounds, DescribeArea(bounds, region.Checked), audioDevice.SelectedIndex > 0);
        controlBar.PauseRequested += () => _ = TogglePauseAsync();
        controlBar.SaveRequested += () => _ = FinishRecordingAsync();
        controlBar.DiscardRequested += () => _ = DiscardRecordingAsync();
        // Protect both HWNDs synchronously: Shown is queued and can run after the first capture.
        RecordingOverlayProtection.Exclude(this);
        RecordingOverlayProtection.Exclude(boundary);
        RecordingOverlayProtection.Exclude(controlBar);
        boundary.Show();
        controlBar.Show();
        DwmFlush();
    }

    private void UpdateRecordingOverlays()
    {
        if (session is null) return;
        controlBar?.UpdateState(session.State, session.RecordedTime, busy, session.CanResume, hotkeyPause, hotkeyStop);
        boundary?.UpdateState(session.State);
    }

    private void CloseRecordingOverlays()
    {
        controlBar?.Dispose();
        boundary?.Dispose();
        controlBar = null;
        boundary = null;
        RecordingOverlayProtection.Restore(this);
    }

    private void ProtectOverlayCapture()
    {
        RecordingOverlayProtection.Exclude(this);
        if (controlBar is not null) RecordingOverlayProtection.Exclude(controlBar);
        if (boundary is not null) RecordingOverlayProtection.Exclude(boundary);
        DwmFlush();
    }

    private void RestoreOverlayCapture()
    {
        RecordingOverlayProtection.Restore(this);
        if (controlBar is not null) RecordingOverlayProtection.Restore(controlBar);
        if (boundary is not null) RecordingOverlayProtection.Restore(boundary);
    }

    private void ShowSettings()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private async Task DiscardRecordingAsync()
    {
        if (busy || session?.State is not (RecordingState.Recording or RecordingState.Paused)) return;
        busy = true;
        SetButtons();
        try
        {
            if (session.State == RecordingState.Recording) await session.PauseAsync();
            RestoreOverlayCapture();
            UpdateRecordingOverlays();
            if (MessageBox.Show(controlBar ?? (IWin32Window)this, "放弃本次录像？尚未保存的画面将被删除。", "放弃录像",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                status.Text = session.CanResume ? "Ⅱ  已暂停 · 可继续录制" : "录像已保留 · 可保存或放弃";
                return;
            }
            await DiscardSessionAsync();
        }
        catch (Exception ex) { await ReportFailureAsync(ex); }
        finally { busy = false; SetButtons(); }
    }

    private async Task DiscardSessionAsync()
    {
        if (session is null) return;
        await session.DiscardAsync();
        session = null;
        timer.Stop();
        UnregisterRecordingHotkeys();
        CloseRecordingOverlays();
        ShowSettings();
        elapsed.Text = "00:00:00";
        status.Text = "已放弃本次录像 · 可以重新录制";
    }

    private async Task OnTimerAsync()
    {
        if (session is null) return;
        var duration = session.RecordedTime;
        elapsed.Text = $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
        UpdateRecordingOverlays();
        if (!busy && session.EncoderExited)
        {
            busy = true;
            try { await session.PauseAsync(); }
            catch (Exception ex) { await ReportFailureAsync(ex); }
            finally { busy = false; SetButtons(); }
        }
    }

    private async Task ReportFailureAsync(Exception exception, bool retrySaving = false)
    {
        timer.Stop();
        UnregisterRecordingHotkeys();
        ShowSettings();
        var message = exception.Message;
        if (retrySaving && session?.State == RecordingState.Paused && !session.EncoderExited)
        {
            RestoreOverlayCapture();
            status.Text = "录像已保留 · 可重新选择位置保存";
            toolTip.SetToolTip(status, "点击“结束”重新选择保存位置。\n" + exception.Message);
            RegisterRecordingHotkeys();
            if (!session.CanResume) hints.Text = "Ctrl+F11 或点击“结束”重新保存。录像已停止追加画面。";
            MessageBox.Show(this, "未能保存到所选位置，录像仍然保留。请点击“结束”重新选择位置。\n\n" + message,
                "录像尚未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        status.Text = "录像失败 · " + exception.Message.Split('\n')[0];
        CloseRecordingOverlays();
        if (session is not null)
        {
            await session.DisposeAsync();
            if (Directory.Exists(session.RecoveryDirectory) && Directory.EnumerateFiles(session.RecoveryDirectory).Any())
                message += "\n\n已保留录像片段，可用于恢复：\n" + session.RecoveryDirectory;
            session = null;
        }
        MessageBox.Show(this, message, "录像未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void SetButtons()
    {
        if (IsDisposed) return;
        var active = session?.State is RecordingState.Recording or RecordingState.Paused or RecordingState.Saving;
        bool testing = levelCheckCancellation != null;
        optionsGroup.Enabled = !busy && !checkingEngine && !selectingRegion && !active;
        captureGroup.Enabled = startButton.Enabled = editButton.Enabled = optionsGroup.Enabled && !testing;
        audioDevice.Enabled = extensionButton.Enabled = !testing;
        savedActions.Enabled = !testing;
        savedActions.Visible = !active && session?.State == RecordingState.Finished && savedActions.Controls.Count > 0;
        pauseButton.Enabled = !busy && (session?.State == RecordingState.Recording || (session?.State == RecordingState.Paused && session.CanResume));
        stopButton.Enabled = !busy && session?.State is RecordingState.Recording or RecordingState.Paused;
        discardButton.Enabled = stopButton.Enabled;
        closeButton.Enabled = !busy && !checkingEngine && !selectingRegion;
        pauseButton.Text = session?.State == RecordingState.Paused ? "▶  继续" : "Ⅱ  暂停";
        var actions = Controls.Find("RecorderSessionActions", true).FirstOrDefault();
        if (actions is not null) actions.Visible = active;
        UpdateRecordingOverlays();
    }

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        levelCheckCancellation?.Cancel();
        if (canClose) return;
        if (busy || checkingEngine || selectingRegion) { e.Cancel = true; return; }
        if (session?.State is RecordingState.Recording or RecordingState.Paused)
        {
            e.Cancel = true;
            await FinishRecordingAsync(closeAfter: true);
            return;
        }
        timer.Stop();
        UnregisterRecordingHotkeys();
        if (session is not null)
        {
            e.Cancel = true;
            await session.DisposeAsync();
            canClose = true;
            BeginInvoke(Close);
        }
    }

    private void RegisterRecordingHotkeys()
    {
        hotkeyPause = RegisterHotKey(Handle, PauseHotkeyId, 0x4002, (int)Keys.F10);
        hotkeyStop = RegisterHotKey(Handle, StopHotkeyId, 0x4002, (int)Keys.F11);
        hints.Text = hotkeyPause && hotkeyStop ? "Ctrl+F10 暂停/继续 · Ctrl+F11 结束（保存或放弃）" : "快捷键被其他程序占用；请使用录制控制条上的按钮。";
    }
    private void UnregisterRecordingHotkeys()
    {
        if (hotkeyPause) UnregisterHotKey(Handle, PauseHotkeyId);
        if (hotkeyStop) UnregisterHotKey(Handle, StopHotkeyId);
        hotkeyPause = hotkeyStop = false;
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            if (m.WParam.ToInt32() == PauseHotkeyId) _ = TogglePauseAsync();
            if (m.WParam.ToInt32() == StopHotkeyId) _ = FinishRecordingAsync();
        }
        base.WndProc(ref m);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { levelCheckCancellation?.Cancel(); timer.Dispose(); toolTip.Dispose(); CloseRecordingOverlays(); }
        base.Dispose(disposing);
    }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}

internal sealed class RecorderPreferences
{
    public string? FFmpegPath { get; set; }
    public string? LastDirectory { get; set; }
    public int FramesPerSecond { get; set; } = 15;
    public bool IncludeCursor { get; set; } = true;
    public bool MinimizeOnStart { get; set; } = true;
    private static string ConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Framelet", "recorder.json");
    public static RecorderPreferences Load()
    {
        try { return JsonSerializer.Deserialize<RecorderPreferences>(File.ReadAllText(ConfigPath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Recording is still usable if settings cannot be saved. */ }
    }
}
