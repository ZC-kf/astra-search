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
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AstraSearch.Desktop.Dialogs;

public partial class ColorPickerWindow : Window
{
    private static readonly (string Name, string Hex)[] ThemePresets =
    [
        ("纸墨朱砂", "#C2452D"),
        ("银河星火", "#E0603F"),
        ("石墨金", "#D3B26D"),
        ("暖砂棕", "#A05A3C"),
        ("纸白", "#F2F0EA"),
        ("夜墨", "#1A1820")
    ];

    private static readonly (string Name, string Hex)[] AccentPresets =
    [
        ("松石", "#2F6F62"),
        ("雾蓝", "#3E5D7A"),
        ("绛红", "#9B2F3C"),
        ("琥珀", "#B68B3C"),
        ("苔绿", "#4F8E7E"),
        ("暮紫", "#6B5C7D"),
        ("珊瑚", "#D9674F"),
        ("沙灰", "#A99B89"),
        ("薄荷", "#7ED4AE"),
        ("深青", "#2F4C5A")
    ];

    private bool _updating;

    public ColorPickerWindow(string? initialHex)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        BuildPresets(ThemePalette, ThemePresets);
        BuildPresets(AccentPalette, AccentPresets);

        var initial = TryParseHex(initialHex, out var parsed)
            ? parsed
            : Color.FromRgb(0xC2, 0x45, 0x2D);
        ApplyColor(initial);
    }

    public string SelectedHex { get; private set; } = string.Empty;

    private void BuildPresets(WrapPanel panel, IEnumerable<(string Name, string Hex)> presets)
    {
        foreach (var (name, hex) in presets)
        {
            var color = ParseHex(hex) ?? Colors.Transparent;
            var button = new Button
            {
                Width = 40,
                Height = 30,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                Style = (Style)FindResource("ColorSwatchButton"),
                Background = new SolidColorBrush(color),
                BorderBrush = (Brush)FindResource("StrongStrokeBrush"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = $"{name}  {hex}",
                Tag = hex
            };
            AutomationProperties.SetName(button, $"{name} {hex}");
            button.Click += (_, _) =>
            {
                if (ParseHex(hex) is { } preset)
                {
                    ApplyColor(preset);
                }
            };
            panel.Children.Add(button);
        }
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (TryParseHex(HexBox.Text, out var color))
        {
            ApplyColor(color, updateHex: false);
            return;
        }

        Preview.Background = Brushes.Transparent;
        Preview.ToolTip = "颜色格式无效";
        RgbSummaryText.Text = "输入有效的 HEX 颜色";
    }

    private void ChannelSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating)
        {
            return;
        }

        ApplyColor(Color.FromRgb(
            (byte)Math.Round(RedSlider.Value),
            (byte)Math.Round(GreenSlider.Value),
            (byte)Math.Round(BlueSlider.Value)));
    }

    private void RgbBox_LostFocus(object sender, RoutedEventArgs e) => ApplyRgbBoxes();

    private void RgbBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyRgbBoxes();
            e.Handled = true;
        }
    }

    private void ApplyRgbBoxes()
    {
        if (!TryParseByte(RedBox.Text, out var red) ||
            !TryParseByte(GreenBox.Text, out var green) ||
            !TryParseByte(BlueBox.Text, out var blue))
        {
            return;
        }

        ApplyColor(Color.FromRgb(red, green, blue));
    }

    private void ApplyColor(Color color, bool updateHex = true)
    {
        _updating = true;
        RedSlider.Value = color.R;
        GreenSlider.Value = color.G;
        BlueSlider.Value = color.B;
        RedBox.Text = color.R.ToString(CultureInfo.InvariantCulture);
        GreenBox.Text = color.G.ToString(CultureInfo.InvariantCulture);
        BlueBox.Text = color.B.ToString(CultureInfo.InvariantCulture);
        Preview.Background = new SolidColorBrush(color);
        Preview.ToolTip = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        RgbSummaryText.Text = $"RGB {color.R} · {color.G} · {color.B}";
        if (updateHex)
        {
            HexBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        _updating = false;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseHex(HexBox.Text, out var color))
        {
            MessageBox.Show(this, "请输入 #RRGGBB 格式，或直接拖拽 RGB 滑块。", "颜色格式", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedHex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        DialogResult = true;
        Close();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        SelectedHex = string.Empty;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }

    private static bool TryParseByte(string? value, out byte result)
    {
        result = 0;
        return byte.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryParseHex(string? value, out Color color)
    {
        color = default;
        var parsed = ParseHex(value);
        if (parsed is null)
        {
            return false;
        }

        color = Color.FromRgb(parsed.Value.R, parsed.Value.G, parsed.Value.B);
        return true;
    }

    private static Color? ParseHex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return (Color)ColorConverter.ConvertFromString(value.Trim());
        }
        catch
        {
            return null;
        }
    }
}
