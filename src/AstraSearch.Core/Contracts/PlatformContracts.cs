// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Contracts;

public interface ITextRecognizer
{
    string EngineName { get; }

    Task<OcrTextResult> RecognizeAsync(
        CapturedImage image,
        string languageTag,
        CancellationToken cancellationToken = default);
}

public interface IScreenCapture
{
    Task<CapturedImage> CaptureAsync(PixelRect rect, CancellationToken cancellationToken = default);
}

public interface IClipboardService
{
    Task SetTextAsync(string text, CancellationToken cancellationToken = default);
}

public interface IStartupService
{
    bool IsEnabled { get; }
    void SetEnabled(bool enabled);
}

public interface ISecretStore
{
    Task<string?> GetAsync(string name, CancellationToken cancellationToken = default);
    Task SetAsync(string name, string value, CancellationToken cancellationToken = default);
    Task RemoveAsync(string name, CancellationToken cancellationToken = default);
}

public sealed record FillTarget(
    nint WindowHandle,
    int ProcessId,
    string ProcessName,
    string WindowTitle,
    int[] RuntimeId,
    string ControlType,
    string Name,
    bool IsEnabled,
    bool IsOffscreen,
    bool IsPassword,
    bool IsReadOnly,
    bool SupportsValuePattern,
    string CurrentValue,
    bool IsSingleLine)
{
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) ? $"{ProcessName} · {ControlType}" : $"{ProcessName} · {Name}";

    public bool IsWritableEmptySingleLine =>
        IsEnabled && !IsOffscreen && !IsPassword && !IsReadOnly &&
        SupportsValuePattern && IsSingleLine && string.IsNullOrEmpty(CurrentValue);
}

public sealed record FillWriteResult(bool Verified, bool PossiblyWritten, string? Error);
