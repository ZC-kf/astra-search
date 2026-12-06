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
using AstraSearch.Core.Experience;
using AstraSearch.Core.Fill;
using AstraSearch.Core.Model;
using AstraSearch.Core.Requests;
using AstraSearch.Core.Session;
using AstraSearch.Core.Watch;

namespace AstraSearch.Core.Tests;

public class PixelRectTests
{
    [Fact]
    public void FromEdges_NormalizesInvertedDrag()
    {
        var rect = PixelRect.FromEdges(300, 200, 100, 50);
        Assert.Equal(new PixelRect(100, 50, 200, 150), rect);
    }

    [Fact]
    public void Intersect_ReturnsEmptyWhenDisjoint()
    {
        var a = new PixelRect(0, 0, 100, 100);
        var b = new PixelRect(200, 200, 50, 50);
        Assert.True(a.Intersect(b).IsEmpty);
    }

    [Fact]
    public void Contains_UsesExclusiveRightBottom()
    {
        var rect = new PixelRect(10, 10, 20, 20);
        Assert.True(rect.Contains(10, 10));
        Assert.True(rect.Contains(29, 29));
        Assert.False(rect.Contains(30, 30));
    }
}

public class ContextBuilderTests
{
    private static SelectionSession NewSession(string text = "选区原文")
    {
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        return new SelectionSession(Guid.NewGuid(), 1, new PixelRect(0, 0, 100, 100), 0, 0, null, text, now);
    }

    [Fact]
    public void CountCodePoints_CountsRunesNotUtf16()
    {
        Assert.Equal(2, ContextBuilder.CountCodePoints("😀a"));
        Assert.Equal(4, ContextBuilder.CountCodePoints("中文ab"));
    }

    [Fact]
    public void Build_KeepsNewestTurnsWithinBudget()
    {
        var session = NewSession("source");
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 8; i++)
        {
            session.BeginAnswer("q" + i, now);
            session.AppendDelta("a" + i, now);
            session.CompleteAnswer(now);
        }

        var result = ContextBuilder.Build("sys", session, "now", 8000, 6);
        Assert.False(result.TooLarge);
        Assert.Equal(6, result.TurnsUsed);
        Assert.Contains(result.Messages, m => m.Text.Contains("q7", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, m => m.Text.Contains("q1", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_DropsOldTurnsToFitBudget()
    {
        var session = NewSession(new string('x', 100));
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 6; i++)
        {
            session.BeginAnswer("question-" + i, now);
            session.AppendDelta(new string('y', 100), now);
            session.CompleteAnswer(now);
        }

        var result = ContextBuilder.Build("sys", session, "ask", 400, 6);
        Assert.False(result.TooLarge);
        Assert.True(result.TurnsUsed < 6);
    }

    [Fact]
    public void Build_FlagsTooLargeWhenSourceAloneExceedsBudget()
    {
        var session = NewSession(new string('x', 500));
        var result = ContextBuilder.Build("sys", session, "ask", 100, 6);
        Assert.True(result.TooLarge);
    }

    [Fact]
    public void FollowUp_PreservesPreviousResultAndKeepsTurnOrder()
    {
        var session = NewSession();
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        session.BeginAnswer("第一问", now);
        session.SetResult(SelectionResult.FromPlainText("第一答"), now);
        session.CompleteAnswer(now);

        session.BeginAnswer("第二问", now, preservePrevious: true);
        Assert.Single(session.PreviousResults);
        Assert.Null(session.Result);

        session.SetResult(SelectionResult.FromPlainText("第二答"), now);
        session.CompleteAnswer(now);

        Assert.Equal(2, session.Turns.Count);
        Assert.Single(session.PreviousResults);
        Assert.Equal("第一答", session.PreviousResults[0].RawText);
        Assert.Equal("第二答", session.Result?.RawText);
    }

    [Fact]
    public void Correction_CreatesNewRevisionAndClearsTurns()
    {
        var session = NewSession();
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        session.BeginAnswer("q", now);
        session.AppendDelta("a", now);
        session.CompleteAnswer(now);
        Assert.Single(session.Turns);

        Assert.True(session.ApplyCorrection("改过的文字", now));
        Assert.Equal(2, session.Revision);
        Assert.Empty(session.Turns);
        Assert.Equal(2, session.AnswerVersion);
    }
}

public class StabilityDetectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RequiresTwoObservationsAtLeastGapApart()
    {
        var detector = new StabilityDetector();
        detector.Reset("A");
        Assert.False(detector.Observe("B", T0, out _));
        Assert.False(detector.Observe("B", T0.AddMilliseconds(200), out _));
        Assert.True(detector.Observe("B", T0.AddMilliseconds(500), out var stable));
        Assert.Equal("B", stable);
    }

    [Fact]
    public void AToBToA_ProducesThreeRevisions()
    {
        var detector = new StabilityDetector();
        detector.Reset("A");
        Assert.False(detector.Observe("A", T0, out _));

        Assert.False(detector.Observe("B", T0.AddSeconds(1), out _));
        Assert.True(detector.Observe("B", T0.AddSeconds(1.5), out var b));
        Assert.Equal("B", b);

        Assert.False(detector.Observe("A", T0.AddSeconds(2), out _));
        Assert.True(detector.Observe("A", T0.AddSeconds(2.5), out var a));
        Assert.Equal("A", a);
    }

    [Fact]
    public void EmptyTextDoesNotCreateRevision()
    {
        var detector = new StabilityDetector();
        detector.Reset();
        Assert.False(detector.Observe("", T0, out _));
        Assert.False(detector.Observe("   ", T0.AddSeconds(1), out _));
    }

    [Fact]
    public void CjkSpacesAreCollapsedButLatinSpacesPreserved()
    {
        var collapsed = TextNormalizer.CollapseCjkSpaces("先 记 录 天 空 hello world 亮 度");
        Assert.Equal("先记录天空 hello world 亮度", collapsed);
    }
}

public class WatchSchedulerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FirstRevisionSendsImmediately()
    {
        var clock = new FakeClock(T0);
        var scheduler = new WatchScheduler(WatchBudget.Default, clock);
        scheduler.Approve(T0);
        var decision = scheduler.Submit("B");
        Assert.Equal(WatchDecisionKind.Send, decision.Kind);
        Assert.Equal("B", decision.Text);
        Assert.True(scheduler.InFlight);
    }

