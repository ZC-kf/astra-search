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
using AstraSearch.Core.Settings;

namespace AstraSearch.Core.Experience;

/// <summary>Where the result is presented after a one-shot selection.</summary>
public enum SelectionOutputMode
{
    Overlay,
    Compare,
    Panel
}

/// <summary>What the hotkey/panel should do with the current selection.</summary>
public enum SelectionAction
{
    Manual,
    Answer,
    Translate,
    Smart,
    Watch
}

/// <summary>
/// A user-defined hotkey profile. Gestures and actions are stored as strings so
/// older settings files keep loading if a new enum member is added.
/// </summary>
public sealed class HotkeyProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "框选";
    public string Gesture { get; set; } = "Ctrl+Shift+F8";
    public string Action { get; set; } = "manual";
    public string OutputMode { get; set; } = "overlay";
    public string TargetLanguage { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public SelectionAction ParsedAction => ParseAction(Action);

    [JsonIgnore]
    public SelectionOutputMode ParsedOutputMode => ParseOutputMode(OutputMode);

    public static SelectionAction ParseAction(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "answer" or "ask" => SelectionAction.Answer,
        "translate" => SelectionAction.Translate,
        "smart" or "auto" => SelectionAction.Smart,
        "watch" or "monitor" => SelectionAction.Watch,
        _ => SelectionAction.Manual
    };

    public static SelectionOutputMode ParseOutputMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "compare" or "contrast" => SelectionOutputMode.Compare,
        "panel" or "window" => SelectionOutputMode.Panel,
        _ => SelectionOutputMode.Overlay
    };

    public static string ActionValue(SelectionAction action) => action switch
    {
        SelectionAction.Answer => "answer",
        SelectionAction.Translate => "translate",
        SelectionAction.Smart => "smart",
        SelectionAction.Watch => "watch",
        _ => "manual"
    };

    public static string OutputValue(SelectionOutputMode mode) => mode switch
    {
        SelectionOutputMode.Compare => "compare",
        SelectionOutputMode.Panel => "panel",
        _ => "overlay"
    };

    public HotkeyProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Gesture = Gesture,
        Action = Action,
        OutputMode = OutputMode,
        TargetLanguage = TargetLanguage,
        Enabled = Enabled
    };
}

public static class SelectionWorkflowDefaults
{
    public static List<HotkeyProfile> CreateProfiles() =>
    [
        new()
        {
            Id = "manual",
            Name = "手动框选",
            Gesture = "Ctrl+Shift+F8",
            Action = "manual",
            OutputMode = "default"
        },
        new()
        {
            Id = "answer",
            Name = "自动解答",
            Gesture = "Ctrl+Alt+F8",
            Action = "answer",
            OutputMode = "default"
        },
        new()
        {
            Id = "translate",
            Name = "自动翻译",
            Gesture = "Ctrl+Alt+F9",
            Action = "translate",
            OutputMode = "default"
        }
    ];

    public static List<TripleTapProfile> CreateTripleProfiles() =>
    [
        new()
        {
            Id = "manual",
            Name = "手动框选",
            HoldKey = "Ctrl",
            TapKey = "Space",
            Enabled = false
        },
        new()
        {
            Id = "answer",
            Name = "自动解答",
            HoldKey = "Ctrl",
            TapKey = "F8",
            Enabled = false
        },
        new()
        {
            Id = "translate",
            Name = "自动翻译",
            HoldKey = "Ctrl",
            TapKey = "F9",
            Enabled = false
        },
        new()
        {
            Id = "watch",
            Name = "持续监看",
            HoldKey = "Ctrl",
            TapKey = "F7",
            Enabled = false
        }
    ];
}
