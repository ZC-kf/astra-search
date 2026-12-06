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

namespace AstraSearch.Desktop.Storage;

public sealed record RuntimeCacheSummary(int Files, long Bytes);

/// <summary>
/// Removes only Astra's disposable runtime files. Settings, usage totals, API
/// key references, tasks, glossaries and user capture folders are explicitly
/// excluded so clearing cache never removes something the user chose to keep.
/// </summary>
public static class RuntimeCacheCleaner
{
    private static readonly string[] RootCacheFiles =
    [
        "pricing-cache.json",
        "pricing-cache.time",
        "diagnostics.log.1",
        "theme.log",
        "agent.log"
    ];

    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AstraSearch");

    public static RuntimeCacheSummary Inspect()
    {
        var files = Enumerate().ToArray();
        long bytes = 0;
        foreach (var file in files)
        {
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch
            {
                // A file can disappear between enumeration and measurement.
            }
        }

        return new RuntimeCacheSummary(files.Length, bytes);
    }

    public static RuntimeCacheSummary Clear()
    {
        var removed = 0;
        long freed = 0;
        foreach (var path in Enumerate())
        {
            try
            {
                var size = new FileInfo(path).Length;
                File.Delete(path);
                removed++;
                freed += size;
            }
            catch
            {
                // Locked or already removed files are harmless; keep going.
            }
        }

        return new RuntimeCacheSummary(removed, freed);
    }

    /// <summary>
    /// Count Astra-generated screenshots and recordings in the configured
    /// capture directory. Only known filename prefixes and media extensions
    /// are included; other user files are left alone.
    /// </summary>
    public static RuntimeCacheSummary InspectCaptures(string? captureDirectory)
    {
        var directory = CaptureStorage.Resolve(captureDirectory);
        var files = EnumerateCaptures(directory).ToArray();
        long bytes = 0;
        foreach (var file in files)
        {
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch
            {
                // File can disappear while the user is inspecting.
            }
        }

        return new RuntimeCacheSummary(files.Length, bytes);
    }

    /// <summary>
    /// Delete only Astra-generated capture files in the configured directory.
    /// The caller must opt in explicitly; settings, tasks and unrelated files
    /// are never touched.
    /// </summary>
    public static RuntimeCacheSummary ClearCaptures(string? captureDirectory)
    {
        var directory = CaptureStorage.Resolve(captureDirectory);
        var removed = 0;
        long freed = 0;
        foreach (var path in EnumerateCaptures(directory))
        {
            try
            {
                var size = new FileInfo(path).Length;
                File.Delete(path);
                removed++;
                freed += size;
            }
            catch
            {
                // A recording may still be open; skip it and continue.
            }
        }

        return new RuntimeCacheSummary(removed, freed);
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("0.#") + " KB";
        }

        return (bytes / (1024.0 * 1024.0)).ToString("0.##") + " MB";
    }

    private static IEnumerable<string> Enumerate()
    {
        var root = DataDirectory;
        if (!Directory.Exists(root))
        {
            yield break;
        }

        foreach (var name in RootCacheFiles)
        {
            var path = Path.Combine(root, name);
            if (File.Exists(path))
            {
                yield return path;
            }
        }

        // Only known cache files above are safe to delete. Do not sweep the
        // data root for *.tmp: settings, usage, tasks and secrets use temp
        // files in the same directory and a concurrent save must not lose
        // the user's real data.
        // Selection context images are temporary copies made for an external
        // Agent. User-visible screenshots live under the configured capture
        // directory and are never touched here.
        var context = Path.Combine(root, "agent-context");
        foreach (var path in EnumerateSafely(context, "selection-*.png"))
        {
            yield return path;
        }
    }

    private static IEnumerable<string> EnumerateSafely(string directory, string pattern)
    {
        if (!Directory.Exists(directory))
        {
            return Array.Empty<string>();
        }

        try
        {
            return Directory.GetFiles(directory, pattern);
        }
        catch
        {
            // A locked directory must not make cache inspection fail.
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> EnumerateCaptures(string directory)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        var root = Path.GetPathRoot(directory);
        if (string.IsNullOrWhiteSpace(root) ||
            string.Equals(
                Path.TrimEndingDirectorySeparator(directory),
                Path.TrimEndingDirectorySeparator(root),
                StringComparison.OrdinalIgnoreCase))
        {
            // Never sweep a drive root, even if the user chose it.
            yield break;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            // A locked directory must not make cleanup fail.
            yield break;
        }

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            var extension = Path.GetExtension(name);
            if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".webm", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.StartsWith("shot-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("long-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("record-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Astra-", StringComparison.OrdinalIgnoreCase))
            {
                yield return path;
            }
        }
    }
}
