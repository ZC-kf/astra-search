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

namespace AstraSearch.Core.Watch;

public static partial class TextNormalizer
{
    /// <summary>Preserves digits, case, punctuation and newlines; normalizes NFC and line endings.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var normalized = text.Normalize(NormalizationForm.FormC)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return normalized.Trim();
    }

    /// <summary>
    /// Windows OCR inserts spaces between CJK glyphs. Remove only spaces that sit
    /// between two CJK characters or between CJK and CJK punctuation.
    /// </summary>
    public static string CollapseCjkSpaces(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = CjkSpaceRegex().Replace(text, string.Empty);
        return result;
    }

    [GeneratedRegex(@"(?<=[\u3400-\u9fff\uf900-\ufaff])\s+(?=[\u3400-\u9fff\uf900-\ufaff\u3000-\u303f\uff00-\uffef])", RegexOptions.Compiled)]
    private static partial Regex CjkSpaceRegex();
}
