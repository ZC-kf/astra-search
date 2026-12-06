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

namespace AstraSearch.Core.Research;

/// <summary>
/// Small, dependency-free parser for the normal Bing result page. It only
/// extracts the organic result title, URL and snippet; it does not execute
/// scripts or follow links while parsing.
/// </summary>
public static partial class BingSearchParser
{
    private static readonly Regex ResultBlock = new(
        @"<li\b[^>]*class\s*=\s*""[^""]*\bb_algo\b[^""]*""[^>]*>(?<block>.*?)</li>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex TitleAnchor = new(
        @"<h2\b[^>]*>.*?<a\b[^>]*href\s*=\s*""(?<url>[^""]+)""[^>]*>(?<title>.*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex SnippetTag = new(
        @"<p\b[^>]*>(?<snippet>.*?)</p>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex Tag = new(
        @"<[^>]+>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex ScriptOrStyle = new(
        @"<(script|style|noscript|svg|template)\b[^>]*>.*?</\1\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex Whitespace = new(
        @"[ \t\f\v]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ManyNewlines = new(
        @"\n{3,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<WebSearchResult> Parse(string? html, int maximum = 8)
    {
        if (string.IsNullOrWhiteSpace(html) || maximum <= 0)
        {
            return Array.Empty<WebSearchResult>();
        }

        var results = new List<WebSearchResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in ResultBlock.Matches(html))
        {
            if (results.Count >= maximum)
            {
                break;
            }

            var block = match.Groups["block"].Value;
            var titleMatch = TitleAnchor.Match(block);
            if (!titleMatch.Success)
            {
                continue;
            }

            var title = CleanText(titleMatch.Groups["title"].Value);
            var url = NormalizeUrl(titleMatch.Groups["url"].Value);
            if (string.IsNullOrWhiteSpace(title) || url is null || !seen.Add(url))
            {
                continue;
            }

            var snippet = string.Empty;
            var snippetMatch = SnippetTag.Match(block);
            if (snippetMatch.Success)
            {
                snippet = CleanText(snippetMatch.Groups["snippet"].Value);
            }

            if (snippet.Length == 0)
            {
                // Bing occasionally puts the caption directly in the result
                // block without a <p>; use a compact text fallback.
                var fallback = CleanText(block);
                if (fallback.Length > title.Length)
                {
                    snippet = fallback[..Math.Min(360, fallback.Length)];
                }
            }

            results.Add(new WebSearchResult(title, url, snippet));
        }

        return results;
    }

    /// <summary>
    /// Convert a result page to readable text for the synthesis prompt. This
    /// deliberately keeps only text and never preserves scripts, styles or
    /// HTML attributes.
    /// </summary>
    public static string ToReadableText(string? html, int maximumChars = 2400)
    {
        if (string.IsNullOrWhiteSpace(html) || maximumChars <= 0)
        {
            return string.Empty;
        }

        var text = ScriptOrStyle.Replace(html, " ");
        text = Regex.Replace(
            text,
            @"<(?:br|/p|/div|/li|/h[1-6]|/tr|/section|/article)\b[^>]*>",
            "\n",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        text = Tag.Replace(text, " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = text.Replace('\u00a0', ' ').Replace('\u3000', ' ');
        text = Whitespace.Replace(text, " ");
        text = Regex.Replace(text, @" *\n *", "\n", RegexOptions.CultureInvariant);
        text = ManyNewlines.Replace(text, "\n\n");
        text = text.Trim();

        if (text.Length > maximumChars)
        {
            text = text[..maximumChars].TrimEnd() + "…";
        }

        return text;
    }

    private static string CleanText(string value)
    {
        var text = ScriptOrStyle.Replace(value, " ");
        text = Tag.Replace(text, " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Whitespace.Replace(text, " ");
        return text.Trim();
    }

    private static string? NormalizeUrl(string value)
    {
        var decoded = System.Net.WebUtility.HtmlDecode(value).Trim();
        if (decoded.Length == 0)
        {
            return null;
        }

        if (decoded.StartsWith("//", StringComparison.Ordinal))
        {
            decoded = "https:" + decoded;
        }

        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        // Bing sometimes wraps results in an intermediate link. Keep the
        // outer link rather than trying to decode an opaque token; the fetch
        // layer follows public redirects and re-validates every hop.
        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        return builder.Uri.AbsoluteUri;
    }
}
