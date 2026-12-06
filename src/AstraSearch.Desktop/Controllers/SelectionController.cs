// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows.Forms;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Export;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Desktop.Experience;
using AstraSearch.Desktop.Export;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Windows.Win32;
using System.Windows.Media.Imaging;

namespace AstraSearch.Desktop.Controllers;

public sealed class SelectionController
{
    private readonly AppHost _host;
    private readonly List<SelectionOverlay> _overlays = [];
    private readonly Dictionary<string, CapturedImage> _frozenBackdrops = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _frozenGate = new();
    private WindowSnapshot? _source;
    private bool _busy;
    private bool _finishing;
    private bool _experienceOpen;
    private bool _closingExperience;
    private SelectionOverlay? _resultOverlay;
    private SelectionPanelWindow? _panel;
    private SelectionToolbarWindow? _toolbar;
    private CompareResultWindow? _compare;
    private SelectionAction _action = SelectionAction.Manual;
    private SelectionOutputMode _outputMode = SelectionOutputMode.Overlay;
    private string? _targetLanguage;
    private int _resizeGeneration;
    private CancellationTokenSource? _resizeCts;
    private CancellationTokenSource? _selectionCts;
    private TaskCompletionSource<SelectionSession?>? _agentRequest;
    private bool _translationHidden;

    public SelectionController(AppHost host)
    {
        _host = host;
        _host.Changed += OnHostChanged;
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (_experienceOpen)
        {
            RefreshOutput();
        }
    }

    public bool IsActive => _busy;
    public bool ExperienceOpen => _experienceOpen;
    public SelectionOutputMode OutputMode => _outputMode;
    public bool TranslationHidden => _translationHidden;
    public SelectionToolbarWindow? ToolbarWindow => _toolbar;
    public SelectionPanelWindow? PanelWindow => _panel;
    public CompareResultWindow? CompareWindow => _compare;

    public event EventHandler? SelectionStarting;
    public event EventHandler? ExperienceReady;
    public event EventHandler? ExperienceClosed;
    public event EventHandler? OutputModeChanged;

    public bool CanToggleTranslation =>
        _experienceOpen &&
        _host.Session is { Action: SelectionAction.Translate, OutputMode: SelectionOutputMode.Overlay, AnswerState: AnswerState.Complete } session &&
        session.Result is { IsEmpty: false };

    /// <summary>
    /// Overlay translation has already been paid for. Let the user pull the
    /// translated paint off the frozen frame to read the source, then paint the
    /// same result again without another model call.
    /// </summary>
    public void ToggleTranslationSource()
    {
        if (!CanToggleTranslation || _resultOverlay is null)
        {
            return;
        }

        _translationHidden = !_translationHidden;
        if (_translationHidden)
        {
            _resultOverlay.ClearResult();
            _host.SetStatus("已临时显示原文；重新显示译文不会再次请求模型。");
        }
        else
        {
            _resultOverlay.ShowResult(_host.Session!);
            _host.SetStatus("已恢复译文。");
        }

        _toolbar?.Refresh();
    }

    public Task<SelectionSession?> RequestSelectionAsync()
    {
        if (_busy)
        {
            return Task.FromResult<SelectionSession?>(null);
        }

        _agentRequest = new TaskCompletionSource<SelectionSession?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = BeginAsync(SelectionAction.Manual, null, null, fromMainWindow: false);
        return _agentRequest.Task;
    }

    public Task BeginAsync(bool fromMainWindow = false) =>
        BeginAsync(SelectionAction.Manual, null, null, fromMainWindow);

    public Task BeginAsync(HotkeyProfile profile, bool fromMainWindow = false)
    {
        var mode = string.Equals(profile.OutputMode, "default", StringComparison.OrdinalIgnoreCase)
            ? HotkeyProfile.ParseOutputMode(_host.Settings.DefaultOutputMode)
            : profile.ParsedOutputMode;
        return BeginAsync(profile.ParsedAction, mode, profile.TargetLanguage, fromMainWindow);
    }

