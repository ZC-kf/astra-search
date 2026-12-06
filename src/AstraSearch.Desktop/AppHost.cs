// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using AstraSearch.Core.Agent;
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Requests;
using AstraSearch.Core.Session;
using AstraSearch.Core.Settings;
using AstraSearch.Core.Translation;
using AstraSearch.Core.Usage;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Agent;
using AstraSearch.Desktop.Controllers;
using AstraSearch.Desktop.Diagnostics;
using AstraSearch.Desktop.Dialogs;
using AstraSearch.Desktop.Integrations;
using AstraSearch.Desktop.Ocr;
using AstraSearch.Desktop.Tray;
using AstraSearch.Desktop.Usage;
using AstraSearch.Desktop.Update;
using AstraSearch.Providers;
using AstraSearch.Windows.Capture;
using AstraSearch.Windows.Clipboard;
using AstraSearch.Windows.Hotkeys;
using AstraSearch.Windows.Ocr;
using AstraSearch.Windows.Secrets;
using AstraSearch.Windows.Startup;
using AstraSearch.Windows.Storage;
using AstraSearch.Windows.Uia;

namespace AstraSearch.Desktop;

public sealed record HotkeyBinding(int Id, HotkeyProfile Profile);

public sealed record ModelProfileChoice(
    string ProviderId,
    string ProviderName,
    string KeyName,
    string DefaultModel,
    int ModelCount,
    bool Ready,
    bool Active,
    int ReasoningDepth)
{
    public string Subtitle =>
        string.Equals(KeyName, ProviderName, StringComparison.OrdinalIgnoreCase)
            ? $"{ModelCount} 个模型"
            : $"{ProviderName} · {ModelCount} 个模型";

    public string Detail
    {
        get
        {
            var state = Active ? "当前配置" : (Ready ? "已保存" : "未配置 Key");
            return $"{Subtitle} · {state}";
        }
    }
}

public sealed class AppHost : IDisposable
{
    private int _refreshScheduled;
    private DateTime _lastRefreshUtc = DateTime.MinValue;
    private readonly CancellationTokenSource _pricingRefreshCts = new();
    private CancellationTokenSource? _idleCleanupCts;
    private DispatcherTimer? _autoThemeTimer;
    private DispatcherTimer? _sessionIdleTimer;
    private int _disposed;
    private readonly CloudOcrRecognizer _cloudOcr;
    private readonly List<HotkeyBinding> _hotkeyBindings = [];
    private static readonly HttpClient ExchangeRateHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private bool _hotkeyCaptureSuspended;
    private bool _checkingUpdate;
    private readonly bool _firstRun;

    public AppHost()
    {
        SettingsStore = new SettingsStore();
        _firstRun = !File.Exists(SettingsStore.FilePath);
        Settings = SettingsStore.Load();
        Settings.Normalize();
        if (SettingsStore.LastLoadFailed)
        {
            StatusText = "设置文件读取失败，本次使用默认值，未覆盖原文件。";
            StatusIsError = true;
        }
        else
        {
            try
            {
                SettingsStore.Save(Settings);
            }
            catch (Exception ex)
            {
                StatusText = "设置保存失败：" + ex.Message;
                StatusIsError = true;
            }
        }
        Theme = new ThemeService();
        Theme.ApplyPreset(
            Settings.ThemePreset,
            AccentForPreset(Settings.ThemePreset),
            Settings.ThemeMainOverride,
            Settings.ThemePanelOverride,
            Settings.ThemeToolbarOverride);
        Secrets = new DpapiSecretStore();
        Capture = new GdiScreenCapture();
        Clipboard = new ClipboardService();
        Startup = new StartupService();
        if (Settings.StartWithWindows && !Startup.IsEnabled &&
            string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "AstraSearch", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Startup.SetEnabled(true);
            }
            catch
            {
                // A portable copy may not be allowed to create a startup shortcut.
            }
        }

