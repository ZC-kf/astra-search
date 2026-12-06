// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Watch;

public sealed record WatchBudget(
    TimeSpan SampleInterval,
    TimeSpan StabilityGap,
    TimeSpan Cooldown,
    int MaxRequests,
    TimeSpan MaxDuration)
{
    public static WatchBudget Default { get; } = new(
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(15),
        20,
        TimeSpan.FromMinutes(10));
}

public enum WatchDecisionKind
{
    None,
    Send,
    Wait,
    Stop
}

public sealed record WatchDecision(WatchDecisionKind Kind, string? Text = null, string? Reason = null)
{
    public static WatchDecision None { get; } = new(WatchDecisionKind.None);
    public static WatchDecision Stop(string reason) => new(WatchDecisionKind.Stop, Reason: reason);
    public static WatchDecision Wait(string reason) => new(WatchDecisionKind.Wait, Reason: reason);
    public static WatchDecision Send(string text) => new(WatchDecisionKind.Send, text);
}
