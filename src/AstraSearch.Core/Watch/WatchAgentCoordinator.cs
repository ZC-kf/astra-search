// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Watch;

/// <summary>
/// A model call made on behalf of one child agent. The coordinator is the
/// parent; implementations only perform the request, never orchestrate roles.
/// </summary>
public interface IWatchSubAgentRunner
{
    Task<string> RunAsync(
        string agentName,
        string systemPrompt,
        string userPrompt,
        ImageAttachment? attachment,
        CancellationToken cancellationToken);
}

/// <summary>
/// Parent agent for watch tasks. It decides whether a task needs child agents,
/// dispatches them, and merges their outputs. Child agents receive only their
/// own role prompt; the controller is no longer responsible for role fan-out.
/// </summary>
public sealed class WatchAgentCoordinator
{
    private readonly IWatchSubAgentRunner _runner;

    public WatchAgentCoordinator(IWatchSubAgentRunner runner)
    {
        _runner = runner;
    }

    public async Task<WatchAgentResult> RunAsync(
        WatchTask task,
        string currentText,
        string? previousText,
        ImageAttachment? attachment,
        IEnumerable<WatchTimelineEvent> recentEvents,
        CancellationToken cancellationToken,
        IReadOnlyList<WatchTextAnchor>? anchors = null,
        IReadOnlyList<string>? history = null,
        int round = 1,
        int maxRounds = 0,
        string? lastStep = null)
    {
        if (!task.IsMultiAgent || task.AllowActions)
        {
            // Action proposals need one JSON response with coordinates; keep
            // the action path single-agent even when the task enables roles.
            if (task.AllowActions && task.IsMultiAgent)
            {
                return await RunActionMultiAsync(
                    task, currentText, previousText, attachment, anchors, cancellationToken,
                    history ?? [], round, maxRounds, lastStep);
            }

            return await RunSingleAsync(
                task, currentText, previousText, attachment, recentEvents, cancellationToken, anchors,
                history ?? [], round, maxRounds, lastStep);
        }

        return await RunMultiAsync(
            task, currentText, previousText, attachment, recentEvents, cancellationToken);
    }

    private async Task<WatchAgentResult> RunActionMultiAsync(
        WatchTask task,
        string currentText,
        string? previousText,
        ImageAttachment? attachment,
        IReadOnlyList<WatchTextAnchor>? anchors,
        CancellationToken cancellationToken,
        IReadOnlyList<string> history,
        int round,
        int maxRounds,
        string? lastStep)
    {
        string plan;
        if (round <= 1)
        {
            try
            {
                plan = await _runner.RunAsync(
                    "planner",
                    WatchAgentPrompts.GoalPlannerSystem,
                    WatchAgentPrompts.BuildGoalPlannerQuestion(
                        task, currentText, previousText, history, round, maxRounds, lastStep),
                    null,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                plan = string.Empty;
            }
        }
        else
        {
            // The first round establishes the plan. Replanning every observed
            // frame doubles model latency without adding information; later
            // rounds keep the executor and the operation history.
            plan = "沿用首轮计划；根据最近操作历史继续，避免重复动作。";
        }

        var raw = await _runner.RunAsync(
            "executor",
            WatchAgentPrompts.GoalSystem,
            WatchAgentPrompts.BuildGoalQuestion(
                task, currentText, previousText, history, round, maxRounds, plan, lastStep, anchors),
            attachment,
            cancellationToken);
        var result = WatchAgentResultParser.Parse(raw, task.ParsedMode, task.TargetLanguage);
        return result with
        {
            Steps = new[]
            {
                new WatchAgentStep("planner", plan),
                new WatchAgentStep("executor", result.DisplayText)
            }
        };
    }

    private async Task<WatchAgentResult> RunSingleAsync(
        WatchTask task,
        string currentText,
        string? previousText,
        ImageAttachment? attachment,
        IEnumerable<WatchTimelineEvent> recentEvents,
        CancellationToken cancellationToken,
        IReadOnlyList<WatchTextAnchor>? anchors = null,
        IReadOnlyList<string>? history = null,
        int round = 1,
        int maxRounds = 0,
        string? lastStep = null)
    {
        var prompt = task.AllowActions
            ? WatchAgentPrompts.BuildGoalQuestion(
                task, currentText, previousText, history ?? [], round, maxRounds, null, lastStep, anchors)
            : WatchAgentPrompts.BuildQuestion(task, currentText, previousText, recentEvents, anchors);
        var raw = await _runner.RunAsync(
            "single",
            task.AllowActions ? WatchAgentPrompts.GoalSystem : WatchAgentPrompts.System,
            prompt,
            attachment,
            cancellationToken);
        return WatchAgentResultParser.Parse(raw, task.ParsedMode, task.TargetLanguage);
    }

    private async Task<WatchAgentResult> RunMultiAsync(
        WatchTask task,
        string currentText,
        string? previousText,
        ImageAttachment? attachment,
        IEnumerable<WatchTimelineEvent> recentEvents,
        CancellationToken cancellationToken)
    {
        string planRaw;
        try
        {
            planRaw = await _runner.RunAsync(
                "planner",
                WatchAgentPrompts.MultiPlannerSystem,
                WatchAgentPrompts.BuildPlannerQuestion(task, currentText, previousText),
                null,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // A failed planner must not lose the monitoring event.
            return await RunSingleAsync(
                task, currentText, previousText, attachment, recentEvents, cancellationToken);
        }

        var roles = WatchAgentPrompts.ParsePlan(planRaw, task.ParsedMode);
        var childTasks = roles
            .Select(role => DispatchChildAsync(task, role, currentText, previousText, attachment, cancellationToken))
            .ToArray();
        var steps = await Task.WhenAll(childTasks);

        if (steps.Length == 0)
        {
            return await RunSingleAsync(
                task, currentText, previousText, attachment, recentEvents, cancellationToken);
        }

        if (steps.All(step => step.Error is not null))
        {
            throw new InvalidOperationException(
                string.Join("；", steps.Select(step => $"{step.Role}: {step.Error}")));
        }

        var answerParts = new List<string>();
        var translation = string.Empty;
        foreach (var step in steps)
        {
            if (step.Error is not null)
            {
                answerParts.Add($"[{RoleLabel(step.Role)}·失败]\n{step.Error}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(step.Output))
            {
                continue;
            }

            if (step.Role == "translate" && steps.Length == 1)
            {
                translation = step.Output;
            }
            else
            {
                answerParts.Add($"[{RoleLabel(step.Role)}]\n{step.Output}");
            }
        }

        var answer = string.Join("\n\n", answerParts);
        var summary = answer.Length > 120 ? answer[..120] + "…" : answer;
        return new WatchAgentResult(roles.FirstOrDefault() ?? "answer", summary, answer, translation, false)
        {
            Steps = steps
        };
    }

    private async Task<WatchAgentStep> DispatchChildAsync(
        WatchTask task,
        string role,
        string currentText,
        string? previousText,
        ImageAttachment? attachment,
        CancellationToken cancellationToken)
    {
        try
        {
            var output = await _runner.RunAsync(
                role,
                WatchAgentPrompts.RoleSystem,
                WatchAgentPrompts.BuildRoleQuestion(task, role, currentText, previousText),
                attachment,
                cancellationToken);
            return new WatchAgentStep(role, output.Trim());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WatchAgentStep(role, string.Empty, ex.Message);
        }
    }

    private static string RoleLabel(string role) => role switch
    {
        "answer" => "解答",
        "translate" => "翻译",
        "summary" => "整理",
        "alert" => "提醒",
        _ => role
    };
}
