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

namespace AstraSearch.Providers.OpenAiCompat;

public sealed class OpenAiCompatibleClient : IModelClient
{
    private readonly HttpClient _http;
    private readonly ProviderDefinition _definition;
    private readonly ProviderConfig _config;
    private readonly string? _apiKey;

    public OpenAiCompatibleClient(HttpClient http, ProviderDefinition definition, ProviderConfig config, string? apiKey)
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
        // A provider may accept the connection and never send response headers.
        // Bound that phase independently; once headers arrive the SSE idle
        // timeout below governs the stream.
        using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        headerTimeout.CancelAfter(TimeSpan.FromSeconds(60));

        using var message = new HttpRequestMessage(HttpMethod.Post, ProviderHttp.BuildUri(_definition, _config, request.Model, _apiKey))
        {
            Content = JsonContent.Create(BuildPayload(request))
        };
        ProviderHttp.ApplyHeaders(message, _definition, _apiKey);

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, headerTimeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await ProviderHttp.ReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        if (mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
        {
            await foreach (var data in SseReader.ReadDataAsync(stream, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false))
            {
                if (data == "[DONE]")
                {
                    yield break;
                }

                var text = ReadOpenAiChunk(data);
                if (!string.IsNullOrEmpty(text))
                {
                    yield return text;
                }
            }

            yield break;
        }

        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var full = ReadOpenAiMessage(document.RootElement);
        if (!string.IsNullOrEmpty(full))
        {
            yield return full;
        }
    }

    private static Dictionary<string, object?> BuildPayload(ModelRequest request)
    {
        var messages = request.Messages.Select(message => new Dictionary<string, object?>
        {
            ["role"] = message.Role switch
            {
                ChatRole.System => "system",
                ChatRole.Assistant => "assistant",
                _ => "user"
            },
            ["content"] = message.Image is null
                ? message.Text
                : new object[]
                {
                    new Dictionary<string, object?> { ["type"] = "text", ["text"] = message.Text },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new Dictionary<string, object?>
                        {
                            ["url"] = "data:" + message.Image.MimeType + ";base64," + Convert.ToBase64String(message.Image.Data)
                        }
                    }
                }
        }).ToArray();

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = messages,
            ["stream"] = true,
            ["max_tokens"] = request.MaxOutputTokens,
            ["temperature"] = request.Temperature
        };
        if (request.ReasoningDepth > 0)
        {
            payload["reasoning_effort"] = request.ReasoningDepth switch
            {
                <= 33 => "low",
                <= 66 => "medium",
                _ => "high"
            };
        }

        return payload;
    }

    private static string? ReadOpenAiChunk(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("error", out var error))
        {
            throw new ModelException(ModelErrorKind.Protocol, error.ToString());
        }

        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var choice = choices[0];
        if (choice.TryGetProperty("delta", out var delta) &&
            delta.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.String)
        {
            return content.GetString();
        }

        return null;
    }

    private static string? ReadOpenAiMessage(JsonElement root)
    {
        if (root.TryGetProperty("error", out var error))
        {
            throw new ModelException(ModelErrorKind.Protocol, error.ToString());
        }

        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var choice = choices[0];
        if (choice.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content))
        {
            return content.ValueKind == JsonValueKind.String ? content.GetString() : null;
        }

        return null;
    }
}