    public async Task BeginAsync(
        SelectionAction action,
        SelectionOutputMode? outputMode = null,
        string? targetLanguage = null,
        bool fromMainWindow = false)
    {
        if (_busy)
        {
            return;
        }

        if (_experienceOpen)
        {
            CloseExperience();
        }

        _host.CancelIdleCleanup();

        _busy = true;
        _finishing = false;
        _experienceOpen = false;
        _translationHidden = false;
        _action = action == SelectionAction.Manual && _host.Settings.AutoAnswer
            ? SelectionAction.Answer
            : action;
        _outputMode = outputMode ?? HotkeyProfile.ParseOutputMode(_host.Settings.DefaultOutputMode);
        _outputMode = NormalizeModeForAction(_action, _outputMode);
        _targetLanguage = targetLanguage;
        _overlays.Clear();
        try
        {
            // Give the onboarding coach one chance to hide its highlight
            // before the screen is frozen for selection.
            SelectionStarting?.Invoke(this, EventArgs.Empty);

            // Hide the main window synchronously before taking the frame. The
            // frame is captured before any overlay exists, so the user's desktop
            // is frozen from the moment the hotkey is handled.
            _host.Main?.Hide();
            _source = WindowInfoService.GetRootWindowUnderCursor() ?? WindowInfoService.GetForeground();
            if (_source is not null && _source.ProcessId == Environment.ProcessId)
            {
                _source = null;
            }

            var monitors = MonitorService.GetAll();
            lock (_frozenGate)
            {
                _frozenBackdrops.Clear();
            }

            var captureTasks = monitors.Select(async monitor =>
            {
                try
                {
                    var frozen = await _host.Capture.CaptureAsync(monitor.Bounds);
                    if (!frozen.IsEmpty)
                    {
                        lock (_frozenGate)
                        {
                            _frozenBackdrops[monitor.DeviceName] = frozen;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _host.Diagnostics.Write("selection.freeze_failed", new { error = ex.GetType().Name, monitor = monitor.DeviceName });
                }
            });
            await Task.WhenAll(captureTasks);

            foreach (var monitor in monitors)
            {
                CapturedImage? frozen;
                lock (_frozenGate)
                {
                    _frozenBackdrops.TryGetValue(monitor.DeviceName, out frozen);
                }

                var overlay = new SelectionOverlay(
                    monitor,
                    _host.Settings.CursorStyle,
                    _host.Settings.SelectionLineStyle,
                    _host.Theme.IsNight,
                    frozen,
                    _action == SelectionAction.Watch
                        ? _host.Settings.SelectionDimWatch
                        : _host.Settings.SelectionDimNormal);
                overlay.Completed += OnCompleted;
                overlay.Cancelled += OnCancelled;
                overlay.Trace = message => _host.Diagnostics.Write("overlay.trace", new { message });
                _overlays.Add(overlay);
                overlay.Show();
                overlay.PositionOnMonitor();
            }

            var cursor = System.Windows.Forms.Cursor.Position;
            var targetOverlay = _overlays.FirstOrDefault(o => o.Monitor.Bounds.Contains(cursor.X, cursor.Y)) ?? _overlays[0];
            targetOverlay.ShowHint();
            targetOverlay.Activate();
            targetOverlay.Focus();
            _host.SetStatus(action == SelectionAction.Watch
                ? "拖选监控区域，松开后配置任务，Esc 取消"
                : "拖动选取区域，松开查看结果，Esc 取消");
        }
        catch (Exception ex)
        {
            _host.Diagnostics.Write("selection.failed", new { error = ex.GetType().Name });
            _agentRequest?.TrySetResult(null);
            _agentRequest = null;
            Cancel();
            _host.SetStatus("框选启动失败：" + ex.Message, true);
        }
    }

    private async void OnCompleted(object? sender, PixelRect rect)
    {
        if (_finishing)
        {
            return;
        }

        _finishing = true;
        _selectionCts?.Cancel();
        _selectionCts?.Dispose();
        var selectionCts = new CancellationTokenSource();
        _selectionCts = selectionCts;
        var token = selectionCts.Token;
        var source = _source;
        // Determine the source from the completed selection, not from the
        // cursor position that started the overlay. The latter is usually the
        // Astra button/menu, which would wrongly bind a watch task to Astra
        // itself. The overlay owns the selection point, so skip this process
        // and ask for the next top-level window under the selection centre.
        var probeX = rect.Left + Math.Max(1, rect.Width / 2);
        var probeY = rect.Top + Math.Max(1, rect.Height / 2);
        var selectionSource = WindowInfoService.GetRootWindowUnderPoint(probeX, probeY, Environment.ProcessId, skipAuxiliary: true);
        if (selectionSource is not null)
        {
            source = selectionSource;
        }
        else if (source is null || source.ProcessId == Environment.ProcessId)
        {
            source = WindowInfoService.GetForeground();
            if (source?.ProcessId == Environment.ProcessId)
            {
                source = null;
            }
        }

        _source = source;
        if (sender is not SelectionOverlay activeOverlay)
        {
            _finishing = false;
            if (ReferenceEquals(_selectionCts, selectionCts))
            {
                _selectionCts = null;
            }

            selectionCts.Dispose();
            return;
        }

        try
        {
            // Other monitors are no longer part of this selection. The active
            // monitor stays alive as the frozen result stage.
            CloseInactiveOverlays(activeOverlay);

            CapturedImage? image = null;
            lock (_frozenGate)
            {
                if (_frozenBackdrops.TryGetValue(activeOverlay.Monitor.DeviceName, out var frozen))
                {
                    try
                    {
                        var local = PixelRect.FromEdges(
                            rect.Left - activeOverlay.Monitor.Bounds.Left,
                            rect.Top - activeOverlay.Monitor.Bounds.Top,
                            rect.Right - activeOverlay.Monitor.Bounds.Left,
                            rect.Bottom - activeOverlay.Monitor.Bounds.Top);
                        image = frozen.Crop(local);
                    }
                    catch (Exception ex)
                    {
                        _host.Diagnostics.Write("selection.frozen_crop_failed", new { error = ex.GetType().Name });
                    }
                }
            }

            if (image is null)
            {
                // Fallback only when the freeze frame was unavailable. This is
                // the old path and is deliberately not used on the happy path.
                await Task.Delay(32, token);
                image = await _host.Capture.CaptureAsync(rect, token);
            }

            token.ThrowIfCancellationRequested();
            _host.SetStatus("正在识别选区…");
            var ocr = await _host.Ocr.RecognizeAsync(image, _host.Settings.OcrLanguage, token);
            token.ThrowIfCancellationRequested();
            var session = new SelectionSession(
                Guid.NewGuid(),
                1,
                rect,
                source?.Handle ?? 0,
                source?.ProcessId ?? 0,
                source?.Title,
                ocr.Text,
                DateTimeOffset.UtcNow,
                ocr.Lines)
            {
                Image = image,
                Action = _action,
                OutputMode = _outputMode,
                TargetLanguage = _targetLanguage
            };

            _host.SetSession(session, image);
            _agentRequest?.TrySetResult(session);
            _agentRequest = null;
            _busy = false;

            if (_action == SelectionAction.Watch)
            {
                // Watch mode is not a frozen single-shot experience. End the
                // selection stage first, then configure the saved task beside
                // the live region.
                CloseExperience(clearSession: false);
                await _host.Watch.BeginSetupAsync(session);
                return;
            }

            _experienceOpen = true;
            _translationHidden = false;
            _resultOverlay = activeOverlay;
            activeOverlay.EnterResultMode(
                rect,
                closeOnOutside: IsOutsideClose,
                requireDoubleClickOutside: _host.Settings.DoubleClickOutsideClose);
            activeOverlay.DismissRequested += OnDismissRequested;
            activeOverlay.Resized += OnResized;
            activeOverlay.ResultInteraction += (_, _) =>
            {
                if (_outputMode == SelectionOutputMode.Panel)
                {
                    _panel?.Activate();
                }
                else
                {
                    _toolbar?.Activate();
                }
            };
            activeOverlay.ShowResult(session);

            if (_outputMode == SelectionOutputMode.Panel)
            {
                _panel = new SelectionPanelWindow(_host);
                _panel.ShowFor(rect);
            }
            else
            {
                _toolbar = new SelectionToolbarWindow(_host);
                _toolbar.ShowFor(rect);
            }

            ApplyOutputMode(_outputMode, session);
            _host.Diagnostics.Write("experience.surface_shown", new
            {
                mode = _outputMode.ToString(),
                action = _action.ToString(),
                panel = _panel?.IsVisible == true,
                toolbar = _toolbar?.IsVisible == true
            });

            ExperienceReady?.Invoke(this, EventArgs.Empty);

            _host.SetStatus(ocr.IsEmpty
                ? "未识别到可读文字，可以重新框选。"
                : $"已识别 {ocr.Text.Length} 个字符 · {ocr.Duration.TotalMilliseconds:F0} ms");

            if (ocr.IsEmpty)
            {
                return;
            }

            var attachment = string.Equals(_host.Settings.ImageSendMode, "off", StringComparison.OrdinalIgnoreCase)
                ? null
                : ImageAttachmentFactory.FromCaptured(image);
            switch (_action)
            {
                case SelectionAction.Answer:
                    _ = _host.Answer.AskAsync(null, attachment, auto: true);
                    break;
                case SelectionAction.Translate:
                    _ = _host.Answer.TranslateAsync(_targetLanguage ?? _host.Settings.AutoTranslateTarget, attachment, auto: true);
                    break;
                case SelectionAction.Smart:
                    _ = _host.Answer.SmartAsync(attachment, auto: true);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            CloseOverlays();
            _busy = false;
            _experienceOpen = false;
            _host.SetStatus("已取消框选");
        }
        catch (Exception ex)
        {
            _host.Diagnostics.Write("capture.failed", new { error = ex.GetType().Name });
            _host.SetStatus("抓取或识别失败：" + ex.Message, true);
            CloseExperience(clearSession: false);
        }
        finally
        {
            _finishing = false;
            if (ReferenceEquals(_selectionCts, selectionCts))
            {
                _selectionCts = null;
            }

            selectionCts.Dispose();
        }
    }

    /// <summary>
    /// The compact strip has no text field. Follow-up is the one action that
    /// intentionally opens the full panel for text entry.
    /// </summary>
    private async void OnResized(object? sender, PixelRect rect)
    {
        if (sender is not SelectionOverlay overlay || !_experienceOpen || _host.Session is not { } current)
        {
            return;
        }

        CancellationTokenSource? resizeCts = null;
        try
        {
            _host.Answer.Cancel();
            var generation = Interlocked.Increment(ref _resizeGeneration);
            _resizeCts?.Cancel();
            resizeCts = new CancellationTokenSource();
            _resizeCts = resizeCts;
            var token = resizeCts.Token;
            var hadResult = current.Result is { IsEmpty: false } ||
                            !string.IsNullOrWhiteSpace(current.CurrentAnswer);
            var source = current.SourceWindow != 0
                ? WindowInfoService.FromHandle(current.SourceWindow)
                : null;
            CapturedImage? image = null;
            lock (_frozenGate)
            {
                if (_frozenBackdrops.TryGetValue(overlay.Monitor.DeviceName, out var frozen))
                {
                    var local = PixelRect.FromEdges(
                        rect.Left - overlay.Monitor.Bounds.Left,
                        rect.Top - overlay.Monitor.Bounds.Top,
                        rect.Right - overlay.Monitor.Bounds.Left,
                        rect.Bottom - overlay.Monitor.Bounds.Top);
                    image = frozen.Crop(local);
                }
            }

            image ??= await _host.Capture.CaptureAsync(rect, token);
            if (image.IsEmpty)
            {
                return;
            }

            var ocr = await _host.Ocr.RecognizeAsync(image, _host.Settings.OcrLanguage, token);
            if (!_experienceOpen || generation != Volatile.Read(ref _resizeGeneration))
            {
                return;
            }

            var next = new SelectionSession(
                current.Id,
                current.Revision + 1,
                rect,
                current.SourceWindow,
                current.SourceProcessId,
                current.WindowTitle,
                ocr.Text,
                DateTimeOffset.UtcNow,
                ocr.Lines)
            {
                Image = image,
                Action = current.Action,
                OutputMode = _outputMode,
                TargetLanguage = current.TargetLanguage
            };

            _host.SetSession(next, image);
            overlay.ClearResult();
            overlay.UpdateResultSelection(rect);
            _toolbar?.UpdateSelection(rect);
            _toolbar?.Refresh();
            if (_panel is not null)
            {
                _panel.ShowFor(rect);
                _panel.RefreshContent();
            }

            _host.SetStatus(ocr.IsEmpty
                ? "调整后的区域没有识别到文字。"
                : $"已重新识别 {ocr.Text.Length} 个字符 · {ocr.Duration.TotalMilliseconds:F0} ms");

            if (ocr.IsEmpty || current.Action == SelectionAction.Manual && !hadResult)
            {
                return;
            }

            switch (current.Action)
            {
                case SelectionAction.Answer:
                    _ = _host.Answer.AskAsync(null, null, auto: true);
                    break;
                case SelectionAction.Translate:
                    _ = _host.Answer.TranslateAsync(next.TargetLanguage ?? _host.Settings.AutoTranslateTarget, null, auto: true);
                    break;
                case SelectionAction.Smart:
                    _ = _host.Answer.SmartAsync(null, auto: true);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // A newer resize or a close won the race.
        }
        catch (Exception ex)
        {
            _host.Diagnostics.Write("selection.resize_failed", new { error = ex.GetType().Name });
            _host.SetStatus("调整区域失败：" + ex.Message, true);
        }
        finally
        {
            if (resizeCts is not null)
            {
                if (ReferenceEquals(_resizeCts, resizeCts))
                {
                    _resizeCts = null;
                }

                resizeCts.Dispose();
            }
        }
    }

    public void OpenPanelForFollowUp()
    {
        var session = _host.Session;
        if (session is null || !_experienceOpen)
        {
            return;
        }

        _panel ??= new SelectionPanelWindow(_host);
        _panel.ShowFor(session.Rect);
        _panel.Activate();
    }

    public BitmapSource? GetExportImage(SelectionExportImageKind kind, out string? error)
    {
        error = null;
        var session = _host.Session;
        if (session is null)
        {
            error = "没有可保存的选区。";
            return null;
        }

        switch (kind)
        {
            case SelectionExportImageKind.Original:
                var original = SelectionExportService.FromCaptured(session.Image);
                if (original is null)
                {
                    error = "原图不可用。";
                }

                return original;
            case SelectionExportImageKind.Answer:
                var answer = SelectionExportService.RenderAnswerImage(session, _host.Theme.IsNight);
                if (answer is null)
                {
                    error = "当前没有答案。";
                }

                return answer;
            default:
                var current = _resultOverlay is { IsVisible: true }
                    ? _resultOverlay.RenderSelectionImage()
                    : null;
                if (current is null)
                {
                    current = SelectionExportService.FromCaptured(session.Image);
                }

                if (current is null)
                {
                    error = "当前选区图像不可用。";
                }

                return current;
        }
    }

    public void SetOutputMode(SelectionOutputMode mode)
    {
        var session = _host.Session;
        if (session is null || !_experienceOpen)
        {
            return;
        }

        mode = NormalizeModeForAction(session.Action, mode);
        _outputMode = mode;
        session.OutputMode = mode;
        _translationHidden = false;
        ApplyOutputMode(mode, session);
        OutputModeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Re-renders the frozen-stage annotations after a streaming answer or a
    /// translation completes. The panel owns the refresh event; the controller
    /// owns the stage and compare windows.
    /// </summary>
    public void RefreshOutput()
    {
        var session = _host.Session;
        if (session is null || !_experienceOpen || _resultOverlay is null)
        {
            return;
        }

        _outputMode = NormalizeModeForAction(session.Action, _outputMode);
        session.OutputMode = _outputMode;
        _toolbar?.Refresh();
        if (_outputMode == SelectionOutputMode.Panel)
        {
            _panel?.RefreshContent();
            return;
        }

        if (_outputMode == SelectionOutputMode.Compare)
        {
            _translationHidden = false;
            EnsureCompareWindow();
            _resultOverlay.ClearResult();
            _compare!.ShowFor(session, session.Rect);
            _toolbar?.UpdateSelection(session.Rect, _compare.BottomPhysical);
            return;
        }

        if (_resultOverlay.IsVisible)
        {
            if (_translationHidden && session.Action == SelectionAction.Translate && _outputMode == SelectionOutputMode.Overlay)
            {
                _resultOverlay.ClearResult();
            }
            else
            {
                _resultOverlay.ShowResult(session);
                _toolbar?.UpdateSelection(session.Rect, _resultOverlay.ResultBottomPhysical);
            }
        }
    }

    /// <summary>Answer presentation is fixed to the in-place panel or the
    /// small window. Only translation may use the copied-region comparison.</summary>
    public void NormalizeOutputForAction(SelectionSession session, SelectionAction action)
    {
        var mode = NormalizeModeForAction(action, session.OutputMode);
        session.OutputMode = mode;
        _outputMode = mode;
        if (!_experienceOpen || _resultOverlay is null)
        {
            return;
        }

        if (mode == SelectionOutputMode.Overlay)
        {
            _resultOverlay.ShowResult(session);
            _toolbar?.UpdateSelection(session.Rect, _resultOverlay.ResultBottomPhysical);
        }
    }

    private static SelectionOutputMode NormalizeModeForAction(SelectionAction action, SelectionOutputMode mode) =>
        mode == SelectionOutputMode.Compare &&
        action is SelectionAction.Answer or SelectionAction.Smart
            ? SelectionOutputMode.Overlay
            : mode;

    private void ApplyOutputMode(SelectionOutputMode mode, SelectionSession session)
    {
        mode = NormalizeModeForAction(session.Action, mode);
        _outputMode = mode;
        session.OutputMode = mode;
        _panel?.RefreshContent();
        if (_resultOverlay is null)
        {
            return;
        }

        if (mode == SelectionOutputMode.Panel)
        {
            _toolbar?.Hide();
            _resultOverlay.ClearResult();
            _resultOverlay.Hide();
            _compare?.Hide();
            _panel ??= new SelectionPanelWindow(_host);
            _panel.ShowFor(session.Rect);
            _panel.Activate();
            return;
        }

        _panel?.Hide();
        _compare?.Hide();
        if (!_resultOverlay.IsVisible)
        {
            _resultOverlay.Show();
        }

        if (mode == SelectionOutputMode.Compare)
        {
            EnsureCompareWindow();
            // Keep the original frozen selection clean; the copied region below
            // is the only surface that receives translated text.
            _resultOverlay.ClearResult();
            _compare!.ShowFor(session, session.Rect);
            _toolbar ??= new SelectionToolbarWindow(_host);
            _toolbar.ShowFor(session.Rect);
            _toolbar.UpdateSelection(session.Rect, _compare.BottomPhysical);
            _toolbar.Refresh();
            _toolbar.Activate();
            return;
        }

        _resultOverlay.ShowResult(session);
        _toolbar ??= new SelectionToolbarWindow(_host);
        _toolbar.ShowFor(session.Rect);
        _toolbar.UpdateSelection(session.Rect, _resultOverlay.ResultBottomPhysical);
        _toolbar.Refresh();
    }

    private void EnsureCompareWindow()
    {
        if (_compare is not null)
        {
            return;
        }

        _compare = new CompareResultWindow(_host);
        _compare.CloseRequested += OnCompareCloseRequested;
    }

    private void OnCompareCloseRequested(object? sender, EventArgs e) =>
        SetOutputMode(SelectionOutputMode.Overlay);

    private bool IsOutsideClose =>
        !string.Equals(_host.Settings.CloseMode, "explicit", StringComparison.OrdinalIgnoreCase);

    private void OnDismissRequested(object? sender, EventArgs e)
    {
        _host.Diagnostics.Write("experience.dismiss_requested", new { sender = sender?.GetType().Name });
        // Closing the floating surface is not the same as discarding the
        // selection. Keep the in-memory session so the result page can reopen
        // it without another OCR or model call.
        CloseExperience(clearSession: false);
        _host.SetStatus("已关闭结果，会话仍可在“选区结果”中查看。");
    }

    public void CloseExperience(bool clearSession = true)
    {
        if (_closingExperience)
        {
            return;
        }

        _host.Diagnostics.Write("experience.close", new { clearSession });
        _closingExperience = true;
        _experienceOpen = false;
        _busy = false;
        _finishing = false;
        _translationHidden = false;
        Interlocked.Increment(ref _resizeGeneration);
        _resizeCts?.Cancel();
        _resizeCts?.Dispose();
        _resizeCts = null;
        _selectionCts?.Cancel();
        _selectionCts?.Dispose();
        _selectionCts = null;
        try
        {
            if (_panel is not null)
            {
                _panel.CloseWithoutNotify();
                _panel = null;
            }

            if (_toolbar is not null)
            {
                _toolbar.Close();
                _toolbar = null;
            }

            if (_compare is not null)
            {
                _compare.Close();
                _compare = null;
            }

            if (_resultOverlay is not null)
            {
                _resultOverlay.DismissRequested -= OnDismissRequested;
                _resultOverlay.Resized -= OnResized;
                _resultOverlay.ClearResult();
                _overlays.Remove(_resultOverlay);
                _resultOverlay.CloseWithoutNotify();
                _resultOverlay = null;
            }

            CloseOverlays();
            if (clearSession)
            {
                _host.ClearSession();
            }
        }
        finally
        {
            _closingExperience = false;
            ExperienceClosed?.Invoke(this, EventArgs.Empty);
            _host.ScheduleIdleCleanup();
        }
    }

    private void OnCancelled(object? sender, EventArgs e)
    {
        _selectionCts?.Cancel();
        CloseOverlays();
        _finishing = false;
        _busy = false;
        _experienceOpen = false;
        _agentRequest?.TrySetResult(null);
        _agentRequest = null;
        _host.SetStatus("已取消框选");
        ExperienceClosed?.Invoke(this, EventArgs.Empty);
        _host.ScheduleIdleCleanup();
    }

    public void Cancel()
    {
        CloseOverlays();
        _busy = false;
        _finishing = false;
        _experienceOpen = false;
        ExperienceClosed?.Invoke(this, EventArgs.Empty);
        _host.ScheduleIdleCleanup();
    }

    private void CloseInactiveOverlays(SelectionOverlay active)
    {
        foreach (var overlay in _overlays.ToArray())
        {
            if (ReferenceEquals(overlay, active))
            {
                continue;
            }

            overlay.Completed -= OnCompleted;
            overlay.Cancelled -= OnCancelled;
            overlay.CloseWithoutNotify();
            _overlays.Remove(overlay);
        }
    }

    private void CloseOverlays()
    {
        foreach (var overlay in _overlays.ToArray())
        {
            overlay.Completed -= OnCompleted;
            overlay.Cancelled -= OnCancelled;
            overlay.CloseWithoutNotify();
        }

        _overlays.Clear();
        lock (_frozenGate)
        {
            _frozenBackdrops.Clear();
        }
    }
}
