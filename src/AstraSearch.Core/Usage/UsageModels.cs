// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AstraSearch.Core.Usage;

/// <summary>
/// Estimated token/cost metadata for one model request. No prompt or answer
/// text is stored in the ledger; only counts and provider identifiers.
/// </summary>
public sealed record UsageEntry(
    DateTimeOffset At,
    string ProviderId,
    string Model,
    int InputTokens,
    int OutputTokens,
    string Source)
{
    public int TotalTokens => Math.Max(0, InputTokens) + Math.Max(0, OutputTokens);

    /// <summary>
    /// Estimated USD cost captured when the request completed. Keeping this
    /// with the entry makes today's total stable across selections and price
    /// catalog refreshes.
    /// </summary>
    public decimal? EstimatedCostUsd { get; init; }
}

public static class TokenEstimator
{
    /// <summary>
    /// Conservative mixed CJK/Latin estimate. This is deliberately labelled as
    /// an estimate in the UI; it does not claim to use the provider tokenizer.
    /// </summary>
    public static int Estimate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        return Math.Max(1, (int)Math.Ceiling(text.Length / 1.5));
    }

    public static int Estimate(IEnumerable<string?> parts) =>
        parts.Where(part => !string.IsNullOrEmpty(part)).Sum(part => Estimate(part));
}
