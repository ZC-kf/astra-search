// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AstraSearch.Core.Agent;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Agents;
using AstraSearch.Desktop.Controllers;
using AstraSearch.Desktop.Experience;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Watch;

public partial class WatchTaskEditorWindow : Window
{
    private readonly AppHost _host;
    private readonly SelectionSession? _session;
    private readonly WatchTask? _existing;
    private bool _loadingModels;

    public WatchTaskEditorWindow(AppHost host, SelectionSession? session, WatchTask? existing)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        CliAgentCheck.Checked += (_, _) => CliAgentBox.IsEnabled = CliAgentBox.Items.Count > 0;
        CliAgentCheck.Unchecked += (_, _) => CliAgentBox.IsEnabled = false;
        Loaded += (_, _) => FitToWorkArea();
        _host = host;
        _session = session;
        _existing = existing;
        if (existing is not null)
        {
            Fill(existing, session);
        }
        else
        {
            // Actions and screenshots are two independent consents. Starting a
            // new task from the safe defaults prevents a checkbox event from
            // silently granting either one.
            Fill(new WatchTask(), session);
        }
    }

    private void FitToWorkArea()
    {
        var monitor = MonitorService.FromPoint((int)Left, (int)Top);
        WindowPlacement.FitInsideWorkArea(this, monitor, 580, 620);
    }

    public WatchTask? Task { get; private set; }
    public bool StartRequested { get; private set; }

    private void Fill(WatchTask source, SelectionSession? session)
    {
        NameBox.Text = source.Name;
        InstructionBox.Text = source.Instruction;
        TargetLanguageBox.Text = string.IsNullOrWhiteSpace(source.TargetLanguage)
            ? AnswerController.NormalizeTargetLanguage(_host.Settings.AutoTranslateTarget)
            : source.TargetLanguage;
        PopulateModelOptions(source);
        AutoProcessCheck.IsChecked = source.AutoProcess;
        AllowActionsCheck.IsChecked = source.AllowActions;
        BackgroundCheck.IsChecked = source.BackgroundMode;
        UiAutomationCheck.IsChecked = source.UseUiAutomation;
        PopulateSkills(source.Skills);
        SampleIntervalBox.Text = source.SampleIntervalMs.ToString();
        CooldownBox.Text = source.CooldownSeconds.ToString();
        MaxRequestsBox.Text = source.MaxRequests.ToString();
        MaxDurationBox.Text = source.MaxDurationMinutes.ToString();
        MultiAgentCheck.IsChecked = source.IsMultiAgent;
        ExternalAgentCheck.IsChecked = source.UseExternalAgent;
        var externalServers = _host.Settings.ExternalMcpServers.Where(server => server.Enabled).ToList();
        ExternalServerBox.ItemsSource = externalServers;
        var selectedServer = externalServers.FirstOrDefault(server => server.Id == source.ExternalServerId)
                             ?? externalServers.FirstOrDefault();
        ExternalServerBox.SelectedItem = selectedServer;
        ExternalToolBox.Text = !string.IsNullOrWhiteSpace(source.ExternalToolName)
            ? source.ExternalToolName
            : selectedServer?.DefaultTool ?? string.Empty;
        var cliAgents = ExternalAgentCatalog.Installed();
        CliAgentBox.ItemsSource = cliAgents;
        var selectedCli = source.UseCliAgent
            ? cliAgents.FirstOrDefault(agent =>
                string.Equals(agent.Key, source.CliAgentKey, StringComparison.OrdinalIgnoreCase))
            : null;
        CliAgentBox.SelectedItem = selectedCli;
        CliAgentCheck.IsChecked = source.UseCliAgent;
        CliAgentBox.IsEnabled = source.UseCliAgent && cliAgents.Count > 0;
        CliAgentHint.Text = cliAgents.Count == 0
            ? "没有检测到已安装的 CLI Agent；请先安装 Hermes、Claude Code 或 Codex 等终端 Agent。"
            : "当前仅开放 CLI Agent；软件版 Agent 暂未开放。会自动打开终端并发送本次变化。";
        ScreenshotCheck.IsChecked = source.ParsedImagePolicy == WatchImagePolicy.OcrPlusScreenshot;
        NotifyCheck.IsChecked = source.Notify;
        SoundCheck.IsChecked = source.Sound;
        ClipboardCheck.IsChecked = source.CopyToClipboard;
        SetRadio(source.Mode, SmartRadio, AnswerRadio, TranslateRadio, SummaryRadio, AlertRadio);
        SetRegion(source.RegionMode, FollowRadio, ForegroundRadio, ScreenRadio);

        if (session is not null)
        {
            var window = WindowInfoService.FromHandle(session.SourceWindow);
            SourceText.Text = window is null
                ? "来源：本次选区"
                : $"来源：{window.ProcessName} · {window.Title}";
            if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == "新监看任务")
            {
                var label = string.IsNullOrWhiteSpace(window?.Title) ? "选区" : Short(window!.Title!, 28);
                NameBox.Text = "监看 · " + label;
            }
        }
        else if (!string.IsNullOrWhiteSpace(source.SourceProcess))
        {
            SourceText.Text = $"来源：{source.SourceProcess} · {source.SourceTitle}";
        }
        else
        {
            SourceText.Text = "来源：未绑定，需要重新框选";
        }
    }

    private void PopulateSkills(IEnumerable<string>? selected)
    {
        var selectedIds = (selected ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        SkillsPanel.Children.Clear();
        foreach (var skill in WatchSkillCatalog.All)
        {
            var check = new CheckBox
            {
                Tag = skill.Id,
                IsChecked = selectedIds.Contains(skill.Id),
                Margin = new Thickness(0, 2, 0, 3),
                Foreground = (Brush)FindResource("TextBrush"),
                ToolTip = skill.Instruction,
                Content = new TextBlock
                {
                    Text = $"{skill.Name} · {skill.Description}",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11,
                    LineHeight = 16
                }
            };
            SkillsPanel.Children.Add(check);
        }
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Save(start: true);

    private void SaveOnly_Click(object sender, RoutedEventArgs e) => Save(start: false);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            Close();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save(bool start)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("监看任务需要名称。");
            return;
        }

        var instruction = InstructionBox.Text.Trim();
        if (instruction.Length == 0)
        {
            ShowError("请写一句监看要求。");
            return;
        }

        var task = _existing?.Clone() ?? new WatchTask();
        task.Name = name;
        task.Instruction = instruction;
        task.Mode = SelectedTag(SmartRadio, AnswerRadio, TranslateRadio, SummaryRadio, AlertRadio) ?? "smart";
        task.RegionMode = SelectedTag(FollowRadio, ForegroundRadio, ScreenRadio) ?? "follow";
        task.AgentMode = MultiAgentCheck.IsChecked == true ? "multi" : "single";
        task.UseExternalAgent = ExternalAgentCheck.IsChecked == true;
        task.ExternalServerId = (ExternalServerBox.SelectedItem as McpServerConfig)?.Id ?? string.Empty;
        task.ExternalToolName = ExternalToolBox.Text.Trim();
        task.UseCliAgent = CliAgentCheck.IsChecked == true;
        task.CliAgentKey = (CliAgentBox.SelectedItem as ExternalAgentDefinition)?.Key ?? string.Empty;
        if (task.UseCliAgent)
        {
            if (string.IsNullOrWhiteSpace(task.CliAgentKey))
            {
                ShowError("请选择一个已安装的 CLI Agent，或先安装 Hermes、Claude Code 或 Codex。");
                return;
            }
        }

        if (task.UseExternalAgent)
        {
            if (string.IsNullOrWhiteSpace(task.ExternalServerId))
            {
                ShowError("请选择一个外部 MCP 服务器，或先到设置中配置。");
                return;
            }

            if (string.IsNullOrWhiteSpace(task.ExternalToolName))
            {
                task.ExternalToolName = (ExternalServerBox.SelectedItem as McpServerConfig)?.DefaultTool ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(task.ExternalToolName))
            {
                ShowError("请填写外部 MCP 工具名，或在服务器配置中设置默认工具。");
                return;
            }
        }

        var sampleInterval = ReadBudget(SampleIntervalBox, "采样间隔", 100, 5000);
        if (sampleInterval is null) return;
        var cooldown = ReadBudget(CooldownBox, "冷却秒数", 0, 3600);
        if (cooldown is null) return;
        var maxRequests = ReadBudget(MaxRequestsBox, "最多请求次数", 0, 500);
        if (maxRequests is null) return;
        var maxDuration = ReadBudget(MaxDurationBox, "最长运行分钟", 0, 240);
        if (maxDuration is null) return;
        task.TargetLanguage = TargetLanguageBox.Text.Trim();
        task.SampleIntervalMs = sampleInterval.Value;
        task.CooldownSeconds = cooldown.Value;
        task.MaxRequests = maxRequests.Value;
        task.MaxDurationMinutes = maxDuration.Value;
        if (AllowActionsCheck.IsChecked == true && ScreenshotCheck.IsChecked != true)
        {
            ShowError("允许自动操作时必须同时发送区域截图，才能让 Agent 定位。");
            return;
        }

        task.ImagePolicy = ScreenshotCheck.IsChecked == true ? "ocr_plus_screenshot" : "ocr";
        var modelProfile = WatchProfileBox.SelectedItem as ProfileOption;
        task.ModelProviderId = modelProfile?.ProviderId?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(task.ModelProviderId) && WatchModelBox.SelectedItem is not string selectedModel)
        {
            ShowError("请选择监看模型，或改用“跟随当前模型”。");
            return;
        }

        task.Model = string.IsNullOrWhiteSpace(task.ModelProviderId)
            ? string.Empty
            : (WatchModelBox.SelectedItem as string ?? string.Empty).Trim();
        task.ReasoningDepth = (WatchReasoningBox.SelectedItem as ReasoningOption)?.Depth;
        task.AllowActions = AllowActionsCheck.IsChecked == true;
        task.BackgroundMode = BackgroundCheck.IsChecked == true;
        task.UseUiAutomation = UiAutomationCheck.IsChecked == true;
        task.Skills = SkillsPanel.Children
            .OfType<CheckBox>()
            .Where(check => check.IsChecked == true && check.Tag is string)
            .Select(check => (string)check.Tag)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        task.MaxActionsPerRun = 3;
        task.AutoProcess = AutoProcessCheck.IsChecked == true;
        task.Notify = NotifyCheck.IsChecked == true;
        task.Sound = SoundCheck.IsChecked == true;
        task.CopyToClipboard = ClipboardCheck.IsChecked == true;
        task.UpdatedAt = DateTimeOffset.UtcNow;

        if (_session is not null)
        {
            var window = WindowInfoService.FromHandle(_session.SourceWindow);
            task.SourceProcess = window?.ProcessName ?? string.Empty;
            task.SourceTitle = window?.Title ?? _session.WindowTitle ?? string.Empty;
            task.SourceDpi = window?.Dpi ?? 96;
            task.ScreenRect = WatchRect.From(_session.Rect);
            task.RelativeRect = window is null
                ? null
                : new WatchRect(
                    _session.Rect.Left - window.Bounds.Left,
                    _session.Rect.Top - window.Bounds.Top,
                    _session.Rect.Width,
                    _session.Rect.Height);
        }

        if (task.ParsedRegionMode == WatchRegionMode.ScreenRegion && task.ScreenRect is null)
        {
            ShowError("固定屏幕模式需要重新框选一次。");
            return;
        }

        Task = task;
        StartRequested = start;
        DialogResult = true;
        Close();
    }

    private void ExternalServer_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExternalServerBox.SelectedItem is McpServerConfig server &&
            string.IsNullOrWhiteSpace(ExternalToolBox.Text))
        {
            ExternalToolBox.Text = server.DefaultTool;
        }
    }

    private void PopulateModelOptions(WatchTask source)
    {
        _loadingModels = true;
        try
        {
            var options = _host.GetModelProfiles()
                .Select(profile => new ProfileOption(
                    profile.ProviderId,
                    string.Equals(profile.ProviderName, profile.KeyName, StringComparison.OrdinalIgnoreCase)
                        ? profile.ProviderName
                        : $"{profile.ProviderName} · {profile.KeyName}",
                    profile.Detail,
                    profile.DefaultModel))
                .ToList();
            options.Insert(0, new ProfileOption(
                string.Empty,
                "跟随当前模型",
                "使用设置里的当前模型与思考强度",
                string.Empty));
            WatchProfileBox.ItemsSource = options;
            var selected = options.FirstOrDefault(profile =>
                               string.Equals(profile.ProviderId, source.ModelProviderId, StringComparison.OrdinalIgnoreCase))
                           ?? options[0];
            WatchProfileBox.SelectedItem = selected;
            PopulateWatchModels(selected, source.Model);

            var reasoning = new[]
            {
                new ReasoningOption(null, "跟随当前"),
                new ReasoningOption(0, "Min · 最少"),
                new ReasoningOption(16, "Low · 低"),
                new ReasoningOption(33, "Med · 中"),
                new ReasoningOption(50, "High · 高"),
                new ReasoningOption(66, "XHigh · 很高"),
                new ReasoningOption(83, "Max · 最大"),
                new ReasoningOption(100, "Ultra · 极限")
            };
            WatchReasoningBox.ItemsSource = reasoning;
            WatchReasoningBox.SelectedItem = reasoning.FirstOrDefault(option => option.Depth == source.ReasoningDepth) ?? reasoning[0];
        }
        finally
        {
            _loadingModels = false;
        }
    }

    private void WatchProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingModels || WatchProfileBox.SelectedItem is not ProfileOption profile)
        {
            return;
        }

        PopulateWatchModels(profile, profile.DefaultModel);
    }

    private void PopulateWatchModels(ProfileOption profile, string preferred)
    {
        if (string.IsNullOrWhiteSpace(profile.ProviderId))
        {
            WatchModelBox.ItemsSource = new[] { "跟随当前模型" };
            WatchModelBox.SelectedIndex = 0;
            WatchModelBox.IsEnabled = false;
            return;
        }

        var models = _host.GetModelsForProfile(profile.ProviderId).ToList();
        if (models.Count == 0 && !string.IsNullOrWhiteSpace(profile.DefaultModel))
        {
            models.Add(profile.DefaultModel);
        }

        WatchModelBox.ItemsSource = models;
        WatchModelBox.IsEnabled = models.Count > 0;
        WatchModelBox.SelectedItem = models.FirstOrDefault(model =>
                                             string.Equals(model, preferred, StringComparison.OrdinalIgnoreCase))
                                         ?? models.FirstOrDefault();
    }

    private int? ReadBudget(TextBox box, string label, int min, int max)
    {
        if (!int.TryParse(box.Text.Trim(), out var value))
        {
            ShowError($"{label}需要是数字（{min}–{max}）。");
            return null;
        }

        if (value < min || value > max)
        {
            ShowError($"{label}范围是 {min}–{max}。");
            return null;
        }

        return value;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private static string? SelectedTag(params RadioButton[] buttons) =>
        buttons.FirstOrDefault(button => button.IsChecked == true)?.Tag as string;

    private static void SetRadio(string? value, params RadioButton[] buttons)
    {
        foreach (var button in buttons)
        {
            button.IsChecked = string.Equals(button.Tag as string, value, StringComparison.OrdinalIgnoreCase);
        }

        if (!buttons.Any(button => button.IsChecked == true) && buttons.Length > 0)
        {
            buttons[0].IsChecked = true;
        }
    }

    private static void SetRegion(string? value, params RadioButton[] buttons) =>
        SetRadio(value, buttons);

    private static string Short(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";

    private sealed record ProfileOption(string ProviderId, string Label, string Detail, string DefaultModel);
    private sealed record ReasoningOption(int? Depth, string Label);
}
