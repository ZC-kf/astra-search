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
using System.Net.Http;
using System.Text.Json;

namespace AstraSearch.Desktop.Usage;

public sealed record OnlineModelPrice(
    decimal InputPerMillionUsd,
    decimal OutputPerMillionUsd,
    string Provider,
    string Model)
{
    public string Display => $"{Provider} · {Model} · ${InputPerMillionUsd:0.####} / ${OutputPerMillionUsd:0.####}";
}

/// <summary>
/// Refreshes public model prices from models.dev. The catalog is cached locally
/// so the toolbar can show an estimate immediately; a failed refresh never
/// blocks a request or falls back to a network call on the UI thread.
/// </summary>
public sealed class OnlinePricingService : IDisposable
{
    private const string CatalogUrl = "https://models.dev/api.json";
    private static readonly Dictionary<string, string> ProviderMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["deepseek"] = "deepseek",
            ["moonshot"] = "moonshotai",
            ["zhipu"] = "zhipuai",
            ["qwen"] = "alibaba",
            ["siliconflow"] = "siliconflow",
            ["volcengine"] = "volcengine",
            ["hunyuan"] = "tencent",
            ["qianfan"] = "baidu",
            ["minimax"] = "minimax",
            ["openai"] = "openai",
            ["openrouter"] = "openrouter",
            ["groq"] = "groq",
            ["xai"] = "xai",
            ["mistral"] = "mistral",
            ["anthropic"] = "anthropic",
            ["gemini"] = "google"
        };

    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly string _cachePath;
    private readonly string _cacheTimePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, OnlineModelPrice> _prices =
        new(StringComparer.OrdinalIgnoreCase);
    private int _refreshing;
    private DateTimeOffset? _updatedAt;

    public OnlinePricingService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        Directory.CreateDirectory(dir);
        _cachePath = Path.Combine(dir, "pricing-cache.json");
        _cacheTimePath = Path.Combine(dir, "pricing-cache.time");
        SeedBuiltInPrices();
        LoadCache();
    }

    public event EventHandler? Changed;

    public DateTimeOffset? UpdatedAt
    {
        get
        {
            lock (_gate)
            {
                return _updatedAt;
            }
        }
    }

    public bool IsLoaded
    {
        get
        {
            lock (_gate)
            {
                return _prices.Count > 0;
            }
        }
    }

    public IReadOnlyList<OnlineModelPrice> AllPrices
    {
        get
        {
            lock (_gate)
            {
                return _prices.Values
                    .OrderBy(price => price.Provider, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(price => price.Model, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
    }

    public int ModelCount
    {
        get
        {
            lock (_gate)
            {
                return _prices.Count;
            }
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            var json = await _client.GetStringAsync(CatalogUrl, cancellationToken).ConfigureAwait(false);
            var parsed = await Task.Run(() => Parse(json), cancellationToken).ConfigureAwait(false);
            if (parsed.Count == 0)
            {
                return;
            }

            lock (_gate)
            {
                _prices.Clear();
                foreach (var pair in parsed)
                {
                    _prices[pair.Key] = pair.Value;
                }

                _updatedAt = DateTimeOffset.Now;
            }

            try
            {
                File.WriteAllText(_cachePath, json);
                File.WriteAllText(_cacheTimePath, DateTimeOffset.Now.ToString("O"));
            }
            catch
            {
                // Cache is an optimization; a read-only install still works.
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Keep the last local cache. Pricing must never break a model call.
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    public OnlineModelPrice? Find(string providerId, string model)
    {
        if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        var normalizedProvider = ProviderMap.TryGetValue(providerId, out var mapped)
            ? mapped
            : providerId;
        var candidates = new[]
        {
            model,
            model.Contains('/') ? model[(model.LastIndexOf('/') + 1)..] : model,
            model.Replace('/', '-')
        };

        lock (_gate)
        {
            foreach (var candidate in candidates)
            {
                if (_prices.TryGetValue(Key(normalizedProvider, candidate), out var exact))
                {
                    return exact;
                }
            }

            var suffix = "|" + model.ToLowerInvariant();
            var fallback = _prices
                .Where(pair => pair.Key.StartsWith(normalizedProvider + "|", StringComparison.OrdinalIgnoreCase) &&
                               pair.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Value)
                .FirstOrDefault();
            return fallback;
        }
    }

    public void Dispose() => _client.Dispose();

    private void SeedBuiltInPrices()
    {
        // Immediate fallback for the default model. The online catalog replaces
        // this value as soon as the background refresh succeeds.
        _prices[Key("deepseek", "deepseek-flash")] =
            new OnlineModelPrice(0.15m, 0.60m, "deepseek", "deepseek-flash");
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return;
            }

            var json = File.ReadAllText(_cachePath);
            var parsed = Parse(json);
            lock (_gate)
            {
                foreach (var pair in parsed)
                {
                    _prices[pair.Key] = pair.Value;
                }

                _updatedAt = File.Exists(_cacheTimePath) &&
                             DateTimeOffset.TryParse(File.ReadAllText(_cacheTimePath), out var fetched)
                    ? fetched
                    : DateTimeOffset.Now;
            }
        }
        catch
        {
            // Corrupt cache is ignored.
        }
    }

    private static Dictionary<string, OnlineModelPrice> Parse(string json)
    {
        var result = new Dictionary<string, OnlineModelPrice>(StringComparer.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(json);
        foreach (var provider in document.RootElement.EnumerateObject())
        {
            if (!provider.Value.TryGetProperty("models", out var models) ||
                models.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var appProvider = ProviderMap
                .FirstOrDefault(pair => string.Equals(pair.Value, provider.Name, StringComparison.OrdinalIgnoreCase))
                .Key ?? provider.Name;

            foreach (var model in models.EnumerateObject())
            {
                if (!model.Value.TryGetProperty("cost", out var cost) ||
                    cost.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var input = ReadDecimal(cost, "input");
                var output = ReadDecimal(cost, "output");
                if (input is null && output is null)
                {
                    continue;
                }

                result[Key(appProvider, model.Name)] = new OnlineModelPrice(
                    input ?? 0,
                    output ?? 0,
                    appProvider,
                    model.Name);
            }
        }

        return result;
    }

    private static decimal? ReadDecimal(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null
        };
    }

    private static string Key(string provider, string model) =>
        provider.ToLowerInvariant() + "|" + model.ToLowerInvariant();
}
