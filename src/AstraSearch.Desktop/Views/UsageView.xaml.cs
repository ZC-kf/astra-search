// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraSearch.Core.Usage;

namespace AstraSearch.Desktop.Views;

public partial class UsageView : UserControl, IRefreshable, IDisposable
{
    private readonly AppHost _host;
    private readonly EventHandler _usageChanged;
    private readonly EventHandler _pricingChanged;
    private bool _loading;
    private PeriodChoice _period;

    private sealed record PeriodChoice(string Key, string Label, int? Days);

    private static readonly PeriodChoice[] PeriodChoices =
    [
        new("today", "今天", 1),
        new("7d", "近 7 天", 7),
        new("30d", "近 30 天", 30),
        new("all", "全部", null)
    ];

    public UsageView(AppHost host)
    {
        InitializeComponent();
        _host = host;
        _period = PeriodChoices[1];
        _usageChanged = (_, _) => Dispatcher.BeginInvoke(new Action(Refresh));
        _pricingChanged = (_, _) => Dispatcher.BeginInvoke(new Action(Refresh));
        _host.Usage.Changed += _usageChanged;
        _host.Pricing.Changed += _pricingChanged;
        _loading = true;
        CurrencyBox.ItemsSource = new[] { "CNY", "USD" };
        CurrencyBox.SelectedItem = _host.Settings.UsageCurrency;
        PeriodBox.ItemsSource = PeriodChoices;
        PeriodBox.SelectedItem = _period;
        _loading = false;
        Refresh();
    }

    public void Dispose()
    {
        _host.Usage.Changed -= _usageChanged;
        _host.Pricing.Changed -= _pricingChanged;
        EntriesPanel.Items.Clear();
    }

    public void Refresh()
    {
        var all = _host.Usage.Entries;
        var today = DateTimeOffset.Now.Date;
        var entries = Filter(all, today);
        var summary = Summarize(entries);
        var todaySummary = Summarize(all.Where(entry => entry.At.ToLocalTime().Date == today).ToArray());

        TotalTokensText.Text = summary.Tokens.ToString("N0");
        TodayText.Text = $"今天 {todaySummary.Tokens:N0} tok · {todaySummary.Calls:N0} 次";
        TotalCostText.Text = summary.Cost is { } cost
            ? _host.FormatMoney(cost)
            : "未配置价格";
        TodayCostText.Text = todaySummary.Cost is { } todayCost
            ? "今日 " + _host.FormatMoney(todayCost)
            : "今日 —";
        CallsText.Text = summary.Calls.ToString("N0");
        var average = summary.Calls == 0 ? 0 : summary.Tokens / summary.Calls;
        CallsHint.Text = $"{_period.Label} · 平均 {average:N0} tok / 次";
        CurrencyHint.Text = $"价格按 models.dev 联网目录 + 实时汇率估算；1 USD ≈ {_host.Settings.UsdToCnyRate:0.##} CNY";
        HistoryCountText.Text = $"{entries.Count:N0} 条";
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        RenderChart(entries, today);
        RenderModels(entries);
        EntriesPanel.Items.Clear();
        foreach (var entry in entries.Take(200))
        {
            EntriesPanel.Items.Add(BuildRow(entry));
        }
    }

    private IReadOnlyList<UsageEntry> Filter(IReadOnlyList<UsageEntry> all, DateTime today)
    {
        var filtered = _period.Days is not { } days
            ? all
            : all.Where(entry => entry.At.ToLocalTime().Date >= today.AddDays(-(days - 1))).ToArray();
        return filtered.OrderByDescending(entry => entry.At).ToArray();
    }

    private (long Tokens, decimal? Cost, int Calls) Summarize(IReadOnlyList<UsageEntry> entries)
    {
        decimal? cost = null;
        foreach (var entry in entries)
        {
            if (_host.EstimateCost(entry) is { } amount)
            {
                cost = (cost ?? 0) + amount;
            }
        }

        return (entries.Sum(entry => (long)entry.TotalTokens), cost, entries.Count);
    }

