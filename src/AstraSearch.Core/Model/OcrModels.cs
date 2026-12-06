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

public sealed record OcrLine(string Text, PixelRect Bounds, double Confidence);

public sealed record OcrTextResult(string Text, IReadOnlyList<OcrLine> Lines, string Engine, TimeSpan Duration)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    public static OcrTextResult Empty(string engine) =>
        new(string.Empty, Array.Empty<OcrLine>(), engine, TimeSpan.Zero);
}
