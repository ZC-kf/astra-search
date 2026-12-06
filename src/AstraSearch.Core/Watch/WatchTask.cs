// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text.Json.Serialization;
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Watch;

public enum WatchTaskMode
{
    Smart,
    Answer,
    Translate,
    Summary,
    Alert
}

public enum WatchActivityTone
{
    Neutral,
    Busy,
    Action,
    Success,
    Error
}

public enum WatchRegionMode
{
    FollowWindow,
    ForegroundOnly,
    ScreenRegion
}

public enum WatchImagePolicy
{
    OcrOnly,
    OcrPlusScreenshot,
    OnDemand
}

/// <summary>Serializable rectangle used by task bindings (physical pixels).</summary>
public sealed record WatchRect(int Left, int Top, int Width, int Height)
{
    public static WatchRect From(PixelRect rect) => new(rect.Left, rect.Top, rect.Width, rect.Height);
    public PixelRect ToPixelRect() => new(Left, Top, Width, Height);
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// A saved monitoring task. Only configuration is persisted; timeline content
/// stays in memory for the current run.
/// </summary>
public sealed class WatchTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "新监看任务";
    public string Instruction { get; set; } = "监控区域里的变化，遇到题目就解答，遇到外语就翻译；没有明确任务时说明变化内容。";
    public string Mode { get; set; } = "smart";
    public string TargetLanguage { get; set; } = string.Empty;
    /// <summary>
    /// Optional watch-specific model profile. Empty means follow the global
    /// active model. Keeping the provider id (instead of only a model name)
    /// allows each API-key profile to use its own endpoint and key.
    /// </summary>
    public string ModelProviderId { get; set; } = string.Empty;
    /// <summary>Optional watch-specific model id; empty follows the active profile.</summary>
    public string Model { get; set; } = string.Empty;
    /// <summary>Optional watch-specific reasoning depth; null follows the active profile.</summary>
    public int? ReasoningDepth { get; set; }
    public string RegionMode { get; set; } = "follow";
    public string ImagePolicy { get; set; } = "ocr";
    public string AgentMode { get; set; } = "single";
    public bool UseExternalAgent { get; set; }
    public string ExternalServerId { get; set; } = string.Empty;
    public string ExternalToolName { get; set; } = string.Empty;
    public bool UseCliAgent { get; set; }
    public string CliAgentKey { get; set; } = string.Empty;
    public bool AutoProcess { get; set; } = true;
    public bool AllowActions { get; set; }
    public int MaxActionsPerRun { get; set; } = 3;
    /// <summary>Read the source window directly with PrintWindow instead of screen pixels.</summary>
    public bool BackgroundMode { get; set; }
    /// <summary>Also read the source window's UI Automation tree for structured text and anchors.</summary>
    public bool UseUiAutomation { get; set; } = true;
    /// <summary>Optional watch skills; each adds a compact capability prompt and can be combined.</summary>
    public List<string> Skills { get; set; } = [];
    /// <summary>Maximum autonomous rounds; 0 means the model decides when the task is complete.</summary>
    public int MaxAgentRounds { get; set; }
    public bool Notify { get; set; }
    public bool Sound { get; set; }
    public bool CopyToClipboard { get; set; }
    public int SampleIntervalMs { get; set; } = 350;
    public int CooldownSeconds { get; set; } = 1;
    public int MaxRequests { get; set; }
    public int MaxDurationMinutes { get; set; }

    public string SourceProcess { get; set; } = string.Empty;
    public string SourceTitle { get; set; } = string.Empty;
    public WatchRect? RelativeRect { get; set; }
    public WatchRect? ScreenRect { get; set; }
    public uint SourceDpi { get; set; } = 96;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public WatchTaskMode ParsedMode => ParseMode(Mode);

    [JsonIgnore]
    public WatchRegionMode ParsedRegionMode => ParseRegionMode(RegionMode);

    [JsonIgnore]
    public WatchImagePolicy ParsedImagePolicy => ParseImagePolicy(ImagePolicy);

    [JsonIgnore]
    public bool IsMultiAgent => string.Equals(AgentMode, "multi", StringComparison.OrdinalIgnoreCase);

