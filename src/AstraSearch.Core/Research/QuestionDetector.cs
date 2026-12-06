// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text.RegularExpressions;

namespace AstraSearch.Core.Research;

/// <summary>
/// Local, deterministic intent hint for a selection. It is intentionally
/// conservative: an explicit question mark or an interrogative phrase wins,
/// otherwise a selection is treated as material to explain rather than a
/// question to answer.
/// </summary>
public static partial class QuestionDetector
{
    private static readonly string[] ChineseMarkers =
    [
        "为什么", "为何", "如何", "怎么", "怎样", "什么", "哪个", "哪些", "哪里", "哪儿",
        "谁", "何时", "什么时候", "多少", "是否", "能否", "可否", "是不是", "有没有",
        "对不对", "好不好", "请问", "请教", "求解", "求问", "选择什么", "选什么",
        "等于几", "等于多少", "怎么算", "怎么做", "怎么办"
    ];

    private static readonly string[] ExamMarkers =
    [
        "选择题", "填空题", "判断题", "简答题", "计算题", "解答题", "阅读题", "作文题",
        "单选题", "多选题", "问答题", "辨析题", "材料题"
    ];

    private static readonly Regex NumberedQuestion = new(
        @"(?:^|\n)\s*(?:第\s*[一二三四五六七八九十百0-9]+\s*题|[0-9]{1,3}\s*[.、．])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Blank = new(
        @"[（(]\s*[)）]|_{2,}|＿{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EnglishQuestionStart = new(
        @"(?:^|[.!?。！？]\s*)(?:what|why|how|when|where|who|whom|whose|which|can|could|should|would|will|is|are|am|do|does|did|was|were|have|has|had)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool ContainsQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = text
            .Replace('\u3000', ' ')
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
        if (normalized.Length == 0)
        {
            return false;
        }

        // A question mark is the strongest signal, including an exam blank
        // followed by a question mark. Do not treat a lone punctuation mark as
        // a question.
        if (normalized.Contains('?') ||
            normalized.Contains('？'))
        {
            return true;
        }

        foreach (var marker in ChineseMarkers)
        {
            if (normalized.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var marker in ExamMarkers)
        {
            if (normalized.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (NumberedQuestion.IsMatch(normalized) && Blank.IsMatch(normalized))
        {
            return true;
        }

        // "已知……求……" and "计算……" are common exam stems even when the
        // punctuation is a full stop.
        if ((normalized.Contains("已知", StringComparison.Ordinal) &&
             (normalized.Contains("求", StringComparison.Ordinal) ||
              normalized.Contains("计算", StringComparison.Ordinal))) ||
            normalized.Contains("计算下列", StringComparison.Ordinal) ||
            normalized.Contains("求证", StringComparison.Ordinal))
        {
            return true;
        }

        return EnglishQuestionStart.IsMatch(normalized);
    }

    /// <summary>
    /// Decides which primary action the selection UI should present. Text
    /// with a question keeps the answer action; statements and image-only
    /// selections use lookup/search mode. The caller supplies whether an
    /// image is actually available and allowed to leave the machine.
    /// </summary>
    public static bool ShouldSearch(string? text, bool hasImage)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            return !ContainsQuestion(text);
        }

        return hasImage;
    }

    /// <summary>
    /// A selection with no readable text is not a question; it is material to
    /// identify or explain. Callers still decide whether an image is available.
    /// </summary>
    public static bool IsStatement(string? text) =>
        !string.IsNullOrWhiteSpace(text) && !ContainsQuestion(text);
}
