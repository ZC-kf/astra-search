// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Runtime.CompilerServices;
using AstraSearch.Core.Model;
using AstraSearch.Core.Research;
using AstraSearch.Core.Session;
using AstraSearch.Core.Settings;
using AstraSearch.Providers;

namespace AstraSearch.Mac.Services;

public sealed class MacAnswerService
{
    private const string MacSystemPrompt = """
        你是 Astra Search 的 macOS 屏幕 AI 助手。用户会给你一段从屏幕选中的文字，
        或者一张框选截图。请把它当作需要理解的材料，而不是只按固定模板作答。
        如果是问题，直接回答；如果是陈述或文章，解释它是什么、关键概念和背景；
        如果是代码或报错，说明原因和可执行的修复方向；如果是外语，先给出简体中文
        翻译再解释。不要复述用户没有问的截图内容，不要编造看不清的信息。
        使用简体中文，除非选区本身要求其他语言。输出纯文本，不使用 Markdown 标记。
        """;

    private readonly MacSettings _settings;
    private readonly string _apiKey;

    public MacAnswerService(MacSettings settings, string apiKey)
    {
        _settings = settings;
        _apiKey = apiKey;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string selection,
        byte[]? image,
        bool search,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(selection) && image is null)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new InvalidOperationException("请先在设置中保存 API Key。");
        }

        var question = string.IsNullOrWhiteSpace(selection)
            ? "请解释这张选区图片中的内容。"
            : "请解释以下选区内容：\n" + selection;

        WebResearch? research = null;
        if (search)
        {
            research = await TryResearchAsync(selection, cancellationToken).ConfigureAwait(false);
            if (research is not null)
            {
                question += "\n\n" + SearchResearchFormatter.BuildPrompt(research);
            }
        }

        var definition = new ProviderDefinition(
            "mac-custom",
            _settings.ProviderName,
            ProviderProtocol.OpenAiCompatible,
            _settings.BaseUrl,
            "chat/completions",
            ProviderAuthStyle.Bearer,
            "Authorization",
            _settings.Model,
            [_settings.Model],
            true,
            true,
            null);
        var config = new ProviderConfig
        {
            ProviderId = "mac-custom",
            ApiKeyName = "Mac",
            BaseUrl = _settings.BaseUrl,
            DisplayName = _settings.ProviderName,
            IsCustom = true,
            Model = _settings.Model,
            KeyRef = null
        };
        var client = new ProviderClientFactory().Create(definition, config, _apiKey);
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, search
                ? ProductPrompts.SearchExplainSystemPrompt
                : MacSystemPrompt),
            new(
                ChatRole.User,
                question,
                image is null ? null : new ImageAttachment(image, "image/png"))
        };
        var request = new ModelRequest(
            _settings.Model,
            messages,
            MaxOutputTokens: 1600,
            Temperature: 0.25);

        await foreach (var chunk in client.StreamAsync(request, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(chunk))
            {
                yield return chunk;
            }
        }
    }

    private static async Task<WebResearch?> TryResearchAsync(
        string selection,
        CancellationToken cancellationToken)
    {
        var query = SearchQueryBuilder.FromSelection(selection);
        if (string.IsNullOrWhiteSpace(query))
        {
            query = SearchQueryBuilder.ForImageFallback();
        }

        try
        {
            var search = new WebSearchService();
            var results = await search.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            if (results.Count == 0)
            {
                return null;
            }

            var sources = await search.FetchSourcesAsync(
                results,
                3,
                1800,
                cancellationToken).ConfigureAwait(false);
            return new WebResearch(query, results, sources);
        }
        catch
        {
            // A search outage must not prevent the ordinary answer path. The
            // UI can still show the model's explanation without sources.
            return null;
        }
    }
}
