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
using AstraSearch.Core.Model;

namespace AstraSearch.Windows.Capture;

/// <summary>
/// Reads a target window through PrintWindow. It never moves the cursor,
/// changes focus or reads the screen compositor, so a watch task can keep
/// observing while another application is in front.
/// </summary>
public static class WindowCapture
{
    private const uint PwRenderFullContent = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hDc, uint flags);

    public static Task<CapturedImage> CaptureAsync(
        nint windowHandle,
        PixelRect region,
        CancellationToken cancellationToken = default)
    {
        if (windowHandle == 0 || region.IsEmpty)
        {
            return Task.FromResult(CapturedImage.Empty);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!GetWindowRect(windowHandle, out var windowRect))
            {
                throw new InvalidOperationException("无法读取来源窗口尺寸。");
            }

            var width = Math.Max(0, windowRect.Right - windowRect.Left);
            var height = Math.Max(0, windowRect.Bottom - windowRect.Top);
            if (width == 0 || height == 0)
            {
                return CapturedImage.Empty;
            }

            using var full = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(full))
            {
                var hdc = graphics.GetHdc();
                try
                {
                    if (!PrintWindow(windowHandle, hdc, PwRenderFullContent))
                    {
                        throw new InvalidOperationException(
                            "来源窗口不支持后台截图；请关闭后台执行或把窗口切到前台。");
                    }
                }
                finally
                {
                    graphics.ReleaseHdc(hdc);
                }
            }

            var cropX = Math.Clamp(region.Left - windowRect.Left, 0, Math.Max(0, width - 1));
            var cropY = Math.Clamp(region.Top - windowRect.Top, 0, Math.Max(0, height - 1));
            var cropWidth = Math.Min(region.Width, width - cropX);
            var cropHeight = Math.Min(region.Height, height - cropY);
            if (cropWidth <= 0 || cropHeight <= 0)
            {
                return CapturedImage.Empty;
            }

            using var crop = full.Clone(
                new Rectangle(cropX, cropY, cropWidth, cropHeight),
                PixelFormat.Format32bppArgb);
            var data = crop.LockBits(
                new Rectangle(0, 0, cropWidth, cropHeight),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(data.Stride);
                var bytes = new byte[stride * cropHeight];
                if (data.Stride < 0)
                {
                    for (var row = 0; row < cropHeight; row++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, row * data.Stride), bytes, row * stride, stride);
                    }
                }
                else
                {
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                }

                var result = new CapturedImage(
                    cropWidth,
                    cropHeight,
                    stride,
                    bytes,
                    DateTimeOffset.UtcNow);
                if (IsLikelyBlank(result))
                {
                    throw new InvalidOperationException(
                        "来源窗口返回空白后台画面；请关闭后台执行或把窗口切到前台。");
                }

                return result;
            }
            finally
            {
                crop.UnlockBits(data);
            }
        }, cancellationToken);
    }

    private static bool IsLikelyBlank(CapturedImage image)
    {
        // PrintWindow on GPU-only surfaces can succeed with an all-zero bitmap.
        // Sample a sparse grid instead of scanning every pixel on each frame.
        if (image.Bgra.Length < 16)
        {
            return true;
        }

        var nonZero = 0;
        var samples = 0;
        for (var y = 0; y < image.Height; y += Math.Max(1, image.Height / 16))
        {
            for (var x = 0; x < image.Width; x += Math.Max(1, image.Width / 16))
            {
                var offset = y * image.Stride + x * 4;
                if (offset + 3 >= image.Bgra.Length)
                {
                    continue;
                }

                samples++;
                if (image.Bgra[offset] != 0 ||
                    image.Bgra[offset + 1] != 0 ||
                    image.Bgra[offset + 2] != 0 ||
                    image.Bgra[offset + 3] != 0)
                {
                    nonZero++;
                }
            }
        }

        return samples > 0 && nonZero == 0;
    }
}
