// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using Avalonia.Controls;
using Avalonia.Interactivity;
using AstraSearch.Mac.Services;

namespace AstraSearch.Mac;

public partial class SettingsWindow : Window
{
    private readonly MacSettingsStore _store;
    private readonly MacSettings _settings;
    private bool _opened;

    public SettingsWindow()
        : this(new MacSettingsStore(), new MacSettings())
    {
    }

    public SettingsWindow(MacSettingsStore store, MacSettings settings)
    {
        _store = store;
        _settings = settings;
        InitializeComponent();
        Opened += OnOpened;
        ProviderNameBox.Text = settings.ProviderName;
        BaseUrlBox.Text = settings.BaseUrl;
        ModelBox.Text = settings.Model;
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (_opened)
        {
            return;
        }

        _opened = true;
        var key = await MacSecretStore.ReadAsync();
        KeyStatus.Text = string.IsNullOrWhiteSpace(key) ? "尚未保存 Key" : "已保存 Key";
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        ValidationText.Text = string.Empty;
        var baseUrl = BaseUrlBox.Text?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !IsLoopback(uri)))
        {
            ValidationText.Text = "Base URL 必须是 HTTPS；只有本机回环地址允许 HTTP。";
            return;
        }

        var model = ModelBox.Text?.Trim() ?? string.Empty;
        if (model.Length == 0)
        {
            ValidationText.Text = "请填写模型名称。";
            return;
        }

        var key = KeyBox.Text?.Trim() ?? string.Empty;
        if (OperatingSystem.IsMacOS() && key.Length > 0)
        {
            var saved = await MacSecretStore.SaveAsync(key);
            if (!saved)
            {
                ValidationText.Text = "Key 写入 Keychain 失败；请检查“钥匙串访问”权限。";
                return;
            }
        }
        else if (OperatingSystem.IsMacOS() && KeyStatus.Text == "尚未保存 Key")
        {
            ValidationText.Text = "请填写 API Key。";
            return;
        }

        _settings.ProviderName = string.IsNullOrWhiteSpace(ProviderNameBox.Text)
            ? "自定义模型"
            : ProviderNameBox.Text.Trim();
        _settings.BaseUrl = baseUrl;
        _settings.Model = model;
        _store.Save(_settings);
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);

    private static bool IsLoopback(Uri uri) =>
        string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (System.Net.IPAddress.TryParse(uri.Host, out var address) &&
         System.Net.IPAddress.IsLoopback(address));
}
