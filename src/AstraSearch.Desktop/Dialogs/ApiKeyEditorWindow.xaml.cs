// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Settings;
using AstraSearch.Desktop.Models;

namespace AstraSearch.Desktop.Dialogs;

/// <summary>
/// Creates or edits one API-key profile. Connectivity is verified against the
/// vendor model-list endpoint before a new key can be stored. The key is held
/// only in this dialog until the final save, then written through DPAPI.
/// </summary>
public partial class ApiKeyEditorWindow : Window
{
    private readonly AppHost _host;
    private readonly string? _profileId;
    private readonly List<ModelOption> _options = [];
    private readonly DispatcherTimer _probeDebounce;
    private ProviderDefinition? _definition;
    private bool _loading = true;
    private bool _verified;
    private string _verifiedKey = string.Empty;
    private CancellationTokenSource? _probeCts;
    private bool _autoName = true;

    public ApiKeyEditorWindow(AppHost host, string? profileId = null)
    {
        _host = host;
        _profileId = profileId;
        InitializeComponent();
        // Keep the editor usable on a small or high-DPI work area instead of
        // letting its fixed design width extend past the screen edge.
        var workArea = SystemParameters.WorkArea;
        MaxWidth = Math.Max(560, workArea.Width - 40);
        MaxHeight = Math.Max(460, workArea.Height - 40);
        if (MinWidth > MaxWidth)
        {
            MinWidth = MaxWidth;
        }
        if (MinHeight > MaxHeight)
        {
            MinHeight = MaxHeight;
        }
        UiMotion.PrepareWindow(this);
        _probeDebounce = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(850)
        };
        _probeDebounce.Tick += async (_, _) =>
        {
            _probeDebounce.Stop();
            await ProbeAsync();
        };

