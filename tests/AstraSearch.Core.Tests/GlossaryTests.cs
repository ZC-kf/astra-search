// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Experience;
using AstraSearch.Core.Settings;
using AstraSearch.Core.Translation;

namespace AstraSearch.Core.Tests;

public sealed class GlossaryTests
{
    [Fact]
    public async Task Glossary_MatchesPhrasesFromSelection()
    {
        var root = Path.Combine(Path.GetTempPath(), "astra-glossary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(root, "general.tsv"),
                "machine learning\t机器学习\ncloud computing\t云计算\n");
            var service = new TranslationGlossaryService(root, root);
            var pack = TranslationGlossaryDefaults.Create().First(item => item.Id == "general");
            var context = await service.BuildContextAsync(
                "Machine learning and cloud computing are useful.",
                [pack]);
            Assert.Contains("机器学习", context);
            Assert.Contains("云计算", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Glossary_RespectsRequestedTargetLanguage()
    {
        var root = Path.Combine(Path.GetTempPath(), "astra-glossary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(root, "multilingual.tsv"),
                "source\ttarget\tsource_lang\ttarget_lang\n" +
                "你好\tこんにちは\tzh-Hans\tja\n" +
                "你好\tBonjour\tzh-Hans\tfr\n" +
                "hello\tこんにちは\ten\tja\n");
            var service = new TranslationGlossaryService(root, root);
            var pack = new TranslationGlossaryPack
            {
                Id = "multilingual",
                Name = "多国语言",
                FileName = "multilingual.tsv"
            };

            var japanese = await service.BuildContextAsync("你好", [pack], "日本語");
            Assert.Contains("こんにちは", japanese);
            Assert.DoesNotContain("Bonjour", japanese);

            var french = await service.BuildContextAsync("你好", [pack], "Français");
            Assert.Contains("Bonjour", french);
            Assert.DoesNotContain("こんにちは", french);

            var englishSource = await service.BuildContextAsync("hello", [pack], "日本語");
            Assert.Contains("こんにちは", englishSource);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ShortcutSettings_AllowAllTriggersOff()
    {
        var settings = new AppSettings
        {
            WatchHotkeyEnabled = false,
            HotkeyProfiles =
            [
                new HotkeyProfile { Id = "manual", Enabled = false },
                new HotkeyProfile { Id = "answer", Enabled = false },
                new HotkeyProfile { Id = "translate", Enabled = false }
            ],
            TripleTapProfiles =
            [
                new TripleTapProfile { Id = "manual", Enabled = false },
                new TripleTapProfile { Id = "answer", Enabled = false },
                new TripleTapProfile { Id = "translate", Enabled = false },
                new TripleTapProfile { Id = "watch", Enabled = false }
            ]
        };

        settings.Normalize();

        Assert.All(settings.HotkeyProfiles, item => Assert.False(item.Enabled));
        Assert.All(settings.TripleTapProfiles, item => Assert.False(item.Enabled));
        Assert.False(settings.WatchHotkeyEnabled);
    }
}
