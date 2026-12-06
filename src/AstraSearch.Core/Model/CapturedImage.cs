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

/// <summary>An immutable BGRA8 crop held in memory. No disk persistence.</summary>
public sealed record CapturedImage(int Width, int Height, int Stride, byte[] Bgra, DateTimeOffset CapturedAt)
{
    public bool IsEmpty =>
        Width <= 0 || Height <= 0 || Stride < Width * 4 || Bgra.Length < Stride * Height;

    public int ByteCount => Stride * Height;

    /// <summary>Crop a local sub-rectangle (coordinates relative to this image).</summary>
    public CapturedImage Crop(PixelRect rect)
    {
        if (rect.Left < 0 || rect.Top < 0 || rect.Right > Width || rect.Bottom > Height ||
            rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rect));
        }

        var stride = rect.Width * 4;
        var bytes = new byte[stride * rect.Height];
        for (var row = 0; row < rect.Height; row++)
        {
            Buffer.BlockCopy(Bgra, (rect.Top + row) * Stride + rect.Left * 4, bytes, row * stride, stride);
        }

        return new CapturedImage(rect.Width, rect.Height, stride, bytes, CapturedAt);
    }

    public static CapturedImage Empty { get; } = new(0, 0, 0, Array.Empty<byte>(), DateTimeOffset.MinValue);
}