        FillService = new UiaFillService();
        Providers = new ProviderClientFactory();
        _cloudOcr = new CloudOcrRecognizer(this);
        Ocr = new EngineSelectingTextRecognizer(
            new WindowsOcrRecognizer(),
            new RapidOcrRecognizer(),
            () => Settings.OcrEngine,
            _cloudOcr.RecognizeAsync);
        Diagnostics = new DiagnosticLog { Enabled = Settings.DiagnosticsEnabled };
        var customGlossaryDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch",
            "glossaries");
        Directory.CreateDirectory(customGlossaryDirectory);
        Glossaries = new TranslationGlossaryService(
            Path.Combine(AppContext.BaseDirectory, "data", "glossaries"),
            customGlossaryDirectory)
        {
            Packs = Settings.TranslationGlossaries
        };

        Tasks = new WatchTaskStore();
        ExternalMcp = new ExternalMcpService();
        Usage = new UsageService();
        Pricing = new OnlinePricingService();
        Pricing.Changed += (_, _) => RequestRefresh();
        _ = InitializeOnlinePricingAsync();
        Selection = new SelectionController(this);
        Answer = new AnswerController(this);
        Watch = new WatchController(this);
        Fill = new FillController(this);
        ConfigureSessionIdleTimer();

        Hotkeys = new GlobalHotkeyService();
        Hotkeys.Pressed += OnHotkey;
        TripleTap = new TripleTapHotkeyService();
        TripleTap.Triggered += OnTripleTap;
        ConfigureTripleTap();
        RegisterHotkeyProfiles();

        Tray = new TrayIcon(this);
        Agent = new AgentServer(this);
        if (Settings.AgentEnabled)
        {
            Agent.Start();
        }

        if (StatusIsError)
        {
            Tray.Notify("Astra Search", StatusText);
        }
        else if (_firstRun)
        {
            Tray.Notify("Astra Search 已驻留托盘", "右键托盘图标打开设置；填入模型 API Key 后即可开始框选。");
        }

        // Update checks must not depend on MainWindow being created: a normal
        // tray launch never opens it. This keeps the "check on startup" setting
        // true for the tray path too.
        if (Settings.AutoUpdateEnabled)
        {
            _ = CheckForUpdatesAsync(silent: true);
        }

        // Scan the common local agents once per launch; the settings page reuses this result.
        AstraSearch.Desktop.Views.SettingsView.WarmAgentDetection();
        ConfigureAutoTheme();
    }

    public SettingsStore SettingsStore { get; }
    public AppSettings Settings { get; private set; }
    public bool IsFirstRun => _firstRun;
    public ISecretStore Secrets { get; }
    public IScreenCapture Capture { get; }
    public ITextRecognizer Ocr { get; }
    public IClipboardService Clipboard { get; }
    public IStartupService Startup { get; }
    public IFillService FillService { get; }
    public ProviderClientFactory Providers { get; }
    public WatchTaskStore Tasks { get; }
    public ExternalMcpService ExternalMcp { get; }
    public UsageService Usage { get; }
    public OnlinePricingService Pricing { get; }
    public TranslationGlossaryService Glossaries { get; }
    public RequestGate Gate { get; } = new();
    public DiagnosticLog Diagnostics { get; }
    public ThemeService Theme { get; }
    public GlobalHotkeyService Hotkeys { get; }
    public TripleTapHotkeyService TripleTap { get; }
    public TrayIcon Tray { get; }
    public AgentServer Agent { get; }

    public SelectionController Selection { get; }
    public AnswerController Answer { get; }
    public WatchController Watch { get; }
    public FillController Fill { get; }

    public MainWindow? Main { get; set; }
    public FloatingCard? Floating { get; set; }

    public SelectionSession? Session { get; private set; }
    public CapturedImage? Image { get; private set; }

    public int SelectHotkeyId { get; set; }
    public int FillHotkeyId { get; set; }
    public int WatchHotkeyId { get; set; }
    public IReadOnlyList<HotkeyBinding> HotkeyBindings => _hotkeyBindings;
    public bool IsHotkeyCaptureSuspended => _hotkeyCaptureSuspended;

    public string StatusText { get; private set; } = "本地工作区";
    public bool StatusIsError { get; private set; }
    public bool IsExiting { get; set; }

    public event EventHandler? Changed;
    public event EventHandler? AppearanceChanged;

    public void NotifyAppearanceChanged() => AppearanceChanged?.Invoke(this, EventArgs.Empty);

    private static readonly ProviderDefinition NoModelDefinition = new(
        "none",
        "未配置模型",
        ProviderProtocol.OpenAiCompatible,
        string.Empty,
        "chat/completions",
        ProviderAuthStyle.Bearer,
        null,
        string.Empty,
        Array.Empty<string>(),
        false,
        true,
        null,
        Notes: "请先在设置中添加 API Key 并选择模型。");

    /// <summary>
    /// True only when a real API-key profile with a model is active. A vendor
    /// preset saved without a KeyRef is not a usable model and must not be
    /// presented as one in the toolbar, home page or first-run guide.
    /// </summary>
    public bool HasConfiguredModel =>
        !string.IsNullOrWhiteSpace(Settings.ActiveProviderId) &&
        Settings.Providers.TryGetValue(Settings.ActiveProviderId, out var active) &&
        !string.IsNullOrWhiteSpace(active.KeyRef) &&
        !string.IsNullOrWhiteSpace(active.Model);

    public ProviderDefinition ActiveDefinition =>
        HasConfiguredModel
            ? FindProviderDefinition(Settings.ActiveProviderId) ?? NoModelDefinition
            : NoModelDefinition;

    /// <summary>Built-in presets plus user-created OpenAI-compatible endpoints.</summary>
    public ProviderDefinition? FindProviderDefinition(string providerId)
    {
        Settings.Providers.TryGetValue(providerId, out var config);
        if (config?.IsCustom == true)
        {
            return BuildCustomDefinition(providerId, config);
        }

        // A saved API-key profile can point at a vendor preset while keeping
        // its own identity. Resolve the vendor through ProviderId so multiple
        // keys for one vendor can coexist.
        var vendorId = config is not null && !string.IsNullOrWhiteSpace(config.ProviderId)
            ? config.ProviderId
            : providerId;
        var builtIn = ProviderCatalog.Find(vendorId) ?? ProviderCatalog.Find(providerId);
        if (builtIn is not null)
        {
            return builtIn;
        }

        return null;
    }

    private ProviderDefinition BuildCustomDefinition(string providerId, ProviderConfig config)
    {
        var model = string.IsNullOrWhiteSpace(config.Model) ? "gpt-4o-mini" : config.Model;
        var name = string.IsNullOrWhiteSpace(config.ApiKeyName)
            ? (string.IsNullOrWhiteSpace(config.DisplayName) ? "自定义 API" : config.DisplayName)
            : config.ApiKeyName;
        return new ProviderDefinition(
            providerId,
            name,
            ProviderProtocol.OpenAiCompatible,
            config.BaseUrl ?? string.Empty,
            "chat/completions",
            ProviderAuthStyle.Bearer,
            null,
            model,
            [model],
            true,
            true,
            null,
            Notes: "自定义 OpenAI 兼容接口");
    }

    public ProviderConfig ActiveConfig
    {
        get
        {
            if (!HasConfiguredModel)
            {
                // Never create a keyless provider just because a toolbar label
                // was refreshed. The settings editor creates profiles
                // explicitly when the user saves a key.
                return new ProviderConfig { Model = string.Empty };
            }

            return Settings.EnsureProvider(Settings.ActiveProviderId, ActiveDefinition.DefaultModel);
        }
    }

    public string ActiveEndpoint =>
        HasConfiguredModel && string.IsNullOrWhiteSpace(ActiveConfig.BaseUrl)
            ? ActiveDefinition.BaseUrl
            : HasConfiguredModel
                ? ActiveConfig.BaseUrl!.Trim()
                : string.Empty;

    public string ActiveModel => HasConfiguredModel ? ActiveConfig.Model : "未配置模型";

    public bool ActiveSupportsVision =>
        HasConfiguredModel && (ActiveConfig.SupportsVision ?? ActiveDefinition.SupportsVision);

    public int EffectiveReasoningDepth =>
        HasConfiguredModel
            ? Math.Clamp(ActiveConfig.ReasoningDepth ?? (Settings.ReasoningEnabled ? Settings.ReasoningDepth : 0), 0, 100)
            : 0;

    public string ActiveProfileName =>
        !HasConfiguredModel
            ? "未配置模型"
            : string.IsNullOrWhiteSpace(ActiveConfig.ApiKeyName)
                ? ActiveDefinition.DisplayName
                : ActiveConfig.ApiKeyName;

    public string ActiveModelSummary =>
        HasConfiguredModel
            ? $"{ActiveProfileName} · {ActiveModel} · {ReasoningLabel(EffectiveReasoningDepth)}"
            : "未配置模型 · 请先在设置中添加 API Key";

    public static string ReasoningLabel(int depth) => depth switch
    {
        <= 0 => "Min",
        <= 16 => "Low",
        <= 33 => "Med",
        <= 50 => "High",
        <= 66 => "XHigh",
        <= 83 => "Max",
        _ => "Ultra"
    };

    /// <summary>
    /// Returns one row per saved API-key profile. Models are intentionally not expanded here:
    /// the toolbar first selects a profile, then chooses a model inside that profile.
    /// </summary>
    public IReadOnlyList<ModelProfileChoice> GetModelProfiles()
    {
        var profiles = new List<ModelProfileChoice>();
        foreach (var pair in Settings.Providers)
        {
            var definition = FindProviderDefinition(pair.Key);
            var config = pair.Value;
            if (definition is null || ProviderCatalog.IsLocal(definition))
            {
                continue;
            }

            var active = string.Equals(pair.Key, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase);
            var hasKey = !string.IsNullOrWhiteSpace(config.KeyRef);
            var models = GetModelsForProfile(pair.Key);
            // A profile without a saved KeyRef is not usable. Showing it in the
            // toolbar switcher makes a fresh install look configured.
            if (!hasKey)
            {
                continue;
            }

            var keyName = ProfileDisplayName(pair.Key, config, definition);
            var defaultModel = !string.IsNullOrWhiteSpace(config.Model)
                ? config.Model
                : (models.FirstOrDefault() ?? definition.DefaultModel);
            profiles.Add(new ModelProfileChoice(
                pair.Key,
                definition.DisplayName,
                keyName,
                defaultModel,
                models.Count,
                hasKey,
                active,
                ProfileReasoningDepth(config)));
        }

        return profiles
            .OrderByDescending(profile => profile.Active)
            .ThenBy(profile => profile.KeyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Returns the models saved under one profile, with the profile's current model first.</summary>
    public IReadOnlyList<string> GetModelsForProfile(string providerId)
    {
        if (!Settings.Providers.TryGetValue(providerId, out var config))
        {
            return [];
        }

        var models = (config.Models ?? [])
            .Select(model => model.Model)
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!string.IsNullOrWhiteSpace(config.Model) &&
            !models.Contains(config.Model, StringComparer.OrdinalIgnoreCase))
        {
            models.Insert(0, config.Model);
        }

        return models;
    }

    public bool SetActiveProfile(string providerId)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null || ProviderCatalog.IsLocal(definition) || !Settings.Providers.TryGetValue(providerId, out var config))
        {
            return false;
        }

        var model = !string.IsNullOrWhiteSpace(config.Model)
            ? config.Model
            : (GetModelsForProfile(providerId).FirstOrDefault() ?? definition.DefaultModel);
        return SetActiveModel(providerId, model);
    }

    /// <summary>
    /// Saves the default model of a profile without changing which profile is
    /// currently active. The settings page uses this when the user edits a
    /// profile that is not currently in use.
    /// </summary>
    public bool SetProfileDefaultModel(string providerId, string model)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null || ProviderCatalog.IsLocal(definition) || string.IsNullOrWhiteSpace(model))
        {
            return false;
        }

        var config = Settings.EnsureProvider(providerId, definition.DefaultModel);
        var saved = Settings.EnsureModel(config, model.Trim());
        config.Model = saved.Model;
        if (config.IsCustom)
        {
            config.SupportsVision = saved.SupportsVision;
            config.InputPricePerMillion = saved.InputPricePerMillion;
            config.OutputPricePerMillion = saved.OutputPricePerMillion;
            config.PriceCurrency = saved.PriceCurrency;
        }

        SaveSettings();
        if (string.Equals(providerId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("默认模型：" + ActiveProfileName + " · " + ActiveModel);
        }

        return true;
    }

    public bool SetProfileReasoningDepth(string providerId, int depth)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null || ProviderCatalog.IsLocal(definition))
        {
            return false;
        }

        var config = Settings.EnsureProvider(providerId, definition.DefaultModel);
        var clamped = Math.Clamp(depth, 0, 100);
        config.ReasoningDepth = clamped;
        if (string.Equals(providerId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase))
        {
            Settings.ReasoningDepth = clamped;
            Settings.ReasoningEnabled = clamped > 0;
            SetStatus("思考程度：" + ReasoningLabel(clamped));
        }

        SaveSettings();
        return true;
    }

    public bool SetProfileReasoningEnabled(string providerId, bool enabled)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null || ProviderCatalog.IsLocal(definition))
        {
            return false;
        }

        var current = ProfileReasoningDepth(Settings.EnsureProvider(providerId, definition.DefaultModel));
        var depth = enabled ? (current <= 0 ? 50 : current) : 0;
        return SetProfileReasoningDepth(providerId, depth);
    }

    private int ProfileReasoningDepth(ProviderConfig config) =>
        Math.Clamp(config.ReasoningDepth ?? (Settings.ReasoningEnabled ? Settings.ReasoningDepth : 0), 0, 100);

    private string ProfileDisplayName(string providerId, ProviderConfig config, ProviderDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(config.ApiKeyName))
        {
            return config.ApiKeyName;
        }

        if (!string.IsNullOrWhiteSpace(config.DisplayName))
        {
            return config.DisplayName;
        }

        return string.Equals(providerId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase)
            ? ActiveProfileName
            : definition.DisplayName;
    }

    public bool SetActiveModel(string providerId, string model)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null || ProviderCatalog.IsLocal(definition) || string.IsNullOrWhiteSpace(model))
        {
            return false;
        }

        var config = Settings.EnsureProvider(providerId, definition.DefaultModel);
        var saved = Settings.EnsureModel(config, model.Trim());
        config.Model = saved.Model;
        if (config.IsCustom)
        {
            config.SupportsVision = saved.SupportsVision;
            config.InputPricePerMillion = saved.InputPricePerMillion;
            config.OutputPricePerMillion = saved.OutputPricePerMillion;
            config.PriceCurrency = saved.PriceCurrency;
        }

        Settings.ActiveProviderId = providerId;
        SaveSettings();
        SetStatus("当前模型：" + ActiveProfileName + " · " + ActiveModel);
        return true;
    }

    public bool SetActiveProvider(string providerId)
    {
        return SetActiveProfile(providerId);
    }

    public void SetReasoningDepth(int depth)
    {
        SetProfileReasoningDepth(Settings.ActiveProviderId, depth);
    }

    public void SetReasoningEnabled(bool enabled)
    {
        SetProfileReasoningEnabled(Settings.ActiveProviderId, enabled);
    }

    public void SetStatus(string text, bool isError = false)
    {
        StatusText = text;
        StatusIsError = isError;
        RequestRefresh();
    }

    public UpdatePackage? AvailableUpdate { get; private set; }

    public Version CurrentAppVersion
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0, 0);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    /// <summary>
    /// Checks the release feed and shows the in-app update prompt. Startup
    /// checks are silent unless a newer release exists; manual checks always
    /// report the result. Downloading and installing are separate, explicit
    /// user actions in UpdateDialog.
    /// </summary>
    public async Task<UpdatePackage?> CheckForUpdatesAsync(bool silent = false, bool force = false)
    {
        if (_checkingUpdate)
        {
            return AvailableUpdate;
        }

        if (silent && !force && !Settings.AutoUpdateEnabled)
        {
            return null;
        }

        _checkingUpdate = true;
        if (!silent)
        {
            SetStatus("正在检查更新…");
        }

        try
        {
            var result = await AppUpdateService.CheckAsync(Settings.UpdateFeedUrl, CurrentAppVersion);
            if (result.Error is not null)
            {
                if (!silent)
                {
                    SetStatus(result.Error, true);
                    ShowMessage("检查更新", result.Error);
                }

                return null;
            }

            AvailableUpdate = result.Package;
            if (!result.HasUpdate)
            {
                if (!silent)
                {
                    SetStatus("当前已是最新版本 · " + CurrentAppVersion.ToString(3));
                    ShowMessage("检查更新", $"当前版本 {CurrentAppVersion.ToString(3)} 已是最新版本。");
                }

                return null;
            }

            if (silent && !force &&
                string.Equals(Settings.SkippedUpdateVersion, result.Package!.DisplayVersion, StringComparison.OrdinalIgnoreCase))
            {
                return result.Package;
            }

            SetStatus($"发现新版本 v{result.Package!.DisplayVersion}");
            var dialog = new UpdateDialog(this, result.Package);
            dialog.ShowDialog();
            return result.Package;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                SetStatus("检查更新失败：" + ex.Message, true);
                ShowMessage("检查更新", "检查更新失败：" + ex.Message);
            }

            return null;
        }
        finally
        {
            _checkingUpdate = false;
        }
    }

    public void RequestRefresh()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (Interlocked.Exchange(ref _refreshScheduled, 1) == 1)
        {
            return;
        }

        // Streaming providers can emit dozens of deltas per second. Refresh at
        // most ~15 times/s; the final delta is still applied because the
        // scheduled callback reads the latest session state.
        var waitMs = 66 - (DateTime.UtcNow - _lastRefreshUtc).TotalMilliseconds;
        if (waitMs > 0)
        {
            _ = Task.Delay(TimeSpan.FromMilliseconds(waitMs)).ContinueWith(_ =>
            {
                if (dispatcher.HasShutdownStarted)
                {
                    return;
                }

                dispatcher.BeginInvoke(new Action(PostRefresh), System.Windows.Threading.DispatcherPriority.Background);
            }, TaskScheduler.Default);
            return;
        }

        dispatcher.BeginInvoke(new Action(PostRefresh), System.Windows.Threading.DispatcherPriority.Background);

        void PostRefresh()
        {
            _lastRefreshUtc = DateTime.UtcNow;
            Volatile.Write(ref _refreshScheduled, 0);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSession(SelectionSession session, CapturedImage image)
    {
        Gate.Invalidate();
        Session = session;
        Image = image;
        Diagnostics.Write("selection.created", new { w = image.Width, h = image.Height, ocrLength = session.OcrText.Length });
        RequestRefresh();
    }

    public void UpsertTask(WatchTask task)
    {
        var tasks = Tasks.Load().ToList();
        var existing = tasks.FirstOrDefault(item => string.Equals(item.Id, task.Id, StringComparison.Ordinal));
        if (existing is null)
        {
            tasks.Add(task);
        }
        else
        {
            tasks[tasks.IndexOf(existing)] = task;
        }

        Tasks.Save(tasks);
        RequestRefresh();
    }

    public void DeleteTask(string id)
    {
        var tasks = Tasks.Load().Where(item => !string.Equals(item.Id, id, StringComparison.Ordinal)).ToList();
        Tasks.Save(tasks);
        RequestRefresh();
    }

    public void Notify(string title, string message) => Tray.Notify(title, message);

    public void ClearSession()
    {
        Gate.Invalidate();
        if (Selection.ExperienceOpen)
        {
            Selection.CloseExperience(clearSession: false);
        }

        Session = null;
        Image = null;
        Watch.Stop("会话已清除");
        RequestRefresh();
    }

    public Task<ExternalMcpTestResult> TestExternalMcpAsync(McpServerConfig config, CancellationToken cancellationToken = default) =>
        ExternalMcp.TestAsync(config, cancellationToken);

    public Task<string> CallExternalMcpAsync(
        McpServerConfig config,
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default) =>
        ExternalMcp.CallAsync(config, toolName, arguments, cancellationToken);

    public async Task<string?> GetApiKeyAsync(string providerId, CancellationToken cancellationToken = default)
    {
        var definition = FindProviderDefinition(providerId);
        var config = Settings.EnsureProvider(providerId, definition?.DefaultModel ?? string.Empty);
        return await Secrets.GetAsync("provider:" + (config.KeyRef ?? providerId), cancellationToken);
    }

    public async Task SetApiKeyAsync(string providerId, string key, CancellationToken cancellationToken = default)
    {
        var config = Settings.EnsureProvider(providerId, FindProviderDefinition(providerId)?.DefaultModel ?? string.Empty);
        await Secrets.SetAsync("provider:" + (config.KeyRef ?? providerId), key, cancellationToken);
    }

    public async Task RemoveApiKeyAsync(string providerId, CancellationToken cancellationToken = default)
    {
        var config = Settings.EnsureProvider(providerId, FindProviderDefinition(providerId)?.DefaultModel ?? string.Empty);
        await Secrets.RemoveAsync("provider:" + (config.KeyRef ?? providerId), cancellationToken);
    }

    /// <summary>
    /// Single entry point for every AI feature. Translation, answers,
    /// follow-ups, watch agents and cloud OCR all come through here; there is
    /// no built-in or local model fallback.
    /// </summary>
    public async Task<(ProviderDefinition Definition, ProviderConfig Config, IModelClient Client, string? Key)> CreateActiveClientAsync(
        CancellationToken cancellationToken = default)
    {
        var definition = ActiveDefinition;
        var config = ActiveConfig;
        var endpoint = string.IsNullOrWhiteSpace(config.BaseUrl) ? definition.BaseUrl : config.BaseUrl.Trim();
        if (ProviderCatalog.IsLocal(definition) || ProviderCatalog.IsLocalEndpoint(endpoint))
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "当前选择的是本地模型。请在设置中选择云端 API 模型后再试。");
        }

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "当前模型没有配置云端 API 地址。请先在设置中完成模型配置。");
        }

        var key = await GetApiKeyAsync(Settings.ActiveProviderId, cancellationToken);
        if (definition.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            throw new ModelException(
                ModelErrorKind.Authentication,
                "当前模型还没有填写 API Key。请先在设置中填写云端 API Key。");
        }

        return (definition, config, Providers.Create(definition, config, key), key);
    }

    /// <summary>
    /// Creates a client for a saved API-key profile and model without changing
    /// the global active model. Watch tasks can therefore use their own model
    /// while leaving translation, answers and follow-ups on the global choice.
    /// </summary>
    public async Task<(ProviderDefinition Definition, ProviderConfig Config, IModelClient Client, string? Key)> CreateClientForProfileAsync(
        string providerId,
        string model,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(providerId) ||
            !Settings.Providers.TryGetValue(providerId, out var saved))
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "所选监看模型配置已不存在，请重新选择模型。");
        }

        var definition = FindProviderDefinition(providerId);
        if (definition is null)
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "所选监看模型的服务商配置已不存在，请重新选择模型。");
        }

        var config = CopyProviderConfig(saved);
        if (!string.IsNullOrWhiteSpace(model))
        {
            config.Model = model.Trim();
            Settings.EnsureModel(config, config.Model);
        }

        var endpoint = string.IsNullOrWhiteSpace(config.BaseUrl) ? definition.BaseUrl : config.BaseUrl.Trim();
        if (ProviderCatalog.IsLocal(definition) || ProviderCatalog.IsLocalEndpoint(endpoint))
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "所选监看模型是本地端点。请在设置中选择云端 API 模型后再试。");
        }

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new ModelException(
                ModelErrorKind.Unsupported,
                "所选监看模型没有配置云端 API 地址。请先在设置中完成模型配置。");
        }

        var key = await GetApiKeyAsync(providerId, cancellationToken);
        if (definition.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            throw new ModelException(
                ModelErrorKind.Authentication,
                "所选监看模型还没有填写 API Key。请先在设置中完成模型配置。");
        }

        return (definition, config, Providers.Create(definition, config, key), key);
    }

    private static ProviderConfig CopyProviderConfig(ProviderConfig source) => new()
    {
        ProviderId = source.ProviderId,
        ApiKeyName = source.ApiKeyName,
        BaseUrl = source.BaseUrl,
        DisplayName = source.DisplayName,
        IsCustom = source.IsCustom,
        Model = source.Model,
        ReasoningDepth = source.ReasoningDepth,
        KeyRef = source.KeyRef,
        SupportsVision = source.SupportsVision,
        Enabled = source.Enabled,
        InputPricePerMillion = source.InputPricePerMillion,
        OutputPricePerMillion = source.OutputPricePerMillion,
        PriceCurrency = source.PriceCurrency,
        Models = (source.Models ?? []).Select(item => new SavedModelConfig
        {
            Model = item.Model,
            DisplayName = item.DisplayName,
            SupportsVision = item.SupportsVision,
            InputPricePerMillion = item.InputPricePerMillion,
            OutputPricePerMillion = item.OutputPricePerMillion,
            PriceCurrency = item.PriceCurrency,
            Source = item.Source
        }).ToList()
    };

    public async Task<bool> HasValidAutoGrantAsync(CancellationToken cancellationToken = default)
    {
        var grant = Settings.AutoAnswerGrant;
        if (grant is null)
        {
            return false;
        }

        var definition = ActiveDefinition;
        var config = ActiveConfig;
        if (!string.Equals(grant.ProviderId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(grant.BaseUrl, ActiveEndpoint, StringComparison.Ordinal) ||
            !string.Equals(grant.Model, config.Model, StringComparison.Ordinal))
        {
            return false;
        }

        var key = await GetApiKeyAsync(Settings.ActiveProviderId, cancellationToken);
        return string.Equals(grant.KeyFingerprint, Fingerprint(key), StringComparison.Ordinal);
    }

    public async Task GrantAutoAnswerAsync(CancellationToken cancellationToken = default)
    {
        var definition = ActiveDefinition;
        var config = ActiveConfig;
        var key = await GetApiKeyAsync(Settings.ActiveProviderId, cancellationToken);
        Settings.AutoAnswerGrant = new AutoAnswerGrant(
            Settings.ActiveProviderId,
            ActiveEndpoint,
            config.Model,
            Fingerprint(key),
            DateTimeOffset.UtcNow);
        SaveSettings();
    }

    public async Task<bool> HasValidImageConsentAsync(CancellationToken cancellationToken = default)
    {
        var grant = Settings.ImageConsent;
        if (grant is null)
        {
            return false;
        }

        var definition = ActiveDefinition;
        var config = ActiveConfig;
        if (!string.Equals(grant.ProviderId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(grant.BaseUrl, ActiveEndpoint, StringComparison.Ordinal) ||
            !string.Equals(grant.Model, config.Model, StringComparison.Ordinal))
        {
            return false;
        }

        var key = await GetApiKeyAsync(Settings.ActiveProviderId, cancellationToken);
        return string.Equals(grant.KeyFingerprint, Fingerprint(key), StringComparison.Ordinal);
    }

    public bool ImageConsentMatchesActive
    {
        get
        {
            var grant = Settings.ImageConsent;
            if (grant is null)
            {
                return false;
            }

            var config = ActiveConfig;
            return string.Equals(grant.ProviderId, Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(grant.BaseUrl, ActiveEndpoint, StringComparison.Ordinal) &&
                   string.Equals(grant.Model, config.Model, StringComparison.Ordinal);
        }
    }

    public async Task GrantImageConsentAsync(CancellationToken cancellationToken = default)
    {
        var definition = ActiveDefinition;
        var config = ActiveConfig;
        var key = await GetApiKeyAsync(Settings.ActiveProviderId, cancellationToken);
        Settings.ImageConsent = new ImageConsentGrant(
            Settings.ActiveProviderId,
            ActiveEndpoint,
            config.Model,
            Fingerprint(key),
            DateTimeOffset.UtcNow);
        SaveSettings();
    }

    public static string? Fingerprint(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
    }

    public async Task SetAgentEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        if (enabled)
        {
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await Secrets.SetAsync("agent:token", token, cancellationToken);
            Settings.AgentEnabled = true;
            Agent.Start();
        }
        else
        {
            Agent.Stop();
            await Secrets.RemoveAsync("agent:token", cancellationToken);
            Settings.AgentEnabled = false;
        }

        SaveSettings();
        SetStatus(enabled ? "Agent 联动已启用（本机 DPAPI 令牌）。" : "Agent 联动已关闭。");
    }

    public string UsageDisplayText
    {
        get
        {
            var entry = Session?.LastUsage;
            return entry is null ? string.Empty : FormatUsage(entry);
        }
    }

    public string FormatUsage(UsageEntry entry)
    {
        var tokens = $"≈ {entry.TotalTokens:N0} tok";
        var cost = EstimateCost(entry);
        return cost is null ? tokens : $"{tokens} · {FormatMoney(cost.Value)}";
    }

    public decimal? EstimateCost(UsageEntry entry)
    {
        if (entry.EstimatedCostUsd is { } captured)
        {
            return ConvertUsd(captured);
        }

        return EstimateCostUsd(entry.ProviderId, entry.Model, entry.InputTokens, entry.OutputTokens) is { } usd
            ? ConvertUsd(usd)
            : null;
    }

    public decimal? EstimateCostUsd(string providerId, string model, int inputTokens, int outputTokens)
    {
        // Prefer the online catalog; it is refreshed from models.dev in the
        // background and keeps the display close to current public pricing.
        var pricingProviderId = Settings.Providers.TryGetValue(providerId, out var pricingProfile) &&
                               !string.IsNullOrWhiteSpace(pricingProfile.ProviderId)
            ? pricingProfile.ProviderId
            : providerId;
        if (Pricing.Find(pricingProviderId, model) is { } online)
        {
            return inputTokens / 1_000_000m * online.InputPerMillionUsd +
                   outputTokens / 1_000_000m * online.OutputPerMillionUsd;
        }

        if (!Settings.Providers.TryGetValue(providerId, out var config) ||
            config.InputPricePerMillion <= 0 && config.OutputPricePerMillion <= 0)
        {
            return null;
        }

        var amount = inputTokens / 1_000_000m * config.InputPricePerMillion +
                     outputTokens / 1_000_000m * config.OutputPricePerMillion;
        return string.Equals(config.PriceCurrency, "CNY", StringComparison.OrdinalIgnoreCase)
            ? amount / Settings.UsdToCnyRate
            : amount;
    }

    private decimal ConvertUsd(decimal usd) =>
        string.Equals(Settings.UsageCurrency, "USD", StringComparison.OrdinalIgnoreCase)
            ? usd
            : usd * Settings.UsdToCnyRate;

    public (long Tokens, decimal? Cost, int Calls) GetUsageSummary()
    {
        return Summarize(Usage.Entries);
    }

    public (long Tokens, decimal? Cost, int Calls) GetTodayUsageSummary()
    {
        var today = DateTimeOffset.Now.Date;
        return Summarize(Usage.Entries.Where(entry => entry.At.ToLocalTime().Date == today).ToArray());
    }

    public string CurrencySymbol => string.Equals(Settings.UsageCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? "$" : "¥";

    public string FormatMoney(decimal value) => CurrencySymbol + value.ToString("0.0000");

    private (long Tokens, decimal? Cost, int Calls) Summarize(IReadOnlyList<UsageEntry> entries)
    {
        decimal? cost = null;
        foreach (var entry in entries)
        {
            if (EstimateCost(entry) is not { } item)
            {
                continue;
            }

            cost = (cost ?? 0) + item;
        }

        return (entries.Sum(entry => (long)entry.TotalTokens), cost, entries.Count);
    }

    private async Task InitializeOnlinePricingAsync()
    {
        while (!_pricingRefreshCts.IsCancellationRequested)
        {
            try
            {
                await Task.WhenAll(
                    Pricing.RefreshAsync(_pricingRefreshCts.Token),
                    RefreshExchangeRateAsync(_pricingRefreshCts.Token, quiet: true));
            }
            catch
            {
                // Online pricing is best effort; local prices remain usable.
            }

            try
            {
                // Prices and FX rates change slowly. A one-minute loop wrote a
                // multi-megabyte catalog every minute; six hours is sufficient
                // while manual refresh remains available.
                await Task.Delay(TimeSpan.FromHours(6), _pricingRefreshCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void ConfigureSessionIdleTimer()
    {
        _sessionIdleTimer?.Stop();
        _sessionIdleTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _sessionIdleTimer.Tick += (_, _) =>
        {
            var session = Session;
            if (session is null)
            {
                return;
            }

            var idle = TimeSpan.FromMinutes(Math.Max(5, Settings.SessionIdleMinutes));
            if (session.IsExpired(DateTimeOffset.Now, idle))
            {
                ClearSession();
                SetStatus($"会话已闲置 {idle.TotalMinutes:0} 分钟，原文与答案已从内存清除。");
            }
        };
        _sessionIdleTimer.Start();
    }

    public void ConfigureAutoTheme()
    {
        _autoThemeTimer?.Stop();
        _autoThemeTimer = null;
        if (!Settings.AutoThemeEnabled)
        {
            return;
        }

        ApplyAutoTheme(animate: false);
        _autoThemeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _autoThemeTimer.Tick += (_, _) => ApplyAutoTheme(animate: true);
        _autoThemeTimer.Start();
    }

    private void ApplyAutoTheme(bool animate)
    {
        if (!Settings.AutoThemeEnabled)
        {
            return;
        }

        var dayStart = TimeOnly.TryParseExact(Settings.AutoThemeDayStart, "HH:mm", out var day)
            ? day
            : new TimeOnly(7, 0);
        var nightStart = TimeOnly.TryParseExact(Settings.AutoThemeNightStart, "HH:mm", out var night)
            ? night
            : new TimeOnly(19, 0);
        var now = TimeOnly.FromDateTime(DateTime.Now);
        var isNight = dayStart < nightStart
            ? now < dayStart || now >= nightStart
            : now >= nightStart && now < dayStart;
        var target = isNight ? AstraThemeMode.Night : AstraThemeMode.Day;
        if (Theme.Mode != target)
        {
            SetTheme(target, animate);
        }
    }

    public void SetTheme(AstraThemeMode mode, bool animate = false)
    {
        if (Theme.Mode == mode)
        {
            return;
        }

        var preset = mode == AstraThemeMode.Night ? "galaxy" : "paper";
        Theme.ApplyPreset(
            preset,
            AccentForMode(mode),
            Settings.ThemeMainOverride,
            Settings.ThemePanelOverride,
            Settings.ThemeToolbarOverride,
            animate);
        Settings.ThemeMode = mode == AstraThemeMode.Night ? "night" : "day";
        Settings.ThemePreset = preset;
        SaveSettings();
    }

    public void ToggleTheme() => SetTheme(Theme.Mode == AstraThemeMode.Night ? AstraThemeMode.Day : AstraThemeMode.Night);

    public async Task RefreshExchangeRateAsync(CancellationToken cancellationToken = default, bool quiet = false)
    {
        try
        {
            var json = await ExchangeRateHttp.GetStringAsync(
                "https://open.er-api.com/v6/latest/USD",
                cancellationToken).ConfigureAwait(true);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("rates", out var rates) &&
                rates.TryGetProperty("CNY", out var cny) &&
                cny.ValueKind == JsonValueKind.Number &&
                cny.TryGetDecimal(out var rate) && rate > 0)
            {
                var rounded = Math.Round(rate, 4);
                if (Settings.UsdToCnyRate == rounded)
                {
                    return;
                }

                Settings.UsdToCnyRate = rounded;
                SaveSettings();
                if (!quiet)
                {
                    SetStatus($"汇率已更新：1 USD ≈ {Settings.UsdToCnyRate:0.####} CNY");
                }

                return;
            }

            if (!quiet)
            {
                SetStatus("汇率服务没有返回 CNY 汇率。", true);
            }
        }
        catch (Exception ex)
        {
            if (!quiet)
            {
                SetStatus("汇率更新失败：" + ex.Message, true);
            }
        }
    }

    public void ApplyThemePreset(string preset, bool animate = false)
    {
        Settings.ThemePreset = preset;
        Theme.ApplyPreset(
            preset,
            AccentForPreset(preset),
            Settings.ThemeMainOverride,
            Settings.ThemePanelOverride,
            Settings.ThemeToolbarOverride,
            animate);
        Settings.ThemeMode = Theme.IsNight ? "night" : "day";
        SaveSettings();
        SetStatus("主题已应用：" + (preset switch
        {
            "galaxy" => "银河星空",
            "graphite" => "冷灰金色",
            "sand" => "米色陶土",
            _ => "纸墨朱砂"
        }));
    }

    public void ApplyThemeColors(string accentDay, string accentNight, string main, string panel, string toolbar)
    {
        Settings.ThemeAccentDay = accentDay.Trim();
        Settings.ThemeAccentNight = accentNight.Trim();
        // The old single field is now only a migration source.
        Settings.ThemeAccentOverride = string.Empty;
        Settings.ThemeMainOverride = main.Trim();
        Settings.ThemePanelOverride = panel.Trim();
        Settings.ThemeToolbarOverride = toolbar.Trim();
        Theme.ApplyPreset(
            Settings.ThemePreset,
            AccentForMode(Theme.Mode),
            Settings.ThemeMainOverride,
            Settings.ThemePanelOverride,
            Settings.ThemeToolbarOverride,
            animate: true);
        SaveSettings();
        SetStatus("配色已应用。");
    }

    private string AccentForMode(AstraThemeMode mode)
    {
        var configured = mode == AstraThemeMode.Night ? Settings.ThemeAccentNight : Settings.ThemeAccentDay;
        return string.IsNullOrWhiteSpace(configured) ? Settings.ThemeAccentOverride : configured;
    }

    private string AccentForPreset(string preset) =>
        preset is "galaxy" or "graphite"
            ? AccentForMode(AstraThemeMode.Night)
            : AccentForMode(AstraThemeMode.Day);

    public void SaveSettings()
    {
        SettingsStore.Save(Settings);
        Diagnostics.Enabled = Settings.DiagnosticsEnabled;
        RequestRefresh();
    }

    public async Task<(bool Ok, string Message)> TestProviderAsync(
        string providerId,
        string? baseUrl,
        string model,
        string? key,
        CancellationToken cancellationToken = default)
    {
        var definition = FindProviderDefinition(providerId);
        if (definition is null)
        {
            return (false, "未知的服务商。");
        }

        if (definition.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            return (false, "该服务商需要 API Key。");
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            return (false, "请填写模型标识。");
        }

        var config = new ProviderConfig { BaseUrl = baseUrl, Model = model };
        var client = Providers.Create(definition, config, key);
        var request = new ModelRequest(
            model,
            [
                new ChatMessage(ChatRole.System, "你是连接测试助手。"),
                new ChatMessage(ChatRole.User, "请只回复 OK。")
            ],
            16,
            0);

        try
        {
            var received = new StringBuilder();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await foreach (var chunk in client.StreamAsync(request, timeout.Token))
            {
                received.Append(chunk);
                if (received.Length >= 16)
                {
                    break;
                }
            }

            return received.Length > 0
                ? (true, "连接成功。")
                : (false, "连接成功但服务商没有返回文本。");
        }
        catch (ModelException ex)
        {
            return (false, ex.ToUserMessage());
        }
        catch (OperationCanceledException)
        {
            return (false, "连接超时。");
        }
        catch (Exception ex)
        {
            return (false, "连接失败：" + ex.Message);
        }
    }

    /// <summary>
    /// Reclaim physical pages after the workspace or OCR work goes idle. This
    /// does not replace disposing the window; it only makes the resident set
    /// reflect the work the app is actually doing.
    /// </summary>
    public static void TrimWorkingSet()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    /// <summary>
    /// Release the OCR model and trim resident pages after the selection UI has
    /// been closed for a while. A tray-resident app should not keep a frozen
    /// screen capture and an ONNX session alive when no selection is open.
    /// </summary>
    public void ScheduleIdleCleanup()
    {
        if (IsExiting)
        {
            return;
        }

        _idleCleanupCts?.Cancel();
        _idleCleanupCts?.Dispose();
        var cts = new CancellationTokenSource();
        _idleCleanupCts = cts;
        _ = Task.Delay(TimeSpan.FromSeconds(45), cts.Token).ContinueWith(task =>
        {
            if (task.IsCanceled)
            {
                return;
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null)
            {
                return;
            }

            dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_idleCleanupCts, cts))
                {
                    return;
                }

                _idleCleanupCts = null;
                cts.Dispose();
                ReleaseIdleResources();
            }));
        }, TaskScheduler.Default);
    }

    public void CancelIdleCleanup()
    {
        _idleCleanupCts?.Cancel();
        _idleCleanupCts?.Dispose();
        _idleCleanupCts = null;
    }

    private void ReleaseIdleResources()
    {
        if (Selection.IsActive || Selection.ExperienceOpen)
        {
            return;
        }

        if (Ocr is EngineSelectingTextRecognizer selecting)
        {
            selecting.ReleaseIdle();
        }

        if (Main?.IsVisible != true)
        {
            TrimWorkingSet();
        }
    }

    public void ShowPage(string page)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => ShowPage(page)));
            return;
        }

        var main = Main ??= new MainWindow(this);
        main.Show();
        if (main.WindowState == WindowState.Minimized)
        {
            main.WindowState = WindowState.Normal;
        }

        main.Activate();
        main.Navigate(page);
    }

    /// <summary>
    /// Opens the offline new-user document. The first launch uses this instead
    /// of an interactive overlay guide; About can reopen it at any time.
    /// </summary>
    public void ShowNewbieDocs()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(ShowNewbieDocs));
            return;
        }

        if (Main is null)
        {
            ShowPage("home");
        }

        if (Main is null)
        {
            return;
        }

        var window = new DocsWindow(DocsMode.Usage)
        {
            Owner = Main
        };
        window.Show();
    }

    public void HideMain() => Main?.Hide();

    public void ShowMessage(string title, string message)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            MessageDialog.Show(Main, title, message);
        }
        else
        {
            dispatcher.BeginInvoke(new Action(() => MessageDialog.Show(Main, title, message)));
        }
    }

    public bool Confirm(string title, string body, string preview, string confirmText)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return ConsentDialog.Show(Main, title, body, preview, confirmText);
        }

        return dispatcher.Invoke(() => ConsentDialog.Show(Main, title, body, preview, confirmText));
    }

    public void ExitApp()
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        Gate.Invalidate();
        Watch.Stop("退出");
        Selection.Cancel();
        Selection.CloseExperience(clearSession: false);
        // Dispose is idempotent and is called by App.OnExit after Shutdown.
        // Do not dispose tray/hotkey objects here a second time.
        Application.Current?.Shutdown();
    }

    private void RegisterHotkeyProfiles()
    {
        foreach (var binding in _hotkeyBindings)
        {
            Hotkeys.Unregister(binding.Id);
        }

        if (WatchHotkeyId != 0)
        {
            Hotkeys.Unregister(WatchHotkeyId);
        }

        _hotkeyBindings.Clear();
        SelectHotkeyId = 0;
        WatchHotkeyId = 0;
        foreach (var profile in Settings.HotkeyProfiles.Where(p => p.Enabled))
        {
            if (string.IsNullOrWhiteSpace(profile.Gesture))
            {
                continue;
            }

            if (FindHotkeyConflict(profile.Gesture, profile.Id) is { } startupConflict)
            {
                StatusText = "快捷键冲突：" + profile.Name + " 与「" + startupConflict + "」重复。";
                StatusIsError = true;
                continue;
            }

            var id = Hotkeys.Register(profile.Gesture, out var error);
            if (id == 0)
            {
                StatusText = error ?? $"快捷键注册失败：{profile.Name}";
                StatusIsError = true;
                continue;
            }

            _hotkeyBindings.Add(new HotkeyBinding(id, profile));
            if (string.Equals(profile.Id, "manual", StringComparison.OrdinalIgnoreCase))
            {
                SelectHotkeyId = id;
            }
        }

        if (SelectHotkeyId == 0 && _hotkeyBindings.Count > 0)
        {
            SelectHotkeyId = _hotkeyBindings[0].Id;
        }

        var manualNormalEnabled = Settings.HotkeyProfiles.Any(profile =>
            profile.Enabled && string.Equals(profile.Id, "manual", StringComparison.OrdinalIgnoreCase));
        var manualTripleEnabled = Settings.TripleTapProfiles.Any(profile =>
            profile.Enabled && string.Equals(profile.Id, "manual", StringComparison.OrdinalIgnoreCase));
        if (SelectHotkeyId == 0 && manualNormalEnabled && !manualTripleEnabled)
        {
            StatusText = "框选快捷键注册失败，请到设置中更换。";
            StatusIsError = true;
        }

        if (Settings.WatchHotkeyEnabled && !string.IsNullOrWhiteSpace(Settings.WatchHotkey))
        {
            WatchHotkeyId = Hotkeys.Register(Settings.WatchHotkey, out var watchError);
            if (WatchHotkeyId == 0)
            {
                StatusText = watchError ?? "监看快捷键注册失败。";
                StatusIsError = true;
            }
        }
    }

    public bool ReplaceProfileHotkey(string profileId, string gesture, out string? error)
    {
        var profile = Settings.HotkeyProfiles.FirstOrDefault(p =>
            string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            error = "找不到快捷键配置。";
            return false;
        }

        if (string.Equals(profile.Gesture, gesture.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            error = null;
            return true;
        }

        if (FindHotkeyConflict(gesture, profile.Id) is { } conflict)
        {
            error = "快捷键已被「" + conflict + "」使用，请换一个组合。";
            return false;
        }

        var oldBinding = _hotkeyBindings.FirstOrDefault(b => b.Profile.Id == profile.Id);
        var newId = Hotkeys.Register(gesture, out error);
        if (newId == 0)
        {
            return false;
        }

        if (oldBinding is not null)
        {
            Hotkeys.Unregister(oldBinding.Id);
            _hotkeyBindings.Remove(oldBinding);
            if (SelectHotkeyId == oldBinding.Id)
            {
                SelectHotkeyId = 0;
            }
        }

        profile.Gesture = gesture;
        _hotkeyBindings.Add(new HotkeyBinding(newId, profile));
        if (SelectHotkeyId == 0)
        {
            SelectHotkeyId = newId;
        }

        SaveSettings();
        error = null;
        return true;
    }

    public bool ReplaceWatchHotkey(string gesture, out string? error)
    {
        if (string.Equals(gesture, Settings.WatchHotkey, StringComparison.OrdinalIgnoreCase) && WatchHotkeyId != 0)
        {
            error = null;
            return true;
        }

        if (FindHotkeyConflict(gesture, null, includeWatch: false) is { } conflict)
        {
            error = "快捷键已被「" + conflict + "」使用，请换一个组合。";
            return false;
        }

        var id = Hotkeys.Register(gesture, out error);
        if (id == 0)
        {
            return false;
        }

        if (WatchHotkeyId != 0)
        {
            Hotkeys.Unregister(WatchHotkeyId);
        }

        WatchHotkeyId = id;
        Settings.WatchHotkey = gesture;
        SaveSettings();
        return true;
    }

    /// <summary>
    /// Temporarily removes RegisterHotKey bindings while the settings page is
    /// recording a key chord, so the chord reaches the WPF text box instead of
    /// opening a selection. The old bindings are restored when recording ends.
    /// </summary>
    public void SuspendHotkeysForCapture()
    {
        if (_hotkeyCaptureSuspended)
        {
            return;
        }

        _hotkeyCaptureSuspended = true;
        foreach (var binding in _hotkeyBindings)
        {
            Hotkeys.Unregister(binding.Id);
        }

        if (WatchHotkeyId != 0)
        {
            Hotkeys.Unregister(WatchHotkeyId);
        }

        // The passive triple-tap hook is separate from RegisterHotKey; disable
        // it too so a recorded key cannot trigger a selection mid-capture.
        TripleTap.DisableForCapture();
    }

    public void ResumeHotkeysForCapture()
    {
        if (!_hotkeyCaptureSuspended)
        {
            return;
        }

        _hotkeyCaptureSuspended = false;
        RegisterHotkeyProfiles();
        ConfigureTripleTap();
    }

    public string? FindHotkeyConflict(string gesture, string? excludeProfileId, bool includeWatch = true, bool includeTriple = true, bool includeFill = true)
    {
        if (!HotkeyGesture.TryParse(gesture, out var candidate, out _) || candidate is null)
        {
            return null;
        }

        foreach (var profile in Settings.HotkeyProfiles.Where(p => p.Enabled))
        {
            if (!string.IsNullOrWhiteSpace(excludeProfileId) &&
                string.Equals(profile.Id, excludeProfileId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (HotkeyGesture.TryParse(profile.Gesture, out var existing, out _) &&
                existing is not null && SameGesture(candidate, existing))
            {
                return profile.Name;
            }
        }

        if (includeWatch && Settings.WatchHotkeyEnabled &&
            HotkeyGesture.TryParse(Settings.WatchHotkey, out var watch, out _) &&
            watch is not null && SameGesture(candidate, watch))
        {
            return "持续监看";
        }

        if (includeFill &&
            HotkeyGesture.TryParse(Settings.FillHotkey, out var fill, out _) &&
            fill is not null && SameGesture(candidate, fill))
        {
            return "填入";
        }

        if (includeTriple)
        {
            foreach (var triple in Settings.TripleTapProfiles.Where(profile => profile.Enabled))
            {
                if (HotkeyGesture.TryParse($"{triple.HoldKey}+{triple.TapKey}", out var parsed, out _) &&
                    parsed is not null &&
                    SameGesture(candidate, parsed))
                {
                    return triple.Name;
                }
            }
        }

        return null;
    }

    public bool ValidateFillHotkey(string gesture, out string? error)
    {
        error = null;
        if (!HotkeyGesture.TryParse(gesture, out _, out error))
        {
            return false;
        }

        if (FindHotkeyConflict(gesture, null, includeFill: false) is { } conflict)
        {
            error = "热键冲突：已被「" + conflict + "」使用。";
            return false;
        }

        return Hotkeys.Probe(gesture, out error);
    }

    public IReadOnlyList<string> DetectHotkeyConflicts()
    {
        var findings = new List<string>();
        var entries = Settings.HotkeyProfiles
            .Where(p => p.Enabled)
            .Select(p => (Name: p.Name, Gesture: p.Gesture))
            .Concat(Settings.WatchHotkeyEnabled
                ? new[] { ("持续监看", Settings.WatchHotkey) }
                : Array.Empty<(string Name, string Gesture)>())
            .Append(("填入", Settings.FillHotkey));
        entries = entries.Concat(Settings.TripleTapProfiles
            .Where(profile => profile.Enabled)
            .Select(profile => (Name: profile.Name + "组合触发", Gesture: $"{profile.HoldKey}+{profile.TapKey}")));
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, gesture) in entries)
        {
            if (!HotkeyGesture.TryParse(gesture, out var parsed, out _) || parsed is null)
            {
                continue;
            }

            var key = parsed.Modifiers + ":" + parsed.VirtualKey;
            if (seen.TryGetValue(key, out var first))
            {
                findings.Add($"{name} 与 {first} 重复：{gesture}");
            }
            else
            {
                seen[key] = name;
            }
        }

        return findings;
    }

    private static bool SameGesture(HotkeyGesture left, HotkeyGesture right) =>
        left.Modifiers == right.Modifiers && left.VirtualKey == right.VirtualKey;

    private void ConfigureTripleTap()
    {
        var ok = TripleTap.Configure(Settings.TripleTapProfiles, out var error);
        if (!ok)
        {
            StatusText = error ?? "组合触发配置无效。";
            StatusIsError = true;
        }
    }

    public TripleTapProfile? FindTripleProfile(string id) =>
        Settings.TripleTapProfiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));

    public bool ReplaceTripleTapProfile(string id, bool enabled, string holdKey, string tapKey, out string? error)
    {
        var profile = FindTripleProfile(id);
        if (profile is null)
        {
            error = "找不到组合触发配置。";
            return false;
        }

        if (enabled &&
            string.Equals(profile.HoldKey, holdKey.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(profile.TapKey, tapKey.Trim(), StringComparison.OrdinalIgnoreCase) &&
            profile.Enabled == enabled)
        {
            error = null;
            return true;
        }

        var previousEnabled = profile.Enabled;
        var previousHold = profile.HoldKey;
        var previousTap = profile.TapKey;
        profile.Enabled = enabled;
        profile.HoldKey = holdKey.Trim();
        profile.TapKey = tapKey.Trim();

        if (!TripleTap.Configure(Settings.TripleTapProfiles, out error))
        {
            profile.Enabled = previousEnabled;
            profile.HoldKey = previousHold;
            profile.TapKey = previousTap;
            TripleTap.Configure(Settings.TripleTapProfiles, out _);
            return false;
        }

        SaveSettings();
        SetStatus(enabled
            ? $"{profile.Name}组合触发：按住 {profile.HoldKey}，2 秒内连点 {profile.TapKey} 三下。"
            : $"{profile.Name}组合触发已关闭。");
        return true;
    }

    public bool ReplaceTripleTapHotkey(bool enabled, string holdKey, string tapKey, out string? error) =>
        ReplaceTripleTapProfile("manual", enabled, holdKey, tapKey, out error);

    public bool SetNormalHotkeyEnabled(string id, bool enabled, out string? error)
    {
        error = null;
        var triple = FindTripleProfile(id);
        var profile = string.Equals(id, "watch", StringComparison.OrdinalIgnoreCase)
            ? null
            : Settings.HotkeyProfiles.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (profile is null && !string.Equals(id, "watch", StringComparison.OrdinalIgnoreCase))
        {
            error = "找不到快捷键配置。";
            return false;
        }

        if (string.Equals(id, "watch", StringComparison.OrdinalIgnoreCase))
        {
            Settings.WatchHotkeyEnabled = enabled;
        }
        else
        {
            profile!.Enabled = enabled;
        }

        SaveSettings();
        RegisterHotkeyProfiles();
        ConfigureTripleTap();
        SetStatus(enabled ? "快捷键已开启。" : "快捷键已关闭。");
        return true;
    }

    public bool SetTripleTapEnabled(string id, bool enabled, out string? error)
    {
        error = null;
        var triple = FindTripleProfile(id);
        if (triple is null)
        {
            error = "找不到组合触发配置。";
            return false;
        }

        var previous = triple.Enabled;
        triple.Enabled = enabled;
        if (!TripleTap.Configure(Settings.TripleTapProfiles, out error))
        {
            triple.Enabled = previous;
            TripleTap.Configure(Settings.TripleTapProfiles, out _);
            return false;
        }

        SaveSettings();
        RegisterHotkeyProfiles();
        SetStatus(enabled ? "组合触发已开启。" : "组合触发已关闭。");
        return true;
    }

    private void OnTripleTap(object? sender, TripleTapTriggeredEventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => OnTripleTap(sender, e)));
            return;
        }

        if (_hotkeyCaptureSuspended || Selection.IsActive || Selection.ExperienceOpen)
        {
            return;
        }

        var action = HotkeyProfile.ParseAction(e.Id);
        _ = Selection.BeginAsync(action);
    }

    private void OnHotkey(object? sender, HotkeyPressedEventArgs e)
    {
        var binding = _hotkeyBindings.FirstOrDefault(b => b.Id == e.Id);
        if (binding is not null)
        {
            _ = Selection.BeginAsync(binding.Profile);
        }
        else if (WatchHotkeyId != 0 && e.Id == WatchHotkeyId)
        {
            Watch.BeginNewSelection();
        }
        else if (FillHotkeyId != 0 && e.Id == FillHotkeyId)
        {
            _ = Fill.OnFillHotkeyAsync();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _pricingRefreshCts.Cancel();
        _pricingRefreshCts.Dispose();
        _sessionIdleTimer?.Stop();
        _sessionIdleTimer = null;
        Gate.Invalidate();
        Watch.Stop("退出", silent: true);
        Selection.Cancel();
        Selection.CloseExperience(clearSession: false);
        Tray.Dispose();
        Agent.Dispose();
        Hotkeys.Dispose();
        TripleTap.Dispose();
        (Ocr as IDisposable)?.Dispose();
        (FillService as IDisposable)?.Dispose();
        Pricing.Dispose();
    }
}
