// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text;
using System.Text.RegularExpressions;

namespace AstraSearch.Core.Translation;

/// <summary>
/// A selectable terminology source. Built-in packs are shipped beside the app
/// under data/glossaries; imported packs live in the app data directory.
/// </summary>
public sealed class TranslationGlossaryPack
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "翻译词库";
    public string FileName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool BuiltIn { get; set; } = true;

    public TranslationGlossaryPack Clone() => new()
    {
        Id = Id,
        Name = Name,
        FileName = FileName,
        Enabled = Enabled,
        BuiltIn = BuiltIn
    };
}

public static class TranslationGlossaryDefaults
{
    public static List<TranslationGlossaryPack> Create() =>
    [
        new()
        {
            Id = "general",
            Name = "综合英汉词典",
            FileName = "general.tsv"
        },
        new()
        {
            Id = "daily",
            Name = "日常实用表达",
            FileName = "daily.tsv"
        },
        new()
        {
            Id = "computer",
            Name = "计算机与信息技术",
            FileName = "computer.tsv"
        },
        new()
        {
            Id = "network",
            Name = "网络、协议与安全",
            FileName = "network.tsv"
        },
        new()
        {
            Id = "documents",
            Name = "文书、公文与研究写作",
            FileName = "documents.tsv"
        },
        new()
        {
            Id = "research",
            Name = "学术研究与论文",
            FileName = "research.tsv"
        },
        new()
        {
            Id = "medical",
            Name = "医学与生物医药",
            FileName = "medical.tsv"
        },
        new()
        {
            Id = "legal",
            Name = "法律与合同",
            FileName = "legal.tsv"
        },
        new()
        {
            Id = "finance",
            Name = "金融与财务",
            FileName = "finance.tsv"
        },
        new()
        {
            Id = "science",
            Name = "科学与工程",
            FileName = "science.tsv"
        },
        new()
        {
            Id = "chemistry",
            Name = "化学与材料",
            FileName = "chemistry.tsv"
        },
        new()
        {
            Id = "dialogue",
            Name = "口语与对话",
            FileName = "dialogue.tsv"
        },
        new()
        {
            Id = "multilingual",
            Name = "多国语言 · 日常与专业",
            FileName = "multilingual.tsv"
        }
    ];
}

public sealed record GlossaryMatch(string Source, string Target, string Pack, int Score);

