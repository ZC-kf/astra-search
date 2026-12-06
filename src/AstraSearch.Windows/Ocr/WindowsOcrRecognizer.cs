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
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using CoreOcrLine = AstraSearch.Core.Model.OcrLine;

namespace AstraSearch.Windows.Ocr;

/// <summary>
/// Uses the in-box Windows OCR engine. Probe result: works in an unpackaged
/// desktop process on Windows 11 26200 and needs no model download.
/// </summary>
public sealed class WindowsOcrRecognizer : ITextRecognizer, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private OcrEngine? _engine;
    private string? _languageTag;

    public string EngineName => "Windows.Media.Ocr";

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
            var engine = GetEngine(languageTag);
            var buffer = CryptographicBuffer.CreateFromByteArray(image.Bgra);
            using var softwareBitmap = SoftwareBitmap.CreateCopyFromBuffer(
                buffer,
                BitmapPixelFormat.Bgra8,
                image.Width,
                image.Height,
                BitmapAlphaMode.Ignore);

            var stopwatch = Stopwatch.StartNew();
            var result = await engine.RecognizeAsync(softwareBitmap);
            stopwatch.Stop();
            cancellationToken.ThrowIfCancellationRequested();

            var lines = new List<CoreOcrLine>(result.Lines.Count);
            foreach (var line in result.Lines)
            {
                var text = line.Text ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var bounds = PixelRect.Empty;
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    var wordRect = PixelRect.FromEdges(
                        (int)Math.Floor(r.X),
                        (int)Math.Floor(r.Y),
                        (int)Math.Ceiling(r.X + r.Width),
                        (int)Math.Ceiling(r.Y + r.Height));
                    bounds = bounds.IsEmpty ? wordRect : Union(bounds, wordRect);
                }

                lines.Add(new CoreOcrLine(text, bounds, 0));
            }

            var joined = string.Join("\n", lines.Select(l => TextNormalizer.CollapseCjkSpaces(l.Text)));
            return new OcrTextResult(joined.Trim(), lines, EngineName, stopwatch.Elapsed);
        }
        finally
        {
            _gate.Release();
        }
    }

    private OcrEngine GetEngine(string languageTag)
    {
        if (_engine is not null && string.Equals(_languageTag, languageTag, StringComparison.OrdinalIgnoreCase))
        {
            return _engine;
        }

        OcrEngine? engine = null;
        if (!string.IsNullOrWhiteSpace(languageTag))
        {
            engine = OcrEngine.TryCreateFromLanguage(new Language(languageTag));
        }

        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            throw new InvalidOperationException(
                "系统没有可用的 OCR 语言包。请在 Windows 设置中安装中文或英文语言包后重试。");
        }

        _engine = engine;
        _languageTag = languageTag;
        return engine;
    }

    private static PixelRect Union(PixelRect a, PixelRect b) =>
        PixelRect.FromEdges(
            Math.Min(a.Left, b.Left),
            Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right),
            Math.Max(a.Bottom, b.Bottom));

    public void Dispose() => _gate.Dispose();
}
