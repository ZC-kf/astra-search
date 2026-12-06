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

/// <summary>Physical-pixel rectangle. Left/Top are inclusive; Right/Bottom are exclusive.</summary>
public readonly record struct PixelRect
{
    public PixelRect(int left, int top, int width, int height)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public int Area => IsEmpty ? 0 : Width * Height;

    public static PixelRect Empty => new(0, 0, 0, 0);

    public static PixelRect FromEdges(int left, int top, int right, int bottom)
    {
        var l = Math.Min(left, right);
        var t = Math.Min(top, bottom);
        var r = Math.Max(left, right);
        var b = Math.Max(top, bottom);
        return new PixelRect(l, t, r - l, b - t);
    }

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    public bool Contains(PixelRect other) =>
        !other.IsEmpty && other.Left >= Left && other.Top >= Top &&
        other.Right <= Right && other.Bottom <= Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        var l = Math.Max(Left, other.Left);
        var t = Math.Max(Top, other.Top);
        var r = Math.Min(Right, other.Right);
        var b = Math.Min(Bottom, other.Bottom);
        return r <= l || b <= t ? Empty : FromEdges(l, t, r, b);
    }

    public PixelRect Offset(int dx, int dy) => new(Left + dx, Top + dy, Width, Height);

    public PixelRect Inflate(int dx, int dy) => new(Left - dx, Top - dy, Width + dx * 2, Height + dy * 2);

    public PixelRect Deflate(int dx, int dy) => Inflate(-dx, -dy);

    public override string ToString() => $"{Left},{Top} {Width}x{Height}";
}
