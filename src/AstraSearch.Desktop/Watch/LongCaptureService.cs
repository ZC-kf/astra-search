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
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Storage;

namespace AstraSearch.Desktop.Watch;

public sealed record LongCaptureResult(
    string Path,
    int Pages,
    int Width,
    int Height,
    string Note);

/// <summary>
/// Experimental browser/page long screenshot. It does not inject scripts or
/// use browser APIs: it scrolls the foreground window at the watched region
/// and stitches the captured frames by finding their vertical overlap.
/// Sticky headers and pages that animate while scrolling can still produce
/// seams, so callers must present this as a best-effort capture.
/// </summary>
public sealed class LongCaptureService
{
    private readonly IScreenCapture _capture;
    private readonly string? _outputDirectory;

    public LongCaptureService(IScreenCapture capture, string? outputDirectory = null)
    {
        _capture = capture;
        _outputDirectory = outputDirectory;
    }

    public async Task<LongCaptureResult> CaptureAsync(
        PixelRect region,
        int maxPages = 6,
        int scrollNotches = 3,
        CancellationToken cancellationToken = default)
    {
        if (region.IsEmpty)
        {
            throw new ArgumentException("长图区域为空。", nameof(region));
        }

        maxPages = Math.Clamp(maxPages, 2, 10);
        scrollNotches = Math.Clamp(scrollNotches, 1, 20);
        var pages = new List<CapturedImage>(maxPages);
        var first = await _capture.CaptureAsync(region, cancellationToken).ConfigureAwait(false);
        if (first.IsEmpty)
        {
            throw new InvalidOperationException("无法截取当前区域。");
        }

        pages.Add(first);
        var lastImage = first;
        var stoppedAtBottom = false;
        for (var page = 1; page < maxPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ScrollAt(region, -scrollNotches))
            {
                break;
            }

            await Task.Delay(650, cancellationToken).ConfigureAwait(false);
            var next = await _capture.CaptureAsync(region, cancellationToken).ConfigureAwait(false);
            if (next.IsEmpty)
            {
                break;
            }

            if (ImagesNearlyEqual(lastImage, next))
            {
                // A viewport-sized PageDown fallback can skip several sections
                // and makes the stitched image discontinuous. Treat an
                // unchanged wheel frame as the end of the scrollable content;
                // the caller can run the capture again after focusing the page.
                stoppedAtBottom = true;
                break;
            }


            pages.Add(next);
            lastImage = next;
        }

        var stitched = Stitch(pages);
        if (pages.Count > 1)
        {
            try
            {
                // The capture scrolls the source page upward one viewport per
                // stitched screenshot. Put it back near the user's starting
                // position; this is best-effort because wheel scrolling is not
                // guaranteed to have a perfectly reversible page offset.
                ScrollAt(region, scrollNotches * (pages.Count - 1));
                await Task.Delay(120, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Capture already succeeded; a scroll restore failure must not
                // discard the stitched image.
            }
        }

        var directory = CaptureStorage.Resolve(_outputDirectory);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"long-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.png");
        SavePng(stitched, path);