/// <summary>
/// Loads enabled bilingual and multilingual glossaries and extracts only the
/// terms present in the selection. Full dictionaries stay on disk; a short,
/// relevant terminology block is sent with the cloud translation request.
/// </summary>
public sealed class TranslationGlossaryService
{
    private static readonly Regex EnglishToken = new(
        @"[A-Za-z][A-Za-z0-9'’\-\.]{1,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CjkRun = new(
        @"[\u3400-\u9fff]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly object _gate = new();
    private readonly Dictionary<string, GlossaryIndex> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _explicitCache = new(StringComparer.Ordinal);
    private readonly string _builtInDirectory;
    private readonly string _customDirectory;

    public TranslationGlossaryService(string builtInDirectory, string customDirectory)
    {
        _builtInDirectory = builtInDirectory;
        _customDirectory = customDirectory;
    }

    public IReadOnlyList<TranslationGlossaryPack> Packs { get; set; } = [];

    public string CustomDirectory => _customDirectory;

    public async Task<string> BuildContextAsync(
        string sourceText,
        IEnumerable<TranslationGlossaryPack> packs,
        string? targetLanguage = null,
        int maxTerms = 80,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            return string.Empty;
        }

        var enabled = packs.Where(pack => pack.Enabled).ToArray();
        if (enabled.Length == 0)
        {
            return string.Empty;
        }

        var needsChinese = CjkRun.IsMatch(sourceText);
        var needsEnglish = EnglishToken.IsMatch(sourceText);
        var target = GlossaryLanguage.NormalizeTarget(targetLanguage);
        // Two-column packs are English→Chinese or Chinese→English only. When
        // the requested target is another language, don't spend time scanning
        // multi-megabyte legacy dictionaries that cannot contribute a hit;
        // keep only packs that declare explicit language pairs.
        var legacyTarget = target is GlossaryLanguage.SimplifiedChinese or GlossaryLanguage.English;
        var relevantPacks = legacyTarget
            ? enabled
            : enabled.Where(HasExplicitPairs).ToArray();
        var indexes = await Task.Run(
            () => relevantPacks.Select(pack => Load(pack, needsEnglish, needsChinese))
                .Where(index => index is not null)
                .Cast<GlossaryIndex>()
                .ToArray(),
            cancellationToken);

        var matches = new Dictionary<string, GlossaryMatch>(StringComparer.OrdinalIgnoreCase);
        var english = EnglishToken.Matches(sourceText)
            .Select(match => match.Value.Trim().ToLowerInvariant())
            .Where(token => token.Length >= 2)
            .Distinct()
            .ToArray();
        var englishCandidates = needsEnglish ? BuildEnglishCandidates(english).ToArray() : [];

        foreach (var index in indexes)
        {
            // Legacy two-column English→Chinese packs are only valid when the
            // requested target is Simplified Chinese. Sending a Chinese gloss
            // while the user asked for Japanese/French is worse than no hint.
            if (target == GlossaryLanguage.SimplifiedChinese && needsEnglish)
            {
                foreach (var term in englishCandidates)
                {
                    if (index.EnglishToChinese.TryGetValue(term, out var translated) &&
                        !string.IsNullOrWhiteSpace(translated))
                    {
                        AddMatch(matches, term, translated, index.Pack.Name, term.Length);
                    }
                }
            }

            // Legacy Chinese→English packs are only valid for an English target.
            if (target == GlossaryLanguage.English && needsChinese)
            {
                foreach (Match run in CjkRun.Matches(sourceText))
                {
                    var chars = run.Value;
                    for (var length = Math.Min(8, chars.Length); length >= 2; length--)
                    {
                        for (var start = 0; start + length <= chars.Length; start++)
                        {
                            var term = chars.Substring(start, length);
                            if (index.ChineseToEnglish.TryGetValue(term, out var translated) &&
                                !string.IsNullOrWhiteSpace(translated))
                            {
                                AddMatch(matches, term, translated, index.Pack.Name, length);
                            }
                        }
                    }
                }
            }

            // Explicit multilingual rows carry their own source/target tags, so
            // they can be used for any target the pack declares.
            foreach (var entry in index.ExplicitEntries)
            {
                if (!GlossaryLanguage.MatchesTarget(entry.TargetLanguage, target))
                {
                    continue;
                }

                if (!ContainsTerm(sourceText, entry.Source, entry.SourceLanguage))
                {
                    continue;
                }

                AddMatch(matches, entry.Source, entry.Target, index.Pack.Name,
                    GlossaryLanguage.Score(entry.Source));
            }
        }

        if (matches.Count == 0)
        {
            return string.Empty;
        }

        var selected = matches.Values
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Source, StringComparer.OrdinalIgnoreCase)
            .Take(maxTerms)
            .ToArray();

        var builder = new StringBuilder();
        builder.AppendLine("【术语约束】以下术语来自用户启用的专业词库；译文必须优先采用对应译法，保持术语一致。");
        foreach (var match in selected)
        {
            builder.Append("- ").Append(match.Source).Append(" => ").Append(match.Target)
                .Append("  [").Append(match.Pack).AppendLine("]");
        }

