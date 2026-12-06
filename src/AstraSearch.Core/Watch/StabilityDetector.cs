// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Watch;

/// <summary>
/// A revision exists only when the same non-empty normalized text is observed
/// twice at least <see cref="RequiredGap"/> apart and differs from the last
/// stable text. A → B → A therefore yields three stable revisions.
/// </summary>
public sealed class StabilityDetector
{
    private string _lastObservation = string.Empty;
    private DateTimeOffset? _lastObservedAt;
    private string _lastStable = string.Empty;

    public TimeSpan RequiredGap { get; set; } = TimeSpan.FromMilliseconds(500);

    public string LastStable => _lastStable;

    public void Reset(string? baseline = null)
    {
        _lastStable = TextNormalizer.Normalize(baseline);
        _lastObservation = string.Empty;
        _lastObservedAt = null;
    }

    public bool Observe(string? rawText, DateTimeOffset at, out string stableText)
    {
        var text = TextNormalizer.Normalize(rawText);
        stableText = string.Empty;

        if (text.Length == 0)
        {
            _lastObservation = text;
            _lastObservedAt = at;
            return false;
        }

        if (string.Equals(text, _lastObservation, StringComparison.Ordinal) &&
            _lastObservedAt is { } previous &&
            at - previous >= RequiredGap &&
            !string.Equals(text, _lastStable, StringComparison.Ordinal))
        {
            _lastStable = text;
            stableText = text;
            _lastObservation = text;
            _lastObservedAt = at;
            return true;
        }

        if (!string.Equals(text, _lastObservation, StringComparison.Ordinal))
        {
            _lastObservation = text;
            _lastObservedAt = at;
        }

        return false;
    }
}
