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
using System.Windows.Media;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Watch;

namespace AstraSearch.Desktop.Views;

public partial class WatchView : UserControl, IRefreshable
{
    private readonly AppHost _host;

    public FrameworkElement NewWatchTarget => NewWatchButton;

    public WatchView(AppHost host)
    {
        InitializeComponent();
        _host = host;
        Refresh();
    }

    public void Refresh()
    {
        var tasks = _host.Watch.LoadTasks();
        var running = _host.Watch.IsRunning ? _host.Watch.Task : null;
        RunTitle.Text = running is null ? "没有正在运行的监看" : running.Name;
        if (running is null)
        {
            var watchProfile = _host.Settings.HotkeyProfiles
                .FirstOrDefault(item => string.Equals(item.Id, "watch", StringComparison.OrdinalIgnoreCase));
            var watchGesture = watchProfile is { Enabled: false }
                ? "未启用"
                : string.IsNullOrWhiteSpace(watchProfile?.Gesture) ? _host.Settings.WatchHotkey : watchProfile.Gesture;
            RunStatus.Text = watchGesture is "未启用" or ""
                ? "从任务库开始，或新建一个监看任务。"
                : $"从任务库开始，或按 {watchGesture} 框选一个新区域。";
        }
        else
        {
            RunStatus.Text = $"{_host.Watch.Status} · {running.SourceProcess} · {RegionLabel(running.ParsedRegionMode)}";
        }
        PauseButton.IsEnabled = _host.Watch.IsRunning;
        PauseButton.Content = _host.Watch.IsPaused ? "继续" : "暂停";
        StopButton.IsEnabled = _host.Watch.IsRunning;
        RunModelButton.IsEnabled = running is not null;
        if (running is null)
        {
            RunModelText.Text = "模型：跟随当前模型";
        }
        else
        {
            var runModel = string.IsNullOrWhiteSpace(running.Model) ? _host.ActiveModel : running.Model;
            var runReasoning = running.ReasoningDepth ?? _host.EffectiveReasoningDepth;
            RunModelText.Text = $"模型：{(string.IsNullOrWhiteSpace(runModel) ? "未配置" : runModel)} · 思考 {AppHost.ReasoningLabel(runReasoning)}";
            RunModelText.ToolTip = RunModelText.Text;
        }

        TasksPanel.Children.Clear();
        EmptyState.Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var task in tasks.OrderByDescending(item => item.UpdatedAt))
        {
            TasksPanel.Children.Add(BuildTaskCard(task, running?.Id == task.Id));
        }
    }

    private FrameworkElement BuildTaskCard(WatchTask task, bool running)
    {
        var accent = new Border
        {
            Width = 3,
            Background = (Brush)FindResource(running ? "OkBrush" : "AccentBrush"),
            Margin = new Thickness(0, 0, 13, 0)
        };

        var info = new StackPanel();
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock
        {
            Text = task.Name,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = task.Name,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(title, 0);
        titleRow.Children.Add(title);
        if (running)
        {
            var chip = new Border
            {
                Background = (Brush)FindResource("OkChipBrush"),
                BorderBrush = (Brush)FindResource("OkChipBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "运行中",
                    FontSize = 9,
                    Foreground = (Brush)FindResource("OkBrush")
                }
            };
            Grid.SetColumn(chip, 1);
            titleRow.Children.Add(chip);
        }

        info.Children.Add(titleRow);
        info.Children.Add(new TextBlock
        {
            Text = $"{ModeLabel(task.ParsedMode)} · {RegionLabel(task.ParsedRegionMode)} · {ImageLabel(task.ParsedImagePolicy)}"
                   + (task.IsMultiAgent ? " · 多 Agent" : string.Empty)
                   + (task.UseExternalAgent ? " · 外部 MCP" : string.Empty)
                   + (task.UseCliAgent ? " · CLI" : string.Empty)
                   + " · " + ModelLabel(task),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("DimBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(task.SourceProcess)
                ? "未绑定来源窗口"
                : $"{task.SourceProcess} · {task.SourceTitle}",
            FontSize = 11,
            Foreground = (Brush)FindResource("MutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = string.IsNullOrWhiteSpace(task.SourceTitle) ? task.SourceProcess : task.SourceTitle,
            Margin = new Thickness(0, 4, 0, 0)
        });
        info.Children.Add(new TextBlock
        {
            Text = task.Instruction,
            FontSize = 11,
            LineHeight = 17,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("DimBrush"),
            Margin = new Thickness(0, 7, 0, 0)
        });

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        var paused = _host.Watch.IsPaused;
        var start = SmallButton(running ? (paused ? "继续" : "暂停") : "开始", "SecondaryButton");
        start.Tag = task;
        start.Click += (_, _) =>
        {
            if (running)
            {
                if (_host.Watch.IsPaused)
                {
                    _host.Watch.Resume();
                }
                else
                {
                    _host.Watch.Pause("用户暂停");
                }

                Refresh();
            }
            else
            {
                StartTask(task);
            }
        };
        actions.Children.Add(start);

        var rebind = SmallButton("重新绑定", "QuietButton");
        rebind.Tag = task;
        rebind.Click += (_, _) => _host.Watch.Rebind(task);
        actions.Children.Add(rebind);

        var edit = SmallButton("编辑", "QuietButton");
        edit.Tag = task;
        edit.Click += (_, _) =>
        {
            _host.Watch.EditTask(task);
            Refresh();
        };
        actions.Children.Add(edit);

        var delete = SmallButton("删除", "DangerButton");
        delete.Tag = task;
        delete.Click += (_, _) =>
        {
            if (!_host.Confirm(
                    "删除监看任务",
                    $"确定删除「{task.Name}」？",
                    "删除后任务配置会从任务库移除；如果它正在运行，会先停止。此操作不可撤销。",
                    "删除"))
            {
                return;
            }

            if (_host.Watch.IsRunning && _host.Watch.Task?.Id == task.Id)
            {
                _host.Watch.Stop("监看任务已删除");
            }

            _host.DeleteTask(task.Id);
            _host.SetStatus("监看任务已删除。");
            Refresh();
        };
        actions.Children.Add(delete);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(info, 1);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(accent);
        grid.Children.Add(info);
        grid.Children.Add(actions);

        return new Border
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(15, 13, 15, 13),
            Margin = new Thickness(0, 0, 0, 10),
            Child = grid
        };
    }

    private void RunModel_Click(object sender, RoutedEventArgs e)
    {
        var task = _host.Watch.Task;
        if (task is null)
        {
            return;
        }

        var dialog = new WatchModelDialog(_host, task) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _host.Watch.ApplyModelSettings(dialog.SelectedProviderId, dialog.SelectedModel, dialog.SelectedReasoningDepth);
        Refresh();
    }

    private string ModelLabel(WatchTask task)
    {
        var model = string.IsNullOrWhiteSpace(task.Model) ? "跟随当前" : task.Model;
        var depth = task.ReasoningDepth ?? _host.EffectiveReasoningDepth;
        return $"模型 {model} · 思考 {AppHost.ReasoningLabel(depth)}";
    }

    private Button SmallButton(string content, string style) => new()
    {
        Style = (Style)FindResource(style),
        Content = content,
        Height = 34,
        Margin = new Thickness(6, 0, 0, 0),
        MinWidth = 58
    };

    private async void StartTask(WatchTask task)
    {
        try
        {
            if (!await _host.Watch.StartSavedAsync(task))
            {
                _host.SetStatus("来源窗口不可用，请用“重新绑定”。", true);
            }

            Refresh();
        }
        catch (Exception ex)
        {
            _host.SetStatus("启动监看失败：" + ex.Message, true);
        }
    }

    private void New_Click(object sender, RoutedEventArgs e) => _host.Watch.BeginNewSelection();

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Watch.IsPaused)
        {
            _host.Watch.Resume();
        }
        else
        {
            _host.Watch.Pause("用户暂停");
        }

        Refresh();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _host.Watch.Stop("监看已停止");
        Refresh();
    }

    private static string ModeLabel(WatchTaskMode mode) => mode switch
    {
        WatchTaskMode.Answer => "解答",
        WatchTaskMode.Translate => "翻译",
        WatchTaskMode.Summary => "整理",
        WatchTaskMode.Alert => "提醒",
        _ => "智能"
    };

    private static string RegionLabel(WatchRegionMode mode) => mode switch
    {
        WatchRegionMode.ForegroundOnly => "仅前台",
        WatchRegionMode.ScreenRegion => "固定屏幕",
        _ => "跟随窗口"
    };

    private static string ImageLabel(WatchImagePolicy policy) => policy switch
    {
        WatchImagePolicy.OcrPlusScreenshot => "带截图",
        WatchImagePolicy.OnDemand => "按需截图",
        _ => "仅 OCR"
    };
}
