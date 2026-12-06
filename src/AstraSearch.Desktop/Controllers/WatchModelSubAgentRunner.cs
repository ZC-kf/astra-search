// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Settings;
using AstraSearch.Core.Watch;

namespace AstraSearch.Desktop.Controllers;

/// <summary>
/// Executes model requests for the parent watch agent and its children.
/// It has no planning or role logic; those belong to WatchAgentCoordinator.
/// </summary>
public sealed class WatchModelSubAgentRunner : IWatchSubAgentRunner
{
    private readonly IModelClient _client;
    private readonly ProviderConfig _config;
    private readonly int _reasoningDepth;

    public WatchModelSubAgentRunner(IModelClient client, ProviderConfig config, int reasoningDepth = 0)
    {
        _client = client;
        _config = config;
        _reasoningDepth = Math.Clamp(reasoningDepth, 0, 100);
    }

    public async Task<string> RunAsync(
        string agentName,
        string systemPrompt,
        string userPrompt,
        ImageAttachment? attachment,
        CancellationToken cancellationToken)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, userPrompt)
        };
        if (attachment is not null)
        {
            messages[^1] = messages[^1] with { Image = attachment };
        }

        var builder = new StringBuilder();
        await foreach (var chunk in _client.StreamAsync(
            new ModelRequest(_config.Model, messages, 1400, 0.2) { ReasoningDepth = _reasoningDepth },
            cancellationToken))
        {
            builder.Append(chunk);
        }

        return builder.ToString();
    }
}
