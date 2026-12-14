using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Framelet;

internal static class WebPExport
{
    private const string MissingEncoder = "无损 WebP 需要包含 libwebp 的 FFmpeg。请在录像机的「录音设置」选择 FFmpeg，或改用 PNG。";

    internal static async Task SaveAsync(EditorDocument document, string path, string? configuredPath)
    {
        string output = Path.GetFullPath(path);
        if (!Path.GetExtension(output).Equals(".webp", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("导出文件名请使用 .webp 扩展名。");
        if (document.FilePath != null && Path.GetFullPath(document.FilePath).Equals(output, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择与原图不同的文件名。");
        var image = document.Image;
        if (image.Width > 16383 || image.Height > 16383)
            throw new ArgumentException("WebP 的宽和高均不能超过 16,383 像素。可使用长图分段 PNG 或先调整尺寸。");
        string executable;
        try { executable = await FFmpegLocator.CheckAvailableAsync(configuredPath); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            throw new InvalidOperationException(MissingEncoder, ex);
        }
        string temp = Path.Combine(Path.GetDirectoryName(output)!, ".framelet-" + Guid.NewGuid().ToString("N") + ".webp");
        try
        {
            // Keep an independent snapshot because the UI can be closed while ffmpeg runs.
            using var snapshot = image.Clone(new Rectangle(Point.Empty, image.Size), PixelFormat.Format32bppArgb);
            await Task.Run(() => EncodeAsync(snapshot, temp, executable));
            File.Move(temp, output, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static async Task EncodeAsync(Bitmap image, string path, string executable)
    {
        using var encoder = new Process
        {
            StartInfo = FFmpegLocator.CreateStartInfo(executable, ["-hide_banner", "-v", "error", "-n", "-f", "rawvideo",
                "-pixel_format", "bgra", "-video_size", $"{image.Width}x{image.Height}", "-i", "pipe:0",
                "-frames:v", "1", "-c:v", "libwebp", "-lossless", "1", "-pix_fmt", "bgra", "-f", "webp", path])
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        encoder.Start();
        var error = encoder.StandardError.ReadToEndAsync();
        try
        {
            var stream = encoder.StandardInput.BaseStream;
            var row = new byte[image.Width * 4];
            var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < data.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    await stream.WriteAsync(row, timeout.Token).ConfigureAwait(false);
                }
            }
            finally { image.UnlockBits(data); }
            encoder.StandardInput.Close();
            await encoder.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (encoder.ExitCode != 0) throw new IOException("FFmpeg 未能编码 WebP。");
        }
        catch (Exception ex)
        {
            if (!encoder.HasExited)
            {
                try { encoder.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
            await encoder.WaitForExitAsync().ConfigureAwait(false);
            var details = await error.ConfigureAwait(false);
            if (timeout.IsCancellationRequested) throw new TimeoutException("WebP 导出超时，原文件未修改。", ex);
            if (details.Contains("libwebp", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(MissingEncoder, ex);
            throw new IOException("WebP 编码失败，请检查 FFmpeg、目标目录和剩余空间。", ex);
        }
        await error.ConfigureAwait(false);
        using var file = File.OpenRead(path);
        byte[] header = new byte[16];
        file.ReadExactly(header);
        if (!header.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !header.AsSpan(8, 8).SequenceEqual("WEBPVP8L"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)) + 8L != file.Length)
            throw new IOException("导出文件未通过无损 WebP 格式检查，原文件未修改。");
    }
}
