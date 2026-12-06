// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Model;

public enum ProviderProtocol
{
    OpenAiCompatible,
    Anthropic,
    Gemini,
    Ollama,
    Fake
}

public enum ProviderAuthStyle
{
    Bearer,
    Header,
    Query,
    None
}

public sealed record ProviderDefinition(
    string Id,
    string DisplayName,
    ProviderProtocol Protocol,
    string BaseUrl,
    string ChatPath,
    ProviderAuthStyle AuthStyle,
    string? AuthHeaderName,
    string DefaultModel,
    IReadOnlyList<string> Models,
    bool SupportsVision,
    bool RequiresKey,
    string? DocsUrl,
    IReadOnlyDictionary<string, string>? ExtraHeaders = null,
    string? Notes = null)
{
    public string ResolveChatPath(string model) =>
        ChatPath.Replace("{model}", Uri.EscapeDataString(model), StringComparison.Ordinal);

    public Uri BuildUri(string model) =>
        new(BaseUrl.TrimEnd('/') + "/" + ResolveChatPath(model).TrimStart('/'));
}
