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
using System.Text.Json;
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Experience;

/// <summary>
/// Parses the model's structured result. The model is asked for JSON, but this
/// parser deliberately accepts plain text and partial objects so a formatting
/// mistake never loses the whole answer.
/// </summary>
public static class SelectionResultParser
{
    public static SelectionResult Parse(
        string raw,
        IReadOnlyList<OcrLine> lines,
        string? kindHint = null,
        string? targetLanguage = null)
    {
        raw = (raw ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return SelectionResult.Empty();
        }

        var json = ExtractJson(raw);
        if (json is null)
        {
            return WrapPlain(RecoverMalformedJson(raw) ?? raw, kindHint, targetLanguage);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var itemsElement = Find(root, "items") ?? (root.ValueKind == JsonValueKind.Array ? root : null);
            var resultItems = new List<SelectionResultItem>();
            if (itemsElement is { ValueKind: JsonValueKind.Array } array)
            {
                var index = 0;
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    index++;
                    var id = GetString(item, "id") ?? $"a{index}";
                    var sourceLineIds = GetIntArray(item, "sourceLineIds", "sourceLines", "lineIds", "line_ids");
                    var sourceText = GetString(item, "sourceText", "source", "text", "question") ?? string.Empty;
                    var question = GetString(item, "question", "prompt") ?? sourceText;
                    var answer = GetString(item, "answer", "explanation", "response") ?? string.Empty;
                    var translation = GetString(item, "translation", "translated", "target") ?? string.Empty;
                    var bounds = GetRect(item, "sourceBounds", "bounds", "rect");
                    var confidence = GetDouble(item, "confidence");
                    if (bounds is null && sourceLineIds.Count > 0)
                    {
                        bounds = UnionLines(lines, sourceLineIds);
                    }

                    if (bounds is null && sourceLineIds.Count == 0)
                    {
                        bounds = MatchText(lines, string.IsNullOrWhiteSpace(sourceText) ? question : sourceText);
                    }

                    if (string.IsNullOrWhiteSpace(answer) && string.IsNullOrWhiteSpace(translation))
                    {
                        // Some providers put the whole item into one text field.
                        answer = GetString(item, "content", "result", "output") ?? string.Empty;
                    }

                    if (string.IsNullOrWhiteSpace(answer) && string.IsNullOrWhiteSpace(translation) &&
                        string.IsNullOrWhiteSpace(sourceText))
                    {
                        continue;
                    }

                    resultItems.Add(new SelectionResultItem(
                        id,
                        sourceLineIds,
                        bounds,
                        sourceText,
                        question,
                        answer,
                        translation,
                        confidence));
                }
            }

            var kind = GetString(root, "kind", "type") ?? kindHint ?? "answer";
            var summary = GetString(root, "summary", "overview", "explanation") ?? string.Empty;
            if (resultItems.Count == 0)
            {
                var answer = GetString(root, "answer", "result", "translation", "content");
                if (!string.IsNullOrWhiteSpace(answer))
                {
                    resultItems.Add(new SelectionResultItem(
                        "a1",
                        Array.Empty<int>(),
                        null,
                        string.Empty,
                        string.Empty,
                        answer!,
                        string.IsNullOrWhiteSpace(kindHint) ? string.Empty : answer!,
                        null));
                }
            }

            if (resultItems.Count == 0)
            {
                return WrapPlain(RecoverMalformedJson(raw) ?? StripCodeFence(raw), kindHint, targetLanguage, json);
            }

            if (string.IsNullOrWhiteSpace(summary))
            {
                summary = resultItems[0].DisplayText;
            }

            return new SelectionResult(kind, summary, resultItems, raw, targetLanguage);
        }
        catch (JsonException)
        {
            return WrapPlain(RecoverMalformedJson(raw) ?? StripCodeFence(raw), kindHint, targetLanguage);
        }
    }

    public static PixelRect? ResolveBounds(SelectionResultItem item, IReadOnlyList<OcrLine> lines)
    {
        if (item.SourceBounds is { IsEmpty: false } bounds)
        {
            return bounds;
        }

        if (item.SourceLineIds.Count > 0)
        {
            return UnionLines(lines, item.SourceLineIds);
        }

        return MatchText(lines, item.SourceText) ?? MatchText(lines, item.Question);
    }

    private static string? RecoverMalformedJson(string raw)
    {
        var text = StripCodeFence(raw).Trim();
        if (!text.StartsWith("{", StringComparison.Ordinal))
        {
            return null;
        }

        // Some providers emit a title with unescaped quotes, which makes the
        // whole JSON invalid. Keep the user-facing summary and step texts
        // instead of dumping raw JSON into the answer card.
        var parts = new List<string>();
        var summary = ExtractStringField(text, "summary");
        if (!string.IsNullOrWhiteSpace(summary))
        {
            parts.Add(summary!);
        }

        foreach (var name in new[] { "text", "content", "answer" })
        {
            var searchFrom = 0;
            while (ExtractStringField(text, name, ref searchFrom) is { } value)
            {
                if (!string.IsNullOrWhiteSpace(value) && !parts.Contains(value, StringComparer.Ordinal))
                {
                    parts.Add(value);
                }
            }
        }

        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    private static string? ExtractStringField(string text, string name)
    {
        var start = 0;
        return ExtractStringField(text, name, ref start);
    }

    private static string? ExtractStringField(string text, string name, ref int searchFrom)
    {
        var key = "\"" + name + "\"";
        var keyIndex = text.IndexOf(key, searchFrom, StringComparison.OrdinalIgnoreCase);
        if (keyIndex < 0)
        {
            return null;
        }

        var colon = text.IndexOf(':', keyIndex + key.Length);
        if (colon < 0)
        {
            return null;
        }

        var quote = text.IndexOf('"', colon + 1);
        if (quote < 0)
        {
            return null;
        }

        var value = new StringBuilder();
        for (var i = quote + 1; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\\')
            {
                if (i + 1 < text.Length)
                {
                    var escaped = text[++i];
                    value.Append(escaped switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        '"' => '"',
                        '\\' => '\\',
                        _ => escaped
                    });
                }

                continue;
            }

            if (ch == '"')
            {
                searchFrom = i + 1;
                return value.ToString();
            }

            value.Append(ch);
        }

        searchFrom = text.Length;
        return value.Length == 0 ? null : value.ToString();
    }

    private static SelectionResult WrapPlain(
        string raw,
        string? kindHint,
        string? targetLanguage,
        string? json = null)
    {
        var text = string.IsNullOrWhiteSpace(raw) ? (json ?? string.Empty) : raw;
        var kind = kindHint ?? "answer";
        var item = new SelectionResultItem(
            "a1",
            Array.Empty<int>(),
            null,
            string.Empty,
            string.Empty,
            kind == "translation" ? string.Empty : text,
            kind == "translation" ? text : string.Empty,
            null);
        return new SelectionResult(kind, text, [item], raw, targetLanguage);
    }

    private static string? ExtractJson(string raw)
    {
        var text = StripCodeFence(raw);
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            var candidate = text[start..(end + 1)];
            try
            {
                using var _ = JsonDocument.Parse(candidate);
                return candidate;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        var arrayStart = text.IndexOf('[');
        var arrayEnd = text.LastIndexOf(']');
        if (arrayStart >= 0 && arrayEnd > arrayStart)
        {
            var candidate = text[arrayStart..(arrayEnd + 1)];
            try
            {
                using var _ = JsonDocument.Parse(candidate);
                return candidate;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private static string StripCodeFence(string raw)
    {
        var text = raw.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstLine = text.IndexOf('\n');
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (firstLine >= 0 && lastFence > firstLine)
        {
            return text[(firstLine + 1)..lastFence].Trim();
        }

        return text;
    }

    private static JsonElement? Find(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            var normalized = Normalize(property.Name);
            if (names.Any(name => normalized == Normalize(name)))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? GetString(JsonElement element, params string[] names)
    {
        var value = Find(element, names);
        return value is { ValueKind: JsonValueKind.String } ? value.Value.GetString() : null;
    }

    private static double? GetDouble(JsonElement element, params string[] names)
    {
        var value = Find(element, names);
        if (value is null)
        {
            return null;
        }

        return value.Value.ValueKind switch
        {
            JsonValueKind.Number when value.Value.TryGetDouble(out var number) => number,
            JsonValueKind.String when double.TryParse(value.Value.GetString(), out var parsed) => parsed,
            _ => null
        };
    }

    private static IReadOnlyList<int> GetIntArray(JsonElement element, params string[] names)
    {
        var value = Find(element, names);
        var result = new List<int>();
        if (value is null)
        {
            return result;
        }

        if (value.Value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.Value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number))
                {
                    result.Add(number);
                }
                else if (item.ValueKind == JsonValueKind.String &&
                         int.TryParse(item.GetString(), out var parsed))
                {
                    result.Add(parsed);
                }
            }
        }
        else if (value.Value.ValueKind == JsonValueKind.Number &&
                 value.Value.TryGetInt32(out var single))
        {
            result.Add(single);
        }

        return result.Where(n => n > 0).Distinct().ToList();
    }

    private static PixelRect? GetRect(JsonElement element, params string[] names)
    {
        var value = Find(element, names);
        if (value is not { ValueKind: JsonValueKind.Object } rect)
        {
            return null;
        }

        var left = GetDouble(rect, "left", "x", "x1");
        var top = GetDouble(rect, "top", "y", "y1");
        var right = GetDouble(rect, "right", "x2");
        var bottom = GetDouble(rect, "bottom", "y2");
        var width = GetDouble(rect, "width", "w");
        var height = GetDouble(rect, "height", "h");

        if (left is null || top is null)
        {
            return null;
        }

        if (right is null && width is not null)
        {
            right = left + width;
        }

        if (bottom is null && height is not null)
        {
            bottom = top + height;
        }

        if (right is null || bottom is null)
        {
            return null;
        }

        return PixelRect.FromEdges(
            (int)Math.Round(left.Value),
            (int)Math.Round(top.Value),
            (int)Math.Round(right.Value),
            (int)Math.Round(bottom.Value));
    }

    private static PixelRect? UnionLines(IReadOnlyList<OcrLine> lines, IReadOnlyList<int> ids)
    {
        if (lines.Count == 0 || ids.Count == 0)
        {
            return null;
        }

        var selected = ids
            .Where(id => id >= 1 && id <= lines.Count)
            .Select(id => lines[id - 1].Bounds)
            .ToList();
        if (selected.Count == 0)
        {
            return null;
        }

        var left = selected.Min(r => r.Left);
        var top = selected.Min(r => r.Top);
        var right = selected.Max(r => r.Right);
        var bottom = selected.Max(r => r.Bottom);
        return PixelRect.FromEdges(left, top, right, bottom);
    }

    private static PixelRect? MatchText(IReadOnlyList<OcrLine> lines, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || lines.Count == 0)
        {
            return null;
        }

        var needle = NormalizeText(text);
        if (needle.Length < 2)
        {
            return null;
        }

        foreach (var line in lines)
        {
            var candidate = NormalizeText(line.Text);
            if (candidate == needle || candidate.Contains(needle, StringComparison.Ordinal) ||
                needle.Contains(candidate, StringComparison.Ordinal))
            {
                return line.Bounds;
            }
        }

        return null;
    }

    private static string Normalize(string value) =>
        value.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();

    private static string NormalizeText(string value) =>
        string.Concat(value.Where(ch => !char.IsWhiteSpace(ch))).ToLowerInvariant();
}
