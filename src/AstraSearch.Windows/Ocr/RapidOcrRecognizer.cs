// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;
using RapidOcrNet;
using SkiaSharp;

namespace AstraSearch.Windows.Ocr;

/// <summary>
/// PP-OCRv5 Chinese recognizer. The NuGet package supplies det/cls; the
/// Chinese rec model and dict are copied to models/v5 by the build.
/// </summary>
public sealed class RapidOcrRecognizer : ITextRecognizer, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RapidOcr? _engine;

    public string EngineName => "RapidOCR PP-OCRv5";

    public async Task<OcrTextResult> RecognizeAsync(
        CapturedImage image,
        string languageTag,
        CancellationToken cancellationToken = default)
    {
        if (image.IsEmpty)
        {
            return OcrTextResult.Empty(EngineName);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // ONNX inference is CPU-heavy and must never run on the WPF
            // dispatcher. Keep the engine gate held while the worker runs so
            // two OCR requests cannot initialize the same model concurrently.
            return await Task.Run(() => RecognizeCore(image, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private OcrTextResult RecognizeCore(CapturedImage image, CancellationToken cancellationToken)
    {
        var engine = EnsureEngine();

        // Thin strips (a single line selected tightly) are resized to a very
        // small height by the detector. Pad them with white to at least 120px
        // so the text keeps enough pixels after the detector's 960px resize.
        const int minSide = 120;
        var padX = Math.Max(0, (minSide - image.Width) / 2);
        var padY = Math.Max(0, (minSide - image.Height) / 2);

        using var bitmap = new SKBitmap(new SKImageInfo(image.Width + padX * 2, image.Height + padY * 2, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        var destination = IntPtr.Add(bitmap.GetPixels(), padY * bitmap.RowBytes + padX * 4);
        var rowBytes = image.Width * 4;
        for (var y = 0; y < image.Height; y++)
        {
            Marshal.Copy(image.Bgra, y * image.Stride, IntPtr.Add(destination, y * bitmap.RowBytes), rowBytes);
        }

        var options = RapidOcrOptions.Default;
        if (image.Width > options.LimitSideLen)
        {
            var limit = Math.Min(2048, image.Width);
            options = options with
            {
                LimitSideLen = limit,
                MaxSideLen = Math.Max(options.MaxSideLen, limit)
            };
        }

        var stopwatch = Stopwatch.StartNew();
        var result = engine.Detect(bitmap, options, cancellationToken);
        stopwatch.Stop();
        cancellationToken.ThrowIfCancellationRequested();

        var lines = new List<OcrLine>(result.TextBlocks.Length);
        foreach (var block in result.TextBlocks)
        {
            if (string.IsNullOrWhiteSpace(block.Text))
            {
                continue;
            }

            var bounds = PixelRect.Empty;
            foreach (var point in block.BoxPoints)
            {
                var x = Math.Clamp(point.X - padX, 0, image.Width - 1);
                var y = Math.Clamp(point.Y - padY, 0, image.Height - 1);
                if (bounds.IsEmpty)
                {
                    bounds = new PixelRect(x, y, 1, 1);
                }
                else
                {
                    var left = Math.Min(bounds.Left, x);
                    var top = Math.Min(bounds.Top, y);
                    var right = Math.Max(bounds.Right, x);
                    var bottom = Math.Max(bounds.Bottom, y);
                    bounds = PixelRect.FromEdges(left, top, right, bottom);
                }
            }

            var confidence = block.CharScores is { Length: > 0 } scores ? scores.Average() : 0;
            lines.Add(new OcrLine(block.Text, bounds, confidence));
        }

        var text = string.Join("\n", lines.Select(l => TextNormalizer.CollapseCjkSpaces(l.Text))).Trim();
        return new OcrTextResult(text, lines, EngineName, stopwatch.Elapsed);
    }

    private RapidOcr EnsureEngine()
    {
        if (_engine is not null)
        {
            return _engine;
        }

        var baseDir = Path.Combine(AppContext.BaseDirectory, "models", "v5");
        var det = Path.Combine(baseDir, "ch_PP-OCRv5_mobile_det.onnx");
        var cls = Path.Combine(baseDir, "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx");
        var rec = Path.Combine(baseDir, "ch_PP-OCRv5_rec_mobile.onnx");
        var dict = Path.Combine(baseDir, "ppocrv5_dict.txt");
        foreach (var path in new[] { det, cls, rec, dict })
        {
            if (!File.Exists(path))
            {
                throw new InvalidOperationException("RapidOCR 模型缺失：" + path);
            }
        }

        var engine = new RapidOcr();
        engine.InitModels(det, cls, rec, dict, 2);
        _engine = engine;
        return engine;
    }

    /// <summary>
    /// Drop the ONNX model after an idle selection session. The next OCR call
    /// initializes it again; this keeps a tray-resident copy from holding
    /// hundreds of megabytes after the overlay is closed.
    /// </summary>
    public bool ReleaseIdle()
    {
        if (!_gate.Wait(0))
        {
            return false;
        }

        try
        {
            if (_engine is null)
            {
                return false;
            }

            _engine.Dispose();
            _engine = null;
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _engine?.Dispose();
        _gate.Dispose();
    }
}
