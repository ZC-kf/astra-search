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
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraSearch.Desktop;

public enum AstraThemeMode
{
    Day,
    Night
}

/// <summary>
/// Day = paper/ink/vermilion. Night = the owner's galaxy/whale material, re-graded
/// and blurred behind semi-transparent "frosted glass" surfaces.
/// Brushes are mutated in place so existing StaticResource references update live.
/// </summary>
public sealed class ThemeService
{
    private static readonly (string Key, string Day, string Night)[] Palette =
    [
        ("BaseBrush", "#FFF2F0EA", "#FF0B0A12"),
        ("RailBrush", "#FFE9E6DE", "#99100D18"),
        ("SurfaceBrush", "#FFFAF9F5", "#B317131D"),
        ("ToolbarSurfaceBrush", "#FFF7F1E7", "#F217131D"),
        ("PanelSurfaceBrush", "#FFF9F5EC", "#F217131D"),
        ("MainSurfaceBrush", "#FFF2F0EA", "#FF0B0A12"),
        ("InsetBrush", "#FFECE9E1", "#66110F1A"),
        ("StrokeBrush", "#FFD5CFC2", "#2EFFFFFF"),
        ("StrongStrokeBrush", "#FFBDB6A7", "#4DFFFFFF"),
        ("TextBrush", "#FF141311", "#FFF7F2E8"),
        ("MutedBrush", "#FF5C574E", "#FFD2C9BB"),
        ("DimBrush", "#FF6F6A60", "#FFA1988B"),
        ("AccentBrush", "#FFC2452D", "#FFE0603F"),
        ("AccentHoverBrush", "#FFA93722", "#FFFF7C59"),
        ("AccentInkBrush", "#FFFFF8F3", "#FF17120F"),
        ("OkBrush", "#FF2E6B4F", "#FF7ED4AE"),
        ("DangerBrush", "#FFA62B1F", "#FFFF8C7A"),
        ("FocusBrush", "#FFC2452D", "#FFE0603F"),
        ("SelectionBrush", "#FFC2452D", "#FFE0603F"),
        ("SecondaryButtonBrush", "#FFF2EFE8", "#1FFFFFFF"),
        ("SecondaryHoverBrush", "#FFE9E5DB", "#33FFFFFF"),
        ("SecondaryBorderBrush", "#FFC9C2B4", "#3DFFFFFF"),
        ("NavHoverBrush", "#FFE2DED4", "#17FFFFFF"),
        ("NavActiveBrush", "#FFDCD7CC", "#2BFFFFFF"),
        ("ChipBrush", "#FFECE9E1", "#17FFFFFF"),
        ("OkChipBrush", "#FFE5EFE8", "#1F4FBF94"),
        ("OkChipBorderBrush", "#FFB9CDBF", "#4D7ED4AE"),
        ("InkSurfaceBrush", "#FF171512", "#E6100D15"),
        ("InkSurfaceRaisedBrush", "#FF201D18", "#F21A1722"),
        ("InkTextBrush", "#FFF3EFE6", "#FFF7F2E8"),
        ("InkMutedBrush", "#FFA9A192", "#FFC9C0B2"),
        ("InkRuleBrush", "#FF3A352C", "#33FFFFFF"),
        ("InkAccentBrush", "#FFE0603F", "#FFFF8A66"),
        ("ControlTrackBrush", "#FFD8D2C5", "#33FFFFFF"),
        ("InsetBorderBrush", "#FFDCD6C9", "#26FFFFFF"),
        ("DangerBorderBrush", "#FFC9A39B", "#66FF8C7A"),
        ("NightVeilBrush", "#00000000", "#3D000000")
    ];

