// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Numerics;
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Watch;

/// <summary>
/// Small perceptual fingerprint used to skip OCR when a monitoring region only
/// changed by carets, antialiasing or other pixel noise. A 32x16 luminance grid
/// is cheap to compute and stable across tiny visual changes.
/// </summary>
public static class ImageFingerprint
{
    public static ulong Compute(CapturedImage image, int columns = 8, int rows = 8)
    {
        if (image.IsEmpty)
        {
            return 0;
        }

        columns = Math.Clamp(columns, 4, 64);
        rows = Math.Clamp(rows, 2, 64);
        var cells = new int[columns * rows];
        var counts = new int[columns * rows];
        var stepX = Math.Max(1, image.Width / (columns * 4));
        var stepY = Math.Max(1, image.Height / (rows * 4));
        for (var y = 0; y < image.Height; y += stepY)
        {
            var row = Math.Min(rows - 1, y * rows / image.Height);
            var offset = y * image.Stride;
            for (var x = 0; x < image.Width; x += stepX)
            {
                var column = Math.Min(columns - 1, x * columns / image.Width);
                var index = row * columns + column;
                var pixel = offset + x * 4;
                // BGRA luminance approximation; alpha is ignored for this UI use.
                cells[index] += (image.Bgra[pixel + 2] * 30 + image.Bgra[pixel + 1] * 59 + image.Bgra[pixel] * 11) / 100;
                counts[index]++;
            }
        }

        var bits = 0UL;
        var total = 0;
        var nonEmpty = 0;
        for (var i = 0; i < cells.Length; i++)
        {
            if (counts[i] == 0)
            {
                continue;
            }

            total += cells[i] / counts[i];
            nonEmpty++;
        }

        var threshold = nonEmpty == 0 ? 0 : total / nonEmpty;
        for (var i = 0; i < cells.Length && i < 64; i++)
        {
            if (counts[i] > 0 && cells[i] / counts[i] >= threshold)
            {
                bits |= 1UL << i;
            }
        }

        return bits;
    }

    public static int Distance(ulong left, ulong right) =>
        BitOperations.PopCount(left ^ right);

    public static bool IsSimilar(ulong left, ulong right, int tolerance = 2) =>
        Distance(left, right) <= Math.Max(0, tolerance);
}
