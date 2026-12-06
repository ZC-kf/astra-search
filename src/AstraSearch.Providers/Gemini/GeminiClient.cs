// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AstraSearch.Core.Model;
using AstraSearch.Core.Settings;
using AstraSearch.Providers.Http;

namespace AstraSearch.Providers.Gemini;

public sealed class GeminiClient : IModelClient
{
    private readonly HttpClient _http;
    private readonly ProviderDefinition _definition;
    private readonly ProviderConfig _config;
    private readonly string? _apiKey;

    public GeminiClient(HttpClient http, ProviderDefinition definition, ProviderConfig config, string? apiKey)
    {
        _http = http;
        _definition = definition;
        _config = config;
        _apiKey = apiKey;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        ModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        using var message = new HttpRequestMessage(HttpMethod.Post, ProviderHttp.BuildUri(_definition, _config, request.Model, _apiKey))
        {
            Content = JsonContent.Create(BuildPayload(request))
        };
        ProviderHttp.ApplyHeaders(message, _definition, _apiKey);

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await ProviderHttp.ReadErrorAsync(response, timeout.Token).ConfigureAwait(false);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await foreach (var data in SseReader.ReadDataAsync(stream, TimeSpan.FromSeconds(20), timeout.Token).ConfigureAwait(false))
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                throw new ModelException(ModelErrorKind.Protocol, error.ToString());
            }

            if (root.TryGetProperty("promptFeedback", out var feedback) &&
                feedback.TryGetProperty("blockReason", out var block) &&
                block.ValueKind == JsonValueKind.String)
            {
                throw new ModelException(ModelErrorKind.Unsupported, "Gemini 拒绝了该请求：" + block.GetString());
            }

            if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
            {
                continue;
            }

            var candidate = candidates[0];
            if (!candidate.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts))
            {
                continue;
            }

            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                {
                    var value = text.GetString();
                    if (!string.IsNullOrEmpty(value))
                    {
                        yield return value;
                    }
                }
            }
        }
    }

    private static Dictionary<string, object?> BuildPayload(ModelRequest request)
    {
        var system = request.Messages.FirstOrDefault(m => m.Role == ChatRole.System)?.Text;
        var contents = request.Messages
            .Where(m => m.Role != ChatRole.System)
            .Select(m =>
            {
                var parts = new List<Dictionary<string, object?>>();
                if (m.Image is not null)
                {
                    parts.Add(new Dictionary<string, object?>
                    {
                        ["inline_data"] = new Dictionary<string, object?>
                        {
                            ["mime_type"] = m.Image.MimeType,
                            ["data"] = Convert.ToBase64String(m.Image.Data)
                        }
                    });
                }
                parts.Add(new Dictionary<string, object?> { ["text"] = m.Text });
                return new Dictionary<string, object?>
                {
                    ["role"] = m.Role == ChatRole.Assistant ? "model" : "user",
                    ["parts"] = parts.ToArray()
                };
            })
            .ToArray();

        var payload = new Dictionary<string, object?>
        {
            ["contents"] = contents,
            ["generationConfig"] = new Dictionary<string, object?>
            {
                ["maxOutputTokens"] = request.MaxOutputTokens,
                ["temperature"] = request.Temperature
            }
        };

        if (!string.IsNullOrWhiteSpace(system))
        {
            payload["systemInstruction"] = new Dictionary<string, object?>
            {
                ["parts"] = new[] { new Dictionary<string, object?> { ["text"] = system } }
            };
        }

        return payload;
    }
}
