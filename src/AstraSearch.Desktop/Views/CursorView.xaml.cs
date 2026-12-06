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
using AstraSearch.Core.Settings;
using AstraSearch.Desktop.Imaging;

namespace AstraSearch.Desktop.Views;

public partial class CursorView : UserControl, IRefreshable
{
    private readonly AppHost _host;
    private bool _loading;

    public CursorView(AppHost host)
    {
        InitializeComponent();
        _host = host;
        Refresh();
    }

    public void Refresh()
    {
        _loading = true;
        var style = NormalizeCursor(_host.Settings.CursorStyle);
        var line = NormalizeLine(_host.Settings.SelectionLineStyle);
        CursorReticleRadio.IsChecked = style == "reticle";
        CursorStarRadio.IsChecked = style == "star";
        LineAutoRadio.IsChecked = line == "auto";
        LineSolidRadio.IsChecked = line == "solid";
        LineInkRadio.IsChecked = line == "ink";
        LineDashRadio.IsChecked = line == "dash";

        CursorPreview.Source = LoadPreview(style, dragging: false);
        DragPreview.Source = LoadPreview(style, dragging: true);
        CursorStyleTag.Text = style == "star" ? "星辰" : "准星";
        CursorStyleHint.Text = style == "star"
            ? "原设计星芒：紫蓝双色，保留最早的光标形态。"
            : "白臂黑边，中心朱砂点；在深浅背景上都清晰。";
        LineStyleHint.Text = line switch
        {
            "solid" => "朱砂实线，始终使用暖红。",
            "ink" => "墨白细线，适合深色画面。",
            "dash" => "朱砂虚线，强调框选范围。",
            _ => "自动：白天朱砂，夜间珊瑚色。"
        };
        LoadDimSettings();
        _loading = false;
    }

    private void LoadDimSettings()
    {
        var normal = _host.Settings.SelectionDimNormal;
        var watch = _host.Settings.SelectionDimWatch;
        NormalDimCheck.IsChecked = normal.Enabled;
        NormalDimColor.Text = normal.Color;
        NormalDimOpacity.Value = normal.Opacity;
        NormalDimBlur.Value = normal.Blur;
        WatchDimCheck.IsChecked = watch.Enabled;
        WatchDimColor.Text = watch.Color;
        WatchDimOpacity.Value = watch.Opacity;
        WatchDimBlur.Value = watch.Blur;
        UpdateDimValueLabels();
    }

    private void UpdateDimValueLabels()
    {
        NormalDimOpacityValue.Text = $"{NormalDimOpacity.Value:P0}";
        NormalDimBlurValue.Text = $"{NormalDimBlur.Value:0} px";
        WatchDimOpacityValue.Text = $"{WatchDimOpacity.Value:P0}";
        WatchDimBlurValue.Text = $"{WatchDimBlur.Value:0} px";
    }

    private SelectionDimSettings DimSettings(string? tag) =>
        string.Equals(tag, "watch", StringComparison.OrdinalIgnoreCase)
            ? _host.Settings.SelectionDimWatch
            : _host.Settings.SelectionDimNormal;

    private void Dim_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not FrameworkElement { Tag: string tag })
        {
            return;
        }

        var settings = DimSettings(tag);
        settings.Enabled = sender is CheckBox { IsChecked: true };
        _host.SaveSettings();
        _host.SetStatus(settings.Enabled ? "选区外遮罩已启用。" : "选区外遮罩已关闭。");
    }

    private void DimColor_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || sender is not TextBox { Tag: string tag } box)
        {
            return;
        }

        var text = box.Text.Trim();
        if (!IsValidDimColor(text))
        {
            return;
        }

        var settings = DimSettings(tag);
        settings.Color = SelectionDimSettings.NormalizeColor(text);
        _host.SaveSettings();
        _host.SetStatus("选区外遮罩颜色已更新。");
    }

    private void DimOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || sender is not Slider { Tag: string tag } slider)
        {
            return;
        }

        var settings = DimSettings(tag);
        settings.Opacity = Math.Clamp(slider.Value, 0, 0.85);
        UpdateDimValueLabels();
        _host.SaveSettings();
    }

    private void DimBlur_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || sender is not Slider { Tag: string tag } slider)
        {
            return;
        }

        var settings = DimSettings(tag);
        settings.Blur = Math.Clamp(slider.Value, 0, 20);
        UpdateDimValueLabels();
        _host.SaveSettings();
    }

    private static bool IsValidDimColor(string text) =>
        text.Length == 7 &&
        text[0] == '#' &&
        text.Skip(1).All(Uri.IsHexDigit);

    private static string NormalizeCursor(string? value) =>
        string.Equals(value, "star", StringComparison.OrdinalIgnoreCase) ? "star" : "reticle";

    private static string NormalizeLine(string? value) =>
        value is "solid" or "ink" or "dash" ? value : "auto";

    private static ImageSource LoadPreview(string style, bool dragging)
    {
        var file = style == "star"
            ? (dragging ? "star-dragging-96.png" : "star-reticle-96.png")
            : (dragging ? "dragging-96.png" : "reticle-96.png");
        return BitmapSourceFactory.LoadResource("Assets/Cursors/" + file);
    }

    private void CursorStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _host.Settings.CursorStyle = NormalizeCursor(tag);
        _host.SaveSettings();
        _host.NotifyAppearanceChanged();
        Refresh();
        _host.SetStatus(_host.Settings.CursorStyle == "star" ? "框选光标：星辰。" : "框选光标：准星。");
    }

    private void LineStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _host.Settings.SelectionLineStyle = NormalizeLine(tag);
        _host.SaveSettings();
        Refresh();
        _host.SetStatus("选区线样式已更新。");
    }

    private void Try_Click(object sender, RoutedEventArgs e) => _ = _host.Selection.BeginAsync(fromMainWindow: true);
}
