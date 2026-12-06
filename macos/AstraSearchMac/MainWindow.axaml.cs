// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AstraSearch.Mac.Services;

namespace AstraSearch.Mac;

public partial class MainWindow : Window
{
    private readonly MacSettingsStore _settingsStore = new();
    private MacSettings _settings = new();
    private string? _apiKey;
    private byte[]? _image;
    private CancellationTokenSource? _cancellation;
    private IDisposable? _hotkey;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
        SelectionBox.TextChanged += (_, _) => UpdateActions();
        UpdateActions();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        try
        {
            _settings = _settingsStore.Load();
            _apiKey = await MacSecretStore.ReadAsync();
            FooterText.Text = string.IsNullOrWhiteSpace(_apiKey)
                ? "macOS 初版 · 尚未保存 API Key"
                : $"macOS 初版 · {_settings.Model}";
            if (OperatingSystem.IsMacOS())
            {
                RegisterHotkey(silent: true);
            }
            else
            {
                HotkeyButton.Content = "快捷键：仅 macOS";
                HotkeyButton.IsEnabled = false;
                StatusText.Text = "当前是 Windows 预览运行；Mac 专属的全局快捷键和系统框选会在 macOS 上启用。";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "加载设置失败：" + ex.GetType().Name;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _hotkey?.Dispose();
        _hotkey = null;
    }

    private async void ReadSelection_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var text = await MacSelectionService.CaptureSelectedTextAsync(this);
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusText.Text = "没有读取到选中文字。请先在目标应用选中文字；macOS 首次使用需要在“系统设置 → 隐私与安全性 → 辅助功能”里允许 Astra Search Mac。";
                return;
            }

            SelectionBox.Text = text;
            _image = null;
            UpdateActions();
            StatusText.Text = "已读取选中文字。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "读取选区失败：" + ex.Message;
        }
    }

    private async void CaptureScreen_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "等待屏幕框选…";
            var image = await MacSelectionService.CaptureScreenRegionAsync();
            if (image is null)
            {
                StatusText.Text = OperatingSystem.IsMacOS()
                    ? "已取消框选，或未授予“屏幕录制”权限。"
                    : "系统框选仅在 macOS 上启用；Windows 预览可先粘贴文字。";
                return;
            }

            _image = image;
            SelectionMeta.Text = $"已截取 {image.Length / 1024} KB 图片";
            UpdateActions();
            StatusText.Text = "屏幕图片已就绪；直接点“解答”或“联网解释”发送给当前模型。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "屏幕框选失败：" + ex.Message;
        }
    }

    private async void Paste_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var text = await MacSelectionService.ReadClipboardAsync(this);
            if (!string.IsNullOrWhiteSpace(text))
            {
                SelectionBox.Text = text;
                _image = null;
                UpdateActions();
                StatusText.Text = "已从剪贴板粘贴。";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "读取剪贴板失败：" + ex.GetType().Name;
        }
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        SelectionBox.Text = string.Empty;
        _image = null;
        AnswerText.Text = string.Empty;
        SelectionMeta.Text = string.Empty;
        AnswerMeta.Text = string.Empty;
        UpdateActions();
        StatusText.Text = "已清空。";
    }

    private async void Ask_Click(object? sender, RoutedEventArgs e) => await RunAsync(search: false);

    private async void Search_Click(object? sender, RoutedEventArgs e) => await RunAsync(search: true);

    private void Stop_Click(object? sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        StatusText.Text = "正在停止…";
    }

    private async Task RunAsync(bool search)
    {
        if (_busy)
        {
            return;
        }

        var selection = SelectionBox.Text?.Trim() ?? string.Empty;
        if (selection.Length == 0 && _image is null)
        {
            StatusText.Text = "先读取选区或粘贴文字，再开始。";
            return;
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            StatusText.Text = "请先在设置中保存 API Key。";
            await OpenSettingsAsync();
            return;
        }

        _busy = true;
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        AnswerText.Text = string.Empty;
        AnswerMeta.Text = search ? "联网解释" : "解答";
        StatusText.Text = search ? "正在检索公开资料并生成解释…" : "正在生成…";
        UpdateActions();

        var builder = new StringBuilder();
        try
        {
            var service = new MacAnswerService(_settings, _apiKey);
            await foreach (var chunk in service.StreamAsync(
                               selection,
                               _image,
                               search,
                               _cancellation.Token))
            {
                builder.Append(chunk);
                AnswerText.Text = builder.ToString();
            }

            StatusText.Text = builder.Length == 0 ? "模型没有返回内容。" : "完成。";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已停止。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "生成失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
            UpdateActions();
        }
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e) => await OpenSettingsAsync();

    private async Task OpenSettingsAsync()
    {
        var dialog = new SettingsWindow(_settingsStore, _settings);
        var saved = await dialog.ShowDialog<bool>(this);
        _settings = _settingsStore.Load();
        _apiKey = await MacSecretStore.ReadAsync();
        FooterText.Text = string.IsNullOrWhiteSpace(_apiKey)
            ? "macOS 初版 · 尚未保存 API Key"
            : $"macOS 初版 · {_settings.Model}";
        if (saved)
        {
            StatusText.Text = "设置已保存。";
        }
    }

    private void Hotkey_Click(object? sender, RoutedEventArgs e)
    {
        if (_hotkey is not null)
        {
            _hotkey.Dispose();
            _hotkey = null;
            HotkeyButton.Content = "启用 ⌥⌘A";
            StatusText.Text = "全局快捷键已停用。";
            return;
        }

        RegisterHotkey(silent: false);
    }

    private void RegisterHotkey(bool silent)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        _hotkey = MacHotkey.TryRegister(
            () => Dispatcher.UIThread.Post(async () => await CaptureFromHotkeyAsync()),
            out var error);
        if (_hotkey is null)
        {
            if (!silent)
            {
                StatusText.Text = error;
            }
            HotkeyButton.Content = "启用 ⌥⌘A";
            return;
        }

        HotkeyButton.Content = "停用 ⌥⌘A";
        if (!silent)
        {
            StatusText.Text = "全局快捷键已启用：在其他应用里选中文字后按 ⌥⌘A。";
        }
    }

    private async Task CaptureFromHotkeyAsync()
    {
        try
        {
            var text = await MacSelectionService.CaptureSelectedTextAsync(this);
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusText.Text = "快捷键已触发，但没有读到选中文字；请检查目标应用是否允许复制，以及辅助功能权限。";
                return;
            }

            Show();
            WindowState = WindowState.Normal;
            Activate();
            SelectionBox.Text = text;
            _image = null;
            UpdateActions();
            StatusText.Text = "已通过 ⌥⌘A 读取选中文字。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "快捷键读取失败：" + ex.Message;
        }
    }

    private void UpdateActions()
    {
        var hasInput = !string.IsNullOrWhiteSpace(SelectionBox?.Text) || _image is not null;
        if (AskButton is not null)
        {
            AskButton.IsEnabled = !_busy && hasInput;
        }
        if (SearchButton is not null)
        {
            SearchButton.IsEnabled = !_busy && hasInput;
        }
        if (StopButton is not null)
        {
            StopButton.IsEnabled = _busy;
        }
    }
}
