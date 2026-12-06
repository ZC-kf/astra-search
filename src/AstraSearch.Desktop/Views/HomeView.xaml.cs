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
using AstraSearch.Desktop.Imaging;

namespace AstraSearch.Desktop.Views;

public partial class HomeView : UserControl, IRefreshable, IDisposable
{
    private readonly AppHost _host;
    private readonly EventHandler _themeChanged;

    public HomeView(AppHost host)
    {
        InitializeComponent();
        _host = host;
        ApplyTheme(host.Theme.IsNight);
        _themeChanged = (_, _) => ApplyTheme(host.Theme.IsNight);
        host.Theme.Changed += _themeChanged;
        Refresh();
    }

    public void Dispose()
    {
        _host.Theme.Changed -= _themeChanged;
        PageNight.Children.Clear();
    }

    private void ApplyTheme(bool galaxy)
    {
        PageNight.Visibility = galaxy ? Visibility.Visible : Visibility.Collapsed;
        if (galaxy)
        {
            PageCard.Background = Brushes.Transparent;
        }
        else
        {
            // Return to the Card style's DynamicResource background instead of
            // capturing a brush instance that can become stale after a theme swap.
            PageCard.ClearValue(Border.BackgroundProperty);
        }
    }

    public void Refresh()
    {
        var session = _host.Session;
        EmptyPanel.Visibility = session is null ? Visibility.Visible : Visibility.Collapsed;
        RecentPanel.Visibility = session is null ? Visibility.Collapsed : Visibility.Visible;

        if (session is not null)
        {
            RecentTitle.Text = string.IsNullOrWhiteSpace(session.WindowTitle) ? "最近选区" : session.WindowTitle!;
            RecentPreview.Text = session.Text.Length > 90 ? session.Text[..90] + "…" : session.Text;
            RecentMeta.Text = $"本地 OCR · {_host.Ocr.EngineName} · 第 {session.Revision} 修订";
            RecentThumb.Background = session.Image is not null
                ? new ImageBrush(BitmapSourceFactory.FromCaptured(session.Image)) { Stretch = Stretch.UniformToFill }
                : new ImageBrush(BitmapSourceFactory.LoadResource("Assets/galaxy.png")) { Stretch = Stretch.UniformToFill };
        }

        RefreshCursorPreview();
        var manualProfile = _host.Settings.HotkeyProfiles
            .FirstOrDefault(profile => string.Equals(profile.Id, "manual", StringComparison.OrdinalIgnoreCase));
        HomeHotkeyDisplay.Text = manualProfile is { Enabled: false }
            ? "未启用"
            : string.IsNullOrWhiteSpace(manualProfile?.Gesture) ? _host.Settings.Hotkey : manualProfile.Gesture;
        EmptyHotkeyHint.Text = HomeHotkeyDisplay.Text is "未启用" or ""
            ? "当前未启用全局快捷键，可从工作台开始框选。"
            : $"按 {HomeHotkeyDisplay.Text} 框选一块区域，或从下面的按钮开始。";
        var engine = (_host.Settings.OcrEngine ?? "rapid").Trim().ToLowerInvariant();
        HomeOcrText.Text = engine switch
        {
            "cloud" => "当前视觉模型",
            "windows" => "Windows OCR",
            _ => "RapidOCR"
        };
        HomeModelText.Text = _host.ActiveModel;
        HomeModelText.ToolTip = _host.HasConfiguredModel
            ? $"{_host.ActiveDefinition.DisplayName} · {_host.ActiveModel}"
            : "尚未配置模型；本地框选、复制和保存仍然可用。";
        HomeSessionText.Text = $"{_host.Settings.SessionIdleMinutes} 分钟";
    }

    private void RefreshCursorPreview()
    {
        var star = string.Equals(_host.Settings.CursorStyle, "star", StringComparison.OrdinalIgnoreCase);
        HomeCursorStyle.Text = star ? "星辰" : "准星";
        HomeCursorImage.Source = BitmapSourceFactory.LoadResource(
            "Assets/Cursors/" + (star ? "star-reticle-96.png" : "reticle-96.png"));
        HomeDragImage.Source = BitmapSourceFactory.LoadResource(
            "Assets/Cursors/" + (star ? "star-dragging-96.png" : "dragging-96.png"));
        var line = _host.Settings.SelectionLineStyle switch
        {
            "solid" => "朱砂",
            "ink" => "墨白",
            "dash" => "虚线",
            _ => "自动"
        };
        CursorSummary.Text = (star ? "星辰" : "准星") + " · 选区线" + line;
    }

    private void Capture_Click(object sender, RoutedEventArgs e) => _ = _host.Selection.BeginAsync(fromMainWindow: true);

    private void Result_Click(object sender, RoutedEventArgs e) => _host.ShowPage("result");

    private void Skin_Click(object sender, RoutedEventArgs e) => _host.ShowPage("skin");

    private void Watch_Click(object sender, RoutedEventArgs e) => _host.ShowPage("watch");

    private void Settings_Click(object sender, RoutedEventArgs e) => _host.ShowPage("settings");
}
