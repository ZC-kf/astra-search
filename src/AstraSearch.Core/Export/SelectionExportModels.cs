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
using AstraSearch.Core.Experience;
using AstraSearch.Core.Session;

namespace AstraSearch.Core.Export;

public enum SelectionExportImageKind
{
    Current,
    Original,
    Answer
}

public enum SelectionExportContentKind
{
    Full,
    Original,
    Answer
}

public enum SelectionExportFormat
{
    Txt,
    Markdown,
    Docx,
    Pdf
}

public static class SelectionExportContent
{
    public static string Build(SelectionSession session, SelectionExportContentKind kind)
    {
        var original = session.Text ?? string.Empty;
        var answer = AnswerText(session);
        return kind switch
        {
            SelectionExportContentKind.Original => original,
            SelectionExportContentKind.Answer => answer,
            _ => BuildFull(original, answer, session)
        };
    }

    public static string AnswerText(SelectionSession session)
    {
        var parts = new List<string>();
        foreach (var result in session.PreviousResults.Concat(
                     session.Result is { IsEmpty: false } current ? new[] { current } : Array.Empty<SelectionResult>()))
        {
            foreach (var item in result.Items)
            {
                if (!string.IsNullOrWhiteSpace(item.DisplayText))
                {
                    parts.Add(item.DisplayText.Trim());
                }
            }
        }

        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(session.CurrentAnswer))
        {
            parts.Add(session.CurrentAnswer.Trim());
        }

        return string.Join("\n\n", parts);
    }

    private static string BuildFull(string original, string answer, SelectionSession session)
    {
        var builder = new StringBuilder();
        builder.AppendLine("原文");
        builder.AppendLine("----");
        builder.AppendLine(original.TrimEnd());
        if (!string.IsNullOrWhiteSpace(answer))
        {
            builder.AppendLine();
            builder.AppendLine(session.Result?.Items.Any(item => item.HasTranslation) == true ? "译文" : "答案");
            builder.AppendLine("----");
            builder.AppendLine(answer.TrimEnd());
        }

        return builder.ToString().TrimEnd();
    }
}