    private void RenderChart(IReadOnlyList<UsageEntry> entries, DateTime today)
    {
        DailyChartPanel.Children.Clear();
        DailyChartPanel.ColumnDefinitions.Clear();
        DailyChartPanel.RowDefinitions.Clear();
        DailyChartPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        DailyChartPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var days = _period.Key == "today" ? 1 : Math.Min(14, _period.Days ?? 14);
        var start = today.AddDays(-(days - 1));
        var groups = Enumerable.Range(0, days)
            .Select(offset => start.AddDays(offset))
            .Select(day => new
            {
                Day = day,
                Tokens = entries
                    .Where(entry => entry.At.ToLocalTime().Date == day)
                    .Sum(entry => (long)entry.TotalTokens)
            })
            .ToArray();
        var max = Math.Max(1, groups.Max(group => group.Tokens));
        var total = groups.Sum(group => group.Tokens);
        ChartTotalText.Text = total.ToString("N0") + " tok";
        ChartHintText.Text = _period.Key == "today" ? "今天" : $"最近 {days} 天 · 按本地日期";
        ChartEmptyText.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (var index = 0; index < groups.Length; index++)
        {
            var group = groups[index];
            var column = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            DailyChartPanel.ColumnDefinitions.Add(column);

            var cell = new Grid { Margin = new Thickness(index == 0 ? 0 : 3, 0, index == groups.Length - 1 ? 0 : 3, 0) };
            cell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var barHeight = group.Tokens == 0 ? 2 : Math.Max(3, 130.0 * group.Tokens / max);
            var bar = new Border
            {
                Height = barHeight,
                Width = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = (Brush)FindResource(group.Tokens == 0 ? "StrokeBrush" : "AccentBrush"),
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                ToolTip = $"{group.Day:MM-dd} · {group.Tokens:N0} tok"
            };
            cell.Children.Add(bar);
            var label = new TextBlock
            {
                Text = group.Day.ToString(days == 1 ? "MM-dd" : "dd", CultureInfo.InvariantCulture),
                FontSize = 9,
                Foreground = (Brush)FindResource("DimBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(label, 1);
            cell.Children.Add(label);
            Grid.SetColumn(cell, index);
            DailyChartPanel.Children.Add(cell);
        }
    }

    private void RenderModels(IReadOnlyList<UsageEntry> entries)
    {
        ModelDistributionPanel.Children.Clear();
        var groups = entries
            .GroupBy(entry => $"{entry.ProviderId} · {entry.Model}", StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Name = group.Key,
                Tokens = group.Sum(entry => (long)entry.TotalTokens),
                Calls = group.Count()
            })
            .OrderByDescending(group => group.Tokens)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray();

        ModelEmptyText.Visibility = groups.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var max = Math.Max(1, groups.Select(group => group.Tokens).DefaultIfEmpty(0).Max());
        foreach (var group in groups)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = group.Name,
                FontSize = 12,
                Foreground = (Brush)FindResource("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var amount = new TextBlock
            {
                Text = $"{group.Tokens:N0} tok · {group.Calls} 次",
                Style = (Style)FindResource("MonoText"),
                Foreground = (Brush)FindResource("DimBrush"),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(amount, 1);
            header.Children.Add(name);
            header.Children.Add(amount);
            row.Children.Add(header);

            var track = new Grid
            {
                Height = 4,
                Background = (Brush)FindResource("StrokeBrush"),
                Margin = new Thickness(0, 7, 0, 0)
            };
            var fill = new Border
            {
                Width = Math.Max(2, 180.0 * group.Tokens / max),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = (Brush)FindResource("AccentBrush"),
                CornerRadius = new CornerRadius(2)
            };
            track.Children.Add(fill);
            row.Children.Add(track);
            ModelDistributionPanel.Children.Add(row);
        }
    }

    private FrameworkElement BuildRow(UsageEntry entry)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });

        var time = new TextBlock
        {
            Text = entry.At.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
            FontSize = 11,
            Foreground = (Brush)FindResource("DimBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var source = new TextBlock
        {
            Text = SourceLabel(entry.Source),
            FontSize = 11,
            Foreground = (Brush)FindResource("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var name = new TextBlock
        {
            Text = $"{entry.ProviderId} · {entry.Model}",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var tokens = new TextBlock
        {
            Text = $"{entry.InputTokens:N0} / {entry.OutputTokens:N0} tok",
            FontSize = 12,
            FontFamily = (FontFamily)FindResource("MonoFont"),
            Foreground = (Brush)FindResource("MutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var cost = _host.EstimateCost(entry);
        var money = new TextBlock
        {
            Text = cost is { } amount ? _host.FormatMoney(amount) : "—",
            FontSize = 12,
            FontFamily = (FontFamily)FindResource("MonoFont"),
            Foreground = (Brush)FindResource("TextBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        Grid.SetColumn(time, 0);
        Grid.SetColumn(source, 1);
        Grid.SetColumn(name, 2);
        Grid.SetColumn(tokens, 3);
        Grid.SetColumn(money, 4);
        grid.Children.Add(time);
        grid.Children.Add(source);
        grid.Children.Add(name);
        grid.Children.Add(tokens);
        grid.Children.Add(money);
        return new Border
        {
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0),
            Child = grid
        };
    }

    private static string SourceLabel(string source) => source.Trim().ToLowerInvariant() switch
    {
        "watch" => "持续监看",
        "selection" => "选区",
        "cloud-ocr" => "云端 OCR",
        _ => string.IsNullOrWhiteSpace(source) ? "其他" : source
    };

    private void Period_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PeriodBox.SelectedItem is not PeriodChoice choice)
        {
            return;
        }

        _period = choice;
        Refresh();
    }

    private void Currency_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CurrencyBox.SelectedItem is not string currency)
        {
            return;
        }

        _host.Settings.UsageCurrency = currency;
        _host.SaveSettings();
        Refresh();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Confirm("清空用量", "将删除本机保存的 token 记录和估算历史。不会影响设置、任务或原文。", "将删除本机用量记录。", "清空记录"))
        {
            return;
        }

        _host.Usage.Clear();
        Refresh();
    }
}
