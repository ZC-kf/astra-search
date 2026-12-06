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
using System.Windows;
using System.Windows.Interop;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Core.Usage;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Agents;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Desktop.Watch;
using AstraSearch.Windows.Capture;
using AstraSearch.Windows.Uia;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Controllers;

/// <summary>
/// One active monitoring run. The task configuration lives in tasks.json;
/// timeline text and captured images stay in memory for this run only.
/// </summary>
public sealed class WatchController
{
    private readonly AppHost _host;
    private readonly StabilityDetector _detector = new();
    private readonly WatchActionVisualizer _visualizer = new();
    private readonly WatchRecordingService _recorder = new();
    private readonly List<WatchTimelineEvent> _events = [];
    private readonly object _eventsGate = new();

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private WatchTask? _task;
    private WatchTask? _pendingTask;
    private WatchPanelWindow? _panel;
    private WatchRegionFrameWindow? _regionFrame;
    private WatchTaskEditorWindow? _editor;
    private nint _sourceHandle;
    private PixelRect _region;
    private bool _paused;
    private bool _pausedBySource;
    private volatile bool _autoBackground;
    private volatile bool _isCapturingLong;
    private string _status = "未开启";
    private ulong? _lastFingerprint;
    private string _lastOcrText = string.Empty;
    private string _lastStable = string.Empty;
    private IReadOnlyList<WatchTextAnchor> _lastAnchors = [];
    private DateTimeOffset _startedAt;
    private DateTimeOffset _lastAiAt = DateTimeOffset.MinValue;
    private int _requestCount;
    private int _nextSequence;
    private int _runId;
    private bool _followUpRequested;
    private string? _lastActionSignature;
    private int _repeatedActionCount;
    private int _noActionRounds;
    private readonly List<string> _agentHistory = [];
    private readonly object _agentHistoryGate = new();
    private string? _pendingText;
    private string? _pendingPrevious;
    private IReadOnlyList<WatchTextAnchor>? _pendingAnchors;
    private CapturedImage? _pendingImage;
    private int _pendingEventIndex = -1;
    private CapturedImage? _lastImage;
    private List<nint> _hiddenForCapture = [];
    private long _inputTokens;
    private long _outputTokens;
    private int _contextTokens;
    private int _compressionCount;
    private int _roundCount;
    private long _lastLatencyMs;
    private int _lastUploadBytes;
    private readonly UiaSnapshotService _uia = new();
    private WatchUiSnapshot _lastUi = WatchUiSnapshot.Empty;
    private string _lastUiText = string.Empty;
    private int _lastUiElements;
    private long _lastUiMs;
    private string _activity = "正在观察来源窗口";
    private string _activityDetail = "等待稳定变化";
    private WatchActivityTone _activityTone = WatchActivityTone.Neutral;
    private const int ContextTokenLimit = 12_000;

    public WatchController(AppHost host) => _host = host;

    public bool IsRunning => _loop is { IsCompleted: false };
    public bool IsPaused => _paused;
    public bool IsAutoBackground => _autoBackground;
    public string Status => _status;
    public WatchTask? Task => _task;
    public PixelRect Region => _region;

    public IReadOnlyList<WatchTimelineEvent> Events
    {
        get
        {
            lock (_eventsGate)
            {
                return _events.ToArray();
            }
        }
    }

    public TimeSpan Runtime => _startedAt == default ? TimeSpan.Zero : DateTimeOffset.UtcNow - _startedAt;
    public long InputTokens => Interlocked.Read(ref _inputTokens);
    public long OutputTokens => Interlocked.Read(ref _outputTokens);
    public int ContextTokens => Volatile.Read(ref _contextTokens);
    public int ContextTokenLimitValue => ContextTokenLimit;
    public int CompressionCount => Volatile.Read(ref _compressionCount);
    public int RoundCount => Volatile.Read(ref _roundCount);
    public long LastLatencyMs => Interlocked.Read(ref _lastLatencyMs);
    public int LastUploadBytes => Volatile.Read(ref _lastUploadBytes);
    public string Activity => _activity;
    public string ActivityDetail => _activityDetail;
    public WatchActivityTone ActivityTone => _activityTone;
    public int UiElementCount => Volatile.Read(ref _lastUiElements);
    public long UiLatencyMs => Interlocked.Read(ref _lastUiMs);

    public IReadOnlyList<WatchTask> LoadTasks() => _host.Tasks.Load();

    /// <summary>
    /// One-shot long screenshot for the current watch region. This is exposed
    /// as an experimental control; it focuses the app under the region, then
    /// scrolls and stitches without injecting scripts into the browser.
    /// </summary>
    public bool IsRecording => _recorder.IsRecording;

    /// <summary>One clean screenshot of the current region; Astra overlays are hidden first.</summary>
    public async Task<string?> CaptureShotAsync()
    {
        if (_region.IsEmpty)
        {
            _host.SetStatus("当前没有可用的监看区域。", true);
            return null;
        }

        var hiddenWindows = HideAstraWindows();
        try
        {
            await System.Threading.Tasks.Task.Delay(90);
            var image = _task is { } backgroundTask && (backgroundTask.BackgroundMode || _autoBackground)
                ? await WindowCapture.CaptureAsync(
                    (_sourceHandle != 0 ? _sourceHandle : FindSource(backgroundTask)?.Handle) ?? 0,
                    _region)
                : await _host.Capture.CaptureAsync(_region);
            var path = WatchActionExecutor.SaveCapture(image, "shot", _host.Settings.CaptureDirectory);
            if (path is null)
            {
                _host.SetStatus("截图保存失败。", true);
                return null;
            }

            _host.SetStatus("截图已保存 · " + Path.GetFileName(path));
            _host.Notify("Astra 截图", path);
            return path;
        }
        catch (Exception ex)
        {
            _host.SetStatus("截图失败：" + ex.Message, true);
            return null;
        }
        finally
        {
            RestoreAstraWindows(hiddenWindows);
        }
    }

    /// <summary>Starts a manual region recording; the panel stays available to stop it.</summary>
    public async Task<string?> StartRecordingAsync()
    {
        if (_region.IsEmpty)
        {
            _host.SetStatus("当前没有可录制的区域。", true);
            return null;
        }

        try
        {
            var path = await _recorder.StartAsync(
                _region,
                outputDirectory: _host.Settings.CaptureDirectory);
            _host.SetStatus("正在录屏 · " + Path.GetFileName(path));
            return path;
        }
        catch (Exception ex)
        {
            _host.SetStatus("录屏失败：" + ex.Message, true);
            return null;
        }
    }

    public async Task<string?> StopRecordingAsync()
    {
        var path = await _recorder.StopAsync();
        _host.SetStatus(path is null ? "录屏已停止。" : "录屏已保存 · " + Path.GetFileName(path), path is null);
        if (path is not null)
        {
            _host.Notify("Astra 录屏", path);
        }

        return path;
    }

    /// <summary>Records a fixed clip for an Agent action while hiding Astra's own windows.</summary>
    public async Task<string?> RecordClipAsync(PixelRect region, int milliseconds)
    {
        if (_recorder.IsRecording)
        {
            _host.SetStatus("已有录屏正在进行，本次 Agent 录屏未执行。", true);
            return null;
        }

        var hiddenWindows = new List<nint>();
        await InvokeOnUiAsync(() => hiddenWindows = HideAstraWindows());
        try
        {
            await System.Threading.Tasks.Task.Delay(90);
            return await _recorder.RecordClipAsync(
                region,
                milliseconds,
                outputDirectory: _host.Settings.CaptureDirectory);
        }
        catch (Exception ex)
        {
            _host.SetStatus("录屏失败：" + ex.Message, true);
            return null;
        }
        finally
        {
            await InvokeOnUiAsync(() => RestoreAstraWindows(hiddenWindows));
        }
    }

    private async Task HideForCaptureAsync()
    {
        await InvokeOnUiAsync(() => _hiddenForCapture = HideAstraWindows());
        await System.Threading.Tasks.Task.Delay(80);
    }

    private Task RestoreAfterCaptureAsync() =>
        InvokeOnUiAsync(() =>
        {
            RestoreAstraWindows(_hiddenForCapture);
            _hiddenForCapture = [];
        });

    private static async Task InvokeOnUiAsync(Action action)
    {
        var application = Application.Current;
        if (application is not null && !application.Dispatcher.CheckAccess())
        {
            await application.Dispatcher.InvokeAsync(action);
            return;
        }

        action();
    }

    public async Task<LongCaptureResult?> CaptureLongAsync(int pages = 10)
    {
        if (_region.IsEmpty)
        {
            _host.SetStatus("当前没有可用的监看区域。", true);
            return null;
        }

        if (_isCapturingLong)
        {
            _host.SetStatus("正在生成上一张长图，请稍候。");
            return null;
        }

        var target = WindowInfoService.GetRootWindowUnderPoint(
            _region.Left + _region.Width / 2,
            _region.Top + _region.Height / 2,
            excludeProcessId: Environment.ProcessId,
            skipAuxiliary: true);
        if (target is null)
        {
            _host.SetStatus("长图需要把浏览器或来源窗口放在监看区域下方。", true);
            return null;
        }

        _isCapturingLong = true;
        var hiddenWindows = HideAstraWindows();
        try
        {
            SetForegroundWindow(target.Handle);
            await System.Threading.Tasks.Task.Delay(280);
            var foreground = WindowInfoService.GetForeground();
            if (foreground?.Handle != target.Handle)
            {
                _host.SetStatus("无法把来源窗口切到前台，长图已取消。", true);
                return null;
            }

            // Browser/OS translation bubbles are part of the target window,
            // not Astra, so hiding Astra windows cannot remove them. Escape
            // dismisses the common non-modal ones before the first frame.
            DismissTargetPopups();
            await System.Threading.Tasks.Task.Delay(180);
            _host.SetStatus("正在滚动并生成浏览器长图…");
            var result = await new LongCaptureService(
                    _host.Capture,
                    _host.Settings.CaptureDirectory)
                .CaptureAsync(_region, Math.Clamp(pages, 2, 10), 2);
            _host.SetStatus($"长图已生成 · {result.Pages} 屏 · {result.Width}×{result.Height}");
            _host.Notify("Astra 长图", result.Note + "\n" + result.Path);
            return result;
        }
        catch (Exception ex)
        {
            _host.SetStatus("长图生成失败：" + ex.Message, true);
            return null;
        }
        finally
        {
            RestoreAstraWindows(hiddenWindows);
            _isCapturingLong = false;
        }
    }

