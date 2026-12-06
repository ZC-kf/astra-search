// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Settings;

namespace AstraSearch.Core.Tests;

public sealed class SettingsNormalizationTests
{
    [Fact]
    public void NormalizeRepairsNullCollections()
    {
        var settings = new AppSettings
        {
            Providers = null!,
            HotkeyProfiles = null!,
            TripleTapProfiles = null!,
            TranslationGlossaries = null!,
            ExternalMcpServers = null!
        };

        settings.Normalize();

        Assert.NotNull(settings.Providers);
        Assert.NotNull(settings.HotkeyProfiles);
        Assert.NotNull(settings.TripleTapProfiles);
        Assert.NotNull(settings.TranslationGlossaries);
        Assert.NotNull(settings.ExternalMcpServers);
    }

    [Fact]
    public void NewSettingsDoNotPretendAModelIsConfigured()
    {
        var defaults = AppSettings.CreateDefault();
        var fresh = new AppSettings();

        Assert.Equal(string.Empty, defaults.ActiveProviderId);
        Assert.Empty(defaults.Providers);
        Assert.Equal(string.Empty, fresh.ActiveProviderId);
    }

    [Fact]
    public void CapturePrivacyIsEnabledByDefault()
    {
        var defaults = AppSettings.CreateDefault();
        var fresh = new AppSettings();

        Assert.True(defaults.ProtectWindowsFromCapture);
        Assert.True(fresh.ProtectWindowsFromCapture);
    }

    [Fact]
    public void WebSearchIsEnabledByDefault()
    {
        var defaults = AppSettings.CreateDefault();
        var fresh = new AppSettings();

        Assert.True(defaults.WebSearchEnabled);
        Assert.True(fresh.WebSearchEnabled);
    }

    [Fact]
    public void SelectionDimDefaultsAreEnabledAndIndependent()
    {
        var settings = AppSettings.CreateDefault();

        Assert.True(settings.SelectionDimNormal.Enabled);
        Assert.True(settings.SelectionDimWatch.Enabled);
        Assert.Equal("#6B7280", settings.SelectionDimNormal.Color);
        Assert.InRange(settings.SelectionDimNormal.Opacity, 0.01, 0.85);
        Assert.NotSame(settings.SelectionDimNormal, settings.SelectionDimWatch);
    }

    [Fact]
    public void NormalizeRepairsSelectionDimSettings()
    {
        var settings = new AppSettings
        {
            SelectionDimNormal = new SelectionDimSettings
            {
                Color = "gray",
                Opacity = -3,
                Blur = 99
            },
            SelectionDimWatch = null!
        };

        settings.Normalize();

        Assert.Equal("#6B7280", settings.SelectionDimNormal.Color);
        Assert.Equal(0, settings.SelectionDimNormal.Opacity);
        Assert.Equal(20, settings.SelectionDimNormal.Blur);
        Assert.NotNull(settings.SelectionDimWatch);
        Assert.Equal("#6B7280", settings.SelectionDimWatch.Color);
    }

    [Fact]
    public void NormalizeRepairsAutoThemeClock()
    {
        var settings = new AppSettings
        {
            AutoThemeDayStart = "7:00",
            AutoThemeNightStart = "25:99"
        };

        settings.Normalize();

        Assert.Equal("07:00", settings.AutoThemeDayStart);
        Assert.Equal("19:00", settings.AutoThemeNightStart);
    }

    [Fact]
    public void NormalizeTrimsSummonAgentKey()
    {
        var settings = new AppSettings { SummonAgentKey = "  claude  " };

        settings.Normalize();

        Assert.Equal("claude", settings.SummonAgentKey);
    }

    [Fact]
    public void NormalizeMigratesLegacyAccentToBothModes()
    {
        var settings = new AppSettings { ThemeAccentOverride = "  #C2452D  " };

        settings.Normalize();

        Assert.Equal("#C2452D", settings.ThemeAccentDay);
        Assert.Equal("#C2452D", settings.ThemeAccentNight);
    }

    [Fact]
    public void NormalizeKeepsIndependentAccentModes()
    {
        var settings = new AppSettings
        {
            ThemeAccentDay = "  #112233  ",
            ThemeAccentNight = "  #AABBCC  "
        };

        settings.Normalize();

        Assert.Equal("#112233", settings.ThemeAccentDay);
        Assert.Equal("#AABBCC", settings.ThemeAccentNight);
    }

    [Fact]
    public void NormalizeKeepsValidAutoThemeClock()
    {
        var settings = new AppSettings
        {
            AutoThemeDayStart = "06:30",
            AutoThemeNightStart = "22:15"
        };

        settings.Normalize();

        Assert.Equal("06:30", settings.AutoThemeDayStart);
        Assert.Equal("22:15", settings.AutoThemeNightStart);
    }

    [Fact]
    public void NormalizeSeedsUpdateFeedAndKeepsAutoUpdatePreference()
    {
        var settings = new AppSettings
        {
            UpdateFeedUrl = "  ",
            AutoUpdateEnabled = false,
            SkippedUpdateVersion = "v1.0.0"
        };

        settings.Normalize();

        Assert.False(settings.AutoUpdateEnabled);
        Assert.Equal(AppSettings.DefaultUpdateFeedUrl, settings.UpdateFeedUrl);
        Assert.Equal("1.0.0", settings.SkippedUpdateVersion);
    }

