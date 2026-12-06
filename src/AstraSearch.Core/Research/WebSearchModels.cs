// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Research;

public sealed record WebSearchResult(
    string Title,
    string Url,
    string Snippet);

public sealed record WebResearchSource(
    WebSearchResult Result,
    string Content);

public sealed record WebResearch(
    string Query,
    IReadOnlyList<WebSearchResult> Results,
    IReadOnlyList<WebResearchSource> Sources)
{
    public bool HasSources => Results.Count > 0;
}
