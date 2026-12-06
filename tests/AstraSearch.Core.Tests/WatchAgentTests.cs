// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Watch;

namespace AstraSearch.Core.Tests;

public class WatchAgentTests
{
    [Fact]
    public void ParsesAnswerResult()
    {
        const string json = """
        {"action":"answer","summary":"水循环","answer":"水受热蒸发，遇冷凝结。","translation":"","notify":false}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Answer, "简体中文");
        Assert.Equal("answer", result.Action);
        Assert.Contains("蒸发", result.Answer);
        Assert.False(result.Notify);
        Assert.Contains("蒸发", result.DisplayText);
    }

    [Fact]
    public void ParsesTranslationResultAndAliases()
    {
        const string json = """
        {"action":"translate","translation":"Photosynthesis","notify":true}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Translate, "English");
        Assert.Equal("translate", result.Action);
        Assert.Equal("Photosynthesis", result.Translation);
        Assert.True(result.Notify);
    }

    [Fact]
    public void FallsBackToPlainText()
    {
        var result = WatchAgentResultParser.Parse("Jupiter is the largest planet.", WatchTaskMode.Answer, "简体中文");
        Assert.Equal("answer", result.Action);
        Assert.Equal("Jupiter is the largest planet.", result.Answer);
    }

    [Fact]
    public void HandlesMalformedJsonWithoutThrowing()
    {
        var result = WatchAgentResultParser.Parse("{not json", WatchTaskMode.Smart, "简体中文");
        Assert.Equal("answer", result.Action);
        Assert.Equal("{not json", result.Answer);
    }

    [Fact]
    public void ParsesTaskModesAndBindings()
    {
        var task = new WatchTask
        {
            Mode = "translate",
            RegionMode = "screen",
            ImagePolicy = "ocr_plus_screenshot",
            TargetLanguage = "English"
        };
        Assert.Equal(WatchTaskMode.Translate, task.ParsedMode);
        Assert.Equal(WatchRegionMode.ScreenRegion, task.ParsedRegionMode);
        Assert.Equal(WatchImagePolicy.OcrPlusScreenshot, task.ParsedImagePolicy);
        Assert.Equal("translate", WatchTask.ModeValue(task.ParsedMode));
        Assert.Equal("screen", WatchTask.RegionModeValue(task.ParsedRegionMode));
    }

    [Fact]
    public void FingerprintIgnoresTinyNoiseAndDetectsLargeChanges()
    {
        var width = 64;
        var height = 32;
        var stride = width * 4;
        var bytes = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = x < width / 2 ? (byte)20 : (byte)220;
                var index = y * stride + x * 4;
                bytes[index] = value;
                bytes[index + 1] = value;
                bytes[index + 2] = value;
                bytes[index + 3] = 255;
            }
        }

        var image = new AstraSearch.Core.Model.CapturedImage(width, height, stride, bytes, DateTimeOffset.UtcNow);
        var first = ImageFingerprint.Compute(image);
        bytes[0] = 40;
        var noisy = ImageFingerprint.Compute(image);
        Assert.True(ImageFingerprint.Distance(first, noisy) <= 2);

        Array.Fill(bytes, (byte)220);
        var changed = ImageFingerprint.Compute(image);
        Assert.True(ImageFingerprint.Distance(first, changed) > 2);
    }

    [Fact]
    public void ParsesMultiAgentRolesAndFallsBack()
    {
        var roles = WatchAgentPrompts.ParsePlan("""{"roles":["answer","translate","answer","unknown"]}""", WatchTaskMode.Smart);
        Assert.Equal(new[] { "answer", "translate" }, roles);
        var fallback = WatchAgentPrompts.ParsePlan("not json", WatchTaskMode.Summary);
        Assert.Equal(new[] { "summary" }, fallback);
    }

    [Fact]
    public void RolePromptCarriesRoleAndTarget()
    {
        var task = new WatchTask { Name = "课堂", Instruction = "遇到题目就解答", TargetLanguage = "English" };
        var prompt = WatchAgentPrompts.BuildRoleQuestion(task, "translate", "光合作用", null);
        Assert.Contains("translate", prompt);
        Assert.Contains("English", prompt);
        Assert.Contains("光合作用", prompt);
    }

    [Fact]
    public void TaskCloneKeepsAgentAndExternalBinding()
    {
        var task = new WatchTask
        {
            AgentMode = "multi",
            UseExternalAgent = true,
            ExternalServerId = "server",
            ExternalToolName = "tool"
        };
        var clone = task.Clone();
        Assert.Equal("multi", clone.AgentMode);
        Assert.True(clone.UseExternalAgent);
        Assert.Equal("server", clone.ExternalServerId);
        Assert.Equal("tool", clone.ExternalToolName);
        Assert.True(clone.IsMultiAgent);
    }

    [Fact]
    public void TaskCloneKeepsWatchBudget()
    {
        var task = new WatchTask
        {
            SampleIntervalMs = 800,
            CooldownSeconds = 12,
            MaxRequests = 18,
            MaxDurationMinutes = 45
        };
        var clone = task.Clone();
        Assert.Equal(800, clone.SampleIntervalMs);
        Assert.Equal(12, clone.CooldownSeconds);
        Assert.Equal(18, clone.MaxRequests);
        Assert.Equal(45, clone.MaxDurationMinutes);
    }

    [Fact]
    public void PromptContainsInstructionAndStableText()
    {
        var task = new WatchTask
        {
            Name = "课堂题目",
            Instruction = "遇到题目就解答",
            Mode = "answer"
        };
        var prompt = WatchAgentPrompts.BuildQuestion(task, "1 + 1 = ?", "0 + 0 = ?");
        Assert.Contains("课堂题目", prompt);
        Assert.Contains("遇到题目就解答", prompt);
        Assert.Contains("1 + 1 = ?", prompt);
        Assert.Contains("0 + 0 = ?", prompt);
        Assert.Contains("解答", prompt);
    }

    [Fact]
    public void ParsesBoundedActionsFromWatchResult()
    {
        var json = """
        {"action":"answer","answer":"点击下一步","actions":[
          {"type":"click","x":0.4,"y":0.8},
          {"type":"type","text":"continue"},
          {"type":"click","x":2,"y":0.2},
          {"type":"click","x":0.1,"y":0.1}
        ]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Answer, "简体中文");
        Assert.Equal(3, result.Actions.Count);
        Assert.Equal("click", result.Actions[0].Type);
        Assert.Equal("type", result.Actions[1].Type);
        Assert.Equal("continue", result.Actions[1].Text);
        Assert.Equal(0.1, result.Actions[2].X, 3);
    }

    [Fact]
    public void CloneKeepsActionPermission()
    {
        var task = new WatchTask { AllowActions = true, MaxActionsPerRun = 2 };
        var clone = task.Clone();
        Assert.True(clone.AllowActions);
        Assert.Equal(2, clone.MaxActionsPerRun);
    }

    [Fact]
    public void ParsesExperimentalControlActions()
    {
        const string json = """
        {"action":"answer","answer":"处理","actions":[
          {"type":"scroll","x":0.5,"y":0.4,"amount":3},
          {"type":"key","key":"PageDown"},
          {"type":"long_screenshot","pages":5}
        ]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Answer, "简体中文");
        Assert.Equal(3, result.Actions.Count);
        Assert.Equal("scroll", result.Actions[0].Type);
        Assert.Equal(3, result.Actions[0].Amount);
        Assert.Equal("PageDown", result.Actions[1].Key);
        Assert.Equal("long_screenshot", result.Actions[2].Type);
        Assert.Equal(5, result.Actions[2].Pages);
    }

    [Fact]
    public void ParsesScreenRecordActionAndClampsDuration()
    {
        const string json = """
        {"actions":[{"type":"screen_record","ms":99999},{"type":"record","ms":100}]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Smart, "简体中文");
        Assert.Equal(2, result.Actions.Count);
        Assert.Equal("screen_record", result.Actions[0].Type);
        Assert.Equal(30000, result.Actions[0].Milliseconds);
        Assert.Equal(1000, result.Actions[1].Milliseconds);
    }

    [Fact]
    public void ActionPromptMentionsScreenshotAndRecording()
    {
        var task = new WatchTask { Name = "录屏测试", Instruction = "截图并录屏", AllowActions = true };
        var prompt = WatchAgentPrompts.BuildQuestion(task, "页面", null);
        Assert.Contains("screenshot", prompt);
        Assert.Contains("screen_record", prompt);
        Assert.Contains("录屏", prompt);
    }

    [Fact]
    public void RejectsUnknownKeysAndBoundsWaitActions()
    {
        const string json = """
        {"actions":[
          {"type":"key","key":"Delete"},
          {"type":"wait","ms":99999},
          {"type":"scroll","amount":99}
        ]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Smart, "简体中文");
        Assert.Equal(2, result.Actions.Count);
        Assert.Equal(3000, result.Actions[0].Milliseconds);
        Assert.Equal(5, result.Actions[1].Amount);
    }

    [Fact]
    public void TaskCloneKeepsCliAgentBinding()
    {
        var task = new WatchTask { UseCliAgent = true, CliAgentKey = "hermes" };
        var clone = task.Clone();
        Assert.True(clone.UseCliAgent);
        Assert.Equal("hermes", clone.CliAgentKey);
    }

    [Fact]
    public void ActionPromptMentionsLongScreenshotAndKeys()
    {
        var task = new WatchTask { Name = "浏览器", Instruction = "滚动并截长图", AllowActions = true };
        var prompt = WatchAgentPrompts.BuildQuestion(task, "页面一", null);
        Assert.Contains("long_screenshot", prompt);
        Assert.Contains("PageDown", prompt);
        Assert.Contains("scroll", prompt);
    }

    [Fact]
    public void ActionPromptIncludesOcrAnchorsAndRequiresActions()
    {
        var task = new WatchTask
        {
            Name = "颜色测试",
            Instruction = "点击变绿按钮",
            AllowActions = true
        };
        var anchors = new[]
        {
            new WatchTextAnchor("变绿", 0.35, 0.62, 0.12, 0.06)
        };
        var prompt = WatchAgentPrompts.BuildQuestion(task, "变绿", null, anchors: anchors);

        Assert.Contains("可点击文字坐标", prompt);
        Assert.Contains("变绿 → x≈0.35, y≈0.62", prompt);
        Assert.Contains("必须返回 actions", prompt);
        Assert.Contains("none", prompt);
    }

    [Fact]
    public void GoalPromptCarriesHistoryAndUnlimitedRound()
    {
        var task = new WatchTask { Name = "长任务", Instruction = "把颜色依次切换完", AllowActions = true };
        var prompt = WatchAgentPrompts.BuildGoalQuestion(
            task, "现在是红色", null,
            new[] { "第1轮：点击变红；已执行 1；done=False" },
            2, 0, null, null, null);
        Assert.Contains("第1轮", prompt);
        Assert.Contains("自动判断完成", prompt);
        Assert.DoesNotContain("2/0", prompt);
    }

    [Fact]
    public void NewTaskHasNoRoundOrBudgetCap()
    {
        var task = new WatchTask();
        Assert.Equal(0, task.MaxAgentRounds);
        Assert.Equal(0, task.MaxRequests);
        Assert.Equal(0, task.MaxDurationMinutes);
    }

    [Fact]
    public void ParsesDoneFlagFromGoalResult()
    {
        const string json = """
        {"done":true,"action":"answer","summary":"已提交","answer":"完成","actions":[]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Answer, "简体中文");
        Assert.True(result.Done);
        Assert.Equal("完成", result.Answer);
    }

    [Fact]
    public void GoalPromptMentionsRoundsAndCompletion()
    {
        var task = new WatchTask
        {
            Name = "多轮任务",
            Instruction = "点击下一步并提交",
            AllowActions = true,
            MaxAgentRounds = 4
        };
        var prompt = WatchAgentPrompts.BuildGoalQuestion(
            task, "当前页面", null, [], 2, 4, "先点击下一步", null, null);
        Assert.Contains("done", prompt);
        Assert.Contains("2/4", prompt);
        Assert.Contains("4", prompt);
        Assert.Contains("点击下一步并提交", prompt);
    }

    [Fact]
    public void TaskCloneKeepsBackgroundAndRoundBudget()
    {
        var task = new WatchTask { BackgroundMode = true, MaxAgentRounds = 8 };
        var clone = task.Clone();
        Assert.True(clone.BackgroundMode);
        Assert.Equal(8, clone.MaxAgentRounds);
    }

    [Fact]
    public async Task ActionMultiAgentUsesPlannerAndExecutor()
    {
        var runner = new FakeRunner(agent => agent switch
        {
            "planner" => """{"roles":["execute"]}""",
            "executor" => """{"done":true,"action":"answer","answer":"已执行","actions":[]}""",
            _ => string.Empty
        });
        var coordinator = new WatchAgentCoordinator(runner);
        var task = new WatchTask
        {
            Name = "多轮",
            Instruction = "点击按钮",
            AgentMode = "multi",
            AllowActions = true,
            MaxAgentRounds = 5
        };

        var result = await coordinator.RunAsync(
            task, "页面", null, null, Array.Empty<WatchTimelineEvent>(), CancellationToken.None);

        Assert.Equal(new[] { "planner", "executor" }, runner.Agents);
        Assert.True(result.Done);
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public async Task ParentAgentDispatchesChildAgentsAndMergesResults()
    {
        var runner = new FakeRunner(agent => agent switch
        {
            "planner" => """{"roles":["answer","translate"]}""",
            "answer" => "木星是太阳系最大的行星。",
            "translate" => "Jupiter is the largest planet in the solar system.",
            _ => string.Empty
        });
        var coordinator = new WatchAgentCoordinator(runner);
        var task = new WatchTask
        {
            Name = "多 Agent",
            Instruction = "遇到题目就解答，遇到外语就翻译",
            AgentMode = "multi",
            TargetLanguage = "English"
        };

        var result = await coordinator.RunAsync(
            task,
            "木星是最大的行星。Jupiter is the largest planet.",
            null,
            null,
            Array.Empty<WatchTimelineEvent>(),
            CancellationToken.None);

        Assert.Contains("planner", runner.Agents);
        Assert.Contains("answer", runner.Agents);
        Assert.Contains("translate", runner.Agents);
        Assert.Equal(2, result.Steps.Count);
        Assert.Contains("[解答]", result.Answer);
        Assert.Contains("[翻译]", result.Answer);
        Assert.Contains("木星", result.Answer);
    }

    [Fact]
    public async Task ParentFallsBackWhenPlannerFails()
    {
        var runner = new FakeRunner(agent =>
        {
            if (agent == "planner") throw new InvalidOperationException("planner unavailable");
            return """{"action":"answer","answer":"fallback answer"}""";
        });
        var coordinator = new WatchAgentCoordinator(runner);
        var task = new WatchTask { AgentMode = "multi", Mode = "answer" };

        var result = await coordinator.RunAsync(
            task, "text", null, null, Array.Empty<WatchTimelineEvent>(), CancellationToken.None);

        Assert.Equal("fallback answer", result.Answer);
        Assert.DoesNotContain("answer", runner.Agents);
        Assert.Contains("single", runner.Agents);
    }

    [Fact]
    public async Task ParentKeepsOtherChildrenWhenOneChildFails()
    {
        var runner = new FakeRunner(agent => agent switch
        {
            "planner" => """{"roles":["answer","translate"]}""",
            "answer" => throw new InvalidOperationException("answer failed"),
            "translate" => "译文",
            _ => string.Empty
        });
        var coordinator = new WatchAgentCoordinator(runner);
        var task = new WatchTask { AgentMode = "multi", Mode = "smart", TargetLanguage = "English" };

        var result = await coordinator.RunAsync(
            task, "text", null, null, Array.Empty<WatchTimelineEvent>(), CancellationToken.None);

        Assert.Equal(2, result.Steps.Count);
        Assert.Contains(result.Steps, step => step.Role == "answer" && step.Error is not null);
        Assert.Contains("[解答·失败]", result.Answer);
        Assert.Contains("译文", result.Answer);
    }

    [Fact]
    public async Task SingleAgentDoesNotDispatchPlanner()
    {
        var runner = new FakeRunner(_ => """{"action":"answer","answer":"single"}""");
        var coordinator = new WatchAgentCoordinator(runner);
        var task = new WatchTask { AgentMode = "single", Mode = "answer" };

        var result = await coordinator.RunAsync(
            task, "text", null, null, Array.Empty<WatchTimelineEvent>(), CancellationToken.None);

        Assert.Equal("single", result.Answer);
        Assert.Equal(new[] { "single" }, runner.Agents);
    }

    [Fact]
    public void ParsesRepeatClickActionWithBoundedCount()
    {
        const string json = """
        {"actions":[{"type":"repeat_click","text":"点击目标","count":999}]}
        """;
        var result = WatchAgentResultParser.Parse(json, WatchTaskMode.Smart, "简体中文");
        Assert.Single(result.Actions);
        Assert.Equal("repeat_click", result.Actions[0].Type);
        Assert.Equal("点击目标", result.Actions[0].Text);
        Assert.Equal(50, result.Actions[0].Count);
    }

    [Fact]
    public void TaskCloneKeepsUiAutomationAndSkills()
    {
        var task = new WatchTask
        {
            UseUiAutomation = true,
            Skills = ["locate", "click"]
        };
        var clone = task.Clone();
        Assert.True(clone.UseUiAutomation);
        Assert.Equal(new[] { "locate", "click" }, clone.Skills);
    }

    [Fact]
    public void GoalPromptCarriesSkillsAndUiRoles()
    {
        var task = new WatchTask
        {
            Name = "控件任务",
            Instruction = "点击变绿",
            AllowActions = true,
            Skills = ["locate", "verify"]
        };
        var anchors = new[]
        {
            new WatchTextAnchor("变绿", 0.4, 0.5, 0.1, 0.06) { Role = "Button" }
        };
        var prompt = WatchAgentPrompts.BuildGoalQuestion(
            task, "变绿", null, [], 1, 0, null, null, anchors);
        Assert.Contains("控件定位", prompt);
        Assert.Contains("结果验证", prompt);
        Assert.Contains("[Button] 变绿", prompt);
        Assert.Contains("UI 控件树", prompt);
    }

    [Fact]
    public void SkillCatalogResolvesOnlyKnownCombinableSkills()
    {
        var skills = WatchSkillCatalog.Resolve(["locate", "form", "does-not-exist", "locate"]);
        Assert.Equal(new[] { "locate", "form" }, skills.Select(skill => skill.Id));
        Assert.Contains("表单填写", WatchSkillCatalog.DisplayNames(["form"]));
        Assert.Equal("未启用技能", WatchSkillCatalog.DisplayNames([]));
    }

    private sealed class FakeRunner : IWatchSubAgentRunner
    {
        private readonly Func<string, string> _handler;

        public FakeRunner(Func<string, string> handler)
        {
            _handler = handler;
        }

        public List<string> Agents { get; } = new();

        public Task<string> RunAsync(
            string agentName,
            string systemPrompt,
            string userPrompt,
            AstraSearch.Core.Model.ImageAttachment? attachment,
            CancellationToken cancellationToken)
        {
            Agents.Add(agentName);
            return Task.FromResult(_handler(agentName));
        }
    }

}
