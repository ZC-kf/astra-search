// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows;
using AstraSearch.Core.Agent;

namespace AstraSearch.Desktop.Agent;

/// <summary>
/// Local named-pipe bridge for the MCP helper. The pipe ACL is limited to the
/// current user; the helper must present the DPAPI-protected agent token.
/// </summary>
public sealed class AgentServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppHost _host;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _busy;
    private readonly object _rateGate = new();
    private readonly Queue<DateTimeOffset> _requestTimes = new();

    public AgentServer(AppHost host) => _host = host;

    public bool IsRunning => _loop is { IsCompleted: false };

    private void Log(string message)
    {
        if (!_host.Diagnostics.Enabled)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraSearch");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "agent.log"), DateTimeOffset.Now.ToString("O") + " " + message + Environment.NewLine);
        }
        catch
        {
        }
    }

    public void Start()
    {
        Log("start requested");
        if (IsRunning)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _loop = null;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var pipe = CreatePipe();
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                await HandleAsync(pipe, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected; accept the next one.
            }
            catch (Exception ex)
            {
                Log("loop error: " + ex);
                _host.Diagnostics.Write("agent.error", new { error = ex.GetType().Name });
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                identity.User,
                PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
                AccessControlType.Allow));
        }

        return NamedPipeServerStreamAcl.Create(
            AgentProtocol.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            4096,
            4096,
            security);
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

        var first = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (first is null)
        {
            return;
        }

        var hello = JsonSerializer.Deserialize<AgentMessage>(first, JsonOptions);
        if (hello is null || hello.Type != "hello" || !await TokenMatchesAsync(hello.Token, cancellationToken).ConfigureAwait(false))
        {
            await WriteAsync(writer, new AgentMessage("hello", Error: "not_paired"), cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteAsync(writer, new AgentMessage("hello", Status: "ready"), cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                return;
            }

            if (line.Length > 64 * 1024)
            {
                await WriteAsync(writer, new AgentMessage("error", Error: "request_too_large"), cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!AllowRequest())
            {
                await WriteAsync(writer, new AgentMessage("error", Error: "rate_limited"), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var request = JsonSerializer.Deserialize<AgentMessage>(line, JsonOptions);
            if (request is null)
            {
                continue;
            }

            if (request.Reason is { Length: > 120 })
            {
                request = request with { Reason = request.Reason[..120] };
            }

            switch (request.Type)
            {
                case "status":
                    await WriteAsync(writer, new AgentMessage("status", Status: _busy ? "busy" : "ready"), cancellationToken).ConfigureAwait(false);
                    break;
                case "request_selection":
                    await HandleSelectionAsync(writer, request, cancellationToken).ConfigureAwait(false);
                    break;
                case "watch_status":
                    await WriteAsync(writer, WatchStatus(), cancellationToken).ConfigureAwait(false);
                    break;
                case "watch_tasks":
                    await WriteAsync(writer, WatchTasks(), cancellationToken).ConfigureAwait(false);
                    break;
                case "watch_timeline":
                    await HandleTimelineAsync(writer, request, cancellationToken).ConfigureAwait(false);
                    break;
                case "capture_screenshot":
                    await HandleCaptureAsync(writer, "capture_screenshot", cancellationToken).ConfigureAwait(false);
                    break;
                case "record_start":
                    await HandleCaptureAsync(writer, "record_start", cancellationToken).ConfigureAwait(false);
                    break;
                case "record_stop":
                    await HandleCaptureAsync(writer, "record_stop", cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await WriteAsync(writer, new AgentMessage("error", Error: "unknown_request"), cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private async Task HandleSelectionAsync(StreamWriter writer, AgentMessage request, CancellationToken cancellationToken)
    {
        if (_busy)
        {
            await WriteAsync(writer, new AgentMessage("selection", Error: "busy"), cancellationToken).ConfigureAwait(false);
            return;
        }

        _busy = true;
        try
        {
            var dispatcher = Application.Current?.Dispatcher
                             ?? throw new InvalidOperationException("桌面 UI 不可用。");
            var task = await dispatcher.InvokeAsync(() => _host.Selection.RequestSelectionAsync());
            var session = await task.WaitAsync(TimeSpan.FromSeconds(50), cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                await WriteAsync(writer, new AgentMessage("selection", Error: "cancelled"), cancellationToken).ConfigureAwait(false);
                return;
            }

            var approved = await dispatcher.InvokeAsync(() => _host.Confirm(
                "Agent 请求分享",
                $"请求：{request.Reason ?? "（未提供原因）"}\n\n接收方：本机已配对的 Agent。\n范围：当前选区的 OCR 文本。",
                session.Text,
                "允许分享")).Task.ConfigureAwait(false);

            if (!approved)
            {
                await WriteAsync(writer, new AgentMessage("selection", Error: "denied"), cancellationToken).ConfigureAwait(false);
                return;
            }

            await WriteAsync(writer, new AgentMessage("selection", Text: session.Text, Status: "ok"), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleCaptureAsync(StreamWriter writer, string type, CancellationToken cancellationToken)
    {
        if (_busy)
        {
            await WriteAsync(writer, new AgentMessage(type, Error: "busy"), cancellationToken).ConfigureAwait(false);
            return;
        }

        _busy = true;
        try
        {
            var dispatcher = Application.Current?.Dispatcher
                             ?? throw new InvalidOperationException("桌面 UI 不可用。");
            string? path = null;
            switch (type)
            {
                case "capture_screenshot":
                    var capture = await dispatcher.InvokeAsync(() => _host.Watch.CaptureShotAsync());
                    path = await capture.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                    break;
                case "record_start":
                    var start = await dispatcher.InvokeAsync(() => _host.Watch.StartRecordingAsync());
                    path = await start.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
                    break;
                case "record_stop":
                    var stop = await dispatcher.InvokeAsync(() => _host.Watch.StopRecordingAsync());
                    path = await stop.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
                    break;
            }

            await WriteAsync(
                writer,
                new AgentMessage(type, Status: path is null ? null : "ok", Text: path, Error: path is null ? "capture_failed" : null),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Do not return host paths or internal exception text to an
            // external Agent; keep diagnostics local only.
            await WriteAsync(writer, new AgentMessage(type, Error: "capture_failed"), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _busy = false;
        }
    }

    private AgentMessage WatchStatus()
    {
        var task = _host.Watch.Task;
        var events = _host.Watch.Events;
        var payload = new
        {
            running = _host.Watch.IsRunning,
            paused = _host.Watch.IsPaused,
            status = _host.Watch.Status,
            eventCount = events.Count,
            task = task is null ? null : new
            {
                id = task.Id,
                name = task.Name,
                mode = task.Mode,
                agentMode = task.AgentMode,
                regionMode = task.RegionMode,
                externalAgent = task.UseExternalAgent
            }
        };
        return new AgentMessage("watch_status", Status: _host.Watch.IsRunning ? "running" : "idle", Text: JsonSerializer.Serialize(payload, JsonOptions));
    }

    private AgentMessage WatchTasks()
    {
        var tasks = _host.Watch.LoadTasks()
            .Select(task => new
            {
                id = task.Id,
                name = task.Name,
                mode = task.Mode,
                agentMode = task.AgentMode,
                regionMode = task.RegionMode,
                externalAgent = task.UseExternalAgent,
                sourceProcess = task.SourceProcess
            })
            .ToArray();
        return new AgentMessage("watch_tasks", Status: "ok", Text: JsonSerializer.Serialize(tasks, JsonOptions));
    }

    private async Task HandleTimelineAsync(StreamWriter writer, AgentMessage request, CancellationToken cancellationToken)
    {
        if (_busy)
        {
            await WriteAsync(writer, new AgentMessage("watch_timeline", Error: "busy"), cancellationToken).ConfigureAwait(false);
            return;
        }

        _busy = true;
        try
        {
            var dispatcher = Application.Current?.Dispatcher
                             ?? throw new InvalidOperationException("桌面 UI 不可用。");
            var result = await dispatcher.InvokeAsync(() =>
            {
                var task = _host.Watch.Task;
                if (task is null)
                {
                    return (Approved: false, Text: (string?)null, Error: "no_active_watch");
                }

                if (!string.IsNullOrWhiteSpace(request.TaskId) &&
                    !string.Equals(request.TaskId, task.Id, StringComparison.Ordinal))
                {
                    return (Approved: false, Text: (string?)null, Error: "task_mismatch");
                }

                var events = _host.Watch.Events.TakeLast(6).ToArray();
                var preview = events.Length == 0
                    ? "当前还没有时间线事件。"
                    : string.Join("\n\n", events.TakeLast(3).Select(item =>
                        $"[{item.DisplayTime}] {item.Status}\n{item.SourceText}\n{item.Answer}"));
                var approved = _host.Confirm(
                    "Agent 请求读取监看时间线",
                    $"请求：{request.Reason ?? "（未提供原因）"}\n任务：{task.Name}\n范围：最近 {events.Length} 条事件（含 OCR 文本）。",
                    preview.Length > 4000 ? preview[..4000] + "…" : preview,
                    "允许读取");
                if (!approved)
                {
                    return (Approved: false, Text: (string?)null, Error: "denied");
                }

                var payload = events.Select(item => new
                {
                    sequence = item.Sequence,
                    at = item.At,
                    source = Cut(item.SourceText, 400),
                    action = item.Action,
                    answer = Cut(item.Answer, 400),
                    status = item.Status,
                    agent = item.Agent,
                    error = Cut(item.Error, 160)
                }).ToArray();
                var text = JsonSerializer.Serialize(payload, JsonOptions);
                if (text.Length > AgentProtocol.MaxTextCodePoints)
                {
                    // Keep the payload valid JSON: return fewer events rather
                    // than slicing in the middle of a string.
                    text = JsonSerializer.Serialize(payload.Take(3), JsonOptions);
                }

                return (Approved: true, Text: text, Error: (string?)null);
            });

            await WriteAsync(
                writer,
                new AgentMessage(
                    "watch_timeline",
                    Text: result.Text,
                    Status: result.Approved ? "ok" : null,
                    Error: result.Error),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await WriteAsync(writer, new AgentMessage("watch_timeline", Error: "timeline_failed"), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _busy = false;
        }
    }

    private bool AllowRequest()
    {
        var now = DateTimeOffset.UtcNow;
        lock (_rateGate)
        {
            while (_requestTimes.Count > 0 && now - _requestTimes.Peek() >= TimeSpan.FromMinutes(1))
            {
                _requestTimes.Dequeue();
            }

            if (_requestTimes.Count >= Math.Max(3, AgentProtocol.RequestsPerMinute * 10))
            {
                return false;
            }

            _requestTimes.Enqueue(now);
            return true;
        }
    }

    private static string Cut(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "…";
    }

    private async Task<bool> TokenMatchesAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var expected = await _host.Secrets.GetAsync("agent:token", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(expected) || expected.Length != token.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(token));
    }

    private static async Task WriteAsync(StreamWriter writer, AgentMessage message, CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(message, JsonOptions).AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        Stop();
    }
}