    [Fact]
    public void SecondRevisionDuringFlightReplacesPending()
    {
        var clock = new FakeClock(T0);
        var scheduler = new WatchScheduler(WatchBudget.Default, clock);
        scheduler.Approve(T0);
        scheduler.Submit("B");
        clock.Advance(TimeSpan.FromSeconds(2));
        var decision = scheduler.Submit("C");
        Assert.Equal(WatchDecisionKind.Wait, decision.Kind);
        Assert.Equal("C", scheduler.PendingText);
    }

    [Fact]
    public void CooldownDelaysPendingUntilFlush()
    {
        var clock = new FakeClock(T0);
        var scheduler = new WatchScheduler(WatchBudget.Default, clock);
        scheduler.Approve(T0);
        scheduler.Submit("B");
        scheduler.OnRequestCompleted();

        clock.Advance(TimeSpan.FromSeconds(2));
        var wait = scheduler.Submit("C");
        Assert.Equal(WatchDecisionKind.Wait, wait.Kind);
        Assert.Equal(WatchDecisionKind.Wait, scheduler.TryFlush().Kind);

        clock.Advance(TimeSpan.FromSeconds(13.5));
        var sent = scheduler.TryFlush();
        Assert.Equal(WatchDecisionKind.Send, sent.Kind);
        Assert.Equal("C", sent.Text);
    }

    [Fact]
    public void StopsAtRequestLimit()
    {
        var clock = new FakeClock(T0);
        var budget = WatchBudget.Default with { MaxRequests = 2, Cooldown = TimeSpan.Zero };
        var scheduler = new WatchScheduler(budget, clock);
        scheduler.Approve(T0);
        scheduler.Submit("1");
        scheduler.OnRequestCompleted();
        scheduler.Submit("2");
        scheduler.OnRequestCompleted();
        var decision = scheduler.Submit("3");
        Assert.Equal(WatchDecisionKind.Stop, decision.Kind);
    }

    [Fact]
    public void StopsAtDurationEvenWhilePaused()
    {
        var clock = new FakeClock(T0);
        var scheduler = new WatchScheduler(WatchBudget.Default, clock);
        scheduler.Approve(T0);
        clock.Advance(TimeSpan.FromMinutes(10));
        var decision = scheduler.Submit("late");
        Assert.Equal(WatchDecisionKind.Stop, decision.Kind);
    }
}

public class FillWorkflowTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static FillTarget Target(string value = "") => new(
        (nint)123, 456, "notepad", "Untitled - Notepad",
        [42, 7], "Edit", "Text editor",
        true, false, false, false, true, value, true);

    [Fact]
    public void BeginsAndLocksWritableEmptyField()
    {
        var flow = new FillWorkflow();
        Assert.True(flow.Begin("答案", 3, T0, out _));
        Assert.True(flow.Lock(Target(), T0.AddSeconds(5), out _));
        Assert.True(flow.CanConfirm(T0.AddSeconds(10), out _));
    }

    [Fact]
    public void RejectsNonEmptyOrPasswordField()
    {
        var flow = new FillWorkflow();
        flow.Begin("答案", 3, T0, out _);
        Assert.False(flow.Lock(Target("already"), T0.AddSeconds(1), out var error));
        Assert.Contains("空白", error);
    }

    [Fact]
    public void LockExpiresAfterThirtySeconds()
    {
        var flow = new FillWorkflow();
        flow.Begin("答案", 3, T0, out _);
        Assert.False(flow.Lock(Target(), T0.AddSeconds(31), out var error));
        Assert.Contains("30", error);
    }

    [Fact]
    public void ConfirmExpiresAfterFifteenSeconds()
    {
        var flow = new FillWorkflow();
        flow.Begin("答案", 3, T0, out _);
        flow.Lock(Target(), T0, out _);
        Assert.False(flow.CanConfirm(T0.AddSeconds(16), out var error));
        Assert.Contains("过期", error);
    }

    [Fact]
    public void ChangedRuntimeIdFailsRevalidation()
    {
        var flow = new FillWorkflow();
        flow.Begin("答案", 3, T0, out _);
        flow.Lock(Target(), T0, out _);
        var changed = Target() with { RuntimeId = [42, 8] };
        Assert.False(flow.Revalidate(changed, out var error));
        Assert.Contains("变化", error);
    }

    [Fact]
    public void RejectsMultilineAndTooLongText()
    {
        var flow = new FillWorkflow();
        Assert.False(flow.Begin("a\nb", 1, T0, out _));
        Assert.False(flow.Begin(new string('x', 501), 1, T0, out _));
    }
}

public class RequestGateTests
{
    [Fact]
    public void NewRequestInvalidatesPreviousGeneration()
    {
        var gate = new RequestGate();
        var first = gate.Begin();
        var second = gate.Begin();
        Assert.False(first.IsCurrent);
        Assert.True(second.IsCurrent);
        Assert.True(first.Token.IsCancellationRequested);
    }
}
