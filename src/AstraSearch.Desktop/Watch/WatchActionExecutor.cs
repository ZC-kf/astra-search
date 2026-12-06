// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.IO;
using System.Runtime.InteropServices;
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Storage;

namespace AstraSearch.Desktop.Watch;

public sealed record WatchActionExecutionResult(
    int Executed,
    IReadOnlyList<string> Details,
    IReadOnlyList<string> Files);

/// <summary>
/// Executes the small action list returned by a watch agent. Coordinates are
/// relative to the watched region. The caller has already authorized actions
/// through the task's AllowActions flag; there is intentionally no second
/// modal confirmation in the hot path.
/// </summary>
public sealed class WatchActionExecutor
{
    private const int MaxActions = 3;
    private readonly IScreenCapture? _capture;
    private readonly WatchActionVisualizer? _visualizer;
    private readonly Func<Task>? _hideForCapture;
    private readonly Func<Task>? _restoreAfterCapture;
    private readonly Func<PixelRect, int, Task<string?>>? _recordClip;
    private readonly string? _captureDirectory;
    private readonly nint _targetWindow;
    private readonly Func<string, int, CancellationToken, Task<int>>? _repeatClick;

    public WatchActionExecutor(
        IScreenCapture? capture = null,
        WatchActionVisualizer? visualizer = null,
        Func<Task>? hideForCapture = null,
        Func<Task>? restoreAfterCapture = null,
        Func<PixelRect, int, Task<string?>>? recordClip = null,
        string? captureDirectory = null,
        nint targetWindow = 0,
        Func<string, int, CancellationToken, Task<int>>? repeatClick = null)
    {
        _capture = capture;
        _visualizer = visualizer;
        _hideForCapture = hideForCapture;
        _restoreAfterCapture = restoreAfterCapture;
        _recordClip = recordClip;
        _captureDirectory = captureDirectory;
        _targetWindow = targetWindow;
        _repeatClick = repeatClick;
    }

