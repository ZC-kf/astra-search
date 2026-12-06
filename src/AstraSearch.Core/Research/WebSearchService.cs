// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace AstraSearch.Core.Research;

/// <summary>
/// Minimal public-web search client. It is intentionally read-only: no
/// credentials, no cookies supplied by the app, no JavaScript execution, and
/// every redirect is checked again before it is followed.
/// </summary>
public sealed class WebSearchService
{
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 AstraSearch/1.0";

    private readonly HttpClient _http;

    public WebSearchService(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip |
                                     DecompressionMethods.Deflate |
                                     DecompressionMethods.Brotli,
            UseCookies = false
        })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        query = SearchQueryBuilder.Sanitize(query);
        if (query.Length == 0)
        {
            return Array.Empty<WebSearchResult>();
        }

        if (query.Length > 220)
        {
            query = query[..220];
        }

        // Prefer the global endpoint, then the mainland-friendly endpoint.
        // The fallback is only attempted when the first page has no organic
        // results, so it does not add a request to the normal path.
        var endpoints = new[]
        {
            "https://www.bing.com/search",
            "https://cn.bing.com/search"
        };
        foreach (var endpoint in endpoints)
        {
            var url = endpoint + "?q=" + Uri.EscapeDataString(query) +
                      "&setlang=zh-Hans&cc=CN&count=10";
            var html = await GetTextAsync(url, 800_000, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(html))
            {
                continue;
            }

            var parsed = BingSearchParser.Parse(html, 10);
            if (parsed.Count > 0)
            {
                return parsed;
            }
        }

        return Array.Empty<WebSearchResult>();
    }

    public async Task<IReadOnlyList<WebResearchSource>> FetchSourcesAsync(
        IReadOnlyList<WebSearchResult> results,
        int maximumSources = 3,
        int maximumChars = 2200,
        CancellationToken cancellationToken = default)
    {
        if (results.Count == 0 || maximumSources <= 0 || maximumChars <= 0)
        {
            return Array.Empty<WebResearchSource>();
        }

        var selected = new List<WebSearchResult>();
        var seenHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var result in results)
        {
            if (selected.Count >= maximumSources)
            {
                break;
            }

            if (!Uri.TryCreate(result.Url, UriKind.Absolute, out var uri))
            {
                continue;
            }

            var hostKey = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? uri.Host[4..]
                : uri.Host;
            if (seenHosts.Add(hostKey))
            {
                selected.Add(result);
            }
        }

        var tasks = selected.Select(result => FetchSourceAsync(result, maximumChars, cancellationToken));
        return (await Task.WhenAll(tasks).ConfigureAwait(false))
            .Where(source => source is not null)
            .Cast<WebResearchSource>()
            .ToArray();
    }

    private async Task<WebResearchSource?> FetchSourceAsync(
        WebSearchResult result,
        int maximumChars,
        CancellationToken cancellationToken)
    {
        try
        {
            var html = await GetTextAsync(result.Url, 500_000, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            var text = BingSearchParser.ToReadableText(html, maximumChars);
            return string.IsNullOrWhiteSpace(text)
                ? null
                : new WebResearchSource(result, text);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A blocked or slow third-party page must not fail the whole
            // research request; its search snippet remains available.
            return null;
        }
    }

    private async Task<string?> GetTextAsync(
        string url,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        var current = url;
        for (var hop = 0; hop <= 3; hop++)
        {
            if (!Uri.TryCreate(current, UriKind.Absolute, out var uri) ||
                !await IsSafePublicUriAsync(uri, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain;q=0.9,*/*;q=0.2");
            request.Headers.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.7");

            using var response = await _http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);

            if ((int)response.StatusCode is >= 300 and <= 399)
            {
                var location = response.Headers.Location;
                if (location is null)
                {
                    return null;
                }

                current = location.IsAbsoluteUri
                    ? location.AbsoluteUri
                    : new Uri(uri, location).AbsoluteUri;
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null &&
                !mediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("text/plain", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            var total = 0;
            while (total < maximumBytes)
            {
                var wanted = Math.Min(buffer.Length, maximumBytes - total);
                var read = await stream.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                memory.Write(buffer, 0, read);
                total += read;
            }

            var bytes = memory.ToArray();
            var encoding = ResolveEncoding(bytes, response.Content.Headers.ContentType?.CharSet);
            return encoding.GetString(bytes);
        }

        return null;
    }

    private static Encoding ResolveEncoding(byte[] bytes, string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim('"', ' '));
            }
            catch (ArgumentException)
            {
                // Fall through to UTF-8.
            }
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode;
        }

        return Encoding.UTF8;
    }

    private static async Task<bool> IsSafePublicUriAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!uri.IsAbsoluteUri ||
            uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 ||
            uri.Port != 443)
        {
            return false;
        }

        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IPAddress.TryParse(uri.Host, out var literal))
        {
            return IsPublicAddress(literal);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken)
                .ConfigureAwait(false);
            return addresses.Length > 0 && addresses.All(IsPublicAddress);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return IsPublicAddress(address.MapToIPv4());
            }

            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal ||
                address.IsIPv6Multicast || IPAddress.IPv6Loopback.Equals(address) ||
                IPAddress.IPv6Any.Equals(address))
            {
                return false;
            }

            var bytes = address.GetAddressBytes();
            // fc00::/7 unique-local.
            if ((bytes[0] & 0xFE) == 0xFC)
            {
                return false;
            }

            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var v4 = address.GetAddressBytes();
        return v4[0] switch
        {
            0 => false,
            10 => false,
            127 => false,
            169 when v4[1] == 254 => false,
            172 when v4[1] is >= 16 and <= 31 => false,
            192 when v4[1] == 168 => false,
            100 when v4[1] is >= 64 and <= 127 => false,
            198 when v4[1] is 18 or 19 => false,
            >= 224 => false,
            _ => true
        };
    }
}
