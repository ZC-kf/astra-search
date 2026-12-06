// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Model;
using AstraSearch.Core.Settings;
using AstraSearch.Providers.Anthropic;
using AstraSearch.Providers.Fake;
using AstraSearch.Providers.Gemini;
using AstraSearch.Providers.Ollama;
using AstraSearch.Providers.OpenAiCompat;

namespace AstraSearch.Providers;

public sealed class ProviderClientFactory
{
    private readonly HttpClient _http;

    public ProviderClientFactory(HttpClient? http = null)
    {
        _http = http ?? Http.ProviderHttp.CreateHttpClient();
    }

    public IModelClient Create(ProviderDefinition definition, ProviderConfig config, string? apiKey) =>
        definition.Protocol switch
        {
            ProviderProtocol.OpenAiCompatible => new OpenAiCompatibleClient(_http, definition, config, apiKey),
            ProviderProtocol.Anthropic => new AnthropicClient(_http, definition, config, apiKey),
            ProviderProtocol.Gemini => new GeminiClient(_http, definition, config, apiKey),
            ProviderProtocol.Ollama => new OllamaClient(_http, definition, config, apiKey),
            ProviderProtocol.Fake => new FakeModelClient(),
            _ => throw new ModelException(ModelErrorKind.Unsupported, "未知的模型协议。")
        };
}
