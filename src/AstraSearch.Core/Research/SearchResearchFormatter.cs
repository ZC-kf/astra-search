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
using AstraSearch.Core.Experience;

namespace AstraSearch.Core.Research;

public static partial class SearchQueryBuilder
{
    private static readonly Regex LeadingMarker = new(
        @"^\s*(?:第\s*[一二三四五六七八九十百0-9]+\s*题|[0-9]{1,3}\s*[.、．)]|[-*•·])\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ExtraWhitespace = new(
        @"\s+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ModelLeadingMarker = new(
        @"^\s*(?:(?:[-*•·]+)|(?:\d{1,3}\s*[.、．)]))\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ModelQueryLabel = new(
        @"^\s*(?:查询词?|检索词|query)\s*\d*\s*[:：]\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EmailAddress = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PhoneNumber = new(
        @"(?<!\d)(?:\+?86[\s-]?)?(?:1[3-9]\d{9}|\d{3,4}[\s-]\d{7,8})(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SecretAssignment = new(
        @"(?i)\b(?:api[_-]?key|access[_-]?token|token|secret|password|passwd|pwd)\b\s*[:=]\s*[^\s,，;；]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BearerToken = new(
        @"(?i)\bbearer\s+[A-Za-z0-9\-._~+/]+=*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ShortSecretToken = new(
        @"(?i)\bsk-[A-Za-z0-9_\-]{8,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LongOpaqueToken = new(
        @"(?=[A-Za-z]*[0-9])(?=[0-9]*[A-Za-z])[A-Za-z0-9_\-]{32,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Turn a selected passage into a short search query. This is deliberately
    /// a local operation: the complete passage is already sent to the model
    /// later, while the public search endpoint only receives the query.
    /// </summary>
    public static string FromSelection(string? text, int maximum = 180)
    {
        if (string.IsNullOrWhiteSpace(text) || maximum < 8)
        {
            return string.Empty;
        }

        var value = Sanitize(text)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        value = ExtraWhitespace.Replace(value, " ");
        value = LeadingMarker.Replace(value, string.Empty);

        // Prefer a complete first sentence when it is reasonably short.
        var sentenceEnd = IndexOfSentenceEnd(value, 16);
        if (sentenceEnd >= 16 && sentenceEnd <= maximum)
        {
            value = value[..(sentenceEnd + 1)];
        }

        if (value.Length > maximum)
        {
            value = value[..maximum];
        }

        value = value.Trim().Trim('“', '”', '「', '」', '『', '』', '《', '》', '"', '\'', ' ');
        return value.Length >= 2 ? value : string.Empty;
    }

    public static string ForImageFallback() => "图片内容 识别 解释";

    /// <summary>
    /// Remove common credential and personal-data shapes before a query is
    /// sent to a public search engine. A selected document can contain an API
    /// key or an email address even when the user only wants its topic
    /// explained; the search provider only needs the topic.
    /// </summary>
    public static string Sanitize(string? query)
    {
        var value = (query ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        value = EmailAddress.Replace(value, "[邮箱已隐去]");
        value = PhoneNumber.Replace(value, "[号码已隐去]");
        value = SecretAssignment.Replace(value, "[凭据已隐去]");
        value = BearerToken.Replace(value, "[令牌已隐去]");
        value = ShortSecretToken.Replace(value, "[密钥已隐去]");
        value = LongOpaqueToken.Replace(value, "[长串已隐去]");
        return ExtraWhitespace.Replace(value, " ").Trim();
    }

    /// <summary>
    /// Read model-produced query lines without trusting formatting. The model
    /// may return a numbered list, bullets, a "检索词：" label, or quotes even
    /// when asked for plain lines. Keep only short, distinct queries so one
    /// malformed response cannot create an unbounded search fan-out.
    /// </summary>
    public static IReadOnlyList<string> ParseModelResponse(string? raw, int maximum = 2)
    {
        if (string.IsNullOrWhiteSpace(raw) || maximum <= 0)
        {
            return Array.Empty<string>();
        }

        var normalized = raw
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        var queries = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in normalized.Split('\n'))
        {
            var value = line.Trim();
            if (value.Length == 0 ||
                value.StartsWith("```", StringComparison.Ordinal) ||
                value is "[" or "]" or "{" or "}")
            {
                continue;
            }

            value = ModelLeadingMarker.Replace(value, string.Empty);
            value = ModelQueryLabel.Replace(value, string.Empty);
            value = value.Trim('"', '“', '”', '「', '」', '『', '』', (char)39, ' ');
            value = Sanitize(value);
            value = value.TrimEnd('。', '；', ';', '，', ',');
            if (value.Length < 2 || value.Length > 80)
            {
                continue;
            }

            if (seen.Add(value))
            {
                queries.Add(value);
                if (queries.Count >= maximum)
                {
                    break;
                }
            }
        }

        return queries;
    }

    public static string WithLookupIntent(string? query)
    {
        var value = (query ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Contains("什么", StringComparison.Ordinal) ||
            value.Contains("是什么", StringComparison.Ordinal) ||
            value.Contains("怎么", StringComparison.Ordinal) ||
            value.Contains("如何", StringComparison.Ordinal) ||
            value.Contains("why", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("what", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        value = value.Length > 190 ? value[..190].Trim() : value;
        value = value.TrimEnd('。', '！', '？', '.', '!', '?', '；', ';', '，', ',');
        return value.Length == 0 ? string.Empty : value + " 是什么";
    }

    private static int IndexOfSentenceEnd(string value, int minimum)
    {
        for (var index = minimum; index < value.Length; index++)
        {
            if (value[index] is '。' or '！' or '？' or '.' or '!' or '?')
            {
                return index;
            }
        }

        return -1;
    }
}

public static class SearchResearchFormatter
{
    public static string BuildPrompt(WebResearch research, int maximumChars = 7200)
    {
        var builder = new StringBuilder();
        builder.AppendLine("【联网检索模式】");
        builder.AppendLine("选区内容可能不是题目。请把它当作需要认识和解释的材料，而不是把它改写成一个问题。");
        builder.AppendLine();
        builder.Append("检索词：").AppendLine(research.Query);
        builder.AppendLine();
        builder.AppendLine("【检索资料】");

        var remaining = Math.Max(600, maximumChars - builder.Length);
        var sourceIndex = 0;
        foreach (var result in research.Results)
        {
            sourceIndex++;
            var label = "[S" + sourceIndex + "] ";
            var block = new StringBuilder();
            block.Append(label).AppendLine(result.Title);
            block.Append("链接：").AppendLine(result.Url);
            if (!string.IsNullOrWhiteSpace(result.Snippet))
            {
                block.Append("摘要：").AppendLine(result.Snippet);
            }

            var fetched = research.Sources.FirstOrDefault(source =>
                string.Equals(source.Result.Url, result.Url, StringComparison.OrdinalIgnoreCase));
            if (fetched is not null && !string.IsNullOrWhiteSpace(fetched.Content))
            {
                block.Append("正文摘录：").AppendLine(fetched.Content);
            }

            var blockText = block.ToString();
            if (blockText.Length > remaining)
            {
                if (remaining < 180)
                {
                    break;
                }

                blockText = blockText[..remaining].TrimEnd() + "…\n";
            }

            builder.Append(blockText);
            remaining -= blockText.Length;
            if (remaining < 180)
            {
                break;
            }
        }

        builder.AppendLine();
        builder.AppendLine("【任务】");
        builder.AppendLine("解释选区内容是什么：先给一句结论，再说明它的含义、背景、用途或相关概念。");
        builder.AppendLine("如果选区包含图片，请结合图片中可见的主体、物体、界面或文字，不要只复述检索摘要。");
        builder.AppendLine("资料之间不一致时说明分歧；资料与选区无关时忽略它；资料不足时直接说明。");
        builder.AppendLine("事实性内容使用 [S1]、[S2] 这样的编号对应上面的来源，不要编造链接或来源。");
        builder.AppendLine("不要输出 JSON，不要输出“这是一道题”之类的模板话。");
        return builder.ToString().TrimEnd();
    }

    public static SelectionResult AttachSources(SelectionResult result, WebResearch research)
    {
        var sources = research.Results
            .Select((item, index) => $"[S{index + 1}] {item.Title}\n{item.Url}")
            .ToArray();
        if (sources.Length == 0)
        {
            return result;
        }

        var reference = "\n\n参考来源\n" + string.Join("\n", sources);
        var items = result.Items
            .Select((item, index) => new SelectionResultItem(
                item.Id,
                item.SourceLineIds,
                item.SourceBounds,
                item.SourceText,
                item.Question,
                AppendIfMissing(
                    CleanPlainText(item.Answer),
                    index == result.Items.Count - 1 ? reference : string.Empty),
                item.Translation,
                item.Confidence))
            .ToArray();

        if (items.Length == 0)
        {
            var answer = "未生成解释。" + reference;
            items =
            [
                new SelectionResultItem(
                    "search-fallback",
                    Array.Empty<int>(),
                    null,
                    string.Empty,
                    string.Empty,
                    answer,
                    string.Empty,
                    null)
            ];
        }

        var summary = items[0].Answer;
        var summaryCut = summary.Length > 320 ? summary[..320].TrimEnd() + "…" : summary;
        return new SelectionResult(
            "search",
            summaryCut,
            items,
            result.RawText + reference,
            result.TargetLanguage);
    }

    private static string AppendIfMissing(string value, string suffix)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return suffix.TrimStart();
        }

        return value.Contains("参考来源", StringComparison.Ordinal) ? value : value.TrimEnd() + suffix;
    }

    private static string CleanPlainText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        return value
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("# ", string.Empty, StringComparison.Ordinal)
            .Replace("## ", string.Empty, StringComparison.Ordinal);
    }
}
