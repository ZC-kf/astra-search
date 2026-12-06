// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.IO;
using AstraSearch.Core.Model;
using AstraSearch.Desktop.Storage;

namespace AstraSearch.Desktop.Watch;

/// <summary>
/// Region screen recording through ffmpeg's gdigrab input. Recording is
/// deliberately a separate process: it does not block the watch loop or the
/// action executor, and stopping a manual recording cannot interrupt an
/// unrelated Agent action.
/// </summary>
public sealed class WatchRecordingService : IDisposable
{
    private Process? _process;
    private string? _path;
    private bool _disposed;

    public bool IsRecording => _process is { HasExited: false };

    public async Task<string> StartAsync(
        PixelRect region,
        CancellationToken cancellationToken = default,
        string? outputDirectory = null)
    {
        if (IsRecording)
        {
            return _path ?? string.Empty;
        }

        if (region.IsEmpty)
        {
            throw new InvalidOperationException("当前没有可录制的区域。");
        }

        var ffmpeg = FindFfmpeg()
            ?? throw new InvalidOperationException("没有找到 ffmpeg，无法开始录屏。请把 ffmpeg 加入 PATH。");
        var width = Math.Max(2, region.Width - (region.Width % 2));
        var height = Math.Max(2, region.Height - (region.Height % 2));
        var directory = CaptureStorage.Resolve(outputDirectory);
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, $"record-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.mp4");

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
                 {
                     "-y", "-hide_banner", "-loglevel", "error",
                     "-f", "gdigrab", "-framerate", "12", "-draw_mouse", "1",
                     "-offset_x", region.Left.ToString(),
                     "-offset_y", region.Top.ToString(),
                     "-video_size", $"{width}x{height}",
                     "-i", "desktop",
                     "-t", "7200",
                     "-c:v", "libx264", "-preset", "veryfast", "-crf", "24",
                     "-pix_fmt", "yuv420p", "-movflags", "+faststart",
                     _path
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, _) => { };
        _process.ErrorDataReceived += (_, _) => { };
        if (!_process.Start())
        {
            throw new InvalidOperationException("无法启动 ffmpeg 录屏进程。");
        }

        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        await Task.Delay(220, cancellationToken);
        if (_process.HasExited)
        {
            var error = "ffmpeg 已退出。";
            _process.Dispose();
            _process = null;
            throw new InvalidOperationException(error);
        }

        return _path;
    }

    public async Task<string?> StopAsync(CancellationToken cancellationToken = default)
    {
        if (_process is null)
        {
            return _path;
        }

        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    await _process.StandardInput.WriteLineAsync("q");
                    await _process.StandardInput.FlushAsync();
                }
                catch
                {
                    // The process may have already closed its stdin.
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(4));
                try
                {
                    await _process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    if (!_process.HasExited)
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                }
            }
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }

        return _path is not null && File.Exists(_path) ? _path : null;
    }

    public async Task<string?> RecordClipAsync(
        PixelRect region,
        int milliseconds,
        CancellationToken cancellationToken = default,
        string? outputDirectory = null)
    {
        await StartAsync(region, cancellationToken, outputDirectory);
        try
        {
            await Task.Delay(Math.Clamp(milliseconds, 1000, 30000), cancellationToken);
        }
        finally
        {
            await StopAsync(cancellationToken);
        }

        return _path is not null && File.Exists(_path) ? _path : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }

        _process?.Dispose();
        _process = null;
    }

    private static string? FindFfmpeg()
    {
        // Prefer a bundled copy so a portable package can record without a
        // machine-wide ffmpeg install.
        foreach (var local in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
                     Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe")
                 })
        {
            if (File.Exists(local))
            {
                return local;
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(directory, "ffmpeg.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
            }
        }

        return null;
    }
}
