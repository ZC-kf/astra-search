// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text.Json.Serialization;
using AstraSearch.Core.Agent;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Translation;

namespace AstraSearch.Core.Settings;

public sealed class AppSettings
{
    public const string DefaultUpdateFeedUrl = "https://api.github.com/repos/ZC-kf/astra-search/releases/latest";
    public int Version { get; set; } = 1;
    public string Hotkey { get; set; } = "Ctrl+Shift+F8";
    public string FillHotkey { get; set; } = "Ctrl+Shift+F9";
    public string OcrLanguage { get; set; } = "zh-Hans";
    public string OcrEngine { get; set; } = "rapid";
    public bool OcrCloudConsent { get; set; }
    public bool StartWithWindows { get; set; }
    public bool StartInTray { get; set; } = true;
    public bool StarCursor { get; set; } = true;
    public bool AutoAnswer { get; set; }
    public AutoAnswerGrant? AutoAnswerGrant { get; set; }
    // A fresh install has no provider and no model. Showing a vendor here
    // before the user has saved an API Key produces a misleading "configured"
    // toolbar and onboarding state.
    public string ActiveProviderId { get; set; } = string.Empty;
    public Dictionary<string, ProviderConfig> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int MaxHistoryTurns { get; set; } = 6;
    public int MaxCodePoints { get; set; } = 8000;
    public int SessionIdleMinutes { get; set; } = 30;
    public bool AgentEnabled { get; set; }
    public string SummonAgentKey { get; set; } = string.Empty;
    public List<McpServerConfig> ExternalMcpServers { get; set; } = [];
    public bool DiagnosticsEnabled { get; set; }
    /// <summary>Allow the search action to query public web pages and use the model to plan and synthesize the result.</summary>
    public bool WebSearchEnabled { get; set; } = true;
    /// <summary>Keep Astra's own windows out of external screen capture.</summary>
    public bool ProtectWindowsFromCapture { get; set; } = true;
    public string UpdateFeedUrl { get; set; } = DefaultUpdateFeedUrl;
    public bool AutoUpdateEnabled { get; set; } = true;
    public string SkippedUpdateVersion { get; set; } = string.Empty;
    public string ThemeMode { get; set; } = "night";
    public bool AutoThemeEnabled { get; set; }
    public string AutoThemeDayStart { get; set; } = "07:00";
    public string AutoThemeNightStart { get; set; } = "19:00";
    public string ThemePreset { get; set; } = string.Empty;
    public string ThemeAccentDay { get; set; } = string.Empty;
    public string ThemeAccentNight { get; set; } = string.Empty;
    // Kept for settings written before day/night accents were split.
    public string ThemeAccentOverride { get; set; } = string.Empty;
    public string ThemeMainOverride { get; set; } = string.Empty;
    public string ThemePanelOverride { get; set; } = string.Empty;
    public string ThemeToolbarOverride { get; set; } = string.Empty;
    public string CursorStyle { get; set; } = "reticle";
    public string SelectionLineStyle { get; set; } = "auto";
    /// <summary>Backdrop treatment for normal selections.</summary>
    public SelectionDimSettings SelectionDimNormal { get; set; } = new();
    /// <summary>Backdrop treatment used while setting up a watch region.</summary>
    public SelectionDimSettings SelectionDimWatch { get; set; } = new();
    public string DefaultSelectionAction { get; set; } = "manual";
    public string DefaultOutputMode { get; set; } = "overlay";
    public string CloseMode { get; set; } = "outside";
    public bool DoubleClickOutsideClose { get; set; }
    public bool ShowToolbarToolTips { get; set; } = true;
    public bool FreezePanelMode { get; set; }
    public string TranslationMode { get; set; } = "auto";
    public string AutoTranslateTarget { get; set; } = "auto";
    public bool SendSelectionImage { get; set; } = true;
    public bool AskUploadImage { get; set; }
    public string ImageSendMode { get; set; } = "ask";
    public string CaptureDirectory { get; set; } = string.Empty;
    /// <summary>When clearing runtime cache, also delete Astra-generated captures in the save directory.</summary>
    public bool ClearCapturesWithCache { get; set; }
    public string UsageDisplayMode { get; set; } = "both";
    public string UsageCurrency { get; set; } = "CNY";
    public List<TranslationGlossaryPack> TranslationGlossaries { get; set; } = [];
    public int ReasoningDepth { get; set; } = 0;
    public bool ReasoningEnabled { get; set; }
    public decimal UsdToCnyRate { get; set; } = 7.2m;
    public string WatchHotkey { get; set; } = "Ctrl+Shift+F7";
    public bool WatchHotkeyEnabled { get; set; } = true;
    public List<TripleTapProfile> TripleTapProfiles { get; set; } = [];
    public bool TripleTapEnabled { get; set; }
    public string TripleTapHoldKey { get; set; } = "Ctrl";
    public string TripleTapTapKey { get; set; } = "Space";
    public List<HotkeyProfile> HotkeyProfiles { get; set; } = [];
    public ImageConsentGrant? ImageConsent { get; set; }

