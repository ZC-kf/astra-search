// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;

namespace AstraSearch.Core.Settings;

/// <summary>
/// Appearance of the frozen-selection stage. The selected rectangle stays
/// sharp; the rest of the monitor is tinted and can optionally be blurred.
/// Normal selections and watch selections are stored independently.
/// </summary>
public sealed class SelectionDimSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>RGB hex in #RRGGBB form. Alpha is applied separately by Opacity.</summary>
    public string Color { get; set; } = "#6B7280";

    public double Opacity { get; set; } = 0.18;

    /// <summary>Blur radius in device-independent pixels; 0 keeps the backdrop sharp.</summary>
    public double Blur { get; set; }

    public void Normalize()
    {
        Color = NormalizeColor(Color);
        Opacity = Math.Clamp(Opacity, 0, 0.85);
        Blur = Math.Clamp(Blur, 0, 20);
    }

    public static string NormalizeColor(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length == 7 && text[0] == '#' &&
            int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return "#" + text[1..].ToUpperInvariant();
        }

        return "#6B7280";
    }
}
