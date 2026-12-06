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

namespace AstraSearch.Providers.Anthropic;

public sealed class AnthropicClient : IModelClient
{
    private readonly HttpClient _http;
    private readonly ProviderDefinition _definition;
    private readonly ProviderConfig _config;
    private readonly string? _apiKey;

    public AnthropicClient(HttpClient http, ProviderDefinition definition, ProviderConfig config, string? apiKey)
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
            var type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            switch (type)
            {
                case "content_block_delta":
                    if (root.TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("text", out var text) &&
                        text.ValueKind == JsonValueKind.String)
                    {
                        var value = text.GetString();
                        if (!string.IsNullOrEmpty(value))
                        {
                            yield return value;
                        }
                    }
                    break;
                case "message_stop":
                    yield break;
                case "error":
                    throw new ModelException(ModelErrorKind.Protocol, root.ToString());
            }
        }
    }

    private static Dictionary<string, object?> BuildPayload(ModelRequest request)
    {
        var system = request.Messages.FirstOrDefault(m => m.Role == ChatRole.System)?.Text;
        var messages = request.Messages
            .Where(m => m.Role != ChatRole.System)
            .Select(m => new Dictionary<string, object?>
            {
                ["role"] = m.Role == ChatRole.Assistant ? "assistant" : "user",
                ["content"] = m.Image is null
                    ? new object[] { new Dictionary<string, object?> { ["type"] = "text", ["text"] = m.Text } }
                    : new object[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "image",
                            ["source"] = new Dictionary<string, object?>
                            {
                                ["type"] = "base64",
                                ["media_type"] = m.Image.MimeType,
                                ["data"] = Convert.ToBase64String(m.Image.Data)
                            }
                        },
                        new Dictionary<string, object?> { ["type"] = "text", ["text"] = m.Text }
                    }
            })
            .ToArray();

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["max_tokens"] = request.MaxOutputTokens,
            ["messages"] = messages,
            ["stream"] = true,
            ["temperature"] = request.Temperature
        };

        if (!string.IsNullOrWhiteSpace(system))
        {
            payload["system"] = system;
        }

        return payload;
    }
}
