// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;

namespace AstraSearch.Windows.Capture;

/// <summary>
/// Pixel-exact one-shot region capture. The overlay must be hidden before the
/// caller invokes this; the controller waits for the compositor.
/// </summary>
public sealed class GdiScreenCapture : IScreenCapture
{
    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int xDest,
        int yDest,
        int width,
        int height,
        IntPtr hdcSrc,
        int xSrc,
        int ySrc,
        uint rop);

    public Task<CapturedImage> CaptureAsync(PixelRect rect, CancellationToken cancellationToken = default)
    {
        if (rect.IsEmpty)
        {
            throw new ArgumentException("Capture rectangle is empty.", nameof(rect));
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var destination = graphics.GetHdc();
                var source = GetDC(IntPtr.Zero);
                try
                {
                    if (!BitBlt(destination, 0, 0, rect.Width, rect.Height, source, rect.Left, rect.Top, SrcCopy | CaptureBlt))
                    {
                        throw new InvalidOperationException("屏幕抓取失败，可能被系统或目标应用阻止。");
                    }
                }
                finally
                {
                    graphics.ReleaseHdc(destination);
                    ReleaseDC(IntPtr.Zero, source);
                }
            }

            var data = bitmap.LockBits(
                new Rectangle(0, 0, rect.Width, rect.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(data.Stride);
                var bytes = new byte[stride * rect.Height];
                if (data.Stride < 0)
                {
                    for (var row = 0; row < rect.Height; row++)
                    {
                        var sourceRow = IntPtr.Add(data.Scan0, row * data.Stride);
                        Marshal.Copy(sourceRow, bytes, row * stride, stride);
                    }
                }
                else
                {
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                }

                return new CapturedImage(rect.Width, rect.Height, stride, bytes, DateTimeOffset.UtcNow);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }, cancellationToken);
    }
}
