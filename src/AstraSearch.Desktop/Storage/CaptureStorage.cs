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

/// <summary>
/// One resolver for every screenshot and recording Astra writes. The user can
/// point it at any folder; an empty or invalid setting falls back to the
/// portable default under LocalAppData so capture never fails just because the
/// chosen drive is offline.
/// </summary>
public static class CaptureStorage
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AstraSearch",
        "watch-captures");

    public static string Resolve(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return EnsureDirectory(DefaultDirectory) ?? DefaultDirectory;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(configured.Trim());
            var full = Path.GetFullPath(expanded);
            return EnsureDirectory(full) ?? DefaultDirectory;
        }
        catch
        {
            return DefaultDirectory;
        }
    }

    public static bool TryValidate(string configured, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(configured))
        {
            normalized = DefaultDirectory;
            return true;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(configured.Trim());
            var full = Path.GetFullPath(expanded);
            if (File.Exists(full))
            {
                error = "这个路径指向一个文件，请选择文件夹。";
                return false;
            }

            Directory.CreateDirectory(full);
            var probe = Path.Combine(full, $".astra-write-{Guid.NewGuid():N}.tmp");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            normalized = full;
            return true;
        }
        catch (Exception ex)
        {
            error = "无法使用该文件夹：" + ex.Message;
            return false;
        }
    }

    private static string? EnsureDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            return directory;
        }
        catch
        {
            return null;
        }
    }
}
