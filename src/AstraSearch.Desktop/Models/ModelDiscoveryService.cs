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
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using AstraSearch.Core.Model;
using AstraSearch.Core.Settings;

namespace AstraSearch.Desktop.Models;

public sealed record ModelDiscoveryResult(
    IReadOnlyList<string> Models,
    string Message,
    bool FromApi);

/// <summary>
/// Reads the model ids exposed by the vendor behind a saved API key. The
/// vendor endpoints are not uniform, so the result always has a useful
/// fallback to the preset catalog: a vendor that does not implement /models
/// must not make the settings page unusable.
/// </summary>
public static class ModelDiscoveryService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(8),
        AllowAutoRedirect = false
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    /// <summary>
    /// A probe carries the user's API key, so it must follow the same transport
    /// rule as a chat request: HTTPS, or a literal loopback address for local
    /// development. A redirect is never followed because it could move the key
    /// to a different host.
    /// </summary>
    public static bool IsAllowedEndpoint(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return uri.Scheme == Uri.UriSchemeHttp &&
               (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address)));
    }

    public static async Task<ModelDiscoveryResult> FetchAsync(
        ProviderDefinition definition,
        ProviderConfig config,
        string? apiKey,
        CancellationToken cancellationToken = default)
    {
        var fallback = BuildFallback(definition, config);
        if (definition.Protocol == ProviderProtocol.Ollama ||
            string.Equals(definition.Id, "azure-openai", StringComparison.OrdinalIgnoreCase))
        {
            return new ModelDiscoveryResult(
                fallback,
                "该服务商不支持通用模型列表接口，已显示内置候选模型；仍可手动添加模型。",
                false);
        }

        var endpoint = BuildEndpoint(definition, config, apiKey);
        if (endpoint is null)
        {
            return new ModelDiscoveryResult(fallback, "Base URL 为空，已显示内置候选模型。", false);
        }

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri) ||
            !IsAllowedEndpoint(endpointUri))
        {
            return new ModelDiscoveryResult(
                fallback,
                "为保护 API Key，模型探测地址必须使用 HTTPS；仅本机回环地址允许 HTTP。",
                false);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            ApplyHeaders(request, definition, apiKey);
            using var response = await Http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ModelDiscoveryResult(
                    fallback,
                    $"服务商没有返回模型列表（HTTP {(int)response.StatusCode}），已显示内置候选模型。",
                    false);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var models = ParseModels(json, definition.Protocol);
            if (models.Count == 0)
            {
                return new ModelDiscoveryResult(
                    fallback,
                    "服务商返回的模型列表为空，已显示内置候选模型。",
                    false);
            }

            return new ModelDiscoveryResult(
                models,
                $"已从 {definition.DisplayName} 读取 {models.Count} 个模型。",
                true);
        }
        catch (OperationCanceledException)
        {
            return new ModelDiscoveryResult(fallback, "读取模型列表超时，已显示内置候选模型。", false);
        }
        catch (Exception ex)
        {
            return new ModelDiscoveryResult(fallback, "读取模型列表失败：" + ex.Message + "；已显示内置候选模型。", false);
        }
    }

    private static string? BuildEndpoint(ProviderDefinition definition, ProviderConfig config, string? apiKey)
    {
        var baseUrl = (string.IsNullOrWhiteSpace(config.BaseUrl) ? definition.BaseUrl : config.BaseUrl)
            .Trim()
            .TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return null;
        }

        var endpoint = definition.Protocol switch
        {
            ProviderProtocol.Anthropic => baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? baseUrl + "/models"
                : baseUrl + "/v1/models",
            ProviderProtocol.Gemini => baseUrl.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase)
                ? baseUrl + "/models"
                : baseUrl + "/v1beta/models",
            _ => baseUrl + "/models"
        };

        if (definition.Protocol == ProviderProtocol.Gemini &&
            !string.IsNullOrWhiteSpace(apiKey))
        {
            // Gemini accepts x-goog-api-key; keeping the key out of the query
            // avoids leaking it through proxy logs and redirects.
            // The header is applied in ApplyHeaders.
        }

        return endpoint;
    }

    private static void ApplyHeaders(HttpRequestMessage request, ProviderDefinition definition, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            switch (definition.AuthStyle)
            {
                case ProviderAuthStyle.Bearer:
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                    break;
                case ProviderAuthStyle.Header:
                    request.Headers.TryAddWithoutValidation(
                        string.IsNullOrWhiteSpace(definition.AuthHeaderName) ? "x-api-key" : definition.AuthHeaderName,
                        apiKey);
                    break;
                case ProviderAuthStyle.Query when definition.Protocol != ProviderProtocol.Gemini:
                    // Query auth is uncommon; endpoint-specific handling is
                    // done by the protocol branch when needed.
                    break;
            }
        }

        if (definition.Protocol == ProviderProtocol.Gemini &&
            !string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        }

        if (definition.ExtraHeaders is not null)
        {
            foreach (var pair in definition.ExtraHeaders)
            {
                request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }
        }
    }

    private static List<string> ParseModels(string json, ProviderProtocol protocol)
    {
        var result = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                AddFromArray(root, result);
            }
            else if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                AddFromArray(data, result);
            }

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("models", out var models) &&
                models.ValueKind == JsonValueKind.Array)
            {
                AddFromArray(models, result);
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return result
            .Select(NormalizeModelId)
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(model => model, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddFromArray(JsonElement array, List<string> result)
    {
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                result.Add(element.GetString()!);
                continue;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var key in new[] { "id", "model", "name" })
            {
                if (element.TryGetProperty(key, out var value) &&
                    value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    result.Add(value.GetString()!);
                    break;
                }
            }
        }
    }

    private static string NormalizeModelId(string model)
    {
        var value = model.Trim();
        return value.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? value["models/".Length..]
            : value;
    }

    private static IReadOnlyList<string> BuildFallback(ProviderDefinition definition, ProviderConfig config)
    {
        return definition.Models
            .Concat((config.Models ?? []).Select(model => model.Model))
            .Append(config.Model)
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(model => model, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
