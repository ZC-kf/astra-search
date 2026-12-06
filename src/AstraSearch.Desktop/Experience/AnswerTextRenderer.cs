// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Renders answer text into a TextBlock while making public source URLs
/// clickable. Answer bodies are plain text; only http(s) links become
/// hyperlinks, and links with user-info are ignored.
/// </summary>
public static class AnswerTextRenderer
{
    private static readonly Regex LinkPattern = new(
        @"https?://[^\s<>()]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static void Fill(TextBlock target, string? text, Brush linkBrush)
    {
        target.Inlines.Clear();
        var value = text ?? string.Empty;
        var cursor = 0;
        foreach (Match match in LinkPattern.Matches(value))
        {
            if (match.Index > cursor)
            {
                AddTextRuns(target, value[cursor..match.Index]);
            }

            var raw = match.Value;
            var url = raw.TrimEnd('.', ',', ';', ':', '!', '?', '，', '。', '；', '：', '！', '？', '）', ')', ']');
            if (TryCreateExternalUri(url, out var uri))
            {
                var link = new Hyperlink(new Run(url))
                {
                    NavigateUri = uri,
                    Foreground = linkBrush,
                    Cursor = Cursors.Hand,
                    ToolTip = "在浏览器打开来源"
                };
                link.RequestNavigate += (_, args) =>
                {
                    args.Handled = true;
                    OpenExternalUri(uri);
                };
                target.Inlines.Add(link);
                var suffix = raw[url.Length..];
                if (suffix.Length > 0)
                {
                    AddTextRuns(target, suffix);
                }
            }
            else
            {
                AddTextRuns(target, raw);
            }

            cursor = match.Index + raw.Length;
        }

        if (cursor < value.Length)
        {
            AddTextRuns(target, value[cursor..]);
        }
    }

    private static void AddTextRuns(TextBlock target, string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != (char)13 && text[index] != (char)10)
            {
                continue;
            }

            if (index > start)
            {
                target.Inlines.Add(new Run(text[start..index]));
            }

            if (text[index] == (char)13 &&
                index + 1 < text.Length &&
                text[index + 1] == (char)10)
            {
                index++;
            }

            target.Inlines.Add(new LineBreak());
            start = index + 1;
        }

        if (start < text.Length)
        {
            target.Inlines.Add(new Run(text[start..]));
        }
    }

    private static bool TryCreateExternalUri(string value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            parsed.UserInfo.Length != 0)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static void OpenExternalUri(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // A browser launch failure must not break the result surface.
        }
    }
}
