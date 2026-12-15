using System.Text.Json;

namespace Framelet;

internal static class AppSelfTests
{
    public static int Run(string[] args)
    {
        int outputIndex = Array.IndexOf(args, "--output");
        string output = Path.GetFullPath(outputIndex >= 0 && outputIndex + 1 < args.Length ? args[outputIndex + 1] : Path.Combine(Environment.CurrentDirectory, "artifacts", "self-tests"));
        Directory.CreateDirectory(output);
        var results = new List<string>();
        try
        {
            results.AddRange(EditorSelfTests.Run(Path.Combine(output, "editor")));
            if (results.Any(result => result.StartsWith("FAIL", StringComparison.Ordinal))) throw new InvalidOperationException("Editor behavior checks failed; see individual results above.");
            ToolbarChecks(results);
            SettingsRoundTrip(output, results);
            PanelDockingChecks(results);
            QuickActionChecks(results);
            if (args.Contains("--with-ocr")) OcrCheck(results);
            results.AddRange(FFmpegDiscoveryChecks.Run(output));
            TestFileFormats(output, results);
            results.AddRange(Task.Run(() => NativeRecordingChecks.RunAsync(Path.Combine(output, "native-recording"))).GetAwaiter().GetResult());
            results.AddRange(Task.Run(RecordingInteractionSelfTests.RunAsync).GetAwaiter().GetResult());
            if (args.Contains("--with-recording"))
            {
                Task.Run(() => EditorSelfTests.CheckWebPAsync(Path.Combine(output, "editor"))).GetAwaiter().GetResult();
                results.Add("PASS WebP: lossless BGRA roundtrip and existing output protection");
                Task.Run(async () => await ScreenRecordingSession.RunEncodingSelfTestAsync(Path.Combine(output, "recording"))).GetAwaiter().GetResult();
                Task.Run(async () => await VideoTrimService.RunSelfTestAsync(Path.Combine(output, "recording", "recording-self-test.mp4"), Path.Combine(output, "recording"))).GetAwaiter().GetResult();
                results.Add("PASS Recording: actual H.264 / WMV encoding, pause/resume and segment joining");
                results.Add("PASS Video trim: preview, MP4/WMV trimmed output, decoding and input protection");
            }
            File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { success = true, timestamp = DateTimeOffset.Now, results }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception ex)
        {
            results.Add("FAIL " + ex);
            File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { success = false, timestamp = DateTimeOffset.Now, results }, new JsonSerializerOptions { WriteIndented = true }));
            return 1;
        }
    }
    private static void SettingsRoundTrip(string output, List<string> results)
    {
        string original = AppSettings.ProfilePath;
        try
        {
            AppSettings.ProfilePath = Path.Combine(output, "test-profile.json");
            var settings = new AppSettings { OutputFolder = Path.Combine(output, "自动保存"), IncludeCursor = true, FixedWidth = 1280, FixedHeight = 720, Output = OutputTarget.EditorAndClipboard, AlternateHotkeys = true, PanelX = -1920, PanelY = 250, PanelDockEdge = "Left" };
            settings.RememberCaptures = true;
            settings.ShortcutOverrides[5] = Keys.Control | Keys.B;
            settings.ToolbarItems = ["Scrolling", "recorder", "Rectangle"];
            settings.Save(); var loaded = AppSettings.Load();
            Assert(loaded.OutputFolder == settings.OutputFolder && loaded.IncludeCursor && loaded.FixedWidth == 1280 && loaded.FixedHeight == 720 && loaded.Output == OutputTarget.EditorAndClipboard && loaded.AlternateHotkeys, "settings round-trip");
            Assert(loaded.RememberCaptures && loaded.ShortcutOverrides[5] == (Keys.Control | Keys.B), "shortcut and history settings round-trip");
            Assert(loaded.PanelX == -1920 && loaded.PanelY == 250 && loaded.PanelDockEdge == "Left", "docked panel position persists");
            Assert(loaded.ToolbarItems.SequenceEqual(settings.ToolbarItems), "custom icon order persists");
            settings.ToolbarItems = [];
            settings.Save();
            Assert(AppSettings.Load().ToolbarItems.Length == 0, "all icons can stay in More after restart");
            settings.ToolbarItems = ["Scrolling", "unknown", "Scrolling", "Rectangle"];
            settings.Save();
            Assert(AppSettings.Load().ToolbarItems.SequenceEqual(["Scrolling", "Rectangle"]), "ignore duplicate and unknown actions");
            File.WriteAllText(AppSettings.ProfilePath, "{\"FixedWidth\":-50,\"DelaySeconds\":10000,\"OutputFormat\":\"invalid\",\"Output\":999}");
            loaded = AppSettings.Load(); Assert(loaded.FixedWidth == 1 && loaded.DelaySeconds == 30 && loaded.OutputFormat == "png" && loaded.Output == OutputTarget.Editor, "settings validation");
            Assert(loaded.ToolbarItems.SequenceEqual(ToolbarLayout.DefaultIds), "old profiles use the compact toolbar");
            File.WriteAllText(AppSettings.ProfilePath, "{ malformed"); loaded = AppSettings.Load();
            Assert(loaded.FixedWidth == 640 && AppSettings.LoadWarning != null && File.ReadAllText(AppSettings.ProfilePath) == "{ malformed", "corrupt profile preservation");
            results.Add("PASS Settings: Unicode path, durable round-trip, invalid value bounds, corrupt input preservation");
        }
        finally { AppSettings.ProfilePath = original; }
    }
    private static void TestFileFormats(string output, List<string> results)
    {
        using var image = new Bitmap(83, 61);
        using (var g = Graphics.FromImage(image)) { g.Clear(Color.White); g.FillRectangle(Brushes.CornflowerBlue, 10, 10, 20, 30); }
        foreach (string extension in new[] { "png", "jpg", "bmp", "gif", "tiff" })
        {
            string path = Path.Combine(output, "capture-export." + extension);
            CapturePanel.SaveBitmap(image, path);
            using var restored = new Bitmap(path);
            Assert(restored.Width == 83 && restored.Height == 61, "output " + extension);
            if (extension is "png" or "bmp" or "tiff") Assert(restored.GetPixel(15, 15).ToArgb() == Color.CornflowerBlue.ToArgb(), "lossless output " + extension);
        }
        results.Add("PASS Capture output: real PNG/JPEG/BMP/GIF/TIFF files decode at expected dimensions");
    }
    private static void QuickActionChecks(List<string> results)
    {
        using var history = new CaptureHistory();
        using var frame = new Bitmap(86, 36);
        for (int i = 0; i < 10; i++)
        {
            frame.SetPixel(0, 0, Color.FromArgb(i, i, i));
            Assert(history.Remember(frame), "remember small bitmap");
        }
        Assert(history.Items.Count == 8 && history.Items[^1].Image.GetPixel(0, 0).R == 2, "bounded independent history");
        history.Dispose();
        Assert(history.Items.Count == 0, "clear screenshot history");
        var custom = new Dictionary<int, Keys> { [5] = Keys.Alt | Keys.B, [3] = Keys.None };
        Assert(CaptureKeys.Resolve(5, false, custom) == (Keys.Alt | Keys.B) && CaptureKeys.Resolve(3, true, custom) == Keys.None,
            "a custom shortcut or a disabled action overrides both presets");
        Assert(CaptureKeys.Label(CaptureKeys.Resolve(2, false, custom)) == "Ctrl+PrtSc"
            && CaptureKeys.Label(CaptureKeys.Resolve(2, true, custom)) == "Ctrl+Shift+3", "shortcut labels reflect the registered keys");
        Assert(!CaptureKeys.Valid(Keys.S) && CaptureKeys.Valid(Keys.F3), "plain letters cannot become global hotkeys");
        results.Add("PASS Quick actions: bounded session history, clear, shortcut presets and per-action overrides");
    }

    private static void OcrCheck(List<string> results)
    {
        using var image = new Bitmap(1024, 180);
        using (var g = Graphics.FromImage(image))
        using (var font = new Font("Microsoft YaHei UI", 42))
        {
            g.Clear(Color.White);
            g.DrawString("一框  Framelet  5128", font, Brushes.Black, 32, 42);
        }
        string text = Task.Run(() => LocalOcr.ReadAsync(image, CancellationToken.None)).GetAwaiter().GetResult();
        Assert(text.Replace(" ", "").Contains("5128"), "local recognition did not read the sample number: " + text);
        results.Add("PASS OCR: Windows recognized the synthetic test number offline");
    }

    private static void ToolbarChecks(List<string> results)
    {
        string[] defaults = ["Rectangle", "ActiveWindow", "FullScreen", "Scrolling", "recorder"];
        Assert(ToolbarLayout.DefaultIds.SequenceEqual(defaults) && ToolbarLayout.Normalize(["unknown"]).SequenceEqual(defaults),
            "compact defaults and unknown layout recovery");
        var bounds = Enumerable.Range(0, 3).Select(i => new Rectangle(i * 28, 0, 28, 30)).ToArray();
        int? DropAt(int x, int source) => ToolbarLayout.DropSlot(new Point(x, 15), new Rectangle(0, 0, 112, 30),
            new Rectangle(84, 0, 28, 30), bounds, source);
        Assert(DropAt(42, 0) == 2 && DropAt(42, 2) == 1 && DropAt(98, 1) == -1 && DropAt(-1, 0) == null,
            "dropping at the centre of a neighbour, on More or outside the row");
        var moved = ToolbarLayout.Move(defaults, 3, 0);
        Assert(moved.SequenceEqual(["Scrolling", "Rectangle", "ActiveWindow", "FullScreen", "recorder"]) &&
            ToolbarLayout.Move(moved, 0, 4).SequenceEqual(defaults), "drag left and right using insertion gaps");
        var unpinned = ToolbarLayout.Move(moved, 2, -1);
        Assert(unpinned.SequenceEqual(["Scrolling", "Rectangle", "FullScreen", "recorder"]), "drop onto More");
        string[] all = ToolbarLayout.Actions.Select(a => a.Id).ToArray();
        foreach (string[] pinned in new[] { defaults, unpinned, Array.Empty<string>(), all })
        {
            using var sample = new CapturePanel(new AppSettings { EnableHotkeys = false, TopMost = false, ToolbarItems = pinned });
            var row = sample.Controls.OfType<ActionToolStrip>().Single();
            var visible = row.Items.OfType<ToolStripButton>().Select(b => b.Tag!.ToString()).ToArray();
            Assert(visible.SequenceEqual(pinned), "pinned actions keep the requested order");
            var more = row.Items.OfType<ToolStripDropDownButton>().Single();
            Assert(more == row.Items[^1] && more.Available && more.Image != null && more.AccessibleName!.Contains("更多") &&
                more.DropDownItems[^1].Text!.Contains("自定义工具栏"), "More and customization always remain accessible");
            var hidden = more.DropDownItems.OfType<ToolStripMenuItem>().Where(item => item.Tag != null).ToArray();
            Assert(hidden.Select(item => item.Tag!.ToString()).SequenceEqual(all.Except(pinned)) &&
                hidden.All(item => item.Enabled && item.Image != null && string.IsNullOrEmpty(item.ShortcutKeyDisplayString)),
                "More shows each unpinned action once, without disabled shortcuts");
        }
        results.Add("PASS Floating toolbar: compact defaults, drag order, unpin, More menu and empty/full layouts");

        using var panel = new CapturePanel(new AppSettings { EnableHotkeys = false, TopMost = false, ToolbarItems = all });
        var strips = panel.Controls.OfType<ToolStrip>().OrderBy(s => s.Left).ToArray();
        var actions = strips[0].Items.OfType<ToolStripButton>().ToArray();
        foreach (var entry in CapturePanel.Captures)
        {
            var action = actions.Single(item => Equals(item.Tag, entry.Mode));
            Assert(action.Available && action.Enabled && action.AccessibleName == entry.Name &&
                action.ToolTipText == entry.Name && action.Image != null && action.DisplayStyle == ToolStripItemDisplayStyle.Image,
                $"{entry.Mode} must have a named icon and a tooltip without disabled shortcuts");
        }
        Assert(actions.Count(item => Equals(item.Tag, "recorder")) == 1 && strips[0].ContextMenuStrip != null,
            "retain recording and the context menu with text labels");
        var originalWidth = actions[0].Width;
        panel.AutoScaleMode = AutoScaleMode.None;
        foreach (int percent in new[] { 100, 200 })
        {
            if (percent == 200) panel.Scale(new SizeF(2, 2));
            foreach (var strip in strips)
            {
                strip.PerformLayout();
                Assert(panel.ClientRectangle.Contains(strip.Bounds), "toolbar must fit the floating panel");
                foreach (ToolStripItem item in strip.Items)
                    Assert(item.Placement == ToolStripItemPlacement.Main && strip.ClientRectangle.Contains(item.Bounds),
                        $"{item.Text} must stay on the floating toolbar at {percent}%");
            }
            Assert(strips[0].Right <= strips[1].Left && strips[1].Right <= panel.Controls.OfType<Button>().Single().Left,
                "capture modes must not overlap the utilities or collapse button");
            Assert(actions.All(item => item.Width >= originalWidth * percent / 100 - 1),
                "all capture buttons scale with the floating toolbar");
        }
        foreach (string[] pinned in new[] { Array.Empty<string>(), defaults, all })
        {
            panel.ApplyToolbar(pinned, save: false);
            var collapse = panel.Controls.OfType<Button>().Single();
            Assert(strips[0].Items.Count == pinned.Length + 1 && strips[0].Right <= strips[1].Left &&
                strips[1].Right <= collapse.Left && panel.ClientRectangle.Contains(collapse.Bounds) &&
                strips[0].Items.Cast<ToolStripItem>().All(i => i.Width >= originalWidth * 2 - 1 && strips[0].ClientRectangle.Contains(i.Bounds)),
                "changing a scaled toolbar retains target sizes and leaves room for utilities");
        }
        results.Add("PASS Floating toolbar: direct icons for all capture modes, accessible names, tooltips and scaled layout");
    }

    private static void PanelDockingChecks(List<string> results)
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        var panel = new Size(420, 208);
        Assert(PanelDocking.Snap(new Point(740, 15), panel, area, 20) == (new Point(740, 0), PanelEdge.Top), "panel snaps to top");
        Assert(PanelDocking.Snap(new Point(8, 300), panel, area, 20) == (new Point(0, 300), PanelEdge.Left), "panel snaps left");
        Assert(PanelDocking.Snap(new Point(1488, 300), panel, area, 20) == (new Point(1500, 300), PanelEdge.Right), "panel snaps right");
        Assert(PanelDocking.Snap(new Point(500, 820), panel, area, 20) == (new Point(500, 832), PanelEdge.Bottom), "panel avoids taskbar");
        Assert(PanelDocking.Snap(new Point(500, 300), panel, area, 20) == (new Point(500, 300), PanelEdge.None), "free panel stays undocked");
        Assert(PanelDocking.Anchor(new Point(1500, 300), new Size(48, 48), area, PanelEdge.Right) == new Point(1872, 300), "collapsed icon stays at right edge");
        Assert(PanelDocking.Anchor(new Point(1872, 300), panel, area, PanelEdge.Right) == new Point(1500, 300), "expanded panel remains on screen");
        var secondary = new Rectangle(-2560, -240, 2560, 1400);
        Assert(PanelDocking.Snap(new Point(-2550, 400), panel, secondary, 20) == (new Point(-2560, 400), PanelEdge.Left), "negative monitor coordinates");
        Assert(PanelDocking.Anchor(new Point(3000, 2000), panel, area, PanelEdge.None) == new Point(1500, 832), "removed monitor recovery");
        Assert(PanelDocking.Anchor(Point.Empty, panel, new Rectangle(0, 0, 320, 200), PanelEdge.Right) == Point.Empty, "small work area clamps safely");
        results.Add("PASS Floating panel: four edges, icon expansion, taskbar avoidance, negative monitors and off-screen recovery");
    }
    private static void Assert(bool condition, string behavior) { if (!condition) throw new InvalidOperationException(behavior); }
}