        return builder.ToString().Trim();
    }

    private static void AddMatch(
        IDictionary<string, GlossaryMatch> matches,
        string source,
        string target,
        string pack,
        int score)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        var key = source.Trim().ToLowerInvariant() + "\u0001" + target.Trim().ToLowerInvariant();
        matches[key] = new GlossaryMatch(source.Trim(), target.Trim(), pack, Math.Max(2, score));
    }

    private static IEnumerable<string> BuildEnglishCandidates(IReadOnlyList<string> tokens)
    {
        for (var length = 1; length <= 4; length++)
        {
            for (var start = 0; start + length <= tokens.Count; start++)
            {
                yield return string.Join(' ', tokens.Skip(start).Take(length));
            }
        }
    }

    private static bool ContainsTerm(string text, string term, string sourceLanguage)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(term) || term.Length < 2)
        {
            return false;
        }

        if (GlossaryLanguage.IsLatin(sourceLanguage))
        {
            // Avoid matching "art" inside "partial" while still allowing
            // multi-word terms such as "access control".
            var pattern = @"(?<![A-Za-z])" + Regex.Escape(term) + @"(?![A-Za-z])";
            return Regex.IsMatch(text, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return text.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private GlossaryIndex? Load(TranslationGlossaryPack pack, bool needEnglish, bool needChinese)
    {
        var path = ResolvePath(pack);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        var stamp = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|en:{needEnglish}|zh:{needChinese}";
        lock (_gate)
        {
            if (_cache.TryGetValue(stamp, out var cached))
            {
                return cached;
            }
        }

        var englishToChinese = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var chineseToEnglish = new Dictionary<string, string>(StringComparer.Ordinal);
        var explicitEntries = new List<GlossaryEntry>();
        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var headerChecked = false;
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                {
                    continue;
                }

                if (!headerChecked)
                {
                    headerChecked = true;
                    if (IsHeader(line))
                    {
                        continue;
                    }
                }

                var parts = SplitColumns(line);
                if (parts.Length < 2)
                {
                    continue;
                }

                var source = Clean(parts[0]);
                var target = Clean(parts[1]);
                if (source.Length == 0 || target.Length == 0 ||
                    string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // ECDICT-style translation cells can contain several senses;
                // keep the shortest clean first sense for deterministic hints.
                target = target.Split('\n', ';', '；').Select(value => value.Trim())
                    .FirstOrDefault(value => value.Length > 0) ?? target;
                if (target.Length == 0)
                {
                    continue;
                }

                var sourceLanguage = parts.Length >= 4
                    ? GlossaryLanguage.Normalize(parts[2], GlossaryLanguage.Detect(source))
                    : GlossaryLanguage.Detect(source);
                var targetLanguage = parts.Length >= 3
                    ? GlossaryLanguage.Normalize(parts[^1], GlossaryLanguage.Detect(target))
                    : GlossaryLanguage.Detect(target);
                if (!GlossaryLanguage.IsUsable(sourceLanguage) ||
                    !GlossaryLanguage.IsUsable(targetLanguage))
                {
                    continue;
                }

                // Three- and four-column files are explicit multilingual
                // pairs. Two-column files retain the historical ECDICT/
                // MeSpEn behavior and are cheaper to index.
                if (parts.Length >= 3)
                {
                    explicitEntries.Add(new GlossaryEntry(
                        source,
                        target,
                        sourceLanguage!,
                        targetLanguage!));
                    continue;
                }

                if (GlossaryLanguage.IsChinese(sourceLanguage!) &&
                    targetLanguage == GlossaryLanguage.English)
                {
                    if (needChinese && !ContainsCjk(target))
                    {
                        chineseToEnglish.TryAdd(source, target);
                    }

                    if (needEnglish && !ContainsCjk(target))
                    {
                        englishToChinese.TryAdd(target.ToLowerInvariant(), source);
                    }
                }
                else if (!GlossaryLanguage.IsChinese(sourceLanguage!) &&
                         GlossaryLanguage.IsChinese(targetLanguage!))
                {
                    if (needEnglish)
                    {
                        englishToChinese.TryAdd(source.ToLowerInvariant(), target);
                    }

                    if (needChinese && ContainsCjk(target))
                    {
                        chineseToEnglish.TryAdd(target, source);
                    }
                }
            }
        }
        catch
        {
            return null;
        }

        var index = new GlossaryIndex(pack, englishToChinese, chineseToEnglish, explicitEntries);
        lock (_gate)
        {
            if (_cache.Count >= 12)
            {
                _cache.Remove(_cache.Keys.First());
            }

            _cache[stamp] = index;
        }

        return index;
    }

    private bool HasExplicitPairs(TranslationGlossaryPack pack)
    {
        var path = ResolvePath(pack);
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        var stamp = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
        lock (_gate)
        {
            if (_explicitCache.TryGetValue(stamp, out var cached))
            {
                return cached;
            }
        }

        var explicitPairs = false;
        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            for (var i = 0; i < 24 && reader.ReadLine() is { } line; i++)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                {
                    continue;
                }

                if (IsHeader(line))
                {
                    continue;
                }

                explicitPairs = SplitColumns(line).Length >= 3;
                break;
            }
        }
        catch
        {
            return false;
        }

        lock (_gate)
        {
            if (_explicitCache.Count >= 32)
            {
                _explicitCache.Remove(_explicitCache.Keys.First());
            }

            _explicitCache[stamp] = explicitPairs;
        }

        return explicitPairs;
    }

    private string? ResolvePath(TranslationGlossaryPack pack)
    {
        if (!pack.BuiltIn && !string.IsNullOrWhiteSpace(pack.FileName))
        {
            return Path.IsPathRooted(pack.FileName)
                ? pack.FileName
                : Path.Combine(_customDirectory, pack.FileName);
        }

        return Path.Combine(_builtInDirectory, pack.FileName);
    }

    private static bool IsHeader(string line)
    {
        var first = line.Split('\t', ',')[0].Trim();
        return first.Equals("word", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("source", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("term", StringComparison.OrdinalIgnoreCase) ||
               first.Equals("英文", StringComparison.Ordinal) ||
               first.Equals("原文", StringComparison.Ordinal);
    }

    private static string[] SplitColumns(string line)
    {
        var parts = line.Split('\t');
        return parts.Length >= 2 ? parts : line.Split(',');
    }

    private static string Clean(string value) =>
        value.Trim().Trim('"').Trim();

    private static bool ContainsCjk(string value) =>
        value.Any(ch => ch is >= '\u3400' and <= '\u9fff');

    private sealed record GlossaryEntry(
        string Source,
        string Target,
        string SourceLanguage,
        string TargetLanguage);

    private sealed record GlossaryIndex(
        TranslationGlossaryPack Pack,
        Dictionary<string, string> EnglishToChinese,
        Dictionary<string, string> ChineseToEnglish,
        List<GlossaryEntry> ExplicitEntries);
}

internal static class GlossaryLanguage
{
    public const string SimplifiedChinese = "zh-Hans";
    public const string TraditionalChinese = "zh-Hant";
    public const string English = "en";

    public static string NormalizeTarget(string? value) =>
        Normalize(value, SimplifiedChinese) ?? SimplifiedChinese;

    public static string? Normalize(string? value, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var text = value.Trim();
        return text.ToLowerInvariant() switch
        {
            "zh" or "zh-hans" or "zh_cn" or "zh-cn" or "chinese" or "中文" or "简体中文" => SimplifiedChinese,
            "zh-hant" or "zh_tw" or "zh-tw" or "繁體中文" or "繁体中文" => TraditionalChinese,
            "en" or "english" or "英文" => English,
            "ja" or "jp" or "japanese" or "日本語" or "日文" => "ja",
            "ko" or "korean" or "한국어" or "韩文" or "韓文" => "ko",
            "fr" or "french" or "français" or "francais" or "法文" => "fr",
            "de" or "german" or "deutsch" or "德文" => "de",
            "es" or "spanish" or "español" or "espanol" or "西班牙文" => "es",
            "ru" or "russian" or "русский" or "俄文" => "ru",
            "ar" or "arabic" or "العربية" or "阿拉伯文" => "ar",
            "pt" or "portuguese" or "português" or "portugues" or "葡萄牙文" => "pt",
            "it" or "italian" or "italiano" or "意大利文" => "it",
            _ => text.ToLowerInvariant()
        };
    }

    public static bool MatchesTarget(string entryTarget, string requestedTarget) =>
        string.Equals(entryTarget, requestedTarget, StringComparison.OrdinalIgnoreCase);

    public static bool IsChinese(string language) =>
        language is SimplifiedChinese or TraditionalChinese;

    public static bool IsLatin(string language) =>
        language is "en" or "fr" or "de" or "es" or "pt" or "it";

    public static bool IsUsable(string? language) =>
        !string.IsNullOrWhiteSpace(language) && language.Length <= 16;

    public static int Score(string source) =>
        Math.Clamp(source.Length, 2, 80);

    public static string Detect(string text)
    {
        if (Regex.IsMatch(text, @"[\u3040-\u30ff]"))
        {
            return "ja";
        }

        if (Regex.IsMatch(text, @"[\uac00-\ud7af]"))
        {
            return "ko";
        }

        if (Regex.IsMatch(text, @"[\u0400-\u04ff]"))
        {
            return "ru";
        }

        if (Regex.IsMatch(text, @"[\u0600-\u06ff]"))
        {
            return "ar";
        }

        if (text.Any(ch => ch is >= '\u3400' and <= '\u9fff'))
        {
            return SimplifiedChinese;
        }

        return English;
    }
}