    [JsonIgnore]
    public ProviderConfig? ActiveProvider =>
        Providers.TryGetValue(ActiveProviderId, out var value) ? value : null;

    public static AppSettings CreateDefault() => new()
    {
        // No API Key and no active model on first launch. The first-run guide
        // owns the "add a model" step; until then the UI must say so plainly.
        ActiveProviderId = string.Empty,
        HotkeyProfiles = SelectionWorkflowDefaults.CreateProfiles()
    };

    /// <summary>
    /// Adds profiles to settings written before 2.0, and normalizes empty
    /// values. Safe to call on every startup; it never overwrites a gesture the
    /// user already chose.
    /// </summary>
    public void Normalize()
    {
        Providers ??= [];
        HotkeyProfiles ??= [];
        TripleTapProfiles ??= [];
        TranslationGlossaries ??= [];
        ExternalMcpServers ??= [];
        SummonAgentKey = SummonAgentKey?.Trim() ?? string.Empty;
        CaptureDirectory = CaptureDirectory?.Trim() ?? string.Empty;
        UpdateFeedUrl = string.IsNullOrWhiteSpace(UpdateFeedUrl) ? DefaultUpdateFeedUrl : UpdateFeedUrl.Trim();

        SkippedUpdateVersion = SkippedUpdateVersion?.Trim().TrimStart('v', 'V') ?? string.Empty;

        SelectionDimNormal ??= new SelectionDimSettings();
        SelectionDimNormal.Normalize();
        SelectionDimWatch ??= new SelectionDimSettings();
        SelectionDimWatch.Normalize();

        if (ImageSendMode is not ("off" or "ask" or "always"))
        {
            ImageSendMode = "ask";
        }

        if (string.IsNullOrWhiteSpace(DefaultSelectionAction))
        {
            DefaultSelectionAction = "manual";
        }

        if (string.IsNullOrWhiteSpace(DefaultOutputMode))
        {
            DefaultOutputMode = "overlay";
        }

        if (string.IsNullOrWhiteSpace(CloseMode))
        {
            CloseMode = "outside";
        }

        if (string.IsNullOrWhiteSpace(TranslationMode))
        {
            TranslationMode = "auto";
        }

        if (string.IsNullOrWhiteSpace(AutoTranslateTarget))
        {
            AutoTranslateTarget = "auto";
        }

        AutoThemeDayStart = NormalizeClock(AutoThemeDayStart, "07:00");
        AutoThemeNightStart = NormalizeClock(AutoThemeNightStart, "19:00");

        if (string.IsNullOrWhiteSpace(ThemePreset))
        {
            ThemePreset = string.Equals(ThemeMode, "night", StringComparison.OrdinalIgnoreCase) ? "galaxy" : "paper";
        }

        if (ThemePreset is not ("paper" or "galaxy" or "graphite" or "sand"))
        {
            ThemePreset = string.Equals(ThemeMode, "night", StringComparison.OrdinalIgnoreCase)
                ? "galaxy"
                : "paper";
        }

        ThemeAccentDay = ThemeAccentDay?.Trim() ?? string.Empty;
        ThemeAccentNight = ThemeAccentNight?.Trim() ?? string.Empty;
        ThemeAccentOverride = ThemeAccentOverride?.Trim() ?? string.Empty;
        // Migrate the old single accent setting into both modes; once the
        // user changes either mode it is independent.
        if (string.IsNullOrWhiteSpace(ThemeAccentDay) && !string.IsNullOrWhiteSpace(ThemeAccentOverride))
        {
            ThemeAccentDay = ThemeAccentOverride;
        }

        if (string.IsNullOrWhiteSpace(ThemeAccentNight) && !string.IsNullOrWhiteSpace(ThemeAccentOverride))
        {
            ThemeAccentNight = ThemeAccentOverride;
        }

        ThemeMainOverride = ThemeMainOverride?.Trim() ?? string.Empty;
        ThemePanelOverride ??= string.Empty;
        ThemeToolbarOverride ??= string.Empty;

        if (OcrEngine is not ("rapid" or "windows" or "cloud"))
        {
            OcrEngine = "rapid";
        }

        if (UsageDisplayMode is not ("off" or "tokens" or "cost" or "both"))
        {
            UsageDisplayMode = "both";
        }

        if (UsageCurrency is not ("CNY" or "USD"))
        {
            UsageCurrency = "CNY";
        }

        if (UsdToCnyRate <= 0)
        {
            UsdToCnyRate = 7.2m;
        }

        TranslationGlossaries ??= [];
        if (TranslationGlossaries.Count == 0)
        {
            TranslationGlossaries = TranslationGlossaryDefaults.Create();
        }

        foreach (var pack in TranslationGlossaries)
        {
            pack.Id = string.IsNullOrWhiteSpace(pack.Id) ? Guid.NewGuid().ToString("N") : pack.Id.Trim();
            pack.Name = string.IsNullOrWhiteSpace(pack.Name) ? "翻译词库" : pack.Name.Trim();
            pack.FileName = pack.FileName?.Trim() ?? string.Empty;
        }

        foreach (var builtIn in TranslationGlossaryDefaults.Create())
        {
            if (!TranslationGlossaries.Any(pack =>
                    string.Equals(pack.Id, builtIn.Id, StringComparison.OrdinalIgnoreCase)))
            {
                TranslationGlossaries.Add(builtIn);
            }
        }

        ReasoningDepth = Math.Clamp(ReasoningDepth, 0, 100);

        foreach (var key in Providers.Keys.ToArray())
        {
            var config = Providers[key] ?? new ProviderConfig();
            if (string.IsNullOrWhiteSpace(config.ProviderId))
            {
                config.ProviderId = key;
            }

            var providerDefinition = ProviderCatalog.Find(config.ProviderId);
            if (config.IsCustom && string.IsNullOrWhiteSpace(config.DisplayName))
            {
                config.DisplayName = "自定义 API";
            }

            if (string.IsNullOrWhiteSpace(config.ApiKeyName))
            {
                config.ApiKeyName = !string.IsNullOrWhiteSpace(config.DisplayName)
                    ? config.DisplayName.Trim()
                    : providerDefinition?.DisplayName ?? key;
            }
            else
            {
                config.ApiKeyName = config.ApiKeyName.Trim();
            }

            config.Models ??= [];
            config.Models.RemoveAll(model => string.IsNullOrWhiteSpace(model.Model));
            config.ReasoningDepth = Math.Clamp(
                config.ReasoningDepth ?? (ReasoningEnabled ? ReasoningDepth : 0), 0, 100);
            foreach (var model in config.Models)
            {
                model.Model = model.Model.Trim();
                model.DisplayName = string.IsNullOrWhiteSpace(model.DisplayName)
                    ? model.Model
                    : model.DisplayName.Trim();
                model.PriceCurrency = string.IsNullOrWhiteSpace(model.PriceCurrency) ? "USD" : model.PriceCurrency;
            }

            if (config.Models.Count == 0 && !string.IsNullOrWhiteSpace(config.Model))
            {
                config.Models.Add(new SavedModelConfig
                {
                    Model = config.Model.Trim(),
                    DisplayName = config.Model.Trim(),
                    SupportsVision = config.SupportsVision,
                    InputPricePerMillion = config.InputPricePerMillion,
                    OutputPricePerMillion = config.OutputPricePerMillion,
                    PriceCurrency = config.PriceCurrency
                });
            }

            if (!string.IsNullOrWhiteSpace(config.Model) &&
                !config.Models.Any(model => string.Equals(model.Model, config.Model, StringComparison.OrdinalIgnoreCase)))
            {
                config.Models.Add(new SavedModelConfig
                {
                    Model = config.Model.Trim(),
                    DisplayName = config.Model.Trim(),
                    SupportsVision = config.SupportsVision,
                    InputPricePerMillion = config.InputPricePerMillion,
                    OutputPricePerMillion = config.OutputPricePerMillion,
                    PriceCurrency = config.PriceCurrency
                });
            }

            if (!config.IsCustom)
            {
                // Official providers use the live models.dev catalog. Do not
                // carry stale hand-entered prices into cost estimates.
                config.InputPricePerMillion = 0;
                config.OutputPricePerMillion = 0;
            }

            Providers[key] = config;
        }

        ExternalMcpServers ??= [];
        foreach (var server in ExternalMcpServers)
        {
            server.Id = string.IsNullOrWhiteSpace(server.Id) ? Guid.NewGuid().ToString("N") : server.Id;
            server.Name = string.IsNullOrWhiteSpace(server.Name) ? "外部 MCP" : server.Name;
            server.Command = server.Command?.Trim() ?? string.Empty;
            server.Arguments = server.Arguments?.Trim() ?? string.Empty;
            server.WorkingDirectory = server.WorkingDirectory?.Trim() ?? string.Empty;
            server.DefaultTool = server.DefaultTool?.Trim() ?? string.Empty;
        }

        TripleTapHoldKey = string.IsNullOrWhiteSpace(TripleTapHoldKey) ? "Ctrl" : TripleTapHoldKey.Trim();
        TripleTapTapKey = string.IsNullOrWhiteSpace(TripleTapTapKey) ? "Space" : TripleTapTapKey.Trim();
        TripleTapProfiles ??= [];
        if (TripleTapProfiles.Count == 0)
        {
            TripleTapProfiles = SelectionWorkflowDefaults.CreateTripleProfiles();
            var manualTriple = TripleTapProfiles.First(p => p.Id == "manual");
            manualTriple.HoldKey = TripleTapHoldKey;
            manualTriple.TapKey = TripleTapTapKey;
            manualTriple.Enabled = TripleTapEnabled;
        }

        foreach (var triple in TripleTapProfiles)
        {
            triple.Id = string.IsNullOrWhiteSpace(triple.Id) ? Guid.NewGuid().ToString("N") : triple.Id.Trim();
            triple.Name = string.IsNullOrWhiteSpace(triple.Name) ? "组合触发" : triple.Name.Trim();
            triple.HoldKey = string.IsNullOrWhiteSpace(triple.HoldKey) ? "Ctrl" : triple.HoldKey.Trim();
            triple.TapKey = string.IsNullOrWhiteSpace(triple.TapKey) ? "Space" : triple.TapKey.Trim();
        }

        foreach (var id in new[] { "manual", "answer", "translate", "watch" })
        {
            if (!TripleTapProfiles.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                var defaults = SelectionWorkflowDefaults.CreateTripleProfiles()
                    .First(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                TripleTapProfiles.Add(defaults);
            }
        }

        HotkeyProfiles ??= [];
        if (HotkeyProfiles.Count == 0)
        {
            HotkeyProfiles = SelectionWorkflowDefaults.CreateProfiles();
        }

        foreach (var profile in HotkeyProfiles)
        {
            profile.Id = string.IsNullOrWhiteSpace(profile.Id) ? Guid.NewGuid().ToString("N") : profile.Id;
            profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? "框选" : profile.Name;
            profile.Gesture = string.IsNullOrWhiteSpace(profile.Gesture) ? Hotkey : profile.Gesture;
            profile.Action = string.IsNullOrWhiteSpace(profile.Action) ? "manual" : profile.Action;
            profile.OutputMode = string.IsNullOrWhiteSpace(profile.OutputMode) ? "default" : profile.OutputMode;
            if (profile.Id is "manual" or "answer" or "translate")
            {
                profile.OutputMode = "default";
            }
        }

        if (!HotkeyProfiles.Any(p => p.Id == "manual" || p.ParsedAction == SelectionAction.Manual))
        {
            HotkeyProfiles.Insert(0, new HotkeyProfile
            {
                Id = "manual",
                Name = "手动框选",
                Gesture = string.IsNullOrWhiteSpace(Hotkey) ? "Ctrl+Shift+F8" : Hotkey,
                Action = "manual",
                OutputMode = "default"
            });
        }

        if (!HotkeyProfiles.Any(p => p.Id == "answer"))
        {
            HotkeyProfiles.Add(new HotkeyProfile
            {
                Id = "answer",
                Name = "自动解答",
                Gesture = "Ctrl+Alt+F8",
                Action = "answer",
                OutputMode = "default"
            });
        }

        if (!HotkeyProfiles.Any(p => p.Id == "translate"))
        {
            HotkeyProfiles.Add(new HotkeyProfile
            {
                Id = "translate",
                Name = "自动翻译",
                Gesture = "Ctrl+Alt+F9",
                Action = "translate",
                OutputMode = "default"
            });
        }

    }

    public ProviderConfig EnsureProvider(string id, string defaultModel)
    {
        if (!Providers.TryGetValue(id, out var config))
        {
            config = new ProviderConfig { Model = defaultModel };
            Providers[id] = config;
        }

        if (string.IsNullOrWhiteSpace(config.Model))
        {
            config.Model = defaultModel;
        }

        config.ReasoningDepth ??= ReasoningEnabled ? ReasoningDepth : 0;
        config.Models ??= [];
        if (config.Models.Count == 0 && !string.IsNullOrWhiteSpace(config.Model))
        {
            config.Models.Add(new SavedModelConfig
            {
                Model = config.Model.Trim(),
                DisplayName = config.Model.Trim(),
                SupportsVision = config.SupportsVision,
                InputPricePerMillion = config.InputPricePerMillion,
                OutputPricePerMillion = config.OutputPricePerMillion,
                PriceCurrency = config.PriceCurrency
            });
        }

        return config;
    }

    public SavedModelConfig EnsureModel(ProviderConfig config, string model)
    {
        config.Models ??= [];
        var existing = config.Models.FirstOrDefault(item =>
            string.Equals(item.Model, model, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var added = new SavedModelConfig
        {
            Model = model,
            DisplayName = model,
            SupportsVision = config.SupportsVision,
            PriceCurrency = config.PriceCurrency
        };
        config.Models.Add(added);
        return added;
    }

    private static string NormalizeClock(string? value, string fallback)
    {
        return TimeOnly.TryParseExact(value, "HH:mm", out var parsed)
            ? parsed.ToString("HH:mm")
            : fallback;
    }
}

public sealed class ProviderConfig
{
    /// <summary>Vendor preset this API-key profile belongs to.</summary>
    public string ProviderId { get; set; } = string.Empty;
    /// <summary>User-visible API-key profile name, used by the model switcher.</summary>
    public string ApiKeyName { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsCustom { get; set; }
    public string Model { get; set; } = string.Empty;
    /// <summary>This profile's saved default reasoning depth. Null means inherit the legacy global value.</summary>
    public int? ReasoningDepth { get; set; }
    public string? KeyRef { get; set; }
    public bool? SupportsVision { get; set; }
    public bool Enabled { get; set; } = true;
    public decimal InputPricePerMillion { get; set; }
    public decimal OutputPricePerMillion { get; set; }
    public string PriceCurrency { get; set; } = "USD";
    public List<SavedModelConfig> Models { get; set; } = [];

}

public sealed class SavedModelConfig
{
    public string Model { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool? SupportsVision { get; set; }
    public decimal InputPricePerMillion { get; set; }
    public decimal OutputPricePerMillion { get; set; }
    public string PriceCurrency { get; set; } = "USD";
    public string Source { get; set; } = "preset";
}

public sealed record ImageConsentGrant(
    string ProviderId,
    string BaseUrl,
    string Model,
    string? KeyFingerprint,
    DateTimeOffset GrantedAt);

public sealed record AutoAnswerGrant(
    string ProviderId,
    string BaseUrl,
    string Model,
    string? KeyFingerprint,
    DateTimeOffset GrantedAt);