        var options = ProviderCatalog.CloudOnly
            .Select(definition => new ProviderOption(definition))
            .ToArray();
        ProviderBox.ItemsSource = options;
        ProviderBox.DisplayMemberPath = nameof(ProviderOption.Label);
        NameBox.TextChanged += (_, _) =>
        {
            if (!_loading)
            {
                _autoName = false;
            }
        };
        BaseUrlBox.TextChanged += (_, _) => InvalidateProbe();
        KeyBox.PasswordChanged += (_, _) =>
        {
            // Never send a partial key: a keystroke-level debounce used to probe
            // after eight characters, which leaked invalid prefixes to vendors
            // and could trigger their abuse controls. The user clicks
            // "测试连接" explicitly.
            InvalidateProbe();
        };
        Loaded += (_, _) =>
        {
            // CenterOwner can place an 820 DIP form below the work area on a
            // 1080p display at 150%. Clamp the form before showing the model
            // footer so the save action remains reachable on small screens.
            var monitor = AstraSearch.Windows.Win32.MonitorService.FromPoint(
                (int)Math.Round(Left + Math.Max(0, ActualWidth) / 2),
                (int)Math.Round(Top + Math.Max(0, ActualHeight) / 2));
            AstraSearch.Desktop.Experience.WindowPlacement.FitInsideWorkArea(this, monitor, 520, 500);
            LoadInitialState();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    public string? SavedProfileId { get; private set; }
    public string ResultMessage { get; private set; } = string.Empty;
    public bool ActivatedModel { get; private set; }

    private void LoadInitialState()
    {
        _loading = true;
        if (_profileId is not null &&
            _host.Settings.Providers.TryGetValue(_profileId, out var profile))
        {
            Title = "编辑模型";
            TitleText.Text = "编辑模型";
            EditorHintText.Text = "修改名称、Base URL 或模型；如需更换 Key，输入新 Key 后会重新检测。";
            SaveButton.Content = "保存模型";
            var providerId = string.IsNullOrWhiteSpace(profile.ProviderId) ? _profileId : profile.ProviderId;
            SelectProvider(providerId);
            NameBox.Text = string.IsNullOrWhiteSpace(profile.ApiKeyName)
                ? (string.IsNullOrWhiteSpace(profile.DisplayName) ? _definition?.DisplayName ?? "API Key" : profile.DisplayName)
                : profile.ApiKeyName;
            BaseUrlBox.Text = profile.BaseUrl ?? _definition?.BaseUrl ?? string.Empty;
            ProviderBox.IsEnabled = false;
            KeyHint.Text = profile.KeyRef is null
                ? "尚未保存 Key；输入后会自动检测。"
                : "Key 已保存。留空则保留原 Key；输入新 Key 会重新检测。";
            _options.Clear();
            _options.AddRange((profile.Models ?? []).Select(model => new ModelOption(model.Model)
            {
                IsSelected = true
            }));
            ModelList.ItemsSource = _options;
            EmptyModelsHint.Visibility = _options.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ModelsHint.Text = _options.Count == 0
                ? "当前 Key 下还没有保存模型，可检测后重新选择。"
                : $"当前保存 {_options.Count} 个模型；可增减后保存。";
            SelectAllBox.IsEnabled = _options.Count > 0;
            if (_options.Count == 0 && profile.KeyRef is not null)
            {
                // Existing profiles may show models only after a fresh probe.
                _ = ProbeAsync();
            }
        }
        else
        {
            TitleText.Text = "添加模型";
            EditorHintText.Text = "填写 Key 后先检测连通性，再从该 Key 返回的模型中选择；检测失败不会保存。";
            SaveButton.Content = "保存 Key 与模型";
            SelectProvider("deepseek");
            NameBox.Text = _definition?.DisplayName ?? "API Key";
            BaseUrlBox.Text = _definition?.BaseUrl ?? string.Empty;
            _autoName = true;
        }

        _loading = false;
        UpdateSaveState();
    }

    private void SelectProvider(string providerId)
    {
        var options = ProviderBox.ItemsSource as IEnumerable<ProviderOption>;
        var selected = options?.FirstOrDefault(option =>
            string.Equals(option.Definition.Id, providerId, StringComparison.OrdinalIgnoreCase));
        ProviderBox.SelectedItem = selected ?? options?.FirstOrDefault();
        _definition = (ProviderBox.SelectedItem as ProviderOption)?.Definition;
    }

    private void ProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _definition = (ProviderBox.SelectedItem as ProviderOption)?.Definition;
        if (_definition is null)
        {
            return;
        }

        if (_autoName || string.IsNullOrWhiteSpace(NameBox.Text))
        {
            NameBox.Text = _definition.DisplayName;
            _autoName = true;
        }

        BaseUrlBox.Text = _definition.BaseUrl;
        InvalidateProbe();
        _options.Clear();
        ModelList.ItemsSource = null;
        EmptyModelsHint.Visibility = Visibility.Visible;
        ModelsHint.Text = "检测通过后显示该 Key 可用的模型。";
        SelectAllBox.IsChecked = false;
        SelectAllBox.IsEnabled = false;
        UpdateSaveState();
    }

    private void InvalidateProbe()
    {
        if (_loading)
        {
            return;
        }

        _verified = false;
        _verifiedKey = string.Empty;
        UpdateSaveState();
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        _probeDebounce.Stop();
        await ProbeAsync();
    }

    private async Task ProbeAsync()
    {
        if (_loading || _definition is null)
        {
            return;
        }

        var baseUrl = BaseUrlBox.Text.Trim();
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            SetStatus("Base URL 无效，请填写以 http:// 或 https:// 开头的完整地址。", error: true);
            return;
        }

        if (!ModelDiscoveryService.IsAllowedEndpoint(uri))
        {
            SetStatus("为保护 API Key，远端地址必须使用 HTTPS；仅 localhost/127.0.0.1 允许 HTTP。", error: true);
            return;
        }

