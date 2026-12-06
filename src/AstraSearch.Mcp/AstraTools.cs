// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.ComponentModel;
using System.Text.Json;
using AstraSearch.Core.Agent;
using ModelContextProtocol.Server;

namespace AstraSearch.Mcp;

[McpServerToolType]
public sealed class AstraTools
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [McpServerTool(Name = "astra_get_status"), Description("Check whether the Astra Search desktop app is ready. Returns ready or busy; never returns window or text content.")]
    public static async Task<string> GetStatus(CancellationToken cancellationToken)
    {
        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage("status"),
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);
            return response.Status ?? "ready";
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

    [McpServerTool(Name = "astra_watch_status"),
     Description("Return only watch metadata (running/paused/task name/mode/event count). Never returns OCR text.")]
    public static async Task<string> GetWatchStatus(CancellationToken cancellationToken)
    {
        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage("watch_status"),
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);
            return response.Text ?? response.Status ?? "idle";
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

    [McpServerTool(Name = "astra_list_watch_tasks"),
     Description("List saved watch task names and modes without OCR text or window content.")]
    public static async Task<string> ListWatchTasks(CancellationToken cancellationToken)
    {
        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage("watch_tasks"),
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);
            return response.Text ?? response.Error ?? "[]";
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

    [McpServerTool(Name = "astra_watch_timeline"),
     Description("Request the active watch timeline. The desktop app shows a consent dialog containing the latest OCR text; only approved events are returned.")]
    public static async Task<string> GetWatchTimeline(
        CancellationToken cancellationToken,
        [Description("Optional saved/active task id; omit for the current run.")] string? taskId = null,
        [Description("Optional short reason shown to the user, at most 120 characters.")] string? reason = null)
    {
        if (reason is { Length: > 120 })
        {
            reason = reason[..120];
        }

        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage("watch_timeline", Reason: reason, TaskId: taskId),
                TimeSpan.FromSeconds(55),
                cancellationToken).ConfigureAwait(false);
            if (response.Error is not null)
            {
                return "error: " + response.Error;
            }

            return response.Text ?? "[]";
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

    [McpServerTool(Name = "astra_request_selection"),
     Description("Ask the user to drag a rectangle on the desktop, read the text locally, and explicitly approve sharing it with this agent. Returns only the approved OCR text.")]
    public static async Task<string> RequestSelection(
        CancellationToken cancellationToken,
        [Description("Optional short reason shown to the user, at most 120 characters.")] string? reason = null)
    {
        if (reason is { Length: > 120 })
        {
            reason = reason[..120];
        }

        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage("request_selection", Reason: reason),
                TimeSpan.FromSeconds(55),
                cancellationToken).ConfigureAwait(false);

            if (response.Error is not null)
            {
                return "error: " + response.Error;
            }

            return JsonSerializer.Serialize(new
            {
                source = "desktop_selection",
                text = response.Text ?? string.Empty
            }, JsonOptions);
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

    [McpServerTool(Name = "astra_capture_screenshot"),
     Description("Capture the current watch region as a clean PNG. Astra's own windows and click feedback are hidden before capture. No confirmation dialog is shown.")]
    public static async Task<string> CaptureScreenshot(CancellationToken cancellationToken)
    {
        return await SendCaptureAsync("capture_screenshot", TimeSpan.FromSeconds(35), cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "astra_start_recording"),
     Description("Start recording the current watch region to MP4 with ffmpeg. Returns the output path; use astra_stop_recording to finish.")]
    public static async Task<string> StartRecording(CancellationToken cancellationToken)
    {
        return await SendCaptureAsync("record_start", TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "astra_stop_recording"),
     Description("Stop the current watch-region recording and finalize the MP4 file.")]
    public static async Task<string> StopRecording(CancellationToken cancellationToken)
    {
        return await SendCaptureAsync("record_stop", TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> SendCaptureAsync(string type, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var response = await AgentClient.SendAsync(
                new AgentMessage(type),
                timeout,
                cancellationToken).ConfigureAwait(false);
            if (response.Error is not null)
            {
                return "error: " + response.Error;
            }

            return response.Text ?? string.Empty;
        }
        catch (Exception)
        {
            return "app_unavailable";
        }
    }

}
