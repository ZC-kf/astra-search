// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraSearch.Core.Model;

namespace AstraSearch.Desktop.Imaging;

public static class BitmapSourceFactory
{
    public static BitmapSource FromCaptured(CapturedImage image)
    {
        var bitmap = BitmapSource.Create(
            image.Width,
            image.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            image.Bgra,
            image.Stride);
        bitmap.Freeze();
        return bitmap;
    }

    public static BitmapSource LoadResource(string relativePath)
    {
        var uri = new Uri("pack://application:,,,/" + relativePath.TrimStart('/'), UriKind.Absolute);
        var decoder = BitmapDecoder.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    public static byte[] ToPngBytes(CapturedImage image)
    {
        var bitmap = FromCaptured(image);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