    [Fact]
    public void NormalizeMigratesLegacyModelIntoCustomSavedModels()
    {
        var settings = new AppSettings
        {
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["custom"] = new()
                {
                    IsCustom = true,
                    DisplayName = "Custom",
                    Model = "local-model",
                    InputPricePerMillion = 1.5m,
                    OutputPricePerMillion = 2.5m,
                    PriceCurrency = "USD"
                }
            }
        };

        settings.Normalize();

        var config = settings.Providers["custom"];
        var saved = Assert.Single(config.Models);
        Assert.Equal("local-model", saved.Model);
        Assert.Equal(1.5m, saved.InputPricePerMillion);
        Assert.Equal(2.5m, saved.OutputPricePerMillion);
    }

    [Fact]
    public void NormalizeAddsActiveModelAndDropsBlankEntries()
    {
        var settings = new AppSettings
        {
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    Model = "deepseek-chat",
                    Models =
                    [
                        new SavedModelConfig { Model = "" },
                        new SavedModelConfig { Model = "deepseek-reasoner" }
                    ]
                }
            }
        };

        settings.Normalize();

        var config = settings.Providers["deepseek"];
        Assert.DoesNotContain(config.Models, model => string.IsNullOrWhiteSpace(model.Model));
        Assert.Contains(config.Models, model => model.Model == "deepseek-chat");
        Assert.Contains(config.Models, model => model.Model == "deepseek-reasoner");
    }

    [Fact]
    public void NormalizeAssignsProviderAndKeyNameToLegacyProfiles()
    {
        var settings = new AppSettings
        {
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    Model = "deepseek-flash"
                }
            }
        };

        settings.Normalize();

        var config = settings.Providers["deepseek"];
        Assert.Equal("deepseek", config.ProviderId);
        Assert.False(string.IsNullOrWhiteSpace(config.ApiKeyName));
    }

    [Fact]
    public void NormalizeKeepsPerProfileReasoningDepths()
    {
        var settings = new AppSettings
        {
            ReasoningDepth = 25,
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    ProviderId = "deepseek",
                    ApiKeyName = "个人 Key",
                    Model = "deepseek-flash",
                    ReasoningDepth = 75
                },
                ["deepseek#team"] = new()
                {
                    ProviderId = "deepseek",
                    ApiKeyName = "团队 Key",
                    Model = "deepseek-v4-pro",
                    ReasoningDepth = 10
                }
            }
        };

        settings.Normalize();

        Assert.Equal(75, settings.Providers["deepseek"].ReasoningDepth);
        Assert.Equal(10, settings.Providers["deepseek#team"].ReasoningDepth);
    }

    [Fact]
    public void NormalizeSeedsAndClampsMissingReasoningDepth()
    {
        var settings = new AppSettings
        {
            ReasoningDepth = 60,
            ReasoningEnabled = true,
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    ProviderId = "deepseek",
                    Model = "deepseek-flash"
                },
                ["other"] = new()
                {
                    ProviderId = "deepseek",
                    Model = "deepseek-v4-pro",
                    ReasoningDepth = 140
                }
            }
        };

        settings.Normalize();

        Assert.Equal(60, settings.Providers["deepseek"].ReasoningDepth);
        Assert.Equal(100, settings.Providers["other"].ReasoningDepth);
    }

    [Fact]
    public void NormalizeDoesNotEnableLegacyReasoningWhenGlobalToggleIsOff()
    {
        var settings = new AppSettings
        {
            ReasoningDepth = 60,
            ReasoningEnabled = false,
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    ProviderId = "deepseek",
                    Model = "deepseek-flash"
                }
            }
        };

        settings.Normalize();

        Assert.Equal(0, settings.Providers["deepseek"].ReasoningDepth);
    }

    [Fact]
    public void NormalizePreservesMultipleApiKeyProfiles()
    {
        var settings = new AppSettings
        {
            ActiveProviderId = "deepseek#team",
            Providers = new Dictionary<string, ProviderConfig>
            {
                ["deepseek"] = new()
                {
                    ProviderId = "deepseek",
                    ApiKeyName = "个人 Key",
                    Model = "deepseek-flash"
                },
                ["deepseek#team"] = new()
                {
                    ProviderId = "deepseek",
                    ApiKeyName = "团队 Key",
                    Model = "deepseek-v4-pro",
                    Models =
                    [
                        new SavedModelConfig { Model = "deepseek-flash" },
                        new SavedModelConfig { Model = "deepseek-v4-pro" }
                    ]
                }
            }
        };

        settings.Normalize();

        Assert.Equal(2, settings.Providers.Count);
        Assert.Equal("deepseek", settings.Providers["deepseek#team"].ProviderId);
        Assert.Equal("团队 Key", settings.Providers["deepseek#team"].ApiKeyName);
        Assert.Equal("deepseek#team", settings.ActiveProviderId);
    }

}
