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
using AstraSearch.Core.Usage;

namespace AstraSearch.Core.Tests;

public class UsageTests
{
    [Fact]
    public void EstimatesEmptyAndTextTokens()
    {
        Assert.Equal(0, TokenEstimator.Estimate(string.Empty));
        Assert.True(TokenEstimator.Estimate("光合作用") >= 1);
        Assert.True(TokenEstimator.Estimate("Jupiter is the largest planet.") >= 1);
        Assert.True(TokenEstimator.Estimate("汉字ABCDEF") > TokenEstimator.Estimate("汉字"));
    }

    [Fact]
    public void EstimatesMultiplePromptParts()
    {
        var estimate = TokenEstimator.Estimate(new[] { "system", null, "用户问题" });
        Assert.True(estimate >= 2);
    }

    [Fact]
    public void NormalizesThemeAndUsageDefaults()
    {
        var settings = new AppSettings { ThemeMode = "night" };
        settings.Normalize();
        Assert.Equal("galaxy", settings.ThemePreset);
        Assert.Equal("both", settings.UsageDisplayMode);
        Assert.Equal("CNY", settings.UsageCurrency);
        Assert.True(settings.UsdToCnyRate > 0);
    }

    [Fact]
    public void NormalizesReasoningAndCustomProviderSettings()
    {
        var settings = new AppSettings { ReasoningDepth = 150, TripleTapHoldKey = " ", TripleTapTapKey = string.Empty };
        settings.Providers["custom-a"] = new ProviderConfig
        {
            IsCustom = true,
            DisplayName = string.Empty,
            Model = "demo"
        };
        settings.Normalize();
        Assert.Equal(100, settings.ReasoningDepth);
        Assert.Equal("自定义 API", settings.Providers["custom-a"].DisplayName);
        Assert.Equal("Ctrl", settings.TripleTapHoldKey);
        Assert.Equal("Space", settings.TripleTapTapKey);
    }

    [Fact]
    public void UsageEntryTotalsInputAndOutput()
    {
        var entry = new UsageEntry(
            DateTimeOffset.UtcNow,
            "deepseek",
            "deepseek-flash",
            120,
            80,
            "selection");
        Assert.Equal(200, entry.TotalTokens);
    }
}
