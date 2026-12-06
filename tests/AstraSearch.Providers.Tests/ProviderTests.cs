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
using System.Text;
using System.Text.Json;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Settings;
using AstraSearch.Providers;
using AstraSearch.Providers.Anthropic;
using AstraSearch.Providers.Gemini;
using AstraSearch.Providers.Ollama;
using AstraSearch.Providers.OpenAiCompat;
using Xunit;

namespace AstraSearch.Providers.Tests;

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

    public List<(Uri Uri, string? Auth, string? ApiKeyHeader, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        request.Headers.TryGetValues("api-key", out var apiKey);
        request.Headers.TryGetValues("x-api-key", out var xApiKey);
        request.Headers.TryGetValues("x-goog-api-key", out var googleApiKey);
        Requests.Add((request.RequestUri!, request.Headers.Authorization?.Parameter, apiKey?.FirstOrDefault() ?? xApiKey?.FirstOrDefault() ?? googleApiKey?.FirstOrDefault(), body));
        return _responder(request);
    }
}

public class ProviderTests
{
    private static HttpResponseMessage Sse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream")
    };

    private static ModelRequest Request(string text = "你好") =>
        new("test-model", [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, text)], 128, 0.2);

    [Fact]
    public async Task OpenAi_ParsesSseAndSendsBearer()
    {
        var handler = new StubHandler(_ => Sse("data: {\"choices\":[{\"delta\":{\"content\":\"你\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}\n\ndata: [DONE]\n\n"));
        var definition = ProviderCatalog.Find("deepseek")!;
        var client = new OpenAiCompatibleClient(new HttpClient(handler), definition, new ProviderConfig { Model = "test-model" }, "sk-test");

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(Request()))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["你", "好"], chunks);
        Assert.Equal("sk-test", handler.Requests[0].Auth);
        Assert.Contains("/chat/completions", handler.Requests[0].Uri.ToString());

        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.True(payload.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal("test-model", payload.RootElement.GetProperty("model").GetString());
        Assert.Equal("system", payload.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal(128, payload.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task OpenAi_VisionPayloadUsesDataUrl()
    {
        var handler = new StubHandler(_ => Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n"));
        var definition = ProviderCatalog.Find("openai")!;
        var client = new OpenAiCompatibleClient(new HttpClient(handler), definition, new ProviderConfig { Model = "gpt-test" }, "sk-test");
        var request = new ModelRequest("gpt-test",
        [
            new ChatMessage(ChatRole.User, "看图", new ImageAttachment(new byte[] { 1, 2, 3 }, "image/png"))
        ]);

        await foreach (var _ in client.StreamAsync(request)) { }

        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        var content = payload.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal(JsonValueKind.Array, content.ValueKind);
        Assert.Equal("image_url", content[1].GetProperty("type").GetString());
        Assert.StartsWith("data:image/png;base64,", content[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Fact]
    public async Task OpenAi_MapsUnauthorized()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"error\":{\"message\":\"bad key\"}}", Encoding.UTF8, "application/json")
        });
        var definition = ProviderCatalog.Find("deepseek")!;
        var client = new OpenAiCompatibleClient(new HttpClient(handler), definition, new ProviderConfig { Model = "m" }, "bad");

        var ex = await Assert.ThrowsAsync<ModelException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(Request())) { }
        });
        Assert.Equal(ModelErrorKind.Authentication, ex.Kind);
        Assert.Equal(401, ex.StatusCode);
    }

    [Fact]
    public async Task OpenAi_MapsRateLimitRetryAfter()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":{\"message\":\"slow down\"}}", Encoding.UTF8, "application/json")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return response;
        });
        var definition = ProviderCatalog.Find("deepseek")!;
        var client = new OpenAiCompatibleClient(new HttpClient(handler), definition, new ProviderConfig { Model = "m" }, "k");

        var ex = await Assert.ThrowsAsync<ModelException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(Request())) { }
        });
        Assert.Equal(ModelErrorKind.RateLimited, ex.Kind);
        Assert.Equal(TimeSpan.FromSeconds(7), ex.RetryAfter);
    }

    [Fact]
    public async Task Anthropic_SendsSystemTopLevelAndParsesDeltas()
    {
        var handler = new StubHandler(_ => Sse(
            "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"hello\"}}\n\n" +
            "data: {\"type\":\"message_stop\"}\n\n"));
        var definition = ProviderCatalog.Find("anthropic")!;
        var client = new AnthropicClient(new HttpClient(handler), definition, new ProviderConfig { Model = "claude-test" }, "sk-ant");

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(Request()))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["hello"], chunks);
        Assert.Equal("sk-ant", handler.Requests[0].ApiKeyHeader);
        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("sys", payload.RootElement.GetProperty("system").GetString());
        Assert.Equal("user", payload.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Gemini_ParsesPartsAndUsesModelInPath()
    {
        var handler = new StubHandler(_ => Sse("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hi\"}]}}]}\n\n"));
        var definition = ProviderCatalog.Find("gemini")!;
        var client = new GeminiClient(new HttpClient(handler), definition, new ProviderConfig { Model = "gemini-test" }, "key-1");

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(Request()))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["hi"], chunks);
        Console.WriteLine("GEMINI URL: " + handler.Requests[0].Uri);
        Assert.Contains("test-model", handler.Requests[0].Uri.ToString(), StringComparison.Ordinal);
        Assert.Contains("streamGenerateContent", handler.Requests[0].Uri.ToString());
        Assert.Equal("key-1", handler.Requests[0].ApiKeyHeader);
        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.True(payload.RootElement.TryGetProperty("systemInstruction", out _));
    }

    [Fact]
    public async Task Ollama_ParsesNdjson()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"message\":{\"role\":\"assistant\",\"content\":\"你\"},\"done\":false}\n" +
                "{\"message\":{\"role\":\"assistant\",\"content\":\"好\"},\"done\":true}\n",
                Encoding.UTF8, "application/x-ndjson")
        });
        var definition = ProviderCatalog.Find("ollama")!;
        var client = new OllamaClient(new HttpClient(handler), definition, new ProviderConfig { Model = "qwen3:8b" }, null);

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(Request()))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["你", "好"], chunks);
        Assert.Contains("/api/chat", handler.Requests[0].Uri.ToString());
    }

    [Fact]
    public void Catalog_HasRequiredProvidersAndUniqueIds()
    {
        var all = ProviderCatalog.All;
        Assert.True(all.Count >= 18);
        Assert.Equal(all.Count, all.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var provider in all.Where(p => p.Id != "custom" && p.Id != "azure-openai"))
        {
            Assert.False(string.IsNullOrWhiteSpace(provider.BaseUrl), provider.Id);
            Assert.False(string.IsNullOrWhiteSpace(provider.DefaultModel), provider.Id);
        }
    }

    [Fact]
    public void CloudOnly_HidesLocalModelRuntimes()
    {
        var cloud = ProviderCatalog.CloudOnly;
        Assert.DoesNotContain(cloud, provider => provider.Id == "ollama");
        Assert.DoesNotContain(cloud, provider => provider.Id == "lmstudio");
        Assert.Contains(cloud, provider => provider.Id == "deepseek");
    }

    [Fact]
    public void ProviderRegistry_CreatesClientForEveryProtocol()
    {
        var factory = new ProviderClientFactory(new HttpClient(new StubHandler(_ => Sse("data: [DONE]\n\n"))));
        foreach (var definition in ProviderCatalog.All.Where(p => p.Id is "deepseek" or "anthropic" or "gemini" or "ollama"))
        {
            var client = factory.Create(definition, new ProviderConfig { Model = definition.DefaultModel }, "k");
            Assert.NotNull(client);
        }
    }
}