        var key = KeyBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(key) && _profileId is not null)
        {
            key = await _host.GetApiKeyAsync(_profileId);
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            SetStatus("请先输入 API Key。", error: true);
            return;
        }

        _probeCts?.Cancel();
        _probeCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        TestButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        SetStatus("正在检测服务商连通性并读取模型列表…", error: false);
        try
        {
            var probeConfig = new ProviderConfig
            {
                BaseUrl = baseUrl,
                Model = _definition.DefaultModel
            };
            var result = await ModelDiscoveryService.FetchAsync(
                _definition,
                probeConfig,
                key,
                _probeCts.Token);

            if (!result.FromApi)
            {
                // Azure and some OpenAI-compatible endpoints do not expose a
                // generic /models list. The provider catalog still has usable
                // deployment/model candidates; show them and let the user pick
                // instead of treating an unlisted endpoint as an invalid key.
                var manualFallback = result.Models.Count > 0 &&
                                     (_definition.Id is "azure-openai" or "custom");
                if (manualFallback)
                {
                    _verified = true;
                    _verifiedKey = key;
                    PopulateModels(result.Models);
                    SetStatus(result.Message + " 请选择模型后保存；保存时会直接使用该配置。", error: false);
                    UpdateSaveState();
                    return;
                }

                _verified = false;
                _verifiedKey = string.Empty;
                _options.Clear();
                ModelList.ItemsSource = null;
                EmptyModelsHint.Visibility = Visibility.Visible;
                SelectAllBox.IsEnabled = false;
                SelectAllBox.IsChecked = false;
                SetStatus("API Key 无效或服务商当前不可用，请检查后重新输入。未保存任何内容。", error: true);
                UpdateSaveState();
                return;
            }

            _verified = true;
            _verifiedKey = key;
            PopulateModels(result.Models);
            SetStatus($"检测通过：已从 {_definition.DisplayName} 读取 {result.Models.Count} 个模型。", error: false);
        }
        catch (OperationCanceledException)
        {
            _verified = false;
            SetStatus("连通性检测超时或已取消，请检查网络后重试。", error: true);
        }
        catch (Exception ex)
        {
            _verified = false;
            SetStatus("连通性检测失败：" + ex.Message, error: true);
        }
        finally
        {
            TestButton.IsEnabled = true;
            UpdateSaveState();
        }
    }

    private void PopulateModels(IEnumerable<string> models)
    {
        var previous = _options
            .Where(option => option.IsSelected)
            .Select(option => option.Model)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = models
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(model => model, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _options.Clear();
        _options.AddRange(candidates.Select(model => new ModelOption(model)
        {
            IsSelected = previous.Count == 0 || previous.Contains(model)
        }));
        ModelList.ItemsSource = null;
        ModelList.ItemsSource = _options;
        EmptyModelsHint.Visibility = _options.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelsHint.Text = $"共 {_options.Count} 个模型；勾选要随这个 Key 一起保存的模型。";
        SelectAllBox.IsEnabled = _options.Count > 0;
        SelectAllBox.IsChecked = _options.Count > 0 && _options.All(option => option.IsSelected);
        UpdateSaveState();
    }

    private void SelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var selected = SelectAllBox.IsChecked == true;
        foreach (var option in _options)
        {
            option.IsSelected = selected;
        }

        UpdateSaveState();
    }

    private void ModelCheck_Changed(object sender, RoutedEventArgs e) => UpdateSaveState();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_definition is null)
        {
            return;
        }

        var name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            SetStatus("请填写 API KEY 名称。", error: true);
            return;
        }

        var baseUrl = BaseUrlBox.Text.Trim();
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            SetStatus("Base URL 无效，请填写完整的 http(s) 地址。", error: true);
            return;
        }

        if (!ModelDiscoveryService.IsAllowedEndpoint(uri))
        {
            SetStatus("为保护 API Key，远端地址必须使用 HTTPS；仅 localhost/127.0.0.1 允许 HTTP。", error: true);
            return;
        }

        var typedKey = KeyBox.Password.Trim();
        if (_profileId is null && string.IsNullOrWhiteSpace(typedKey))
        {
            SetStatus("新 API Key 必须先检测连通性并保存 Key。", error: true);
            return;
        }

        if (!string.IsNullOrWhiteSpace(typedKey) &&
            (!_verified || !string.Equals(_verifiedKey, typedKey, StringComparison.Ordinal)))
        {
            SetStatus("Key 已修改，请先完成连通性检测。", error: true);
            return;
        }

        var selectedModels = _options
            .Where(option => option.IsSelected)
            .Select(option => option.Model)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (selectedModels.Length == 0)
        {
            SetStatus("请至少选择一个要保存的模型。", error: true);
            return;
        }

        var profileId = _profileId ?? _definition.Id + "#" + Guid.NewGuid().ToString("N")[..8];
        if (!_host.Settings.Providers.TryGetValue(profileId, out var config))
        {
            config = new ProviderConfig();
            _host.Settings.Providers[profileId] = config;
        }

        config.ProviderId = _definition.Id;
        config.IsCustom = string.Equals(_definition.Id, "custom", StringComparison.OrdinalIgnoreCase);
        config.ApiKeyName = name;
        config.DisplayName = config.IsCustom ? name : config.DisplayName;
        config.BaseUrl = baseUrl;
        var existingModels = (config.Models ?? []).ToArray();
        config.Models = selectedModels.Select(modelId =>
        {
            var previous = existingModels.FirstOrDefault(item =>
                string.Equals(item.Model, modelId, StringComparison.OrdinalIgnoreCase));
            return previous ?? new SavedModelConfig
            {
                Model = modelId,
                DisplayName = modelId,
                SupportsVision = _definition.SupportsVision,
                PriceCurrency = "USD",
                Source = "api"
            };
        }).ToList();
        config.Model = config.Models.Any(item => string.Equals(item.Model, config.Model, StringComparison.OrdinalIgnoreCase))
            ? config.Model
            : config.Models[0].Model;

        try
        {
            if (!string.IsNullOrWhiteSpace(typedKey))
            {
                config.KeyRef = profileId;
                await _host.SetApiKeyAsync(profileId, typedKey);
            }
            else if (string.IsNullOrWhiteSpace(config.KeyRef))
            {
                SetStatus("没有可用的 Key，请重新输入并检测。", error: true);
                return;
            }

            _host.SaveSettings();
            SavedProfileId = profileId;
            var activate = string.IsNullOrWhiteSpace(_host.ActiveConfig.KeyRef) ||
                           string.Equals(profileId, _host.Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase);
            if (activate && _host.SetActiveModel(profileId, config.Model))
            {
                ActivatedModel = true;
            }

            ResultMessage = $"已保存「{name}」及 {config.Models.Count} 个模型。";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            SetStatus("保存失败：" + ex.Message, error: true);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void SetStatus(string message, bool error)
    {
        TestStatus.Text = message;
        TestStatus.Foreground = (Brush)FindResource(error ? "DangerBrush" : "OkBrush");
        FooterStatus.Text = message;
    }

    private void UpdateSaveState()
    {
        var selected = _options.Count(option => option.IsSelected);
        if (_profileId is null)
        {
            SaveButton.IsEnabled = _verified && selected > 0;
        }
        else
        {
            SaveButton.IsEnabled = selected > 0 &&
                (string.IsNullOrWhiteSpace(KeyBox.Password) || _verified);
        }

        FooterStatus.Text = selected == 0
            ? "尚未选择模型。"
            : $"已选择 {selected} 个模型。";
    }

    private sealed record ProviderOption(ProviderDefinition Definition)
    {
        public string Label => Definition.DisplayName;

        public override string ToString() => Label;
    }

    public sealed class ModelOption : INotifyPropertyChanged
    {
        private bool _isSelected;

        public ModelOption(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                {
                    return;
                }

                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