    private static readonly Dictionary<string, Dictionary<string, string>> PresetOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["graphite"] = new()
        {
            ["BaseBrush"] = "#FF1C1D21",
            ["RailBrush"] = "#FF232429",
            ["SurfaceBrush"] = "#FF2A2B31",
            ["ToolbarSurfaceBrush"] = "#FF2A2B31",
            ["PanelSurfaceBrush"] = "#FF2A2B31",
            ["MainSurfaceBrush"] = "#FF1C1D21",
            ["InsetBrush"] = "#FF222329",
            ["StrokeBrush"] = "#FF44464E",
            ["StrongStrokeBrush"] = "#FF666974",
            ["TextBrush"] = "#FFF2F0EA",
            ["MutedBrush"] = "#FFC3C1BA",
            ["DimBrush"] = "#FF9B9992",
            ["AccentBrush"] = "#FFD3B26D",
            ["AccentHoverBrush"] = "#FFE8CA87",
            ["AccentInkBrush"] = "#FF1B1710",
            ["FocusBrush"] = "#FFD3B26D",
            ["SelectionBrush"] = "#FFD3B26D",
            ["InkSurfaceBrush"] = "#FF121317",
            ["InkSurfaceRaisedBrush"] = "#FF1C1D22",
            ["InkTextBrush"] = "#FFF2F0EA",
            ["InkMutedBrush"] = "#FFC3C1BA",
            ["InkAccentBrush"] = "#FFE8CA87",
            ["NightVeilBrush"] = "#00000000"
        },
        ["sand"] = new()
        {
            ["BaseBrush"] = "#FFF3E8D6",
            ["RailBrush"] = "#FFEBDCC5",
            ["SurfaceBrush"] = "#FFFCF6EA",
            ["ToolbarSurfaceBrush"] = "#FFFCF6EA",
            ["PanelSurfaceBrush"] = "#FFFCF6EA",
            ["MainSurfaceBrush"] = "#FFF3E8D6",
            ["InsetBrush"] = "#FFEADCC7",
            ["StrokeBrush"] = "#FFD5C2A6",
            ["StrongStrokeBrush"] = "#FFBFA783",
            ["TextBrush"] = "#FF2A2118",
            ["MutedBrush"] = "#FF6B5C49",
            ["DimBrush"] = "#FF7C6B55",
            ["AccentBrush"] = "#FFA05A3C",
            ["AccentHoverBrush"] = "#FFB96B49",
            ["AccentInkBrush"] = "#FFFFF8F0",
            ["FocusBrush"] = "#FFA05A3C",
            ["SelectionBrush"] = "#FFA05A3C",
            ["InkSurfaceBrush"] = "#FF211B15",
            ["InkSurfaceRaisedBrush"] = "#FF2C241C",
            ["InkTextBrush"] = "#FFFFF8F0",
            ["InkMutedBrush"] = "#FFD8C8B3",
            ["InkAccentBrush"] = "#FFD08A64",
            ["NightVeilBrush"] = "#00000000"
        }
    };

    public static IReadOnlyList<string> PresetNames { get; } = ["paper", "galaxy", "graphite", "sand"];

    public static ThemeService? Current { get; private set; }

    public ThemeService()
    {
        Current = this;
    }

    public AstraThemeMode Mode { get; private set; } = AstraThemeMode.Day;
    public string Preset { get; private set; } = "paper";
    public bool IsNight => Mode == AstraThemeMode.Night;

    public event EventHandler? Changed;

    public void Apply(AstraThemeMode mode) =>
        ApplyPreset(mode == AstraThemeMode.Night ? "galaxy" : "paper");

    public void ApplyPreset(
        string preset,
        string? accentOverride = null,
        string? mainOverride = null,
        string? panelOverride = null,
        string? toolbarOverride = null,
        bool animate = false)
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        preset = PresetNames.Contains(preset, StringComparer.OrdinalIgnoreCase) ? preset : "paper";
        var night = preset is "galaxy" or "graphite";
        var overrides = PresetOverrides.TryGetValue(preset, out var values) ? values : null;
        foreach (var (key, day, nightValue) in Palette)
        {
            if (resources[key] is not SolidColorBrush brush)
            {
                continue;
            }

            var raw = overrides is not null && overrides.TryGetValue(key, out var overrideValue)
                ? overrideValue
                : night ? nightValue : day;
            if (!TryParseColor(raw, out var value))
            {
                continue;
            }

            try
            {
                brush = EnsureMutable(resources, key, brush);
                ApplyColor(brush, value, animate);
            }
            catch (Exception ex)
            {
                LogThemeError(key, ex.Message);
            }
        }

        ApplyOverride(resources, "AccentBrush", accentOverride, animate);
        ApplyOverride(resources, "AccentHoverBrush", accentOverride, animate);
        ApplyOverride(resources, "FocusBrush", accentOverride, animate);
        ApplyOverride(resources, "SelectionBrush", accentOverride, animate);
        ApplyOverride(resources, "InkAccentBrush", accentOverride, animate);
        ApplyOverride(resources, "MainSurfaceBrush", mainOverride, animate);
        ApplyOverride(resources, "PanelSurfaceBrush", panelOverride, animate);
        ApplyOverride(resources, "ToolbarSurfaceBrush", toolbarOverride, animate);

        Mode = night ? AstraThemeMode.Night : AstraThemeMode.Day;
        Preset = preset.ToLowerInvariant();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void ApplyOverride(ResourceDictionary resources, string key, string? raw, bool animate)
    {
        if (string.IsNullOrWhiteSpace(raw) || !TryParseColor(raw, out var value) ||
            resources[key] is not SolidColorBrush brush)
        {
            return;
        }

        brush = EnsureMutable(resources, key, brush);
        ApplyColor(brush, value, animate);
    }

    /// <summary>
    /// A brush placed directly into Application.Resources is frozen by WPF.  Keep one
    /// mutable brush per resource key so DynamicResource consumers and code-held
    /// brush references both follow subsequent theme changes.  A short no-op clock
    /// before insertion prevents the resource dictionary from freezing the brush;
    /// the clock is removed immediately after insertion.
    /// </summary>
    private static SolidColorBrush EnsureMutable(ResourceDictionary resources, string key, SolidColorBrush brush)
    {
        if (!brush.IsFrozen)
        {
            return brush;
        }

        var mutable = new SolidColorBrush(brush.Color);
        mutable.BeginAnimation(
            SolidColorBrush.ColorProperty,
            new ColorAnimation
            {
                From = brush.Color,
                To = brush.Color,
                Duration = TimeSpan.Zero
            });
        resources[key] = mutable;
        mutable.BeginAnimation(SolidColorBrush.ColorProperty, null);
        return mutable;
    }

    private static void ApplyColor(SolidColorBrush brush, Color value, bool animate)
    {
        if (!animate)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = value;
            return;
        }

        var from = brush.Color;
        brush.BeginAnimation(
            SolidColorBrush.ColorProperty,
            new ColorAnimation
            {
                From = from,
                To = value,
                Duration = TimeSpan.FromMilliseconds(340),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            });
        brush.Color = value;
    }

    private static bool TryParseColor(string? raw, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        try
        {
            color = (Color)ColorConverter.ConvertFromString(raw.Trim())!;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void LogThemeError(string key, string message)
    {
        try
        {
            var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraSearch");
            Directory.CreateDirectory(log);
            File.AppendAllText(Path.Combine(log, "theme.log"), $"{DateTimeOffset.Now:O} {key}: {message}\n");
        }
        catch
        {
            // Keep the app alive if the log path is unavailable.
        }
    }
}
