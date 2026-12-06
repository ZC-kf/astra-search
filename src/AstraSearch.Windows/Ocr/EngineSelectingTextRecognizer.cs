// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;

namespace AstraSearch.Windows.Ocr;

/// <summary>
/// Uses Windows OCR by default. If the requested engine is RapidOCR, or the
/// Windows language pack is missing, falls back to the bundled PP-OCRv5 model.
/// </summary>
public sealed class EngineSelectingTextRecognizer : ITextRecognizer, IDisposable
{
    private readonly WindowsOcrRecognizer _windows;
    private readonly RapidOcrRecognizer _rapid;
    private readonly Func<string> _mode;
    private readonly Func<CapturedImage, string, CancellationToken, Task<OcrTextResult>>? _cloud;

    public EngineSelectingTextRecognizer(
        WindowsOcrRecognizer windows,
        RapidOcrRecognizer rapid,
        Func<string> mode,
        Func<CapturedImage, string, CancellationToken, Task<OcrTextResult>>? cloud = null)
    {
        _windows = windows;
        _rapid = rapid;
        _mode = mode;
        _cloud = cloud;
    }

    public string EngineName => string.Equals(_mode(), "cloud", StringComparison.OrdinalIgnoreCase)
        ? "Cloud Vision / " + _rapid.EngineName
        : string.Equals(_mode(), "rapid", StringComparison.OrdinalIgnoreCase)
            ? _rapid.EngineName
            : _windows.EngineName + " / " + _rapid.EngineName;

    public async Task<OcrTextResult> RecognizeAsync(
        CapturedImage image,
        string languageTag,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(_mode(), "cloud", StringComparison.OrdinalIgnoreCase) && _cloud is not null)
        {
            try
            {
                var cloud = await _cloud(image, languageTag, cancellationToken).ConfigureAwait(false);
                if (cloud.Text.Length > 0)
                {
                    return cloud;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // A network/consent failure must not disable selection; local OCR remains.
            }
        }

        if (string.Equals(_mode(), "rapid", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var rapid = await _rapid.RecognizeAsync(image, languageTag, cancellationToken).ConfigureAwait(false);
                if (rapid.Text.Length > 0)
                {
                    return rapid;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // A missing VC++ runtime or model must not disable selection;
                // Windows OCR is the built-in fallback.
            }

            try
            {
                return await _windows.RecognizeAsync(image, languageTag, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                return new OcrTextResult(string.Empty, Array.Empty<OcrLine>(), _windows.EngineName, TimeSpan.Zero);
            }
        }

        try
        {
            var windows = await _windows.RecognizeAsync(image, languageTag, cancellationToken).ConfigureAwait(false);
            if (windows.Text.Length > 0)
            {
                return windows;
            }
        }
        catch (InvalidOperationException)
        {
            // No Windows language pack; the bundled model is the fallback.
        }

        return await _rapid.RecognizeAsync(image, languageTag, cancellationToken).ConfigureAwait(false);
    }

    public bool ReleaseIdle() => _rapid.ReleaseIdle();

    public void Dispose()
    {
        _windows.Dispose();
        _rapid.Dispose();
    }
}
