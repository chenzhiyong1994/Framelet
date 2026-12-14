using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text;

namespace Framelet;

// The optional history is process-local. Count and byte limits apply together.
internal sealed class CaptureHistory : IDisposable
{
    private readonly List<(DateTime Time, Bitmap Image)> items = [];
    internal IReadOnlyList<(DateTime Time, Bitmap Image)> Items => items;
    private const long Budget = 96L * 1024 * 1024;

    internal bool Remember(Bitmap source)
    {
        static long Cost(Bitmap image) => (long)image.Width * image.Height * 4;
        if (Cost(source) > Budget) return false;
        while (items.Count >= 8 || items.Sum(i => Cost(i.Image)) + Cost(source) > Budget)
        {
            items[^1].Image.Dispose();
            items.RemoveAt(items.Count - 1);
        }
        items.Insert(0, (DateTime.Now, (Bitmap)source.Clone()));
        return true;
    }

    public void Dispose()
    {
        foreach (var item in items) item.Image.Dispose();
        items.Clear();
    }
}

internal sealed class PinnedImage : Form
{
    private readonly Bitmap image;
    private Point origin;
    private readonly PictureBox picture;
    private bool moving;
    private readonly ContextMenuStrip commands = new();

    internal PinnedImage(Bitmap source, Rectangle bounds)
    {
        image = (Bitmap)source.Clone();
        var area = Screen.FromRectangle(bounds).WorkingArea;
        BrandTheme.Apply(this);
        Text = "贴图 · 一框";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = BrandTheme.Blue;
        Padding = new Padding(1);
        picture = new PictureBox { Dock = DockStyle.Fill, Image = image, SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = BrandTheme.Surface, Cursor = Cursors.SizeAll, AccessibleName = "贴图，可拖动，右键打开菜单，双击关闭" };
        Controls.Add(picture);
        SetScale(Math.Min(1, Math.Min(area.Width * .85 / image.Width, area.Height * .85 / image.Height)), area);
        Location = PanelDocking.Anchor(bounds.Location, Size, area, PanelEdge.None);
        picture.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            origin = e.Location;
            moving = true;
            picture.Capture = true;
        };
        picture.MouseMove += (_, e) => { if (moving) Location = new Point(Left + e.X - origin.X, Top + e.Y - origin.Y); };
        picture.MouseCaptureChanged += (_, _) => moving = false;
        picture.MouseUp += (_, _) => { moving = picture.Capture = false; };
        picture.DoubleClick += (_, _) => Close();
        MouseWheel += (_, e) => SetScale((Width - 2.0) / image.Width * (e.Delta > 0 ? 1.12 : 1 / 1.12), Screen.FromPoint(Cursor.Position).WorkingArea);
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) Copy();
        };
        commands.Items.Add("复制原图    Ctrl+C", null, (_, _) => Copy());
        commands.Items.Add("实际大小", null, (_, _) => SetScale(1, Screen.FromControl(this).WorkingArea));
        commands.Items.Add("关闭贴图    Esc", null, (_, _) => Close());
        picture.ContextMenuStrip = commands;
    }

    private void Copy()
    {
        try { Clipboard.SetImage(image); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法复制，请重试"); }
    }

    private void SetScale(double scale, Rectangle area)
    {
        scale = Math.Min(scale, Math.Min((area.Width - 2d) / image.Width, (area.Height - 2d) / image.Height));
        ClientSize = new Size(Math.Max(24, (int)(image.Width * scale)) + 2, Math.Max(24, (int)(image.Height * scale)) + 2);
        Location = PanelDocking.Anchor(Location, Size, area, PanelEdge.None);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { commands.Dispose(); image.Dispose(); }
        base.Dispose(disposing);
    }
}

