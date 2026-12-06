// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Experience;

public sealed record SelectionResultItem(
    string Id,
    IReadOnlyList<int> SourceLineIds,
    PixelRect? SourceBounds,
    string SourceText,
    string Question,
    string Answer,
    string Translation,
    double? Confidence)
{
    public bool HasAnswer => !string.IsNullOrWhiteSpace(Answer);
    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);
    public string DisplayText => HasTranslation ? Translation : Answer;
}

public sealed record SelectionResult(
    string Kind,
    string Summary,
    IReadOnlyList<SelectionResultItem> Items,
    string RawText,
    string? TargetLanguage = null)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Summary) && Items.Count == 0;

    public static SelectionResult Empty(string? raw = null) =>
        new("empty", string.Empty, Array.Empty<SelectionResultItem>(), raw ?? string.Empty);

    public static SelectionResult FromPlainText(string text, IReadOnlyList<OcrLine>? lines = null)
    {
        text ??= string.Empty;
        var item = new SelectionResultItem(
            "a1",
            lines is { Count: > 0 } ? Enumerable.Range(1, lines.Count).ToArray() : Array.Empty<int>(),
            lines is { Count: > 0 } ? Union(lines) : null,
            lines is { Count: > 0 } ? string.Join("\n", lines.Select(l => l.Text)) : string.Empty,
            string.Empty,
            text,
            string.Empty,
            null);
        return new SelectionResult("answer", text, [item], text);
    }

    private static PixelRect Union(IReadOnlyList<OcrLine> lines)
    {
        var first = lines[0].Bounds;
        var left = first.Left;
        var top = first.Top;
        var right = first.Right;
        var bottom = first.Bottom;
        foreach (var line in lines.Skip(1))
        {
            left = Math.Min(left, line.Bounds.Left);
            top = Math.Min(top, line.Bounds.Top);
            right = Math.Max(right, line.Bounds.Right);
            bottom = Math.Max(bottom, line.Bounds.Bottom);
        }

        return PixelRect.FromEdges(left, top, right, bottom);
    }
}
