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
using AstraSearch.Core.Usage;

namespace AstraSearch.Desktop.Usage;

/// <summary>
/// Persists aggregate token metadata only. No OCR text, prompt or answer body
/// is written here.
/// </summary>
public sealed class UsageService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly object _gate = new();
    private readonly List<UsageEntry> _entries = [];

    public UsageService(string? directory = null)
    {
        var dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "usage.json");
        Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<UsageEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public long TotalTokens
    {
        get
        {
            lock (_gate)
            {
                return _entries.Sum(entry => (long)entry.TotalTokens);
            }
        }
    }

    public long TodayTokens
    {
        get
        {
            var today = DateTimeOffset.Now.Date;
            lock (_gate)
            {
                return _entries.Where(entry => entry.At.ToLocalTime().Date == today)
                    .Sum(entry => (long)entry.TotalTokens);
            }
        }
    }

    public UsageEntry Record(
        string providerId,
        string model,
        int inputTokens,
        int outputTokens,
        string source,
        decimal? estimatedCostUsd = null)
    {
        var entry = new UsageEntry(
            DateTimeOffset.Now,
            string.IsNullOrWhiteSpace(providerId) ? "unknown" : providerId,
            string.IsNullOrWhiteSpace(model) ? "unknown" : model,
            Math.Max(0, inputTokens),
            Math.Max(0, outputTokens),
            string.IsNullOrWhiteSpace(source) ? "selection" : source)
        {
            EstimatedCostUsd = estimatedCostUsd
        };

        lock (_gate)
        {
            _entries.Add(entry);
            // Keep the local ledger bounded; totals remain over the retained
            // window and the UI labels it as local history.
            if (_entries.Count > 500)
            {
                _entries.RemoveRange(0, _entries.Count - 500);
            }

            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = File.ReadAllText(_filePath);
            var entries = JsonSerializer.Deserialize<List<UsageEntry>>(json, Options);
            if (entries is not null)
            {
                _entries.AddRange(entries.TakeLast(500));
            }
        }
        catch
        {
            // A corrupt metadata file must not prevent startup.
        }
    }

    private void SaveLocked()
    {
        try
        {
            var json = JsonSerializer.Serialize(_entries, Options);
            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _filePath, overwrite: true);
        }
        catch
        {
            // Usage telemetry is best effort; never break the answer flow.
        }
    }
}
