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

namespace AstraSearch.Desktop.Diagnostics;

/// <summary>Content-free event log: type, time, duration, lengths, error class.</summary>
public sealed class DiagnosticLog
{
    private readonly object _lock = new();
    private readonly string _path;
    private readonly long _maxBytes = 5 * 1024 * 1024;

    public DiagnosticLog(string? directory = null)
    {
        var dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        System.IO.Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "diagnostics.log");
        Prune();
    }

    public bool Enabled { get; set; }

    public void Write(string eventName, object? data = null)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var line = JsonSerializer.Serialize(new
            {
                at = DateTimeOffset.UtcNow,
                evt = eventName,
                data
            });

            lock (_lock)
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > _maxBytes)
                {
                    var old = _path + ".1";
                    File.Move(_path, old, overwrite: true);
                }

                File.AppendAllText(_path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Diagnostics must never break the app.
        }
    }

    private void Prune()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            if (File.GetLastWriteTimeUtc(_path) < DateTime.UtcNow.AddDays(-7))
            {
                File.Delete(_path);
            }
        }
        catch
        {
            // Best-effort.
        }
    }
}
