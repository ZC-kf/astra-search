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

namespace AstraSearch.Providers.Ollama;

public sealed class OllamaClient : IModelClient
{
    private readonly HttpClient _http;
    private readonly ProviderDefinition _definition;
    private readonly ProviderConfig _config;
    private readonly string? _apiKey;

    public OllamaClient(HttpClient http, ProviderDefinition definition, ProviderConfig config, string? apiKey)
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
        await foreach (var line in SseReader.ReadJsonLinesAsync(stream, TimeSpan.FromSeconds(20), timeout.Token).ConfigureAwait(false))
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                throw new ModelException(ModelErrorKind.Protocol, error.ToString());
            }

            if (root.TryGetProperty("message", out var messageElement) &&
                messageElement.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String)
            {
                var value = content.GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    yield return value;
                }
            }

            if (root.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True)
            {
                yield break;
            }
        }
    }

    private static Dictionary<string, object?> BuildPayload(ModelRequest request)
    {
        var messages = request.Messages.Select(m => new Dictionary<string, object?>
        {
            ["role"] = m.Role switch
            {
                ChatRole.System => "system",
                ChatRole.Assistant => "assistant",
                _ => "user"
            },
            ["content"] = m.Text,
            ["images"] = m.Image is null ? null : new[] { Convert.ToBase64String(m.Image.Data) }
        }).ToArray();

        return new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = messages,
            ["stream"] = true,
            ["options"] = new Dictionary<string, object?>
            {
                ["temperature"] = request.Temperature,
                ["num_predict"] = request.MaxOutputTokens
            }
        };
    }
}