internal static class LocalOcr
{
    // Windows PowerShell exposes the system WinRT projection without an SDK
    // dependency in the portable application. Only the PNG goes through stdin.
    private const string Script = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $null = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime]
        $null = [Windows.Storage.Streams.InMemoryRandomAccessStream,Windows.Foundation,ContentType=WindowsRuntime]
        $null = [Windows.Storage.Streams.DataWriter,Windows.Foundation,ContentType=WindowsRuntime]
        $null = [Windows.Globalization.Language,Windows.Foundation,ContentType=WindowsRuntime]
        $toTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetGenericArguments().Count -eq 1 -and
            $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -like 'IAsyncOperation*'
        } | Select-Object -First 1
        function Wait-WinRtOperation($operation, [Type]$type) {
            $task = $toTask.MakeGenericMethod($type).Invoke($null, @($operation))
            return $task.GetAwaiter().GetResult()
        }
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('zh-Hans-CN'))
        if (!$engine) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
        if (!$engine) { throw 'OCR language unavailable' }
        $stream = [Windows.Storage.Streams.InMemoryRandomAccessStream]::new()
        $writer = [Windows.Storage.Streams.DataWriter]::new($stream)
        $writer.WriteBytes([Convert]::FromBase64String([Console]::In.ReadToEnd()))
        $null = Wait-WinRtOperation $writer.StoreAsync() ([uint32])
        $null = $writer.DetachStream()
        $stream.Seek(0)
        $decoder = Wait-WinRtOperation ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Wait-WinRtOperation $decoder.GetSoftwareBitmapAsync() ([Windows.Graphics.Imaging.SoftwareBitmap])
        $result = Wait-WinRtOperation $engine.RecognizeAsync($bitmap) ([Windows.Media.Ocr.OcrResult])
        foreach ($line in $result.Lines) { [Console]::WriteLine($line.Text) }
        """;

    internal static async Task<string> ReadAsync(Bitmap source, CancellationToken cancellation)
    {
        if (Math.Max(source.Height, source.Width) > 10000)
            throw new InvalidOperationException("请分段框选文字，每边不超过 10000 像素。");
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = Encoding.ASCII
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", Script }) start.ArgumentList.Add(arg);
        using var buffer = new MemoryStream();
        source.Save(buffer, ImageFormat.Png);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动系统文字识别。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var registration = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length));
        process.StandardInput.Close();
        await process.WaitForExitAsync(timeout.Token);
        string text = (await output).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException("系统文字识别不可用，请检查 Windows OCR 语言包和 PowerShell。\n" + (await error).Split('\n')[0]);
        return text;
    }

    internal static async Task ShowAsync(Bitmap source)
    {
        using var dialog = new Form { Text = "提取文字 · 本机识别", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(550, 380), MinimumSize = new Size(340, 220), Padding = new Padding(14) };
        BrandTheme.Apply(dialog);
        var text = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = "正在本机识别…", ReadOnly = true };
        var copy = new Button { Text = "复制文字", Dock = DockStyle.Bottom, Height = 40, Enabled = false };
        BrandTheme.StyleButton(copy, true);
        dialog.Controls.AddRange([text, copy]);
        using var cancel = new CancellationTokenSource();
        dialog.FormClosing += (_, _) => cancel.Cancel();
        copy.Click += (_, _) =>
        {
            try { if (text.TextLength > 0) { Clipboard.SetText(text.Text); dialog.Close(); } }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "复制失败"); }
        };
        using var clone = (Bitmap)source.Clone();
        var job = Task.Run(() => ReadAsync(clone, cancel.Token));
        dialog.Shown += async (_, _) =>
        {
            try
            {
                var result = await job;
                if (dialog.IsDisposed || cancel.IsCancellationRequested) return;
                text.Text = result.Length == 0 ? "未检测到文字，请尝试更清晰的选区。" : result;
                text.ReadOnly = result.Length == 0;
                copy.Enabled = result.Length > 0;
            }
            catch (Exception ex) { if (!dialog.IsDisposed && !cancel.IsCancellationRequested) text.Text = ex.Message; }
        };
        dialog.ShowDialog();
        try { await job; } catch (Exception) { /* Already displayed unless cancelled. */ }
    }
}
