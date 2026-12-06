// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Contracts;

namespace AstraSearch.Core.Watch;

/// <summary>
/// Keeps one pending revision and one in-flight request. A new stable revision
/// replaces the pending one; the previous in-flight generation is invalidated by
/// the controller, not by this scheduler.
/// </summary>
public sealed class WatchScheduler
{
    private readonly IClock _clock;

    public WatchScheduler(WatchBudget budget, IClock clock)
    {
        Budget = budget;
        _clock = clock;
    }

    public WatchBudget Budget { get; }
    public DateTimeOffset ApprovedAt { get; private set; }
    public int RequestsStarted { get; private set; }
    public DateTimeOffset? LastRequestAt { get; private set; }
    public string? PendingText { get; private set; }
    public bool InFlight { get; private set; }
    public bool IsStopped { get; private set; }

    public void Approve(DateTimeOffset at)
    {
        ApprovedAt = at;
        RequestsStarted = 0;
        LastRequestAt = null;
        PendingText = null;
        InFlight = false;
        IsStopped = false;
    }

    public WatchDecision Submit(string stableText)
    {
        if (IsStopped)
        {
            return WatchDecision.Stop("已到达监看上限");
        }

        var now = _clock.UtcNow;
        if (now - ApprovedAt >= Budget.MaxDuration)
        {
            IsStopped = true;
            return WatchDecision.Stop("监看时长已达上限");
        }

        if (RequestsStarted >= Budget.MaxRequests)
        {
            IsStopped = true;
            return WatchDecision.Stop("监看请求次数已达上限");
        }

        PendingText = stableText;
        if (InFlight)
        {
            return WatchDecision.Wait("已有请求在途，保留最新修订");
        }

        return TryTake(now);
    }

    public WatchDecision TryFlush()
    {
        if (IsStopped || InFlight || PendingText is null)
        {
            return WatchDecision.None;
        }

        return TryTake(_clock.UtcNow);
    }

    public WatchDecision OnRequestCompleted()
    {
        InFlight = false;
        if (IsStopped || PendingText is null)
        {
            return WatchDecision.None;
        }

        return TryTake(_clock.UtcNow);
    }

    public void Stop() => IsStopped = true;

    private WatchDecision TryTake(DateTimeOffset now)
    {
        if (PendingText is null)
        {
            return WatchDecision.None;
        }

        if (LastRequestAt is { } last && now - last < Budget.Cooldown)
        {
            return WatchDecision.Wait("冷却中");
        }

        var text = PendingText;
        PendingText = null;
        RequestsStarted++;
        LastRequestAt = now;
        InFlight = true;
        return WatchDecision.Send(text);
    }
}