    public async Task<WatchActionExecutionResult> ExecuteAsync(
        IReadOnlyList<WatchAction> actions,
        PixelRect region,
        CancellationToken cancellationToken = default)
    {
        var executed = 0;
        var details = new List<string>();
        var files = new List<string>();
        var lastX = region.Left + region.Width / 2;
        var lastY = region.Top + region.Height / 2;
        foreach (var action in actions.Take(MaxActions))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (action.Type)
            {
                case "click":
                {
                    var x = region.Left + (int)Math.Round(Math.Clamp(action.X, 0, 1) * Math.Max(1, region.Width - 1));
                    var y = region.Top + (int)Math.Round(Math.Clamp(action.Y, 0, 1) * Math.Max(1, region.Height - 1));
                    var clicked = VirtualInput.Click(x, y, _targetWindow);
                    lastX = x;
                    lastY = y;
                    _visualizer?.ShowClick(x, y);
                    details.Add(clicked
                        ? $"点击 ({action.X:0.##}, {action.Y:0.##})"
                        : "点击未能送达目标窗口");
                    if (clicked)
                    {
                        executed++;
                    }
                    break;
                }
                case "type" when !string.IsNullOrWhiteSpace(action.Text):
                {
                    var text = action.Text[..Math.Min(500, action.Text.Length)];
                    var typed = VirtualInput.Type(lastX, lastY, text, region, _targetWindow);
                    _visualizer?.ShowType(lastX, lastY);
                    details.Add(typed ? "输入文字" : "文字未能送达目标窗口");
                    if (typed)
                    {
                        executed++;
                    }

                    break;
                }
                case "scroll" when Math.Abs(action.Amount) >= 0.1:
                {
                    var scrollX = region.Left + (int)Math.Round(Math.Clamp(action.X, 0, 1) * Math.Max(1, region.Width - 1));
                    var scrollY = region.Top + (int)Math.Round(Math.Clamp(action.Y, 0, 1) * Math.Max(1, region.Height - 1));
                    var scrolled = VirtualInput.Scroll(scrollX, scrollY, action.Amount, _targetWindow);
                    _visualizer?.ShowScroll(scrollX, scrollY, action.Amount);
                    details.Add(scrolled
                        ? $"滚动 {(action.Amount > 0 ? "向下" : "向上")} {Math.Abs(action.Amount):0.#} 格"
                        : "滚动未能送达目标窗口");
                    if (scrolled)
                    {
                        executed++;
                    }
                }
                    break;
                case "key" when TryKey(action.Key, out _):
                {
                    TryKey(action.Key, out var keyCode);
                    var keyed = VirtualInput.Key(lastX, lastY, keyCode, _targetWindow);
                    _visualizer?.ShowKey(lastX, lastY, action.Key!);
                    details.Add(keyed ? "按下 " + action.Key : "按键未能送达目标窗口");
                    if (keyed)
                    {
                        executed++;
                    }

                    break;
                }
                case "wait":
                {
                    var milliseconds = Math.Clamp(action.Milliseconds, 100, 3000);
                    await Task.Delay(milliseconds, cancellationToken).ConfigureAwait(false);
                    details.Add($"等待 {milliseconds} ms");
                    executed++;
                    break;
                }
                case "repeat_click" when _repeatClick is not null && !string.IsNullOrWhiteSpace(action.Text):
                {
                    var targetCount = Math.Clamp(action.Count, 1, 50);
                    var clickedCount = await _repeatClick(action.Text!, targetCount, cancellationToken).ConfigureAwait(false);
                    if (clickedCount > 0)
                    {
                        executed++;
                        details.Add($"快速点击「{action.Text}」{clickedCount} 次");
                    }
                    else
                    {
                        details.Add("未找到可连点的目标");
                    }

                    break;
                }
                case "screenshot" when _capture is not null:
                {
                    await HideForCaptureAsync().ConfigureAwait(false);
                    try
                    {
                        var image = await _capture.CaptureAsync(region, cancellationToken).ConfigureAwait(false);
                        var path = SaveCapture(image, "shot", _captureDirectory);
                        if (path is not null)
                        {
                            files.Add(path);
                            details.Add("截取当前区域");
                            executed++;
                        }
                    }
                    finally
                    {
                        await RestoreAfterCaptureAsync().ConfigureAwait(false);
                    }

                    break;
                }
                case "long_screenshot" when _capture is not null:
                {
                    await HideForCaptureAsync().ConfigureAwait(false);
                    try
                    {
                        var result = await new LongCaptureService(_capture, _captureDirectory)
                            .CaptureAsync(region, Math.Clamp(action.Pages, 2, 10), 2, cancellationToken)
                            .ConfigureAwait(false);
                        files.Add(result.Path);
                        details.Add($"已生成长图（{result.Pages} 屏）");
                        executed++;
                    }
                    finally
                    {
                        await RestoreAfterCaptureAsync().ConfigureAwait(false);
                    }

                    break;
                }
                case "screen_record" when _recordClip is not null:
                {
                    var path = await _recordClip(
                        region,
                        Math.Clamp(action.Milliseconds, 1000, 30000)).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        files.Add(path);
                        details.Add("录制区域屏幕");
                        executed++;
                    }

                    break;
                }
            }

            await Task.Delay(80, cancellationToken);
        }

        return new WatchActionExecutionResult(executed, details, files);
    }

    private async Task HideForCaptureAsync()
    {
        if (_hideForCapture is not null)
        {
            await _hideForCapture().ConfigureAwait(false);
        }
    }

    private async Task RestoreAfterCaptureAsync()
    {
        if (_restoreAfterCapture is not null)
        {
            await _restoreAfterCapture().ConfigureAwait(false);
        }
    }

    private static bool TryKey(string? key, out ushort virtualKey)
    {
        virtualKey = key?.Trim().ToLowerInvariant() switch
        {
            "pagedown" => 0x22,
            "pageup" => 0x21,
            "home" => 0x24,
            "end" => 0x23,
            "space" => 0x20,
            "enter" => 0x0D,
            "tab" => 0x09,
            "escape" => 0x1B,
            _ => (ushort)0
        };
        return virtualKey != 0;
    }

    internal static string? SaveCapture(CapturedImage image, string prefix, string? captureDirectory = null)
    {
        if (image.IsEmpty)
        {
            return null;
        }

        var directory = CaptureStorage.Resolve(captureDirectory);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.png");
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
            image.Width,
            image.Height,
            96,
            96,
            System.Windows.Media.PixelFormats.Bgra32,
            null,
            image.Bgra,
            image.Stride);
        bitmap.Freeze();
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }
}
