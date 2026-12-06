// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace AstraSearch.Mac.Services;

/// <summary>
/// Captures the current app selection using the macOS clipboard. The app does
/// not use a private event tap or Accessibility tree injection: it asks System
/// Events to send the standard Cmd+C shortcut, then restores the previous
/// clipboard text. macOS may ask for Accessibility permission on first use.
/// </summary>
public static class MacSelectionService
{
    public static async Task<string> ReadClipboardAsync(TopLevel topLevel)
    {
        var clipboard = topLevel.Clipboard;
        return clipboard is null ? string.Empty : (await clipboard.TryGetTextAsync()) ?? string.Empty;
    }

    public static async Task<string> CaptureSelectedTextAsync(TopLevel topLevel)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return await ReadClipboardAsync(topLevel);
        }

        var clipboard = topLevel.Clipboard;
        var previous = clipboard is null ? null : await clipboard.TryGetTextAsync();
        var copy = await ProcessRunner.RunAsync(
            "/usr/bin/osascript",
            ["-e", "tell application \"System Events\" to keystroke \"c\" using command down"]);
        if (copy.ExitCode != 0)
        {
            return string.Empty;
        }

        await Task.Delay(180);
        var selection = await ProcessRunner.RunAsync("/usr/bin/pbpaste", []);
        if (clipboard is not null && previous is not null)
        {
            try
            {
                await clipboard.SetTextAsync(previous);
            }
            catch
            {
                // Restoring the clipboard is best effort. The captured text is
                // already in memory and must not be discarded because a
                // clipboard lock was held by another app.
            }
        }

        return selection.ExitCode == 0 ? selection.Stdout.Trim() : string.Empty;
    }

    public static async Task<byte[]?> CaptureScreenRegionAsync()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        var path = Path.Combine(Path.GetTempPath(), "astra-mac-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var result = await ProcessRunner.RunAsync(
                "/usr/sbin/screencapture",
                ["-i", "-x", "-t", "png", path]);
            if (result.ExitCode != 0 || !File.Exists(path))
            {
                return null;
            }

            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // The temp screenshot is removed best effort. It is never
                // written to the Astra settings or capture directory.
            }
        }
    }
}
