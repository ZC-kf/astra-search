// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Experience;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Watch;

public partial class WatchPanelWindow : Window
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _statsTimer;
    private bool _closing;
    private bool _chatBusy;
    private PixelRect _region;
    private bool _chatWelcomeAdded;
    private bool _userPositioned;
    private bool _positioning;

    public WatchPanelWindow(AppHost host)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _host = host;
        _statsTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _statsTimer.Tick += (_, _) => RefreshStats();
        _host.Changed += OnHostChanged;
        LocationChanged += (_, _) => UpdateOverlapOpacity();
        SizeChanged += (_, _) => UpdateOverlapOpacity();
        Closed += OnClosed;
        Loaded += (_, _) =>
        {
            _statsTimer.Start();
            if (!_chatWelcomeAdded)
            {
                _chatWelcomeAdded = true;
                AppendChatMessage("ASTRA", "监看区域稳定后，可以直接在这里提问、让它继续处理，或下达有限的操作指令。");
            }

            RefreshContent();
        };
    }

    public void ShowFor(PixelRect region)
    {
        _region = region;
        _userPositioned = false;
        FitPanelToWorkArea();
        RefreshContent();
        var appearing = !IsVisible;
        if (appearing)
        {
            Show();
        }

        UpdateLayout();
        PositionBesideRegion();
    }

    private void FitPanelToWorkArea()
    {
        var monitor = MonitorService.FromPoint(_region.Left, _region.Top);
        var scale = Math.Max(1.0, monitor.Dpi / 96.0);
        var availableWidth = Math.Max(320, (monitor.WorkingArea.Width / scale) - 16);
        var availableHeight = Math.Max(460, (monitor.WorkingArea.Height / scale) - 16);
        if (availableWidth < MinWidth)
        {
            MinWidth = Math.Max(320, availableWidth);
        }

        if (availableHeight < MinHeight)
        {
            MinHeight = Math.Max(460, availableHeight);
        }

        Width = Math.Clamp(Math.Min(500, availableWidth), MinWidth, Math.Max(MinWidth, availableWidth));
        Height = Math.Clamp(Math.Min(880, availableHeight), MinHeight, Math.Max(MinHeight, availableHeight));
    }

    public void RefreshContent()
    {
        var task = _host.Watch.Task;
        var events = _host.Watch.Events;
        TaskNameText.Text = task?.Name ?? "监看任务";
        TaskNameText.ToolTip = task?.Name ?? "监看任务";
        StatusText.Text = _host.Watch.Status;
        StatusDot.Fill = (Brush)FindResource(
            _host.Watch.ActivityTone == WatchActivityTone.Error
                ? "DangerBrush"
                : _host.Watch.IsPaused
                    ? "AccentBrush"
                    : "OkBrush");
        MetaText.Text = task is null
            ? "—"
            : $"{ModeLabel(task.ParsedMode)} · {RegionLabel(task.ParsedRegionMode)}"
              + (task.IsMultiAgent ? " · 多Agent" : string.Empty)
              + (task.BackgroundMode ? " · 后台" : string.Empty)
              + (_host.Watch.IsAutoBackground ? " · 自动后台" : string.Empty)
              + (task.UseUiAutomation ? " · 控件树" : string.Empty)
              + (task.UseExternalAgent ? " · MCP" : string.Empty)
              + (task.UseCliAgent ? " · CLI" : string.Empty);
        SkillsText.Text = "技能：" + WatchSkillCatalog.DisplayNames(task?.Skills);
        var reasoningDepth = task?.ReasoningDepth ?? _host.EffectiveReasoningDepth;
        var modelName = string.IsNullOrWhiteSpace(task?.Model) ? _host.ActiveModel : task!.Model;
        ModelText.Text = task is null
            ? "模型：跟随当前模型"
            : $"模型：{(string.IsNullOrWhiteSpace(modelName) ? "未配置" : modelName)} · 思考 {AppHost.ReasoningLabel(reasoningDepth)}";
        ModelText.ToolTip = ModelText.Text;
        ModelButton.IsEnabled = task is not null;
        RefreshActivity();
        EventCountText.Text = events.Count == 0 ? "0" : events.Count.ToString();
        EmptyTimeline.Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Content = _host.Watch.IsPaused ? "继续" : "暂停";
        PauseButton.IsEnabled = _host.Watch.IsRunning;
        AnalyzeButton.IsEnabled = _host.Watch.IsRunning &&
                                  events.Any(item => item.Status is "待处理" or "冷却中");
        ScreenshotButton.IsEnabled = _host.Watch.IsRunning;
        LongShotButton.IsEnabled = _host.Watch.IsRunning;
        RecordButton.IsEnabled = _host.Watch.IsRunning;
        RecordButton.Content = _host.Watch.IsRecording ? "停止录屏" : "录屏";
        EditButton.IsEnabled = task is not null;
        StopButton.IsEnabled = _host.Watch.IsRunning;
        ChatHintText.Text = _host.Watch.IsRunning
            ? "可对话 · 可下达操作"
            : "需要先开启监看";
        ChatInput.IsEnabled = _host.Watch.IsRunning && !_chatBusy;
        ChatSendButton.IsEnabled = _host.Watch.IsRunning && !_chatBusy;
        ChatSendButton.Content = _chatBusy ? "处理中" : "发送";

        RefreshStats();

        TimelinePanel.Children.Clear();
        foreach (var item in events.Reverse().Take(60))
        {
            TimelinePanel.Children.Add(BuildEventCard(item));
        }
    }

    public void UpdateRegion(PixelRect region)
    {
        _region = region;
        if (!_userPositioned)
        {
            _positioning = true;
            try
            {
                FitPanelToWorkArea();
                PositionBesideRegion();
            }
            finally
            {
                _positioning = false;
            }
        }
        else
        {
            UpdateOverlapOpacity();
        }
    }

    private void RefreshStats()
    {
        if (_closing)
        {
            return;
        }

        var watch = _host.Watch;
        var runtime = watch.Runtime;
        var latency = watch.LastLatencyMs > 0 ? $" · 最近 {(watch.LastLatencyMs >= 1000 ? $"{watch.LastLatencyMs / 1000.0:0.0}s" : $"{watch.LastLatencyMs}ms")}" : string.Empty;
        var upload = watch.LastUploadBytes > 0 ? $" · 图片≈{watch.LastUploadBytes / 1024.0:0}KB" : string.Empty;
        var ui = watch.UiElementCount > 0 ? $" · 控件 {watch.UiElementCount}" : string.Empty;
        StatsText.Text =
            $"运行 {FormatDuration(runtime)} · {watch.RoundCount} 轮 · 输入≈{watch.InputTokens:N0} / 输出≈{watch.OutputTokens:N0} tokens{latency}{upload}{ui}";
        var limit = Math.Max(1, watch.ContextTokenLimitValue);
        var context = Math.Max(0, watch.ContextTokens);
        ContextBar.Value = Math.Clamp(context * 100.0 / limit, 0, 100);
        ContextText.Text = watch.CompressionCount > 0
            ? $"上下文≈{context:N0} / {limit:N0} tokens · 已自动压缩 {watch.CompressionCount} 次"
            : $"上下文≈{context:N0} / {limit:N0} tokens";
    }

    private void RefreshActivity()
    {
        var watch = _host.Watch;
        ActivityText.Text = watch.Activity;
        ActivityDetailText.Text = watch.ActivityDetail;
        var color = watch.ActivityTone switch
        {
            WatchActivityTone.Success => "OkBrush",
            WatchActivityTone.Error => "DangerBrush",
            WatchActivityTone.Busy or WatchActivityTone.Action => "AccentBrush",
            _ => "DimBrush"
        };
        ActivityText.Foreground = (Brush)FindResource(color);
        ActivityBar.Background = (Brush)FindResource(color);
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalHours >= 1)
        {
            return $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}";
        }

        return $"{value.Minutes:00}:{value.Seconds:00}";
    }

    private FrameworkElement BuildEventCard(WatchTimelineEvent item)
    {
        var statusColor = item.Status switch
        {
            "失败" => "DangerBrush",
            "待处理" or "冷却中" or "处理中" => "AccentBrush",
            _ => "OkBrush"
        };

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var time = new TextBlock
        {
            Text = item.DisplayTime,
            Style = (Style)FindResource("MonoText"),
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var action = new TextBlock
        {
            Text = ActionLabel(item.Action),
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(statusColor),
            Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var state = new TextBlock
        {
            Text = item.Status,
            FontSize = 9,
            Foreground = (Brush)FindResource(statusColor),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(time, 0);
        Grid.SetColumn(action, 1);
        Grid.SetColumn(state, 2);
        header.Children.Add(time);
        header.Children.Add(action);
        header.Children.Add(state);

        var body = new StackPanel();
        body.Children.Add(header);

        var summaryText = EventSummary(item);
        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            body.Children.Add(new TextBlock
            {
                Text = summaryText,
                FontSize = 11,
                LineHeight = 15,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource(
                    !string.IsNullOrWhiteSpace(item.Error) ? "DangerBrush" : "TextBrush"),
                ToolTip = string.IsNullOrWhiteSpace(item.Answer) ? item.SourceText : item.Answer,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }

        var meta = EventMeta(item);
        if (!string.IsNullOrWhiteSpace(meta))
        {
            body.Children.Add(new TextBlock
            {
                Text = meta,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 9,
                Foreground = (Brush)FindResource("DimBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = ToolDetail(item),
                Margin = new Thickness(0, 3, 0, 0)
            });
        }

        if (item.Steps.Count > 0)
        {
            body.Children.Add(BuildThinkingExpander(item.Steps));
        }

        var accent = new Border
        {
            Width = 2,
            Background = (Brush)FindResource(statusColor),
            Margin = new Thickness(0, 1, 8, 1)
        };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(body, 1);
        row.Children.Add(accent);
        row.Children.Add(body);

        return new Border
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 5),
            Child = row
        };
    }

    private static string EventSummary(WatchTimelineEvent item)
    {
        if (!string.IsNullOrWhiteSpace(item.Error))
        {
            return Shorten(CollapseWhitespace(item.Error), 180);
        }

        if (!string.IsNullOrWhiteSpace(item.Answer))
        {
            return Shorten(CollapseWhitespace(item.Answer), 180);
        }

        if (!string.IsNullOrWhiteSpace(item.SourceText))
        {
            return "观察到 " + Shorten(CollapseWhitespace(item.SourceText), 150);
        }

        return ActionLabel(item.Action);
    }

    private static string EventMeta(WatchTimelineEvent item)
    {
        var parts = new List<string>();
        if (item.Tools.Count > 0)
        {
            var tools = item.Tools
                .Take(4)
                .Select(tool => tool.Name + (tool.Milliseconds > 0 ? $" {tool.Milliseconds}ms" : string.Empty));
            parts.Add("工具 " + string.Join(" · ", tools));
        }

        if (!string.IsNullOrWhiteSpace(item.Agent))
        {
            parts.Add("Agent " + item.Agent);
        }

        if (item.LatencyMs > 0)
        {
            parts.Add($"{item.LatencyMs}ms");
        }

        return string.Join("  ·  ", parts);
    }

    private static string ToolDetail(WatchTimelineEvent item)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Answer))
        {
            parts.Add(item.Answer);
        }

        if (!string.IsNullOrWhiteSpace(item.SourceText))
        {
            parts.Add(item.SourceText);
        }

        return Shorten(string.Join("\n", parts), 1200);
    }

    private static string CollapseWhitespace(string? value) =>
        string.Join(' ', (value ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private FrameworkElement BuildToolChips(IReadOnlyList<WatchToolTrace> tools)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var tool in tools.Take(8))
        {
            var detail = Shorten(tool.Detail, 44);
            var latency = tool.Milliseconds > 0 ? $" · {tool.Milliseconds}ms" : string.Empty;
            var chip = new Border
            {
                Background = (Brush)FindResource("InsetBrush"),
                BorderBrush = (Brush)FindResource(tool.Ok ? "StrokeBrush" : "DangerBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(5, 3, 5, 3),
                Margin = new Thickness(0, 0, 5, 4),
                Child = new TextBlock
                {
                    Text = $"{tool.Name} · {detail}{latency}",
                    FontSize = 9,
                    Foreground = (Brush)FindResource(tool.Ok ? "DimBrush" : "DangerBrush")
                }
            };
            wrap.Children.Add(chip);
        }

        return wrap;
    }

    private FrameworkElement BuildThinkingExpander(IReadOnlyList<WatchAgentStep> steps)
    {
        var content = new StackPanel();
        foreach (var step in steps.Take(6))
        {
            var role = new TextBlock
            {
                Text = RoleLabel(step.Role),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(step.Error is null ? "AccentBrush" : "DangerBrush"),
                Margin = new Thickness(0, content.Children.Count == 0 ? 0 : 8, 0, 2)
            };
            content.Children.Add(role);
            content.Children.Add(new TextBlock
            {
                Text = step.Error ?? Shorten(step.Output, 700),
                FontSize = 10,
                LineHeight = 15,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource(step.Error is null ? "DimBrush" : "DangerBrush")
            });
        }

        return new Expander
        {
            Header = new TextBlock
            {
                Text = "查看思考细节",
                FontSize = 9,
                Foreground = (Brush)FindResource("DimBrush")
            },
            Content = new ScrollViewer
            {
                MaxHeight = 170,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = content
            },
            IsExpanded = false,
            Margin = new Thickness(0, 3, 0, 0)
        };
    }

    private static string RoleLabel(string role) => role switch
    {
        "planner" => "规划 Agent",
        "executor" => "执行 Agent",
        "single" => "主 Agent",
        "answer" => "解答 Agent",
        "translate" => "翻译 Agent",
        "summary" => "整理 Agent",
        "alert" => "提醒 Agent",
        "cli-agent" => "CLI Agent",
        "external" => "外部 Agent",
        _ => role
    };

    private void PositionBesideRegion()
    {
        var monitor = MonitorService.FromPoint(_region.Left, _region.Top);
        var scale = Math.Max(1.0, monitor.Dpi / 96.0);
        var widthPx = (int)Math.Ceiling(ActualWidth * scale);
        var heightPx = (int)Math.Ceiling(ActualHeight * scale);
        var work = monitor.WorkingArea;
        var gap = 12;
        var region = _region;
        var left = work.Left + 8;
        var top = work.Top + 8;
        var right = work.Right - widthPx - 8;
        var bottom = work.Bottom - heightPx - 8;

        // For a side placement, keep the panel outside the region but allow
        // its cross-axis position to slide within the monitor. Without this,
        // a region near the bottom made a perfectly valid right-side strip look
        // "too short" and forced the panel on top of the watched region.
        var candidates = new[]
        {
            new PlacementCandidate(
                region.Right + gap,
                Math.Clamp(region.Top, top, Math.Max(top, bottom)),
                work.Right - (region.Right + gap),
                heightPx),
            new PlacementCandidate(
                region.Left - widthPx - gap,
                Math.Clamp(region.Top, top, Math.Max(top, bottom)),
                region.Left - gap - work.Left,
                heightPx),
            new PlacementCandidate(
                Math.Clamp(region.Left, left, Math.Max(left, right)),
                region.Bottom + gap,
                widthPx,
                work.Bottom - (region.Bottom + gap)),
            new PlacementCandidate(
                Math.Clamp(region.Left, left, Math.Max(left, right)),
                region.Top - heightPx - gap,
                widthPx,
                region.Top - gap - work.Top)
        };

        var available = candidates
            .Where(candidate =>
                candidate.X >= left && candidate.Y >= top &&
                candidate.X <= right && candidate.Y <= bottom &&
                candidate.SpaceX >= widthPx && candidate.SpaceY >= heightPx)
            .OrderByDescending(candidate => candidate.SpaceY)
            .ThenByDescending(candidate => candidate.SpaceX)
            .FirstOrDefault();

        _positioning = true;
        try
        {
            if (available is not null)
            {
                WindowPositioner.SetLocationPhysical(this, available.X, available.Y, noActivate: true);
                Opacity = 1.0;
            }
            else
            {
                // The selection is larger than every outside strip. Put the
                // panel in the top-right corner *inside* the selection, keep it
                // fully visible, and make it semi-transparent so the user can
                // still see what is being watched. Agent actions already set
                // this window click-through while they are being dispatched.
                var x = Math.Clamp(region.Right - widthPx - 12, left, Math.Max(left, right));
                var y = Math.Clamp(region.Top + 12, top, Math.Max(top, bottom));
                WindowPositioner.SetLocationPhysical(this, x, y, noActivate: true);
                Opacity = 0.84;
            }
        }
        finally
        {
            _positioning = false;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            _userPositioned = true;
            DragMove();
            UpdateOverlapOpacity();
        }
    }

    private void UpdateOverlapOpacity()
    {
        if (_positioning || _closing || !IsVisible)
        {
            return;
        }

        var monitor = MonitorService.FromPoint((int)Left, (int)Top);
        var scale = Math.Max(1.0, monitor.Dpi / 96.0);
        var panel = new PixelRect(
            (int)Math.Round(Left * scale),
            (int)Math.Round(Top * scale),
            (int)Math.Round(ActualWidth * scale),
            (int)Math.Round(ActualHeight * scale));
        Opacity = Intersects(panel, _region) ? 0.84 : 1.0;
    }

    private static bool Intersects(PixelRect a, PixelRect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    private sealed record PlacementCandidate(int X, int Y, int SpaceX, int SpaceY);

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Watch.IsPaused)
        {
            _host.Watch.Resume();
        }
        else
        {
            _host.Watch.Pause("手动暂停");
        }
    }

    private void ChatInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var enter = e.Key == System.Windows.Input.Key.Enter ||
                    (e.Key == System.Windows.Input.Key.ImeProcessed &&
                     e.ImeProcessedKey == System.Windows.Input.Key.Enter);
        if (!enter ||
            System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift))
        {
            return;
        }

        e.Handled = true;
        _ = SendChatAsync();
    }

    private void ChatSend_Click(object sender, RoutedEventArgs e)
    {
        _ = SendChatAsync();
    }

    private async Task SendChatAsync()
    {
        if (_chatBusy || !_host.Watch.IsRunning)
        {
            return;
        }

        var instruction = ChatInput.Text.Trim();
        if (instruction.Length == 0)
        {
            return;
        }

        _chatBusy = true;
        ChatInput.Clear();
        ChatInput.IsEnabled = false;
        ChatSendButton.IsEnabled = false;
        ChatSendButton.Content = "处理中";
        AppendChatMessage("你", instruction);
        AppendChatMessage("ASTRA", "正在读取当前区域并处理…");
        try
        {
            var answer = await _host.Watch.ChatAsync(instruction);
            // Replace the progress line with the actual answer so the panel
            // does not retain a misleading "processing" message.
            if (ChatMessagesPanel.Children.Count > 0 &&
                ChatMessagesPanel.Children[^1] is FrameworkElement last &&
                last.Tag is string tag && tag == "progress")
            {
                ChatMessagesPanel.Children.RemoveAt(ChatMessagesPanel.Children.Count - 1);
            }

            AppendChatMessage("ASTRA", answer);
        }
        catch (Exception ex)
        {
            AppendChatMessage("ASTRA", "处理失败：" + ex.Message);
        }
        finally
        {
            _chatBusy = false;
            if (IsVisible)
            {
                ChatInput.IsEnabled = _host.Watch.IsRunning;
                ChatSendButton.IsEnabled = _host.Watch.IsRunning;
                ChatSendButton.Content = "发送";
                ChatInput.Focus();
            }

            RefreshContent();
        }
    }

    private void AppendChatMessage(string role, string text)
    {
        var isUser = role == "你";
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
        row.Children.Add(new TextBlock
        {
            Text = role,
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(isUser ? "AccentBrush" : "OkBrush"),
            Margin = new Thickness(0, 0, 0, 2)
        });
        row.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11,
            LineHeight = 16,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextBrush")
        });
        var card = new Border
        {
            Background = (Brush)FindResource(isUser ? "SurfaceBrush" : "PanelSurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 6, 8, 6),
            Child = row
        };
        if (text.StartsWith("正在读取", StringComparison.Ordinal))
        {
            card.Tag = "progress";
        }

        ChatMessagesPanel.Children.Add(card);
        Dispatcher.BeginInvoke(new Action(() => ChatScroll.ScrollToEnd()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _host.Watch.AnalyzeLastAsync();
        }
        catch (Exception ex)
        {
            _host.SetStatus("处理失败：" + ex.Message, true);
        }
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Watch.IsRunning)
        {
            return;
        }

        ScreenshotButton.IsEnabled = false;
        var wasVisible = IsVisible;
        try
        {
            // Screenshot itself hides every Astra window, including this
            // panel; hide first so the panel is not in the frame even for a
            // single composition tick.
            Hide();
            await Task.Delay(140);
            var path = await _host.Watch.CaptureShotAsync();
            if (path is not null)
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _host.SetStatus("截图失败：" + ex.Message, true);
        }
        finally
        {
            if (wasVisible)
            {
                Show();
            }

            RefreshContent();
            if (IsVisible)
            {
                UpdateLayout();
                PositionBesideRegion();
            }
        }
    }

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Watch.IsRunning)
        {
            return;
        }

        RecordButton.IsEnabled = false;
        try
        {
            if (_host.Watch.IsRecording)
            {
                var path = await _host.Watch.StopRecordingAsync();
                if (path is not null)
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            else
            {
                await _host.Watch.StartRecordingAsync();
            }
        }
        catch (Exception ex)
        {
            _host.SetStatus("录屏失败：" + ex.Message, true);
        }
        finally
        {
            RefreshContent();
            RecordButton.IsEnabled = _host.Watch.IsRunning;
        }
    }

    private async void LongShot_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Watch.IsRunning)
        {
            return;
        }

        LongShotButton.IsEnabled = false;
        var wasVisible = IsVisible;
        try
        {
            // Hide the topmost panel so it cannot cover the browser region
            // while the long capture scrolls and captures frames.
            Hide();
            await Task.Delay(180);
            var result = await _host.Watch.CaptureLongAsync();
            if (result is not null)
            {
                Process.Start(new ProcessStartInfo(result.Path) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _host.SetStatus("长图失败：" + ex.Message, true);
        }
        finally
        {
            if (wasVisible)
            {
                Show();
            }

            RefreshContent();
            if (IsVisible)
            {
                UpdateLayout();
                PositionBesideRegion();
            }
        }
    }

    private void Model_Click(object sender, RoutedEventArgs e)
    {
        var task = _host.Watch.Task;
        if (task is null)
        {
            return;
        }

        var dialog = new WatchModelDialog(_host, task) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _host.Watch.ApplyModelSettings(dialog.SelectedProviderId, dialog.SelectedModel, dialog.SelectedReasoningDepth);
        RefreshContent();
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Watch.Task is { } task)
        {
            _host.Watch.EditTask(task);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _host.Watch.Stop("监看已停止");

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        // Closing the panel is an explicit end of the watch session. Stop()
        // cancels the loop, clears the selected region and closes the region
        // frame as well, so the border cannot outlive the panel.
        _host.Watch.Stop("监看小窗已关闭，监看已停止");
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (!_closing && IsVisible)
        {
            RefreshContent();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _statsTimer.Stop();
        _host.Changed -= OnHostChanged;
    }

    public void CloseWithoutNotify()
    {
        _closing = true;
        Close();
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

    private static string ActionLabel(string action) => action switch
    {
        "answer" => "解答",
        "translate" => "翻译",
        "summary" => "整理",
        "alert" => "提醒",
        "click" => "点击",
        "repeat_click" => "连点",
        "type" => "输入",
        "key" => "按键",
        "scroll" => "滚动",
        "wait" => "等待",
        "capture" => "截图",
        "done" => "完成",
        "none" => "无操作",
        "失败" => "失败",
        "处理中" => "处理中",
        _ => action
    };

    private static string Shorten(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int index, nint value);

    /// <summary>
    /// Let automated clicks reach the source window when the panel happens to
    /// sit over the watched region. The panel stays visible but becomes
    /// click-through until the action list has been dispatched.
    /// </summary>
    public void SetClickThrough(bool enabled)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetClickThrough(enabled));
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0)
        {
            return;
        }

        var current = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        var next = enabled ? current | WsExTransparent : current & ~WsExTransparent;
        if (next != current)
        {
            SetWindowLongPtr(handle, GwlExStyle, (nint)next);
        }
    }
}
