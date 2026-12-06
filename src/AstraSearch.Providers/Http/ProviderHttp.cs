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
using System.Text.Json;
using AstraSearch.Core.Model;
using AstraSearch.Core.Settings;

namespace AstraSearch.Providers.Http;

internal static class ProviderHttp
{
    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static Uri BuildUri(
        ProviderDefinition definition,
        ProviderConfig config,
        string model,
        string? apiKey)
    {
        var baseUrl = string.IsNullOrWhiteSpace(config.BaseUrl) ? definition.BaseUrl : config.BaseUrl.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ModelException(ModelErrorKind.Protocol, "尚未填写服务商 BaseUrl。");
        }

        var path = definition.ResolveChatPath(model).TrimStart('/');
        var uri = new Uri(baseUrl.TrimEnd('/') + "/" + path);
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ModelException(ModelErrorKind.Protocol, "API 地址不能包含用户名或密码。");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            !IsLoopbackHost(uri.Host))
        {
            throw new ModelException(
                ModelErrorKind.Protocol,
                "为保护 API Key，云端 API 地址必须使用 HTTPS；仅本机回环地址允许 HTTP。");
        }

        if (definition.AuthStyle == ProviderAuthStyle.Query && !string.IsNullOrEmpty(apiKey))
        {
            var separator = string.IsNullOrEmpty(uri.Query) ? "?" : "&";
            uri = new Uri(uri + separator + "key=" + Uri.EscapeDataString(apiKey));
        }

        return uri;
    }

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

    public static void ApplyHeaders(HttpRequestMessage request, ProviderDefinition definition, string? apiKey)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", "AstraSearch/1.0");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(
            definition.Protocol == ProviderProtocol.Ollama ? "application/x-ndjson" : "text/event-stream"));

        if (definition.ExtraHeaders is not null)
        {
            foreach (var (name, value) in definition.ExtraHeaders)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        switch (definition.AuthStyle)
        {
            case ProviderAuthStyle.Bearer when !string.IsNullOrEmpty(apiKey):
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                break;
            case ProviderAuthStyle.Header when !string.IsNullOrEmpty(apiKey):
                request.Headers.TryAddWithoutValidation(definition.AuthHeaderName ?? "api-key", apiKey);
                break;
        }
    }

    public static async Task<ModelException> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = string.Empty;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (body.Length > 4096)
            {
                body = body[..4096];
            }
        }
        catch
        {
            // The status code still carries enough information.
        }

        var message = ExtractMessage(body) ?? $"HTTP {(int)response.StatusCode}";
        var kind = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ModelErrorKind.Authentication,
            HttpStatusCode.TooManyRequests => ModelErrorKind.RateLimited,
            HttpStatusCode.BadRequest when LooksLikeUnsupported(message) => ModelErrorKind.Unsupported,
            HttpStatusCode.NotFound => ModelErrorKind.Protocol,
            >= HttpStatusCode.InternalServerError => ModelErrorKind.Network,
            _ => ModelErrorKind.Protocol
        };

        TimeSpan? retryAfter = null;
        if (response.Headers.RetryAfter is { } header)
        {
            retryAfter = header.Delta ?? (header.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        }

        return new ModelException(kind, message, (int)response.StatusCode, retryAfter);
    }

    private static bool LooksLikeUnsupported(string message) =>
        message.Contains("image", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("vision", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("multimodal", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("not support", StringComparison.OrdinalIgnoreCase);

    private static string? ExtractMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString();
                }

                if (error.TryGetProperty("message", out var nested) && nested.ValueKind == JsonValueKind.String)
                {
                    return nested.GetString();
                }
            }

            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                return message.GetString();
            }
        }
        catch (JsonException)
        {
            // Fall through to a trimmed plain-text excerpt.
        }

        return body.Length > 300 ? body[..300] : body;
    }
}
