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
using System.Text.Json;
using System.Threading;
using AstraSearch.Core.Settings;

namespace AstraSearch.Windows.Storage;

public sealed class SettingsStore
{
    private readonly object _saveGate = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public SettingsStore(string? directory = null)
    {
        DirectoryPath = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        Directory.CreateDirectory(DirectoryPath);
        FilePath = Path.Combine(DirectoryPath, "settings.json");
    }

    public string DirectoryPath { get; }
    public string FilePath { get; }
    public bool LastLoadFailed { get; private set; }

    public AppSettings Load()
    {
        LastLoadFailed = false;
        if (!File.Exists(FilePath))
        {
            return AppSettings.CreateDefault();
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? AppSettings.CreateDefault();
            if (settings.Version < 1)
            {
                settings.Version = 1;
            }

            return settings;
        }
        catch (JsonException)
        {
            LastLoadFailed = true;
            TryBackupBrokenFile();
            return AppSettings.CreateDefault();
        }
        catch (IOException)
        {
            LastLoadFailed = true;
            return AppSettings.CreateDefault();
        }
        catch (UnauthorizedAccessException)
        {
            LastLoadFailed = true;
            return AppSettings.CreateDefault();
        }
    }

    public void Save(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, Options);
        lock (_saveGate)
        {
            Exception? last = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, json);
                    File.Move(temp, FilePath, overwrite: true);
                    return;
                }
                catch (IOException ex)
                {
                    last = ex;
                    try
                    {
                        if (File.Exists(temp))
                        {
                            File.Delete(temp);
                        }
                    }
                    catch
                    {
                        // Best effort cleanup.
                    }

                    if (attempt < 2)
                    {
                        Thread.Sleep(20);
                    }
                }
            }

            throw last ?? new IOException("设置保存失败。");
        }
    }

    private void TryBackupBrokenFile()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".broken-" + DateTimeOffset.Now.ToUnixTimeSeconds(), overwrite: true);
        }
        catch
        {
            // A backup is best-effort; the app still starts with defaults.
        }
    }
}
