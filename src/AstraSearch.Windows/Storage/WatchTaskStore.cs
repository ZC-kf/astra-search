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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AstraSearch.Core.Watch;

namespace AstraSearch.Windows.Storage;

/// <summary>
/// Stores watch task configuration only. Timeline text and OCR content are
/// intentionally memory-only for the current run. The task list is encrypted
/// at rest with current-user DPAPI so a plain file reader does not see task
/// instructions or source-window titles.
/// </summary>
public sealed class WatchTaskStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly byte[] Entropy =
        SHA256.HashData(Encoding.UTF8.GetBytes("AstraSearch.WatchTasks.v1"));

    public WatchTaskStore(string? directory = null)
    {
        DirectoryPath = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        Directory.CreateDirectory(DirectoryPath);
        FilePath = Path.Combine(DirectoryPath, "tasks.json");
    }

    public string DirectoryPath { get; }
    public string FilePath { get; }

    public IReadOnlyList<WatchTask> Load()
    {
        if (!File.Exists(FilePath))
        {
            return Array.Empty<WatchTask>();
        }

        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            string json;
            var wasProtected = true;
            try
            {
                var plain = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
                json = Encoding.UTF8.GetString(plain);
            }
            catch (CryptographicException)
            {
                // Migration path for tasks.json written before encryption.
                wasProtected = false;
                json = Encoding.UTF8.GetString(bytes);
            }

            var tasks = JsonSerializer.Deserialize<List<WatchTask>>(json, Options)
                   ?? new List<WatchTask>();
            foreach (var task in tasks)
            {
                task.Skills ??= [];
                task.Skills = task.Skills
                    .Where(skill => !string.IsNullOrWhiteSpace(skill))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (!wasProtected)
            {
                try
                {
                    Save(tasks);
                }
                catch
                {
                    // Keep the readable legacy list even if migration fails.
                }
            }

            return tasks;
        }
        catch (JsonException)
        {
            TryBackup();
            return Array.Empty<WatchTask>();
        }
        catch (IOException)
        {
            return Array.Empty<WatchTask>();
        }
    }

    public void Save(IReadOnlyList<WatchTask> tasks)
    {
        var json = JsonSerializer.Serialize(tasks, Options);
        var plain = Encoding.UTF8.GetBytes(json);
        var protectedBytes = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        var temp = FilePath + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        File.Move(temp, FilePath, overwrite: true);
    }

    private void TryBackup()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".broken-" + DateTimeOffset.Now.ToUnixTimeSeconds(), overwrite: true);
        }
        catch
        {
            // Best effort.
        }
    }
}