        var note = stoppedAtBottom
            ? $"已到页面底部或内容不再变化，共拼接 {pages.Count} 屏。"
            : $"已拼接 {pages.Count} 屏；如果页面还有内容，可再次点击长图继续。";
        return new LongCaptureResult(path, pages.Count, stitched.Width, stitched.Height, note);
    }

    private static CapturedImage Stitch(IReadOnlyList<CapturedImage> pages)
    {
        var width = pages.Min(image => image.Width);
        var segments = new List<(CapturedImage Image, int SkipRows)>();
        var totalHeight = pages[0].Height;
        segments.Add((pages[0], 0));

        for (var index = 1; index < pages.Count; index++)
        {
            var previous = pages[index - 1];
            var current = pages[index];
            var overlap = FindVerticalOverlap(previous, current);
            var skip = Math.Clamp(overlap, 0, current.Height - 1);
            var added = current.Height - skip;
            if (added <= 0)
            {
                continue;
            }

            segments.Add((current, skip));
            totalHeight += added;
        }

        var stride = width * 4;
        var bytes = new byte[stride * totalHeight];
        var destinationRow = 0;
        foreach (var segment in segments)
        {
            var image = segment.Image;
            var copyStride = Math.Min(image.Stride, stride);
            for (var row = segment.SkipRows; row < image.Height; row++)
            {
                Buffer.BlockCopy(
                    image.Bgra,
                    row * image.Stride,
                    bytes,
                    destinationRow * stride,
                    copyStride);
                destinationRow++;
            }
        }

        return new CapturedImage(width, totalHeight, stride, bytes, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Fingerprint filtering alone is too coarse for a long, mostly empty
    /// page: a real scroll can change only one or two of its 64 bits. Compare
    /// sampled pixels as the stop condition instead, so a page that stopped
    /// moving is not mistaken for one that merely has similar content.
    /// </summary>
    private static bool ImagesNearlyEqual(CapturedImage first, CapturedImage second)
    {
        if (first.Width != second.Width || first.Height != second.Height)
        {
            return false;
        }

        var stepX = Math.Max(1, first.Width / 64);
        var stepY = Math.Max(1, first.Height / 48);
        long total = 0;
        var samples = 0;
        for (var y = 0; y < first.Height; y += stepY)
        {
            var firstOffset = y * first.Stride;
            var secondOffset = y * second.Stride;
            for (var x = 0; x < first.Width; x += stepX)
            {
                var index = x * 4;
                total += Math.Abs(first.Bgra[firstOffset + index] - second.Bgra[secondOffset + index]);
                total += Math.Abs(first.Bgra[firstOffset + index + 1] - second.Bgra[secondOffset + index + 1]);
                total += Math.Abs(first.Bgra[firstOffset + index + 2] - second.Bgra[secondOffset + index + 2]);
                samples++;
            }
        }

        return samples > 0 && total / (samples * 3.0) <= 2.5;
    }

    private static int FindVerticalOverlap(CapturedImage previous, CapturedImage current)
    {
        var height = Math.Min(previous.Height, current.Height);
        var maxOffset = height - 4;
        if (maxOffset <= 4)
        {
            return 0;
        }

        // Pick the smallest average pixel difference, not the first
        // "almost matching" overlap. Repetitive pages (cards, lists, docs)
        // otherwise look like a near-perfect match at almost any offset.
        var bestOffset = 4;
        var bestScore = double.MaxValue;
        for (var offset = 4; offset <= maxOffset; offset += 4)
        {
            var score = OverlapScore(previous, current, offset);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = offset;
            }
        }

        var fineStart = Math.Max(1, bestOffset - 6);
        var fineEnd = Math.Min(maxOffset, bestOffset + 6);
        for (var offset = fineStart; offset <= fineEnd; offset++)
        {
            var score = OverlapScore(previous, current, offset);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = offset;
            }
        }

        // Returning the number of rows shared by both frames.
        return Math.Clamp(height - bestOffset, 0, height - 1);
    }

    private static double OverlapScore(CapturedImage previous, CapturedImage current, int offset)
    {
        var height = Math.Min(previous.Height, current.Height) - offset;
        if (height <= 0)
        {
            return double.MaxValue;
        }

        long total = 0;
        var samples = 0;
        for (var y = 0; y < height; y += 6)
        {
            total += RowDifference(previous, y + offset, current, y);
            samples++;
        }

        return samples == 0 ? double.MaxValue : (double)total / samples;
    }

    private static int RowDifference(CapturedImage first, int firstRow, CapturedImage second, int secondRow)
    {
        var width = Math.Min(first.Width, second.Width);
        var step = Math.Max(4, width / 64) * 4;
        var total = 0;
        var samples = 0;
        var firstOffset = firstRow * first.Stride;
        var secondOffset = secondRow * second.Stride;
        for (var x = 0; x + 4 <= width * 4; x += step)
        {
            total += Math.Abs(first.Bgra[firstOffset + x] - second.Bgra[secondOffset + x]);
            total += Math.Abs(first.Bgra[firstOffset + x + 1] - second.Bgra[secondOffset + x + 1]);
            total += Math.Abs(first.Bgra[firstOffset + x + 2] - second.Bgra[secondOffset + x + 2]);
            samples++;
        }

        return samples == 0 ? int.MaxValue : total / (samples * 3);
    }

    private static void SavePng(CapturedImage image, string path)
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
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static bool ScrollAt(PixelRect region, int notches)
    {
        var x = region.Left + region.Width / 2;
        var y = region.Top + region.Height / 2;

        // UIA ScrollPattern / window messages do not move the physical mouse.
        // Long capture remains usable while the user keeps their pointer.
        var scrolled = VirtualInput.Scroll(x, y, notches);
        Thread.Sleep(140);
        return scrolled;
    }
}