    public static WatchTaskMode ParseMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "answer" => WatchTaskMode.Answer,
        "translate" => WatchTaskMode.Translate,
        "summary" or "summarize" => WatchTaskMode.Summary,
        "alert" or "notify" => WatchTaskMode.Alert,
        _ => WatchTaskMode.Smart
    };

    public static WatchRegionMode ParseRegionMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "foreground" or "foregroundonly" => WatchRegionMode.ForegroundOnly,
        "screen" or "screenregion" => WatchRegionMode.ScreenRegion,
        _ => WatchRegionMode.FollowWindow
    };

    public static WatchImagePolicy ParseImagePolicy(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "screenshot" or "ocr_plus_screenshot" => WatchImagePolicy.OcrPlusScreenshot,
        "ondemand" or "on_demand" => WatchImagePolicy.OnDemand,
        _ => WatchImagePolicy.OcrOnly
    };

    public static string ModeValue(WatchTaskMode mode) => mode switch
    {
        WatchTaskMode.Answer => "answer",
        WatchTaskMode.Translate => "translate",
        WatchTaskMode.Summary => "summary",
        WatchTaskMode.Alert => "alert",
        _ => "smart"
    };

    public static string RegionModeValue(WatchRegionMode mode) => mode switch
    {
        WatchRegionMode.ForegroundOnly => "foreground",
        WatchRegionMode.ScreenRegion => "screen",
        _ => "follow"
    };

    public static WatchImagePolicy ImagePolicyFromText(string? value) => ParseImagePolicy(value);

    public WatchTask Clone() => new()
    {
        Id = Id,
        Name = Name,
        Instruction = Instruction,
        Mode = Mode,
        TargetLanguage = TargetLanguage,
        ModelProviderId = ModelProviderId,
        Model = Model,
        ReasoningDepth = ReasoningDepth,
        RegionMode = RegionMode,
        ImagePolicy = ImagePolicy,
        AgentMode = AgentMode,
        UseExternalAgent = UseExternalAgent,
        ExternalServerId = ExternalServerId,
        ExternalToolName = ExternalToolName,
        UseCliAgent = UseCliAgent,
        CliAgentKey = CliAgentKey,
        AutoProcess = AutoProcess,
        AllowActions = AllowActions,
        MaxActionsPerRun = MaxActionsPerRun,
        BackgroundMode = BackgroundMode,
        UseUiAutomation = UseUiAutomation,
        Skills = Skills?.ToList() ?? [],
        MaxAgentRounds = MaxAgentRounds,
        Notify = Notify,
        Sound = Sound,
        CopyToClipboard = CopyToClipboard,
        SampleIntervalMs = SampleIntervalMs,
        CooldownSeconds = CooldownSeconds,
        MaxRequests = MaxRequests,
        MaxDurationMinutes = MaxDurationMinutes,
        SourceProcess = SourceProcess,
        SourceTitle = SourceTitle,
        RelativeRect = RelativeRect,
        ScreenRect = ScreenRect,
        SourceDpi = SourceDpi,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}

public sealed record WatchTimelineEvent(
    int Sequence,
    DateTimeOffset At,
    string SourceText,
    string Action,
    string Answer,
    string Status,
    long LatencyMs = 0,
    string? Error = null,
    string? Agent = null)
{
    public string DisplayTime => At.ToLocalTime().ToString("HH:mm:ss");

    /// <summary>Parent/child agent outputs for this round; shown in a collapsed detail block.</summary>
    public IReadOnlyList<WatchAgentStep> Steps { get; init; } = [];

    /// <summary>Local tools used for this round, such as capture, OCR, UIA or action execution.</summary>
    public IReadOnlyList<WatchToolTrace> Tools { get; init; } = [];
}

public sealed record WatchAgentStep(string Role, string Output, string? Error = null);

public sealed record WatchToolTrace(string Name, string Detail, long Milliseconds = 0, bool Ok = true);

/// <summary>Structured UI Automation view of the watched window.</summary>
public sealed record WatchUiSnapshot(
    string Text,
    IReadOnlyList<WatchTextAnchor> Anchors,
    int Elements,
    long ElapsedMs,
    string? Error = null)
{
    public static readonly WatchUiSnapshot Empty = new(string.Empty, [], 0, 0);
}

/// <summary>
/// One OCR or UI Automation line projected into the watched region's 0..1
/// coordinate space. Action prompts use these anchors so a text model can
/// pick a real target instead of guessing coordinates.
/// </summary>
public sealed record WatchTextAnchor(
    string Text,
    double X,
    double Y,
    double Width,
    double Height)
{
    /// <summary>Control role from UI Automation, for example Button or Edit.</summary>
    public string? Role { get; init; }

    /// <summary>Stable AutomationId when the source exposes one.</summary>
    public string? AutomationId { get; init; }
}

public sealed record WatchAction(string Type, double X, double Y, string? Text = null)
{
    /// <summary>Wheel notches for scroll actions; positive scrolls down.</summary>
    public double Amount { get; init; }

    /// <summary>Whitelisted keyboard key for key actions.</summary>
    public string? Key { get; init; }

    /// <summary>Delay for wait actions, clamped by the executor.</summary>
    public int Milliseconds { get; init; }

    /// <summary>Page cap for a long screenshot action.</summary>
    public int Pages { get; init; }

    /// <summary>Repeat count for a fast click-text action.</summary>
    public int Count { get; init; } = 1;
}

public sealed record WatchAgentResult(
    string Action,
    string Summary,
    string Answer,
    string Translation,
    bool Notify)
{
    public IReadOnlyList<WatchAgentStep> Steps { get; init; } = [];
    public IReadOnlyList<WatchAction> Actions { get; init; } = [];

    /// <summary>True when an autonomous goal round reports the user's task complete.</summary>
    public bool Done { get; init; }

    public string DisplayText => !string.IsNullOrWhiteSpace(Translation)
        ? Translation
        : !string.IsNullOrWhiteSpace(Answer)
            ? Answer
            : Summary;
}
