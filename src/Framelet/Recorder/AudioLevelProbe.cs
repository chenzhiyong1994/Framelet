using System.Buffers.Binary;
using System.Diagnostics;

namespace Framelet;

/// <summary>Five-second, explicitly requested input check. PCM stays in the process pipe.</summary>
internal static class AudioLevelProbe
{
    public static Task<int> MeasureAsync(string executable, string device, IProgress<int> levels, CancellationToken stop)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(device);
        return RunAsync(executable, ["-f", "dshow", "-i", "audio=" + device], levels, stop);
    }

    internal static async Task<int> RunAsync(string executable, string[] input, IProgress<int> levels, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var process = new Process
        {
            StartInfo = FFmpegLocator.CreateStartInfo(executable, ["-hide_banner", "-loglevel", "error",
                "-nostdin", ..input, "-t", "5", "-vn", "-ac", "1", "-ar", "16000", "-f", "s16le", "pipe:1"])
        };
        stop.ThrowIfCancellationRequested();
        process.Start();
        using var terminate = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            int peak = await ReadLevelsAsync(process.StandardOutput.BaseStream, levels, timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || peak == int.MinValue)
                throw new InvalidOperationException("无法从所选设备读取声音。请检查麦克风权限、设备连接或录音设置。");
            return peak;
        }
        catch
        {
            bool timedOut = timeout.IsCancellationRequested && !stop.IsCancellationRequested;
            timeout.Cancel();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if (timedOut) throw new TimeoutException("声音设备响应超时，请检查连接后重试。");
            throw;
        }
    }

    internal static async Task<int> ReadLevelsAsync(Stream stream, IProgress<int> levels, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[3200]; // 100 ms of 16 kHz mono signed 16-bit PCM.
        int loudest = int.MinValue;
        while (true)
        {
            int length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false,
                cancellationToken).ConfigureAwait(false);
            if (length < 2) break;
            int peak = 0;
            for (int offset = 0; offset + 1 < length; offset += 2)
                peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset))));
            int db = peak == 0 ? -96 : (int)Math.Round(20 * Math.Log10(peak / 32768d));
            loudest = Math.Max(loudest, db);
            levels.Report(db);
        }
        return loudest;
    }
}