    private static void DismissTargetPopups()
    {
        keybd_event(0x1B, 0, 0, UIntPtr.Zero);
        keybd_event(0x1B, 0, 2, UIntPtr.Zero);
    }

    private static List<nint> HideAstraWindows()
    {
        var hidden = new List<nint>();

        // Win32 ShowWindow alone does not always remove a WPF-owned flyout
        // from the next composition frame. Hide the WPF windows as well so a
        // translation popup or a dialog cannot leak into a long screenshot.
        var application = Application.Current;
        if (application is not null)
        {
            foreach (var window in application.Windows.OfType<Window>())
            {
                try
                {
                    if (window.IsVisible)
                    {
                        var handle = new WindowInteropHelper(window).Handle;
                        if (handle != IntPtr.Zero)
                        {
                            hidden.Add(handle);
                        }

                        window.Hide();
                    }
                }
                catch
                {
                    // A window can close while a capture is running.
                }
            }
        }
        void HideIfOurs(nint window)
        {
            GetWindowThreadProcessId(window, out var processId);
            if (processId == (uint)Environment.ProcessId && IsWindowVisible(window))
            {
                ShowWindow(window, SwHide);
                hidden.Add(window);
            }
        }

        EnumWindows((window, _) =>
        {
            HideIfOurs(window);
            return true;
        }, nint.Zero);

        // Popups (translation flyouts, composer menus) are often owned by the
        // WPF thread but do not always appear in EnumWindows. Hide them too so
        // they cannot appear in a long screenshot.
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            HideIfOurs(window);
            return true;
        }, nint.Zero);
        return hidden;
    }

    private static void RestoreAstraWindows(IReadOnlyList<nint> windows)
    {
        // Win32 ShowWindow can leave WPF's Visibility state untouched. Show
        // the WPF windows explicitly first, then restore any popup HWNDs that
        // were hidden alongside them.
        var application = Application.Current;
        if (application is not null)
        {
            foreach (var window in application.Windows.OfType<Window>())
            {
                try
                {
                    if (window.Tag is string tag && tag == WatchActionVisualizer.WindowTag)
                    {
                        continue;
                    }

                    var handle = new WindowInteropHelper(window).Handle;
                    if (handle == IntPtr.Zero || !windows.Contains(handle))
                    {
                        continue;
                    }

                    if (window.IsLoaded)
                    {
                        window.Show();
                    }
                }
                catch
                {
                    // A window can close while a capture is running.
                }
            }
        }

        foreach (var window in windows)
        {
            if (WatchActionVisualizer.IsVisualizerHandle(window))
            {
                continue;
            }

            ShowWindow(window, SwShowNoActivate);
        }
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scan, uint flags, UIntPtr extraInfo);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumWindowsProc callback, nint lParam);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    /// <summary>Starts the "select a region, then edit a task" flow.</summary>
    public async Task<bool> BeginSetupAsync(SelectionSession session, WatchTask? existing = null)
    {
        if (IsRunning)
        {
            Stop("已停止上一项监看");
        }

        var task = existing ?? _pendingTask;
        _pendingTask = null;
        var editor = new WatchTaskEditorWindow(_host, session, task);
        _editor = editor;
        try
        {
            if (editor.ShowDialog() != true || editor.Task is null)
            {
                _host.SetStatus("未开始监看。");
                return false;
            }

            if (!editor.StartRequested)
            {
                _host.UpsertTask(editor.Task);
                _host.SetStatus("监看任务已保存，可从任务库开始。");
                return false;
            }

            return await StartAsync(editor.Task, session);
        }
        finally
        {
            _editor = null;
        }
    }

    /// <summary>Opens the editor for an existing task without starting it.</summary>
    public void EditTask(WatchTask task)
    {
        var editor = new WatchTaskEditorWindow(_host, null, task);
        _editor = editor;
        try
        {
            if (editor.ShowDialog() == true && editor.Task is not null)
            {
                _host.UpsertTask(editor.Task);
                if (IsRunning && _task?.Id == editor.Task.Id)
                {
                    // Apply configuration edits to the live task. The source
                    // binding is left untouched because this editor has no
                    // fresh selection rectangle.
                    editor.Task.SourceProcess = _task.SourceProcess;
                    editor.Task.SourceTitle = _task.SourceTitle;
                    editor.Task.SourceDpi = _task.SourceDpi;
                    editor.Task.ScreenRect = _task.ScreenRect;
                    editor.Task.RelativeRect = _task.RelativeRect;
                    _task = editor.Task.Clone();
                }

                _host.SetStatus("监看任务已保存。");
                _host.RequestRefresh();
            }
        }
        finally
        {
            _editor = null;
        }
    }

    /// <summary>
    /// Applies a model / reasoning choice from the watch panel or the watch
    /// home page to the currently running task. The next round uses the new
    /// values; the global model for answer, translation and OCR is untouched.
    /// </summary>
    public void ApplyModelSettings(string providerId, string model, int? reasoningDepth)
    {
        if (_task is null)
        {
            return;
        }

        _task.ModelProviderId = providerId?.Trim() ?? string.Empty;
        _task.Model = model?.Trim() ?? string.Empty;
        _task.ReasoningDepth = reasoningDepth;
        _task.UpdatedAt = DateTimeOffset.UtcNow;
        _host.UpsertTask(_task);
        var label = string.IsNullOrWhiteSpace(_task.Model) ? "跟随当前模型" : _task.Model;
        _host.SetStatus($"监看模型已更新：{label} · 思考 {AppHost.ReasoningLabel(reasoningDepth ?? _host.EffectiveReasoningDepth)}");
        _host.RequestRefresh();
    }

    public async Task<bool> StartSavedAsync(WatchTask task)
    {
        var source = FindSource(task);
        if (task.ParsedRegionMode != WatchRegionMode.ScreenRegion && source is null)
        {
            _host.ShowMessage("来源窗口不可用", $"找不到“{task.SourceProcess}”窗口。可以点“重新绑定”再框选一次。");
            return false;
        }

        return await StartAsync(task, null);
    }

    public void Rebind(WatchTask task)
    {
        if (IsRunning)
        {
            Stop("准备重新绑定");
        }

        _pendingTask = task.Clone();
        if (_host.Main?.IsVisible == true)
        {
            _host.Main.Hide();
        }

        _ = _host.Selection.BeginAsync(SelectionAction.Watch, SelectionOutputMode.Panel, null, fromMainWindow: false);
    }

    public void BeginNewSelection()
    {
        if (IsRunning)
        {
            Stop("准备新建监看");
        }

        _pendingTask = null;
        if (_host.Main?.IsVisible == true)
        {
            _host.Main.Hide();
        }

        _ = _host.Selection.BeginAsync(SelectionAction.Watch, SelectionOutputMode.Panel, null, fromMainWindow: false);
    }

    public void DeleteTask(string id)
    {
        _host.DeleteTask(id);
    }

    private async Task<bool> StartAsync(WatchTask task, SelectionSession? session)
    {
        Stop("重新开始监看", silent: true);
        var source = session is not null
            ? WindowInfoService.FromHandle(session.SourceWindow)
            : FindSource(task);
        var region = ResolveRegion(task, session, source, out var sourceHandle);
        if (region.IsEmpty)
        {
            _host.ShowMessage("无法开始监看", "没有可用的来源窗口或区域。请重新框选。");
            return false;
        }

        if (session is not null)
        {
            task.SourceProcess = source?.ProcessName ?? task.SourceProcess;
            task.SourceTitle = source?.Title ?? session.WindowTitle ?? task.SourceTitle;
            task.SourceDpi = source?.Dpi ?? task.SourceDpi;
            task.ScreenRect = WatchRect.From(session.Rect);
            task.RelativeRect = source is null
                ? null
                : new WatchRect(
                    session.Rect.Left - source.Bounds.Left,
                    session.Rect.Top - source.Bounds.Top,
                    session.Rect.Width,
                    session.Rect.Height);
        }

        task.UpdatedAt = DateTimeOffset.UtcNow;
        _host.UpsertTask(task);
        _task = task.Clone();
        _sourceHandle = sourceHandle;
        _region = region;
        _startedAt = DateTimeOffset.UtcNow;
        _lastAiAt = DateTimeOffset.MinValue;
        _requestCount = 0;
        _nextSequence = 0;
        _lastFingerprint = null;
        _lastOcrText = string.Empty;
        _lastStable = string.Empty;
        _lastUi = WatchUiSnapshot.Empty;
        _lastUiText = string.Empty;
        Volatile.Write(ref _lastUiElements, 0);
        Interlocked.Exchange(ref _lastUiMs, 0);
        _pendingText = null;
        _pendingPrevious = null;
        _pendingImage = null;
        _pendingEventIndex = -1;
        _lastImage = null;
        _followUpRequested = false;
        ResetAgentHistory();
        _paused = false;
        _pausedBySource = false;
        _autoBackground = false;
        _status = "监看中";
        SetActivity("正在观察来源窗口", "等待稳定变化", WatchActivityTone.Neutral);
        Interlocked.Exchange(ref _inputTokens, 0);
        Interlocked.Exchange(ref _outputTokens, 0);
        Volatile.Write(ref _contextTokens, 0);
        Volatile.Write(ref _compressionCount, 0);
        Volatile.Write(ref _roundCount, 0);
        Interlocked.Exchange(ref _lastLatencyMs, 0);
        Volatile.Write(ref _lastUploadBytes, 0);
        lock (_eventsGate)
        {
            _events.Clear();
        }

        _detector.Reset();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var runId = Interlocked.Increment(ref _runId);
        var cancellationToken = cts.Token;
        _host.HideMain();
        if (_host.Selection.ExperienceOpen)
        {
            _host.Selection.CloseExperience(clearSession: false);
        }

        ShowPanel();
        _host.Diagnostics.Write("watch.start", new { task = task.Id, region = region.ToString(), source = sourceHandle, mode = task.RegionMode, relative = task.RelativeRect });
        _loop = System.Threading.Tasks.Task.Run(() => LoopAsync(runId, cancellationToken));
        _host.SetStatus($"监看中 · {task.Name}");
        _host.RequestRefresh();
        await System.Threading.Tasks.Task.CompletedTask;
        return true;
    }

    private void ShowPanel()
    {
        _panel?.CloseWithoutNotify();
        var panel = new WatchPanelWindow(_host);
        panel.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_panel, panel))
            {
                return;
            }

            if (IsRunning)
            {
                Stop("监看小窗已关闭");
            }

            _panel = null;
        };
        _panel = panel;
        panel.ShowFor(_region);
        ShowRegionFrame(_region);
        _host.RequestRefresh();
    }

    private void ShowRegionFrame(PixelRect region)
    {
        if (_regionFrame is null)
        {
            _regionFrame = new WatchRegionFrameWindow();
        }

        _regionFrame.ShowFor(region);
    }

    private void UpdateRegionFrame(PixelRect region)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() =>
            {
                _regionFrame?.Update(region);
                _panel?.UpdateRegion(region);
            }));
            return;
        }

        _regionFrame?.Update(region);
        _panel?.UpdateRegion(region);
    }

    public void Pause(string reason)
    {
        if (!IsRunning || _paused)
        {
            return;
        }

        _paused = true;
        _pausedBySource = false;
        _status = "已暂停：" + reason;
        SetActivity("监看已暂停", reason, WatchActivityTone.Neutral);
        _host.SetStatus(_status, true);
        _host.RequestRefresh();
    }

    public void Resume()
    {
        if (!IsRunning)
        {
            return;
        }

        _paused = false;
        _pausedBySource = false;
        _status = "监看中";
        SetActivity("正在观察来源窗口", "等待稳定变化", WatchActivityTone.Neutral);
        _host.SetStatus("监看中");
        _host.RequestRefresh();
    }

    public void Stop(string reason, bool silent = false)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => Stop(reason, silent)));
            return;
        }

        Interlocked.Increment(ref _runId);
        var oldCts = _cts;
        var oldLoop = _loop;
        _cts = null;
        _loop = null;
        oldCts?.Cancel();
        if (oldLoop is not null && oldCts is not null)
        {
            // Do not dispose the source while the old loop may still be
            // unwinding. Dispose after its final cancellation completion.
            _ = oldLoop.ContinueWith(
                _ => oldCts.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        else
        {
            oldCts?.Dispose();
        }
        _paused = false;
        _pausedBySource = false;
        _autoBackground = false;
        _pendingText = null;
        _pendingPrevious = null;
        _pendingImage = null;
        _pendingEventIndex = -1;
        _lastImage = null;
        _lastOcrText = string.Empty;
        _lastAnchors = [];
        _lastUi = WatchUiSnapshot.Empty;
        _lastUiText = string.Empty;
        Volatile.Write(ref _lastUiElements, 0);
        Interlocked.Exchange(ref _lastUiMs, 0);
        _lastFingerprint = null;
        SetActivity("监看已停止", "任务已结束", WatchActivityTone.Neutral);
        // A stopped watch has no active region. Leaving the last rectangle here
        // let an MCP screenshot silently reuse it after the user stopped watch.
        _region = default;
        _status = "未开启";
        _visualizer.Close();
        var regionFrame = _regionFrame;
        _regionFrame = null;
        regionFrame?.CloseWithoutNotify();
        if (_recorder.IsRecording)
        {
            _ = _recorder.StopAsync();
        }

        var panel = _panel;
        _panel = null;
        panel?.CloseWithoutNotify();
        if (!silent && !string.IsNullOrWhiteSpace(reason))
        {
            _host.SetStatus(reason);
        }

        _host.RequestRefresh();
    }

    /// <summary>Kept for the old AnswerController callback; the new controller owns its requests.</summary>
    public void NotifyAnswerCompleted()
    {
    }

    public async Task AnalyzeLastAsync()
    {
        if (_task is null || !IsRunning)
        {
            return;
        }

        var events = Events;
        var last = events.LastOrDefault(e => e.Status is "待处理" or "冷却中");
        if (last is null)
        {
            _host.SetStatus("没有等待处理的变化。");
            return;
        }

        var index = events.ToList().IndexOf(last);
        if (index == _pendingEventIndex)
        {
            _pendingText = null;
            _pendingPrevious = null;
            _pendingImage = null;
            _pendingEventIndex = -1;
        }

        await AnalyzeAsync(last.SourceText, _lastImage, index, runId: Volatile.Read(ref _runId), anchors: _lastAnchors);
    }

    /// <summary>
    /// Sends a one-off instruction into the running watch Agent. Chat still uses
    /// the same vision/OCR context, source-window checks and action executor as
    /// preset monitoring, so a user can ask the Agent to inspect or operate the
    /// current region without leaving the panel.
    /// </summary>
    public async Task<string> ChatAsync(string instruction, CancellationToken cancellationToken = default)
    {
        if (_task is null || !IsRunning || _region.IsEmpty)
        {
            return "当前没有正在运行的监看任务。";
        }

        instruction = instruction.Trim();
        if (instruction.Length == 0)
        {
            return "请输入要交给监看 Agent 的指令。";
        }

        if (_task.MaxRequests > 0 && _requestCount >= _task.MaxRequests)
        {
            return "本次监看已达到请求次数上限，请先调整任务上限或重新开始监看。";
        }

        var sourceText = _lastOcrText;
        var image = _lastImage;
        if (string.IsNullOrWhiteSpace(sourceText) || image is null)
        {
            try
            {
                image = await CaptureRegionAsync(_task!, _region, _sourceHandle != 0 ? WindowInfoService.FromHandle(_sourceHandle) : null, cancellationToken);
                var ui = await CaptureUiAsync(_task!, _region, _sourceHandle != 0 ? WindowInfoService.FromHandle(_sourceHandle) : null, cancellationToken);
                var ocr = await _host.Ocr.RecognizeAsync(image, _host.Settings.OcrLanguage, cancellationToken);
                sourceText = string.IsNullOrWhiteSpace(ocr.Text) ? ui.Text : ocr.Text;
                _lastOcrText = sourceText;
                _lastImage = image;
                _lastAnchors = BuildAnchors(ocr.Lines, image, ui.Anchors);
            }
            catch (Exception ex)
            {
                return "读取监看区域失败：" + ex.Message;
            }
        }

        if (string.IsNullOrWhiteSpace(sourceText))
        {
            return "当前区域没有识别到文字，请换一个区域或先等待画面出现内容。";
        }

        var chatTask = _task.Clone();
        chatTask.Name = "实时对话";
        chatTask.AutoProcess = true;
        // A conversational message must not silently escalate a watch task
        // that the user created with AllowActions=false. Keep the original
        // safety switch; execution remains gated by task.AllowActions.
        chatTask.AllowActions = _task.AllowActions;
        chatTask.Notify = false;
        chatTask.Sound = false;
        chatTask.CopyToClipboard = false;
        chatTask.Instruction = "用户通过监看窗口发来的实时指令：\n" + instruction +
                               "\n\n当前监看任务的原始目标：\n" + _task.Instruction +
                               "\n\n请先检查当前区域的实际内容，再决定回答或执行操作；不要执行与当前区域无关的动作。";

        var sequence = NextSequence();
        var eventIndex = AddEvent(new WatchTimelineEvent(
            sequence,
            DateTimeOffset.Now,
            sourceText,
            "实时对话",
            string.Empty,
            "处理中"));
        _host.RequestRefresh();

        try
        {
            await AnalyzeAsync(
                sourceText,
                image,
                eventIndex,
                _lastStable,
                Volatile.Read(ref _runId),
                cancellationToken,
                _lastAnchors,
                chatTask);
        }
        catch (Exception ex)
        {
            UpdateEvent(eventIndex, "实时对话", string.Empty, "失败", error: ex.Message);
        }

        // A single chat turn used to stop after one action. Keep the same
        // observe -> act -> re-observe loop as automatic monitoring so a
        // multi-step instruction (click, type, submit) can finish in one send.
        if (chatTask.AllowActions)
        {
            var round = 1;
            while (_followUpRequested)
            {
                _followUpRequested = false;
                round++;
                if (!TryResolveLiveRegion(chatTask, out var followRegion, out var followSource, out var followReason))
                {
                    _host.SetStatus("继续操作已停止：" + (followReason ?? "区域不可用"), true);
                    break;
                }

                var observation = await ObserveAsync(chatTask, followRegion, followSource, CancellationToken.None);
                if (observation.Image.IsEmpty || string.IsNullOrWhiteSpace(observation.Text))
                {
                    _host.SetStatus("继续操作已停止：区域没有可读文字。", true);
                    break;
                }

                _region = followRegion;
                _lastImage = observation.Image;
                _lastOcrText = observation.Text;
                _lastAnchors = observation.Anchors;
                var continuation = observation.Text +
                    "\n\n[系统] 这是多轮任务的继续检查。根据目标判断是否完成；未完成则执行下一步，完成后把 done 设为 true。不要重复已经生效的动作。";
                var continuationIndex = AddEvent(new WatchTimelineEvent(
                    NextSequence(),
                    DateTimeOffset.Now,
                    observation.Text,
                    "处理中",
                    string.Empty,
                    "自动继续 · 第 " + (round + 2) + " 轮"));
                _host.RequestRefresh();
                await AnalyzeAsync(
                    continuation,
                    observation.Image,
                    continuationIndex,
                    _lastStable,
                    Volatile.Read(ref _runId),
                    CancellationToken.None,
                    observation.Anchors,
                    chatTask);
            }

            _followUpRequested = false;
        }

        var result = Events.FirstOrDefault(item => item.Sequence == sequence);
        _host.RequestRefresh();
        return result?.Status == "失败"
            ? "Agent 处理失败：" + (result.Error ?? "未知错误")
            : string.IsNullOrWhiteSpace(result?.Answer)
                ? "Agent 没有返回内容。"
                : result.Answer;
    }

    private async Task<CapturedImage> CaptureRegionAsync(
        WatchTask task,
        PixelRect region,
        WindowSnapshot? source,
        CancellationToken cancellationToken)
    {
        // A source window has its own surface. Reading it directly keeps the
        // topmost watch panel (and any other overlay) out of OCR/vision frames,
        // even when the panel has to sit over the watched region.
        if (source is not null)
        {
            try
            {
                var windowImage = await WindowCapture.CaptureAsync(source.Handle, region, cancellationToken);
                if (!windowImage.IsEmpty)
                {
                    return windowImage;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch when (!task.BackgroundMode && !_autoBackground)
            {
                // Some GPU surfaces refuse PrintWindow. Fall back to the screen
                // for a foreground task; background mode still reports the error
                // so it cannot silently watch the wrong surface.
            }
        }

        if ((task.BackgroundMode || _autoBackground) && source is not null)
        {
            return await WindowCapture.CaptureAsync(source.Handle, region, cancellationToken);
        }

        return await _host.Capture.CaptureAsync(region, cancellationToken);
    }

    private static IReadOnlyList<WatchAction> AllowedActions(WatchTask task, IReadOnlyList<WatchAction> actions)
    {
        if (task.Skills is null ||
            !task.Skills.Any(skill => string.Equals(skill, "reflex", StringComparison.OrdinalIgnoreCase)))
        {
            return actions.Where(action => !string.Equals(action.Type, "repeat_click", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return actions;
    }

    private async Task<int> RepeatClickTextAsync(
        nint sourceHandle,
        PixelRect region,
        string text,
        int count,
        CancellationToken cancellationToken)
    {
        if (sourceHandle == nint.Zero || string.IsNullOrWhiteSpace(text) || count <= 0)
        {
            return 0;
        }

        var clicked = 0;
        _panel?.SetClickThrough(true);
        try
        {
            for (var i = 0; i < Math.Clamp(count, 1, 50); i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snapshot = await _uia.CaptureAsync(sourceHandle, region, cancellationToken);
                var anchor = snapshot.Anchors
                    .Where(item => string.Equals(item.Role, "Button", StringComparison.OrdinalIgnoreCase) &&
                                   item.Text.Contains(text, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(item => item.Width * item.Height)
                    .FirstOrDefault();
                if (anchor is null)
                {
                    break;
                }

                var x = region.Left + (int)Math.Round(Math.Clamp(anchor.X, 0, 1) * Math.Max(1, region.Width - 1));
                var y = region.Top + (int)Math.Round(Math.Clamp(anchor.Y, 0, 1) * Math.Max(1, region.Height - 1));
                if (!VirtualInput.Click(x, y, sourceHandle))
                {
                    break;
                }

                clicked++;
                await System.Threading.Tasks.Task.Delay(70, cancellationToken);
            }
        }
        finally
        {
            _panel?.SetClickThrough(false);
        }

        return clicked;
    }

    private async Task<WatchUiSnapshot> CaptureUiAsync(
        WatchTask task,
        PixelRect region,
        WindowSnapshot? source,
        CancellationToken cancellationToken)
    {
        if (!task.UseUiAutomation)
        {
            _lastUi = WatchUiSnapshot.Empty;
            _lastUiText = string.Empty;
            Volatile.Write(ref _lastUiElements, 0);
            Interlocked.Exchange(ref _lastUiMs, 0);
            return _lastUi;
        }

        var handle = source?.Handle ?? _sourceHandle;
        var snapshot = await _uia.CaptureAsync(handle, region, cancellationToken);
        _lastUi = snapshot;
        _lastUiText = snapshot.Text;
        Volatile.Write(ref _lastUiElements, snapshot.Elements);
        Interlocked.Exchange(ref _lastUiMs, snapshot.ElapsedMs);
        return snapshot;
    }

    private async Task<LoopObservation> ObserveAsync(
        WatchTask task,
        PixelRect region,
        WindowSnapshot? source,
        CancellationToken cancellationToken)
    {
        var image = await CaptureRegionAsync(task, region, source, cancellationToken);
        if (image.IsEmpty)
        {
            return new LoopObservation(image, string.Empty, [], WatchUiSnapshot.Empty);
        }

        var uiTask = CaptureUiAsync(task, region, source, cancellationToken);
        var ocr = await _host.Ocr.RecognizeAsync(image, _host.Settings.OcrLanguage, cancellationToken);
        var ui = await uiTask;
        var text = string.IsNullOrWhiteSpace(ocr.Text) ? ui.Text : ocr.Text;
        return new LoopObservation(image, text, BuildAnchors(ocr.Lines, image, ui.Anchors), ui);
    }

    private sealed record LoopObservation(
        CapturedImage Image,
        string Text,
        IReadOnlyList<WatchTextAnchor> Anchors,
        WatchUiSnapshot Ui);

    private async Task<string?> ExecuteActionsAsync(
        WatchTask task,
        WatchAgentResult result,
        int eventIndex,
        long latencyMs,
        int runId,
        CancellationToken cancellationToken)
    {
        if (!task.AllowActions || result.Actions.Count == 0)
        {
            return null;
        }

        if (!TryResolveLiveRegion(task, out var actionRegion, out var actionSource, out _))
        {
            _host.SetStatus("来源窗口或区域已变化，监看操作已取消。", true);
            return "[操作取消：来源窗口或区域已变化]";
        }

        var expectedHandle = actionSource?.Handle ??
                             (task.ParsedRegionMode == WatchRegionMode.ScreenRegion ? 0 : _sourceHandle);
        var foreground = WindowInfoService.GetForeground();
        if (!task.BackgroundMode &&
            !_autoBackground &&
            expectedHandle != 0 &&
            foreground?.Handle != expectedHandle &&
            foreground?.ProcessId == Environment.ProcessId)
        {
            SetForegroundWindow(expectedHandle);
            await System.Threading.Tasks.Task.Delay(180, cancellationToken);
            foreground = WindowInfoService.GetForeground();
        }

        if (!task.BackgroundMode &&
            !_autoBackground &&
            expectedHandle != 0 &&
            foreground?.Handle != expectedHandle)
        {
            _host.SetStatus("来源窗口已变化，监看操作已取消。", true);
            return "[操作取消：来源窗口已变化]";
        }

        var actions = result.Actions.Take(Math.Clamp(task.MaxActionsPerRun, 1, 3)).ToArray();
        WatchActionExecutionResult executed;
        _panel?.SetClickThrough(true);
        try
        {
            executed = await new WatchActionExecutor(
                    _host.Capture,
                    _visualizer,
                    HideForCaptureAsync,
                    RestoreAfterCaptureAsync,
                    RecordClipAsync,
                    _host.Settings.CaptureDirectory,
                    actionSource?.Handle ?? 0,
                    (text, count, ct) => RepeatClickTextAsync(actionSource?.Handle ?? 0, actionRegion, text, count, ct))
                .ExecuteAsync(AllowedActions(task, actions), actionRegion, cancellationToken);
        }
        finally
        {
            _panel?.SetClickThrough(false);
        }
        var details = executed.Details.Count == 0
            ? string.Empty
            : "：" + string.Join("；", executed.Details);
        var detail = $"[已执行 {executed.Executed} 个操作{details}]";
        if (executed.Files.Count > 0)
        {
            detail += "\n[文件]" + string.Join("\n", executed.Files);
        }

        if (eventIndex >= 0)
        {
            UpdateEvent(eventIndex, result.Action, result.DisplayText, "已完成", latencyMs, agent: AgentLabel(result));
        }

        if (executed.Executed > 0)
        {
            _followUpRequested = true;
        }

        return detail;
    }

    private async Task LoopAsync(int runId, CancellationToken cancellationToken)
    {
        var task = _task;
        if (task is null || !IsCurrent(runId))
        {
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
            var sampleMs = Math.Clamp(task.SampleIntervalMs, 100, 5000);
            if (task.AllowActions)
            {
                // A task that just clicked needs its verification frame quickly;
                // waiting the full user sampling interval dominates reaction time.
                sampleMs = Math.Min(sampleMs, 150);
            }

            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(sampleMs));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (!IsCurrent(runId))
                {
                    return;
                }

                if (task.MaxDurationMinutes > 0 &&
                    DateTimeOffset.UtcNow - _startedAt > TimeSpan.FromMinutes(Math.Clamp(task.MaxDurationMinutes, 1, 240)))
                {
                    _host.SetStatus("监看已到时间上限，自动停止。");
                    Stop("监看已到时间上限。", silent: true);
                    return;
                }

                if (_paused)
                {
                    if (_pausedBySource && TryResolveLiveRegion(task, out _, out _, out _))
                    {
                        _paused = false;
                        _pausedBySource = false;
                        _status = "监看中";
                        _host.SetStatus("监看中");
                        _host.RequestRefresh();
                    }
                    else
                    {
                        continue;
                    }
                }

                if (!TryResolveLiveRegion(task, out var region, out var source, out var pauseReason))
                {
                    if (!IsCurrent(runId))
                    {
                        return;
                    }

                    _host.Diagnostics.Write("watch.source_fail", new { reason = pauseReason, source = _sourceHandle, fgProcess = WindowInfoService.GetForeground()?.ProcessId });
                    if (!_paused)
                    {
                        _paused = true;
                        _pausedBySource = true;
                        _status = "已暂停：" + (pauseReason ?? "来源窗口不可用");
                        _host.SetStatus(_status, true);
                        _host.RequestRefresh();
                    }

                    continue;
                }

                if (!IsCurrent(runId))
                {
                    return;
                }

                _region = region;
                UpdateRegionFrame(region);
                if (!task.BackgroundMode)
                {
                    if (_autoBackground && _status != "后台继续")
                    {
                        _status = "后台继续";
                        SetActivity("后台观察来源窗口", "不抢占前台，继续执行任务", WatchActivityTone.Busy);
                        _host.SetStatus("来源窗口不在前台，已自动切换后台继续。");
                        _host.RequestRefresh();
                    }
                    else if (!_autoBackground && _status == "后台继续")
                    {
                        _status = "监看中";
                        SetActivity("正在观察来源窗口", "来源窗口已回到前台", WatchActivityTone.Neutral);
                        _host.SetStatus("来源窗口已回到前台，继续监看。");
                        _host.RequestRefresh();
                    }
                }

                if (_pendingText is not null && DateTimeOffset.UtcNow - _lastAiAt >= TimeSpan.FromSeconds(Math.Max(0, task.CooldownSeconds)))
                {
                    var pendingText = _pendingText;
                    var pendingPrevious = _pendingPrevious;
                    var pendingAnchors = _pendingAnchors;
                    var pendingImage = _pendingImage;
                    var index = _pendingEventIndex;
                    _pendingText = null;
                    _pendingPrevious = null;
                    _pendingAnchors = null;
                    _pendingImage = null;
                    _pendingEventIndex = -1;
                    await AnalyzeAsync(pendingText, pendingImage, index, pendingPrevious, runId, cancellationToken, pendingAnchors);
                    if (!IsCurrent(runId))
                    {
                        return;
                    }

                    continue;
                }

                // An Agent that just clicked or typed may need another round to
                // inspect the result and decide whether the task is complete.
                // Rounds are not capped here: the model's done flag, the user's
                // stop, a lost source, or the repeated-action guard ends the run.
                if (_followUpRequested &&
                    !string.IsNullOrWhiteSpace(_lastOcrText) &&
                    _lastImage is not null &&
                    DateTimeOffset.UtcNow - _lastAiAt >= TimeSpan.FromSeconds(Math.Max(0, task.CooldownSeconds)))
                {
                    _followUpRequested = false;
                    var followImage = _lastImage;
                    var followText = _lastOcrText;
                    var followAnchors = _lastAnchors;
                    try
                    {
                        // Re-read the region after the action; using the
                        // pre-action screenshot would make the second round
                        // blind to the result of the first one. UI Automation
                        // and OCR run in parallel so the verification frame is
                        // ready before the model round starts.
                        var freshImage = await CaptureRegionAsync(task, region, source, cancellationToken);
                        var freshUiTask = CaptureUiAsync(task, region, source, cancellationToken);
                        var freshOcrTask = _host.Ocr.RecognizeAsync(freshImage, _host.Settings.OcrLanguage, cancellationToken);
                        await System.Threading.Tasks.Task.WhenAll(freshUiTask, freshOcrTask);
                        var freshUi = await freshUiTask;
                        var freshOcr = await freshOcrTask;
                        var freshText = string.IsNullOrWhiteSpace(freshOcr.Text) ? freshUi.Text : freshOcr.Text;
                        if (freshImage is not null && !string.IsNullOrWhiteSpace(freshText))
                        {
                            followImage = freshImage;
                            followText = freshText;
                            followAnchors = BuildAnchors(freshOcr.Lines, freshImage, freshUi.Anchors);
                            _lastImage = freshImage;
                            _lastOcrText = freshText;
                            _lastAnchors = followAnchors;

                            // A click/tap that changed the frame will be picked up
                            // by the normal change detector on the next tick. Skip
                            // a redundant verification model call; only an
                            // unchanged frame needs the explicit continuation.
                            if (!ImageFingerprint.IsSimilar(
                                    ImageFingerprint.Compute(followImage),
                                    ImageFingerprint.Compute(freshImage),
                                    tolerance: 2))
                            {
                                continue;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Keep the previous observation if a transient capture
                        // fails; the bounded continuation can still inspect it.
                    }

                    var continuationText = followText +
                        "\n\n[系统] 这是上一轮操作后的继续检查。若目标已经完成，请结束；不要重复执行已经生效的操作。";
                    var followIndex = AddEvent(new WatchTimelineEvent(
                        NextSequence(),
                        DateTimeOffset.Now,
                        followText,
                        "处理中",
                        string.Empty,
                        "继续处理上一轮操作"));
                    _host.RequestRefresh();
                    await AnalyzeAsync(continuationText, followImage, followIndex, _lastStable, runId, cancellationToken, followAnchors);
                    if (!IsCurrent(runId))
                    {
                        return;
                    }

                    continue;
                }

                var image = await CaptureRegionAsync(task, region, source, cancellationToken);
                if (!IsCurrent(runId))
                {
                    return;
                }

                if (image.IsEmpty)
                {
                    _host.SetStatus("抓取不到监控区域，暂停。", true);
                    Pause("抓取不到监控区域");
                    continue;
                }

                var fingerprint = ImageFingerprint.Compute(image);
                if (_lastFingerprint is { } previousFingerprint &&
                    ImageFingerprint.Distance(previousFingerprint, fingerprint) <= 2)
                {
                    // The pixels are unchanged, so reuse the previous OCR text
                    // to satisfy the two-observation stability rule without
                    // paying for OCR on every sample.
                    if (_lastOcrText.Length > 0 &&
                        _detector.Observe(_lastOcrText, DateTimeOffset.UtcNow, out var cachedStable) &&
                        !string.Equals(cachedStable, _lastStable, StringComparison.Ordinal))
                    {
                        var cachedPrevious = _lastStable;
                        _lastStable = cachedStable;
                        _host.Diagnostics.Write("watch.stable_cached", new { length = cachedStable.Length });
                        if (!await HandleStableAsync(task, cachedStable, image, cachedPrevious, runId, cancellationToken, _lastAnchors))
                        {
                            return;
                        }
                    }

                    continue;
                }

                var uiTask = CaptureUiAsync(task, region, source, cancellationToken);
                var ocr = await _host.Ocr.RecognizeAsync(image, _host.Settings.OcrLanguage, cancellationToken);
                var ui = await uiTask;
                if (!IsCurrent(runId))
                {
                    return;
                }

                _host.Diagnostics.Write("watch.ocr", new { empty = ocr.IsEmpty, length = ocr.Text.Length, region = region.ToString(), uiElements = ui.Elements, uiMs = ui.ElapsedMs });
                var observedText = string.IsNullOrWhiteSpace(ocr.Text) ? ui.Text : ocr.Text;
                if (string.IsNullOrWhiteSpace(observedText))
                {
                    // Do not commit a fingerprint for a failed/empty OCR and UIA
                    // pass; otherwise an unchanged region would never be retried.
                    _lastFingerprint = null;
                    _lastOcrText = string.Empty;
                    continue;
                }

                _lastFingerprint = fingerprint;
                _lastOcrText = observedText;
                _lastImage = image;
                _lastAnchors = BuildAnchors(ocr.Lines, image, ui.Anchors);
                if (!_detector.Observe(observedText, DateTimeOffset.UtcNow, out var stable) ||
                    string.Equals(stable, _lastStable, StringComparison.Ordinal))
                {
                    continue;
                }

                var previousStable = _lastStable;
                _host.Diagnostics.Write("watch.stable", new { length = stable.Length });
                _lastStable = stable;
                _followUpRequested = false;
                _lastActionSignature = null;
                _repeatedActionCount = 0;
                _noActionRounds = 0;
                if (!await HandleStableAsync(task, stable, image, previousStable, runId, cancellationToken, _lastAnchors))
                {
                    return;
                }
            }
        }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!IsCurrent(runId))
                {
                    return;
                }

                _host.Diagnostics.Write("watch.failed", new { error = ex.GetType().Name });
                Pause("监看出错，正在重试：" + ex.Message);
                try
                {
                    await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (!IsCurrent(runId))
                {
                    return;
                }

                Resume();
            }
        }
    }

    private async Task<bool> HandleStableAsync(
        WatchTask task,
        string stable,
        CapturedImage image,
        string previousStable,
        int runId,
        CancellationToken cancellationToken,
        IReadOnlyList<WatchTextAnchor> anchors)
    {
        if (!IsCurrent(runId))
        {
            return false;
        }

        // A long screenshot is a user-triggered, destructive-ish screen
        // operation. Do not let a simultaneous model decision put a dialog
        // over the page while frames are being captured.
        if (_isCapturingLong)
        {
            return true;
        }

        var eventIndex = AddEvent(new WatchTimelineEvent(
            NextSequence(),
            DateTimeOffset.Now,
            stable,
            "待处理",
            string.Empty,
            task.AutoProcess ? "等待处理" : "待处理"));

        if (!task.AutoProcess)
        {
            _host.RequestRefresh();
            return true;
        }

        var cooldown = TimeSpan.FromSeconds(Math.Max(0, task.CooldownSeconds));
        if (DateTimeOffset.UtcNow - _lastAiAt < cooldown)
        {
            _pendingText = stable;
            _pendingImage = image;
            _pendingAnchors = anchors;
            _pendingEventIndex = eventIndex;
            _pendingPrevious = previousStable;
            UpdateEvent(eventIndex, "待处理", string.Empty, "冷却中");
            _host.RequestRefresh();
            return true;
        }

        await AnalyzeAsync(stable, image, eventIndex, previousStable, runId, cancellationToken, anchors);
        return IsCurrent(runId);
    }

    private async Task AnalyzeAsync(
        string sourceText,
        CapturedImage? image,
        int eventIndex,
        string? previousText = null,
        int runId = 0,
        CancellationToken cancellationToken = default,
        IReadOnlyList<WatchTextAnchor>? anchors = null,
        WatchTask? taskOverride = null)
    {
        var token = cancellationToken == default
            ? (_cts?.Token ?? CancellationToken.None)
            : cancellationToken;
        var task = taskOverride ?? _task;
        if (task is null || !IsCurrent(runId))
        {
            return;
        }

        if (eventIndex >= 0)
        {
            UpdateEvent(eventIndex, "处理中", string.Empty, "处理中");
        }

        if (task.MaxRequests > 0 && _requestCount >= task.MaxRequests)
        {
            if (taskOverride is null)
            {
                Stop("监看请求次数已达上限。");
            }

            return;
        }

        _requestCount++;
        _lastAiAt = DateTimeOffset.UtcNow;
        Interlocked.Increment(ref _roundCount);
        var stopwatch = Stopwatch.StartNew();
        _host.SetStatus($"监看 Agent 正在处理 · {task.Name}…");
        SetActivity("正在理解当前画面", $"第 {_roundCount} 轮 · 读取文本与控件", WatchActivityTone.Busy);
        _host.RequestRefresh();

        var promptText = sourceText;
        if (task.UseUiAutomation && !string.IsNullOrWhiteSpace(_lastUiText))
        {
            promptText += "\n\n【UI 控件树（来自可访问性树，优先使用）】\n" + _lastUiText;
        }
        var toolTrace = new List<WatchToolTrace>
        {
            new("截图", image is null ? "无截图" : $"{image.Width}×{image.Height}", 0, image is not null),
            new("OCR", $"{sourceText.Length} 字", 0, !string.IsNullOrWhiteSpace(sourceText))
        };
        if (task.UseUiAutomation)
        {
            toolTrace.Add(new WatchToolTrace(
                "控件树",
                _lastUiElements > 0 ? $"{_lastUiElements} 个元素" : (_lastUi.Error ?? "没有可用元素"),
                _lastUiMs,
                _lastUiElements > 0));
        }
        var history = SnapshotAgentHistory();
        var round = Volatile.Read(ref _roundCount);
        var compressed = false;
        var estimatedInput = TokenEstimator.Estimate(
            new[] { promptText, task.Instruction, previousText, string.Join("\n", history) });
        if (estimatedInput > ContextTokenLimit)
        {
            promptText = CompactForPrompt(promptText, ContextTokenLimit);
            estimatedInput = TokenEstimator.Estimate(
                new[] { promptText, task.Instruction, previousText, string.Join("\n", history) });
            Interlocked.Increment(ref _compressionCount);
            compressed = true;
        }

        Volatile.Write(ref _contextTokens, estimatedInput);
        _host.Diagnostics.Write("watch.context", new
        {
            round,
            history = history.Count,
            contextTokens = estimatedInput,
            compressed
        });
        var executedCount = 0;



        try
        {
            var separateModel = !string.IsNullOrWhiteSpace(task.ModelProviderId) &&
                                !string.IsNullOrWhiteSpace(task.Model);
            var usesGlobalModel = !separateModel ||
                                  (string.Equals(task.ModelProviderId, _host.Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(task.Model, _host.ActiveModel, StringComparison.OrdinalIgnoreCase));
            ImageAttachment? attachment = null;
            if (task.ParsedImagePolicy == WatchImagePolicy.OcrPlusScreenshot)
            {
                if (!usesGlobalModel)
                {
                    // Image consent is scoped to the globally active provider,
                    // endpoint and model. Never send a screenshot to a different
                    // watch model under an old grant.
                    _host.SetStatus("监看任务使用独立模型，未自动发送截图；如需视觉输入，请选择当前全局模型，或重新授权。", true);
                }
                else if (!_host.ActiveSupportsVision)
                {
                    _host.SetStatus("当前模型未声明视觉能力，本次只发送 OCR 文本。", true);
                }
                else if (!await _host.HasValidImageConsentAsync(token))
                {
                    _host.SetStatus("未授权发送截图，本次只发送 OCR 文本。", true);
                }
                else
                {
                    attachment = ImageAttachmentFactory.FromCaptured(image);
                    Volatile.Write(ref _lastUploadBytes, attachment?.Data.Length ?? 0);
                }
            }

            var (_, config, client, _) = separateModel
                ? await _host.CreateClientForProfileAsync(task.ModelProviderId, task.Model, token)
                : await _host.CreateActiveClientAsync(token);
            toolTrace.Add(new WatchToolTrace("模型", config.Model));
            SetActivity("正在思考下一步", $"{task.Name} · {config.Model}", WatchActivityTone.Busy);

            var reasoningDepth = task.ReasoningDepth ?? _host.EffectiveReasoningDepth;
            var coordinator = new WatchAgentCoordinator(new WatchModelSubAgentRunner(client, config, reasoningDepth));
            var result = await coordinator.RunAsync(
                task, promptText, previousText, attachment, Events, token, anchors,
                history, round, maxRounds: 0, lastStep: history.LastOrDefault());

            if (task.UseExternalAgent)
            {
                result = await AppendExternalAsync(task, sourceText, previousText, result, token);
            }

            if (task.UseCliAgent)
            {
                result = await AppendCliAgentAsync(task, sourceText, previousText, result, token);
            }

            stopwatch.Stop();
            Interlocked.Exchange(ref _lastLatencyMs, stopwatch.ElapsedMilliseconds);
            if (!IsCurrent(runId))
            {
                return;
            }

            var display = result.DisplayText;
            if (string.IsNullOrWhiteSpace(display))
            {
                display = "本次变化无需操作。";
            }

            var inputTokens = TokenEstimator.Estimate(new[] { promptText, task.Instruction, previousText });
            var outputTokens = TokenEstimator.Estimate(display);
            Interlocked.Add(ref _inputTokens, inputTokens);
            Interlocked.Add(ref _outputTokens, outputTokens);
            var usageProviderId = separateModel
                ? task.ModelProviderId
                : _host.Settings.ActiveProviderId;
            _host.Usage.Record(
                usageProviderId,
                config.Model,
                inputTokens,
                outputTokens,
                "watch",
                _host.EstimateCostUsd(usageProviderId, config.Model, inputTokens, outputTokens));

            if (eventIndex >= 0)
            {
                UpdateEvent(
                    eventIndex,
                    result.Action,
                    display,
                    "已完成",
                    stopwatch.ElapsedMilliseconds,
                    agent: AgentLabel(result),
                    steps: result.Steps,
                    tools: toolTrace);
            }

            if (task.AllowActions && result.Actions.Count > 0)
            {
                SetActivity("正在执行屏幕操作", $"{task.Name} · 第 {round} 轮", WatchActivityTone.Action);
                var actions = result.Actions.Take(Math.Clamp(task.MaxActionsPerRun, 1, 3)).ToArray();
                var live = TryResolveLiveRegion(task, out var actionRegion, out var actionSource, out _);
                // A fixed-screen task has no source window to restore; using a
                // stale _sourceHandle here would cancel every action whenever
                // the user moves to another window. Only window-follow tasks
                // need the source-window validation.
                var expectedHandle = actionSource?.Handle ??
                                     (task.ParsedRegionMode == WatchRegionMode.ScreenRegion ? 0 : _sourceHandle);
                var foreground = WindowInfoService.GetForeground();
                if (expectedHandle != 0 &&
                    !_autoBackground &&
                    foreground?.Handle != expectedHandle &&
                    foreground?.ProcessId == Environment.ProcessId)
                {
                    // Astra's own panel or a transient popup is in front.
                    // Restore the watched app before sending clicks or keys;
                    // never steal focus from an unrelated application.
                    SetForegroundWindow(expectedHandle);
                    await System.Threading.Tasks.Task.Delay(180);
                    foreground = WindowInfoService.GetForeground();
                }

                if (!live ||
                    (expectedHandle != 0 && !_autoBackground && foreground?.Handle != expectedHandle))
                {
                    display += "\n\n[操作取消：来源窗口或区域已变化]";
                    _host.SetStatus("来源窗口或区域已变化，监看操作已取消。", true);
                }
                else
                {
                    WatchActionExecutionResult executed;
                    _panel?.SetClickThrough(true);
                    try
                    {
                        executed = await new WatchActionExecutor(
                                _host.Capture,
                                _visualizer,
                                HideForCaptureAsync,
                                RestoreAfterCaptureAsync,
                                RecordClipAsync,
                                _host.Settings.CaptureDirectory,
                                expectedHandle,
                                (text, count, ct) => RepeatClickTextAsync(expectedHandle, actionRegion, text, count, ct))
                            .ExecuteAsync(AllowedActions(task, actions), actionRegion, token);
                    }
                    finally
                    {
                        _panel?.SetClickThrough(false);
                    }
                    executedCount = executed.Executed;
                    toolTrace.Add(new WatchToolTrace(
                        "操作",
                        executed.Details.Count == 0 ? "没有可用动作" : string.Join("；", executed.Details),
                        0,
                        executed.Executed > 0));
                    var details = executed.Details.Count == 0
                        ? string.Empty
                        : "：" + string.Join("；", executed.Details);
                    display += $"\n\n[已执行 {executed.Executed} 个操作{details}]";
                    if (executed.Files.Count > 0)
                    {
                        display += "\n[文件]" + string.Join("\n", executed.Files);
                    }

                    _host.SetStatus($"监看操作已执行 {executed.Executed} 个。");
                    if (executed.Executed > 0 && !result.Done)
                    {
                        _followUpRequested = true;
                    }

                    // A model can get stuck re-issuing the same click/type
                    // against an unchanged frame. That is not a task budget;
                    // stop only after the same action has failed to advance
                    // the screen three times.
                    var signature = string.Join("|", actions.Select(action =>
                        $"{action.Type}:{action.X:0.##}:{action.Y:0.##}:{action.Text}:{action.Key}:{action.Amount}"));
                    if (string.Equals(signature, _lastActionSignature, StringComparison.Ordinal))
                    {
                        _repeatedActionCount++;
                    }
                    else
                    {
                        _lastActionSignature = signature;
                        _repeatedActionCount = 0;
                    }

                    if (_repeatedActionCount >= 2)
                    {
                        _followUpRequested = false;
                        _host.SetStatus("连续重复同一操作，监看已停止。", true);
                    }
                }

                if (eventIndex >= 0)
                {
                    UpdateEvent(
                        eventIndex,
                        result.Action,
                        display,
                        "已完成",
                        stopwatch.ElapsedMilliseconds,
                        agent: AgentLabel(result),
                        steps: result.Steps,
                        tools: toolTrace);
                }
            }

            if (result.Done)
            {
                _followUpRequested = false;
                _noActionRounds = 0;
                SetActivity("任务已完成", $"第 {round} 轮 · 等待你的下一步指令", WatchActivityTone.Success);
            }
            else if (task.AllowActions && executedCount == 0)
            {
                // An invalid or unexecutable action is still a failed step. Let
                // the model see the result of that failure and choose another
                // action; three no-progress rounds stop the loop.
                _noActionRounds++;
                if (_noActionRounds <= 3)
                {
                    _followUpRequested = true;
                }
                else
                {
                    _followUpRequested = false;
                    _host.SetStatus("Agent 连续没有推进任务，监看继续等待画面变化。", true);
                }
            }
            else
            {
                _noActionRounds = 0;
            }

            var actionSummary = result.Actions.Count == 0
                ? "无动作"
                : string.Join(", ", result.Actions.Select(action =>
                    action.Type + (string.IsNullOrWhiteSpace(action.Key) ? string.Empty : ":" + action.Key)));
            AppendAgentHistory(
                $"第{round}轮：{result.Action}；{result.Summary}；动作 {actionSummary}；已执行 {executedCount}；done={result.Done}；画面：{ShortenOneLine(sourceText, 140)}");

            if (task.Notify || result.Notify)
            {
                _host.Notify("Astra 监看 · " + task.Name, display);
            }

            if (task.Sound)
            {
                System.Media.SystemSounds.Exclamation.Play();
            }

            if (task.CopyToClipboard && !string.IsNullOrWhiteSpace(display))
            {
                try
                {
                    await _host.Clipboard.SetTextAsync(display);
                }
                catch
                {
                    // Clipboard can be temporarily unavailable; timeline still has the result.
                }
            }

            _host.SetStatus($"监看完成 · {task.Name}");
            if (!result.Done)
            {
                SetActivity(
                    "正在等待下一次变化",
                    $"{stopwatch.ElapsedMilliseconds} ms · 第 {round} 轮",
                    WatchActivityTone.Neutral);
            }
        }
        catch (OperationCanceledException)
        {
            SetActivity("监看已取消", "请求已取消", WatchActivityTone.Neutral);
            if (IsCurrent(runId) && eventIndex >= 0)
            {
                UpdateEvent(eventIndex, "取消", string.Empty, "已取消", stopwatch.ElapsedMilliseconds);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            Interlocked.Exchange(ref _lastLatencyMs, stopwatch.ElapsedMilliseconds);
            SetActivity("处理遇到问题", ex.Message, WatchActivityTone.Error);
            if (!IsCurrent(runId))
            {
                return;
            }

            if (eventIndex >= 0)
            {
                UpdateEvent(eventIndex, "失败", string.Empty, "失败", stopwatch.ElapsedMilliseconds, ex.Message);
            }

            _host.SetStatus("监看请求失败：" + ex.Message, true);
        }
        finally
        {
            _host.RequestRefresh();
        }
    }

    private void ResetAgentHistory()
    {
        lock (_agentHistoryGate)
        {
            _agentHistory.Clear();
        }

        _lastActionSignature = null;
        _repeatedActionCount = 0;
        _noActionRounds = 0;
    }

    private IReadOnlyList<string> SnapshotAgentHistory()
    {
        lock (_agentHistoryGate)
        {
            return _agentHistory.TakeLast(12).ToArray();
        }
    }

    private void AppendAgentHistory(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return;
        }

        lock (_agentHistoryGate)
        {
            _agentHistory.Add(entry.Length > 360 ? entry[..360] + "…" : entry);
            if (_agentHistory.Count > 24)
            {
                _agentHistory.RemoveRange(0, _agentHistory.Count - 24);
            }
        }
    }

    private static string CompactForPrompt(string text, int tokenLimit)
    {
        var maxChars = Math.Max(1600, tokenLimit * 4);
        if (text.Length <= maxChars)
        {
            return text;
        }

        var head = text[..(maxChars * 2 / 3)];
        var tailLength = Math.Max(200, maxChars / 6);
        var tail = text[^tailLength..];
        return head + "\n…[上下文已自动压缩]…\n" + tail;
    }

    private static string ShortenOneLine(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = string.Join(" ", text
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= max ? normalized : normalized[..max] + "…";
    }

    private static IReadOnlyList<WatchTextAnchor> BuildAnchors(
        IReadOnlyList<OcrLine> lines,
        CapturedImage image,
        IReadOnlyList<WatchTextAnchor>? uiAnchors = null)
    {
        if ((lines.Count == 0 && (uiAnchors is null || uiAnchors.Count == 0)) ||
            image.Width <= 0 ||
            image.Height <= 0)
        {
            return [];
        }

        var anchors = new List<WatchTextAnchor>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (uiAnchors is { Count: > 0 })
        {
            foreach (var anchor in uiAnchors)
            {
                var text = (anchor.Text ?? string.Empty).Trim();
                if (text.Length < 1 || !seen.Add("ui|" + text + "|" + anchor.Role))
                {
                    continue;
                }

                anchors.Add(anchor with
                {
                    Text = text.Length > 80 ? text[..80] : text,
                    X = Math.Clamp(anchor.X, 0, 1),
                    Y = Math.Clamp(anchor.Y, 0, 1),
                    Width = Math.Clamp(anchor.Width, 0, 1),
                    Height = Math.Clamp(anchor.Height, 0, 1)
                });
            }
        }

        foreach (var line in lines)
        {
            var text = (line.Text ?? string.Empty).Trim();
            if (text.Length < 2 || seen.Contains("ocr|" + text) || anchors.Any(anchor =>
                    string.Equals(anchor.Text, text, StringComparison.Ordinal)))
            {
                continue;
            }

            var bounds = line.Bounds;
            if (bounds.IsEmpty || bounds.Width <= 2 || bounds.Height <= 2)
            {
                continue;
            }

            var x = Math.Clamp((bounds.Left + bounds.Width / 2.0) / image.Width, 0, 1);
            var y = Math.Clamp((bounds.Top + bounds.Height / 2.0) / image.Height, 0, 1);
            seen.Add("ocr|" + text);
            anchors.Add(new WatchTextAnchor(
                text.Length > 80 ? text[..80] : text,
                x,
                y,
                Math.Clamp(bounds.Width / (double)image.Width, 0, 1),
                Math.Clamp(bounds.Height / (double)image.Height, 0, 1)));
        }

        return anchors
            .OrderBy(anchor => anchor.Y)
            .ThenBy(anchor => anchor.X)
            .Take(60)
            .ToArray();
    }

    private static string ActionDescription(WatchAction action) => action.Type switch
    {
        "click" => $"点击 ({action.X:0.##}, {action.Y:0.##})",
        "type" => "输入文字：" + (action.Text ?? string.Empty),
        "scroll" => $"滚动 {(action.Amount > 0 ? "向下" : "向上")} {Math.Abs(action.Amount):0.#} 格",
        "key" => "按下 " + action.Key,
        "wait" => $"等待 {action.Milliseconds} ms",
        "screenshot" => "截取当前区域",
        "long_screenshot" => $"生成浏览器长图（最多 {action.Pages} 屏）",
        _ => action.Type
    };

    private async Task<WatchAgentResult> AppendCliAgentAsync(
        WatchTask task,
        string sourceText,
        string? previousText,
        WatchAgentResult localResult,
        CancellationToken cancellationToken)
    {
        var agent = ExternalAgentCatalog.Find(task.CliAgentKey);
        if (agent is null || !ExternalAgentCatalog.IsInstalled(agent))
        {
            return localResult with
            {
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("cli-agent", string.Empty, "外部 CLI Agent 未安装或不可用"))
                    .ToArray()
            };
        }

        try
        {
            var prompt = ExternalAgentLauncher.BuildWatchPrompt(task, sourceText, previousText, localResult);
            var launch = await ExternalAgentLauncher
                .LaunchPromptAsync(agent, prompt, cancellationToken)
                .ConfigureAwait(false);
            var note = $"[外部 CLI Agent] {launch.Message}";
            var answer = string.IsNullOrWhiteSpace(localResult.Translation)
                ? localResult.Answer + "\n\n" + note
                : localResult.Answer;
            var translation = string.IsNullOrWhiteSpace(localResult.Translation)
                ? localResult.Translation
                : localResult.Translation + "\n\n" + note;
            return localResult with
            {
                Answer = answer,
                Translation = translation,
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("cli-agent", launch.Message, launch.Ok ? null : launch.Message))
                    .ToArray()
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return localResult with
            {
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("cli-agent", string.Empty, ex.Message))
                    .ToArray()
            };
        }
    }

    private async Task<WatchAgentResult> AppendExternalAsync(
        WatchTask task,
        string sourceText,
        string? previousText,
        WatchAgentResult localResult,
        CancellationToken cancellationToken)
    {
        var server = _host.Settings.ExternalMcpServers.FirstOrDefault(item =>
            string.Equals(item.Id, task.ExternalServerId, StringComparison.Ordinal) && item.Enabled);
        var toolName = !string.IsNullOrWhiteSpace(task.ExternalToolName)
            ? task.ExternalToolName
            : server?.DefaultTool;
        if (server is null || string.IsNullOrWhiteSpace(toolName))
        {
            return localResult with
            {
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("external", string.Empty, "外部 MCP 未配置或已禁用"))
                    .ToArray()
            };
        }

        try
        {
            var prompt = WatchAgentPrompts.BuildExternalQuestion(task, sourceText, previousText, localResult);
            var arguments = new Dictionary<string, object?>
            {
                ["text"] = sourceText,
                ["task"] = task.Instruction,
                ["prompt"] = prompt,
                ["answer"] = localResult.Answer,
                ["translation"] = localResult.Translation
            };
            var output = await _host.CallExternalMcpAsync(server, toolName, arguments, cancellationToken);
            output = output.Length > 8000 ? output[..8000] + "\n…" : output;
            var suffix = "\n\n[外部 Agent]\n" + output;
            var translation = string.IsNullOrWhiteSpace(localResult.Translation)
                ? localResult.Translation
                : localResult.Translation + suffix;
            var answer = string.IsNullOrWhiteSpace(localResult.Translation)
                ? localResult.Answer + suffix
                : localResult.Answer;
            return localResult with
            {
                Answer = answer,
                Translation = translation,
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("external", output))
                    .ToArray()
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _host.SetStatus("外部 MCP 调用失败：" + ex.Message, true);
            return localResult with
            {
                Steps = localResult.Steps
                    .Append(new WatchAgentStep("external", string.Empty, ex.Message))
                    .ToArray()
            };
        }
    }

    private static string? AgentLabel(WatchAgentResult result) =>
        result.Steps.Count == 0 ? null : string.Join(" + ", result.Steps.Select(step => step.Role));

    private bool TryResolveLiveRegion(
        WatchTask task,
        out PixelRect region,
        out WindowSnapshot? source,
        out string? pauseReason)
    {
        region = PixelRect.Empty;
        source = null;
        pauseReason = null;
        if (task.ParsedRegionMode == WatchRegionMode.ScreenRegion)
        {
            _autoBackground = false;
            region = task.ScreenRect?.ToPixelRect() ?? _region;
            if (task.BackgroundMode)
            {
                source = _sourceHandle != 0 ? WindowInfoService.FromHandle(_sourceHandle) : null;
                if (source is null)
                {
                    source = FindSource(task);
                    if (source is not null)
                    {
                        _sourceHandle = source.Handle;
                    }
                }
            }

            return !region.IsEmpty;
        }

        source = _sourceHandle != 0 ? WindowInfoService.FromHandle(_sourceHandle) : null;
        if (source is null)
        {
            source = FindSource(task);
            if (source is not null)
            {
                _sourceHandle = source.Handle;
            }
        }

        if (source is null)
        {
            pauseReason = "来源窗口已关闭";
            return false;
        }

        if (!NativeMethodsInterop.IsVisibleAndNotMinimized(source.Handle))
        {
            pauseReason = "来源窗口已最小化";
            return false;
        }

        // A foreground app switch must not stop the task. PrintWindow and UIA
        // read the source window without activating it; the loop keeps running
        // in the background and returns to the normal path when the source is
        // foreground again. Explicit background tasks keep their existing mode.
        var foreground = WindowInfoService.GetForeground();
        _autoBackground = !task.BackgroundMode && foreground?.Handle != source.Handle;

        var relative = task.RelativeRect;
        region = relative is null
            ? new PixelRect(source.Bounds.Left + Math.Max(0, _region.Left - source.Bounds.Left), source.Bounds.Top + Math.Max(0, _region.Top - source.Bounds.Top), _region.Width, _region.Height)
            : new PixelRect(
                source.Bounds.Left + relative.Left,
                source.Bounds.Top + relative.Top,
                relative.Width,
                relative.Height);
        return !region.IsEmpty;
    }

    private PixelRect ResolveRegion(WatchTask task, SelectionSession? session, WindowSnapshot? source, out nint sourceHandle)
    {
        sourceHandle = source?.Handle ?? 0;
        if (task.ParsedRegionMode == WatchRegionMode.ScreenRegion && task.ScreenRect is not null)
        {
            return task.ScreenRect.ToPixelRect();
        }

        if (session is not null)
        {
            return session.Rect;
        }

        if (source is not null && task.RelativeRect is not null)
        {
            return new PixelRect(
                source.Bounds.Left + task.RelativeRect.Left,
                source.Bounds.Top + task.RelativeRect.Top,
                task.RelativeRect.Width,
                task.RelativeRect.Height);
        }

        return task.ScreenRect?.ToPixelRect() ?? PixelRect.Empty;
    }

    private WindowSnapshot? FindSource(WatchTask task)
    {
        if (string.IsNullOrWhiteSpace(task.SourceProcess))
        {
            return null;
        }

        WindowSnapshot? fallback = null;
        foreach (var process in Process.GetProcessesByName(task.SourceProcess))
        {
            try
            {
                if (process.MainWindowHandle == 0)
                {
                    continue;
                }

                var snapshot = WindowInfoService.FromHandle(process.MainWindowHandle);
                if (snapshot is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(task.SourceTitle) ||
                    snapshot.Title.Contains(task.SourceTitle, StringComparison.OrdinalIgnoreCase))
                {
                    return snapshot;
                }

                fallback ??= snapshot;
            }
            finally
            {
                process.Dispose();
            }
        }

        return fallback;
    }

    private void SetActivity(string text, string detail, WatchActivityTone tone)
    {
        _activity = text;
        _activityDetail = detail;
        _activityTone = tone;
    }

    private int AddEvent(WatchTimelineEvent item)
    {
        lock (_eventsGate)
        {
            _events.Add(item);
            if (_events.Count > 200)
            {
                _events.RemoveRange(0, _events.Count - 200);
            }

            return _events.Count - 1;
        }
    }

    private void UpdateEvent(
        int index,
        string action,
        string answer,
        string status,
        long latency = 0,
        string? error = null,
        string? agent = null,
        IReadOnlyList<WatchAgentStep>? steps = null,
        IReadOnlyList<WatchToolTrace>? tools = null)
    {
        lock (_eventsGate)
        {
            if (index < 0 || index >= _events.Count)
            {
                return;
            }

            var existing = _events[index];
            _events[index] = existing with
            {
                Action = action,
                Answer = answer,
                Status = status,
                LatencyMs = latency,
                Error = error,
                Agent = agent,
                Steps = steps ?? existing.Steps,
                Tools = tools ?? existing.Tools
            };
        }
    }

    private bool IsCurrent(int runId) => Volatile.Read(ref _runId) == runId;

    private int NextSequence() => Interlocked.Increment(ref _nextSequence);
}

internal static class NativeMethodsInterop
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(nint handle);

    public static bool IsVisibleAndNotMinimized(nint handle) =>
        IsWindowVisible(handle) && !IsIconic(handle);
}
