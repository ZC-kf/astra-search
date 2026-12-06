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

public static class ImageAttachmentFactory
{
    /// <summary>
    /// Builds a vision attachment that is fast to upload. The watched frame is
    /// still available locally at full resolution; the model only needs enough
    /// pixels to read the UI and locate controls.
    /// </summary>
    public static ImageAttachment? FromCaptured(
        CapturedImage? image,
        int maxEdge = 1600,
        int jpegQuality = 82)
    {
        if (image is null || image.IsEmpty)
        {
            return null;
        }

        var source = BitmapSourceFactory.FromCaptured(image);
        var longest = Math.Max(image.Width, image.Height);
        if (longest > maxEdge)
        {
            var scale = maxEdge / (double)longest;
            var scaled = new TransformedBitmap(
                source,
                new ScaleTransform(scale, scale));
            scaled.Freeze();
            source = scaled;
        }

        var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 60, 95) };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new ImageAttachment(stream.ToArray(), "image/jpeg");
    }
}
