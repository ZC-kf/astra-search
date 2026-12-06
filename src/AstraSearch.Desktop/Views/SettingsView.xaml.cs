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
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using AstraSearch.Core.Agent;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Settings;
using AstraSearch.Core.Translation;
using AstraSearch.Desktop.Controllers;
using AstraSearch.Desktop.Models;
using AstraSearch.Desktop.Privacy;
using AstraSearch.Desktop.Storage;
using Microsoft.Win32;
using AstraSearch.Desktop.Dialogs;
using AstraSearch.Windows.Hotkeys;

namespace AstraSearch.Desktop.Views;

public partial class SettingsView : UserControl, IRefreshable
{
    private readonly AppHost _host;
    private bool _loading = true;
    private bool _settingTheme;
    private bool _settingOutput;
    private bool _loadingProfileEditor;
    private string? _selectedProviderId;
    private string? _selectedMcpId;
    private bool _agentBusy;
    private bool _agentScanBusy;
    private int _undetectedAgentCount;
    private static readonly object AgentScanLock = new();
    private static IReadOnlyList<AgentScanResult>? _agentScanCache;
    private static Task<IReadOnlyList<AgentScanResult>>? _agentScanTask;
    private TextBox? _hotkeyCaptureBox;
    private string _hotkeyCaptureOriginal = string.Empty;
    private TextBox? _singleKeyCaptureBox;
    private string _singleKeyCaptureOriginal = string.Empty;
    private string _singleKeyCaptureId = "manual";
    private static readonly string[] TranslationTargets =
    [
        "简体中文", "繁體中文", "English", "日本語", "한국어",
        "Français", "Deutsch", "Español", "Русский", "العربية"
    ];
    private static readonly ImageSendModeChoice[] ImageSendModeChoices =
    [
        new("off", "关闭 · 只发文字"),
        new("ask", "每次询问"),
        new("always", "总是上传")
    ];

    public string CurrentSection { get; private set; } = "general";
    public FrameworkElement SetActiveProviderButton => SetActiveProviderTarget;
    public FrameworkElement TestProviderButton => TestProviderTarget;
    public FrameworkElement ProviderListField => ProviderList;
    public FrameworkElement ActiveModelField => ActiveModelSwitchBox;
    public FrameworkElement AddApiKeyField => AddApiKeyTarget;

    public event EventHandler? ProviderPicked;
    public event EventHandler? ProviderSaved;
    public event EventHandler? ProviderActivated;
    public event EventHandler? ModelsChanged;
    public event EventHandler? ApiKeyDialogOpened;
    public event EventHandler<string>? SectionChanged;

    public bool HasSelectedProviderKey =>
        _selectedProviderId is not null &&
        _host.Settings.Providers.TryGetValue(_selectedProviderId, out var config) &&
        !string.IsNullOrWhiteSpace(config.KeyRef);

    public void RevealTarget(FrameworkElement target)
    {
        target.BringIntoView();
        // BringIntoView alone is not reliable inside the page's ScrollViewer
        // when the settings section changed just before the call. Walk upward
        // and explicitly scroll the target into the viewport.
        for (DependencyObject? current = target; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is not ScrollViewer scroll)
            {
                continue;
            }

            try
            {
                var point = target.TransformToAncestor(scroll).Transform(new Point(0, 0));
                var viewportBottom = scroll.VerticalOffset + scroll.ViewportHeight;
                if (point.Y < scroll.VerticalOffset)
                {
                    scroll.ScrollToVerticalOffset(Math.Max(0, point.Y - 24));
                }
                else if (point.Y + target.ActualHeight > viewportBottom)
                {
                    scroll.ScrollToVerticalOffset(
                        Math.Max(0, point.Y + target.ActualHeight - scroll.ViewportHeight + 28));
                }
            }
            catch (InvalidOperationException)
            {
                // The target is not in this visual tree yet.
            }

            break;
        }
    }

    private static bool IsInsideProviderItem(DependencyObject source)
    {
        for (var current = source; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is ListBoxItem)
            {
                return true;
            }
        }

        return false;
    }

    public SettingsView(AppHost host)
    {
        _host = host;
        InitializeComponent();
        SmoothScroll.SetIsEnabled(SettingsScroll, true);
        ProviderList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_loading && e.OriginalSource is DependencyObject source && IsInsideProviderItem(source))
            {
                ProviderPicked?.Invoke(this, EventArgs.Empty);
            }
        };
        WireHotkeyCapture();
        WireSingleKeyCapture();
        Unloaded += (_, _) =>
        {
            CancelHotkeyCapture();
            CancelSingleKeyCapture();
            ApplyCaptureDirectory(silent: true);
        };
        LoadSettings();
        SettingsNav.SelectedIndex = 0;
        ShowSettingsSection("general");
    }

    private void WireHotkeyCapture()
    {
        foreach (var box in HotkeyBoxes())
        {
            box.IsReadOnly = true;
            box.Cursor = Cursors.Hand;
            box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                BeginHotkeyCapture(box);
                e.Handled = true;
            };
            box.GotKeyboardFocus += (_, _) =>
            {
                if (!_loading && !ReferenceEquals(_hotkeyCaptureBox, box))
                {
                    BeginHotkeyCapture(box);
                }
            };
            box.PreviewKeyDown += HotkeyCapture_PreviewKeyDown;
            box.LostKeyboardFocus += (_, _) =>
            {
                if (ReferenceEquals(_hotkeyCaptureBox, box))
                {
                    CancelHotkeyCapture();
                }
            };
        }
    }

    private IEnumerable<(TextBox Hold, TextBox Tap, string Id)> TripleKeyBoxes()
    {
        yield return (TripleHoldBox, TripleTapBox, "manual");
        yield return (AnswerTripleHoldBox, AnswerTripleTapBox, "answer");
        yield return (TranslateTripleHoldBox, TranslateTripleTapBox, "translate");
        yield return (WatchTripleHoldBox, WatchTripleTapBox, "watch");
    }

    private void WireSingleKeyCapture()
    {
        foreach (var (hold, tap, id) in TripleKeyBoxes())
        {
            WireTripleKeyBox(hold, id);
            WireTripleKeyBox(tap, id);
        }
    }

    private void WireTripleKeyBox(TextBox box, string id)
    {
        box.IsReadOnly = true;
        box.Cursor = Cursors.Hand;
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            BeginSingleKeyCapture(box, id);
            e.Handled = true;
        };
        box.GotKeyboardFocus += (_, _) =>
        {
            if (!_loading && !ReferenceEquals(_singleKeyCaptureBox, box))
            {
                BeginSingleKeyCapture(box, id);
            }
        };
        box.PreviewKeyDown += SingleKeyCapture_PreviewKeyDown;
        box.LostKeyboardFocus += (_, _) =>
        {
            if (ReferenceEquals(_singleKeyCaptureBox, box))
            {
                CancelSingleKeyCapture();
            }
        };
    }

    private void BeginSingleKeyCapture(TextBox box, string id)
    {
        if (_hotkeyCaptureBox is not null)
        {
            CancelHotkeyCapture();
        }

        if (_singleKeyCaptureBox is not null)
        {
            CancelSingleKeyCapture();
        }

        _singleKeyCaptureBox = box;
        _singleKeyCaptureOriginal = box.Text;
        _singleKeyCaptureId = id;
        _host.SuspendHotkeysForCapture();
        box.Text = "按键…";
        box.Focus();
        Keyboard.Focus(box);
        if (HotkeyErrorText is not null)
        {
            HotkeyErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelSingleKeyCapture()
    {
        if (_singleKeyCaptureBox is null)
        {
            return;
        }

        _singleKeyCaptureBox.Text = _singleKeyCaptureOriginal;
        _singleKeyCaptureBox = null;
        _host.ResumeHotkeysForCapture();
    }

    private void SingleKeyCapture_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_singleKeyCaptureBox is null || !ReferenceEquals(sender, _singleKeyCaptureBox))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            CancelSingleKeyCapture();
            e.Handled = true;
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.ImeProcessed)
        {
            key = e.ImeProcessedKey;
        }

        var text = SingleKeyText(key);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        FinishSingleKeyCapture(text);
        e.Handled = true;
    }

    private void FinishSingleKeyCapture(string keyText)
    {
        var box = _singleKeyCaptureBox;
        if (box is null)
        {
            return;
        }

        var original = _singleKeyCaptureOriginal;
        _singleKeyCaptureBox = null;
        _host.ResumeHotkeysForCapture();
        box.Text = keyText;
        if (!TryApplyTripleTap(_singleKeyCaptureId, out var error))
        {
            box.Text = original;
            ShowHotkeyError(error ?? "组合触发设置失败。");
            return;
        }

        RefreshShortcutToggles();
        ClearHotkeyError();
        _host.SetStatus("组合触发按键已保存。");
    }

    private static string? SingleKeyText(Key key) => key switch
    {
        Key.None => null,
        Key.LeftCtrl or Key.RightCtrl => "Ctrl",
        Key.LeftShift or Key.RightShift => "Shift",
        Key.LeftAlt or Key.RightAlt => "Alt",
        Key.LWin or Key.RWin => "Win",
        _ => KeyText(key)
    };

    private IEnumerable<TextBox> HotkeyBoxes()
    {
        yield return SelectHotkeyBox;
        yield return AnswerHotkeyBox;
        yield return TranslateHotkeyBox;
        yield return WatchHotkeyBox;
        yield return FillHotkeyBox;
    }

    private void BeginHotkeyCapture(TextBox box)
    {
        if (_singleKeyCaptureBox is not null)
        {
            CancelSingleKeyCapture();
        }

        if (_hotkeyCaptureBox is not null)
        {
            CancelHotkeyCapture();
        }

        _hotkeyCaptureBox = box;
        _hotkeyCaptureOriginal = box.Text;
        _host.SuspendHotkeysForCapture();
        box.Text = "按下组合键…";
        box.Focus();
        Keyboard.Focus(box);
        if (HotkeyErrorText is not null)
        {
            HotkeyErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelHotkeyCapture()
    {
        if (_hotkeyCaptureBox is null)
        {
            return;
        }

        _hotkeyCaptureBox.Text = _hotkeyCaptureOriginal;
        _hotkeyCaptureBox = null;
        _host.ResumeHotkeysForCapture();
    }

    private void HotkeyCapture_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_hotkeyCaptureBox is null || !ReferenceEquals(sender, _hotkeyCaptureBox))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            CancelHotkeyCapture();
            e.Handled = true;
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.ImeProcessed)
        {
            key = e.ImeProcessedKey;
        }

        if (IsModifierKey(key))
        {
            var modifiers = Keyboard.Modifiers;
            _hotkeyCaptureBox.Text = (modifiers == ModifierKeys.None ? "请按主键…" : ModifierText(modifiers) + "…");
            e.Handled = true;
            return;
        }

        var pressedModifiers = Keyboard.Modifiers;
        if (pressedModifiers == ModifierKeys.None)
        {
            _hotkeyCaptureBox.Text = "需要至少一个修饰键…";
            e.Handled = true;
            return;
        }

        var gesture = ModifierText(pressedModifiers) + "+" + KeyText(key);
        FinishHotkeyCapture(gesture);
        e.Handled = true;
    }

    private void FinishHotkeyCapture(string gesture)
    {
        var box = _hotkeyCaptureBox;
        if (box is null)
        {
            return;
        }

        var original = _hotkeyCaptureOriginal;
        _hotkeyCaptureBox = null;
        _host.ResumeHotkeysForCapture();
        box.Text = gesture;
        if (!TryApplyHotkey(box, gesture, out var error))
        {
            box.Text = original;
            ShowHotkeyError(error ?? "无法设置这个快捷键。");
            return;
        }

        ClearHotkeyError();
        _host.SetStatus("快捷键已更新。");
    }

    private bool TryApplyHotkey(TextBox box, string gesture, out string? error)
    {
        if (ReferenceEquals(box, SelectHotkeyBox))
        {
            return TryApplyProfileHotkey("manual", gesture, out error);
        }

        if (ReferenceEquals(box, AnswerHotkeyBox))
        {
            return TryApplyProfileHotkey("answer", gesture, out error);
        }

        if (ReferenceEquals(box, TranslateHotkeyBox))
        {
            return TryApplyProfileHotkey("translate", gesture, out error);
        }

        if (ReferenceEquals(box, WatchHotkeyBox))
        {
            return TryApplyWatchHotkey(gesture, out error);
        }

        if (ReferenceEquals(box, FillHotkeyBox))
        {
            return TryApplyFillHotkey(gesture, out error);
        }

        error = "未知的快捷键字段。";
        return false;
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    private static string ModifierText(ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        return string.Join("+", parts);
    }

    private static string KeyText(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "NumPad" + (key - Key.NumPad0),
        Key.Return => "Return",
        Key.Back => "Back",
        Key.Escape => "Escape",
        Key.Space => "Space",
        Key.OemPlus => "OemPlus",
        Key.OemMinus => "OemMinus",
        Key.OemComma => "OemComma",
        Key.OemPeriod => "OemPeriod",
        Key.OemQuestion => "OemQuestion",
        Key.OemSemicolon => "OemSemicolon",
        Key.OemQuotes => "OemQuotes",
        Key.OemOpenBrackets => "OemOpenBrackets",
        Key.OemCloseBrackets => "OemCloseBrackets",
        Key.OemPipe => "OemPipe",
        Key.OemTilde => "OemTilde",
        _ => key.ToString()
    };

    private void ShowHotkeyError(string message)
    {
        if (HotkeyErrorText is not null)
        {
            HotkeyErrorText.Text = message.StartsWith("热键冲突", StringComparison.Ordinal)
                ? message
                : "热键冲突：" + message;
            HotkeyErrorText.Visibility = Visibility.Visible;
        }

        _host.SetStatus(message, true);
    }

    private void ClearHotkeyError()
    {
        if (HotkeyErrorText is not null)
        {
            HotkeyErrorText.Visibility = Visibility.Collapsed;
            HotkeyErrorText.Text = string.Empty;
        }
    }

    private void CaptureDirectory_LostFocus(object sender, RoutedEventArgs e)
    {
        ApplyCaptureDirectory(silent: true);
    }

    private void CaptureDirectory_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCaptureDirectory(silent: false);
            e.Handled = true;
        }
    }

    private void BrowseCaptureDirectory_Click(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择 Astra Search 保存截图和录屏的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = CaptureStorage.Resolve(_host.Settings.CaptureDirectory)
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        CaptureDirectoryBox.Text = dialog.SelectedPath;
        ApplyCaptureDirectory(silent: false);
    }

    private void OpenCaptureDirectory_Click(object sender, RoutedEventArgs e)
    {
        var directory = CaptureStorage.Resolve(_host.Settings.CaptureDirectory);
        try
        {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetCapturePathStatus("无法打开文件夹：" + ex.Message, error: true);
        }
    }

    private void DefaultCaptureDirectory_Click(object sender, RoutedEventArgs e)
    {
        CaptureDirectoryBox.Text = CaptureStorage.DefaultDirectory;
        ApplyCaptureDirectory(silent: false);
    }

    private void ApplyCaptureDirectory_Click(object sender, RoutedEventArgs e)
    {
        ApplyCaptureDirectory(silent: false);
    }

    private bool ApplyCaptureDirectory(bool silent)
    {
        if (_loading || CaptureDirectoryBox is null)
        {
            return false;
        }

        var text = (CaptureDirectoryBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            _host.Settings.CaptureDirectory = string.Empty;
            CaptureDirectoryBox.Text = CaptureStorage.DefaultDirectory;
            _host.SaveSettings();
            SetCapturePathStatus("已使用默认保存目录：" + CaptureStorage.DefaultDirectory, error: false);
            return true;
        }

        if (!CaptureStorage.TryValidate(text, out var normalized, out var error))
        {
            if (!silent)
            {
                SetCapturePathStatus(error, error: true);
            }

            return false;
        }

        _host.Settings.CaptureDirectory = normalized;
        _host.SaveSettings();
        CaptureDirectoryBox.Text = normalized;
        SetCapturePathStatus("已保存。后续截图和录屏将写入：" + normalized, error: false);
        return true;
    }

    private void SetCapturePathStatus(string message, bool error)
    {
        CapturePathStatusText.Text = message;
        CapturePathStatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : "OkBrush");
    }

    private void SettingsNav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SettingsNav.SelectedItem is not ListBoxItem { Tag: string key })
        {
            return;
        }

        ShowSettingsSection(key);
    }

    public ListBoxItem? FindSectionItem(string key) =>
        SettingsNav.Items
            .OfType<ListBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, key, StringComparison.OrdinalIgnoreCase));

    private void ShowSettingsSection(string key)
    {
        var titles = new Dictionary<string, (string Title, string Subtitle)>
        {
            ["general"] = ("常规", "启动、快捷键与默认结果。"),
            ["appearance"] = ("外观", "主题、配色与框选外观。"),
            ["models"] = ("模型与费用", "当前模型、功能分配与费用。"),
            ["agent"] = ("外部 Agent", "快捷连接本机与外部 MCP。"),
            ["recognition"] = ("识别与隐私", "当前识别路径、图片授权与本机数据。"),
            ["glossary"] = ("翻译词库", "专业术语、用语与翻译一致性。"),
            ["about"] = ("关于", "软件信息、作者与文档。")
        };
        var selected = titles.TryGetValue(key, out var value) ? value : titles["general"];
        CurrentSection = key;
        SettingsSectionTitle.Text = selected.Title;
        SettingsSectionSubtitle.Text = selected.Subtitle;
        GeneralPage.Visibility = key == "general" ? Visibility.Visible : Visibility.Collapsed;
        AppearancePage.Visibility = key == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        ModelsPage.Visibility = key == "models" ? Visibility.Visible : Visibility.Collapsed;
        AgentPage.Visibility = key == "agent" ? Visibility.Visible : Visibility.Collapsed;
        RecognitionPage.Visibility = key == "recognition" ? Visibility.Visible : Visibility.Collapsed;
        GlossaryPage.Visibility = key == "glossary" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = key == "about" ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
        var activePage = key switch
        {
            "appearance" => AppearancePage,
            "models" => ModelsPage,
            "agent" => AgentPage,
            "recognition" => RecognitionPage,
            "glossary" => GlossaryPage,
            "about" => AboutPage,
            _ => GeneralPage
        };
        UiMotion.Slide(activePage, 6, 160);
        if (key == "agent")
        {
            _ = RefreshAgentDetectionAsync();
        }

        if (key == "about")
        {
            RefreshUpdateStatus();
        }

        SectionChanged?.Invoke(this, key);
    }

    public void Refresh()
    {
        if (_loading)
        {
            return;
        }

        TestStatus.Text = _host.StatusText;
        if (_host.StatusIsError && _host.StatusText.Contains("热键", StringComparison.OrdinalIgnoreCase))
        {
            HotkeyErrorText.Text = _host.StatusText;
            HotkeyErrorText.Visibility = Visibility.Visible;
        }

        RefreshThemeLabel();
        RefreshPricingList();
    }

    private void RefreshThemeLabel()
    {
        var night = _host.Theme.IsNight;
        _settingTheme = true;
        ThemeDayRadio.IsChecked = !night;
        ThemeNightRadio.IsChecked = night;
        var presetChoice = ThemePresetChoices.FirstOrDefault(item => item.Preset == _host.Settings.ThemePreset);
        if (presetChoice is not null && !ReferenceEquals(ThemePresetBox.SelectedItem, presetChoice))
        {
            ThemePresetBox.SelectedItem = presetChoice;
        }
        _settingTheme = false;
        var preset = PresetLabel(_host.Settings.ThemePreset);
        var mode = night ? "夜间" : "白天";
        ThemeHint.Text = $"当前：{mode} · {preset}";
        if (AppearanceSummaryText is not null)
        {
            AppearanceSummaryText.Text = $"{mode} · {preset}";
        }
    }

    private void AutoTheme_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || AutoThemeToggle is null)
        {
            return;
        }

        SaveAutoThemeSettings();
    }

    private void AutoThemeTime_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            SaveAutoThemeSettings();
        }
    }

    private void SaveAutoThemeSettings()
    {
        if (AutoThemeDayBox is null || AutoThemeNightBox is null || AutoThemeToggle is null)
        {
            return;
        }

        var dayText = AutoThemeDayBox.Text.Trim();
        var nightText = AutoThemeNightBox.Text.Trim();
        if (!TimeOnly.TryParseExact(dayText, "HH:mm", out var day) ||
            !TimeOnly.TryParseExact(nightText, "HH:mm", out var night))
        {
            _host.SetStatus("自动切换时间格式应为 HH:mm，例如 07:00。", true);
            return;
        }

        _host.Settings.AutoThemeEnabled = AutoThemeToggle.IsChecked == true;
        _host.Settings.AutoThemeDayStart = day.ToString("HH:mm");
        _host.Settings.AutoThemeNightStart = night.ToString("HH:mm");
        _host.SaveSettings();
        _host.ConfigureAutoTheme();
        AutoThemeDayBox.Text = _host.Settings.AutoThemeDayStart;
        AutoThemeNightBox.Text = _host.Settings.AutoThemeNightStart;
        _host.SetStatus(_host.Settings.AutoThemeEnabled
            ? $"自动切换已开启：{_host.Settings.AutoThemeDayStart} 白天，{_host.Settings.AutoThemeNightStart} 夜间。"
            : "自动切换已关闭。");
    }

    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _settingTheme || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _host.SetTheme(string.Equals(tag, "night", StringComparison.OrdinalIgnoreCase)
            ? AstraThemeMode.Night
            : AstraThemeMode.Day, animate: true);
        RefreshThemeLabel();
        RefreshAccentPreview();
    }

    private void LoadSettings()
    {
        _loading = true;
        var settings = _host.Settings;
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        AboutVersionText.Text = $"版本 {(version is null ? "unknown" : $"{version.Major}.{version.Minor}.{version.Build}")}";
        var dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraSearch");
        // Keep the visible label free of the Windows user name so screenshots
        // and support posts do not leak a local profile path. The real path is
        // available as a tooltip and through the "open program folder" button.
        AboutDataPathText.Text = "数据目录：%LOCALAPPDATA%\\AstraSearch";
        AboutDataPathText.ToolTip = dataPath;
        var cache = RuntimeCacheCleaner.Inspect();
        CacheStatusText.Text = cache.Files == 0
            ? "运行缓存已是干净的。清理不会删除设置、用量、任务或你保存的截图。"
            : $"运行缓存：{cache.Files} 个文件，{RuntimeCacheCleaner.FormatSize(cache.Bytes)}。清理不会删除设置、用量、任务或你保存的截图。";
        var mcpPath = McpExecutablePath;
        AstraMcpPathText.Text = File.Exists(mcpPath)
            ? "本机 MCP 助手 · AstraSearch.Mcp.exe"
            : "本机 MCP 助手 · 未随包提供";
        AstraMcpPathText.ToolTip = mcpPath;
        StartupToggle.IsChecked = _host.Startup.IsEnabled;
        AutoToggle.IsChecked = settings.AutoAnswer;
        DiagnosticsToggle.IsChecked = settings.DiagnosticsEnabled;
        WebSearchToggle.IsChecked = settings.WebSearchEnabled;
        CaptureProtectionToggle.IsChecked = settings.ProtectWindowsFromCapture;
        AutoUpdateToggle.IsChecked = settings.AutoUpdateEnabled;
        RefreshUpdateStatus();
        var captureDirectory = string.IsNullOrWhiteSpace(settings.CaptureDirectory)
            ? CaptureStorage.DefaultDirectory
            : settings.CaptureDirectory;
        CaptureDirectoryBox.Text = captureDirectory;
        CapturePathStatusText.Text = "当前保存目录：" + captureDirectory;
        CleanupCapturesCheck.IsChecked = settings.ClearCapturesWithCache;
        AgentToggle.IsChecked = settings.AgentEnabled;
        EnableAgentButton.Content = settings.AgentEnabled ? "已启用" : "启用本机";
        AgentLocalStatusText.Text = settings.AgentEnabled
            ? "本机 MCP 服务已启用。复制配置给外部 Agent 后，仍需在对方端确认连接。"
            : "启用本机：启动供外部 Agent 连接的 MCP 服务。复制配置：只复制 JSON，不会擅自修改其他软件。";
        var manual = FindProfile("manual");
        SelectHotkeyBox.Text = manual?.Gesture ?? settings.Hotkey;
        AnswerHotkeyBox.Text = FindProfile("answer")?.Gesture ?? "Ctrl+Alt+F8";
        TranslateHotkeyBox.Text = FindProfile("translate")?.Gesture ?? "Ctrl+Alt+F9";
        FillHotkeyBox.Text = settings.FillHotkey;
        WatchHotkeyBox.Text = settings.WatchHotkey;
        ManualHotkeyToggle.IsChecked = FindProfile("manual")?.Enabled ?? true;
        AnswerHotkeyToggle.IsChecked = FindProfile("answer")?.Enabled ?? true;
        TranslateHotkeyToggle.IsChecked = FindProfile("translate")?.Enabled ?? true;
        WatchHotkeyToggle.IsChecked = settings.WatchHotkeyEnabled;
        foreach (var (hold, tap, id) in TripleKeyBoxes())
        {
            var triple = _host.FindTripleProfile(id);
            hold.Text = triple?.HoldKey ?? "Ctrl";
            tap.Text = triple?.TapKey ?? "Space";
            var toggle = TripleToggleFor(id);
            if (toggle is not null)
            {
                toggle.IsChecked = triple?.Enabled ?? false;
            }
        }
        OcrLanguageBox.Text = settings.OcrLanguage;
        SelectOcrEngine(settings.OcrEngine);
        OcrCloudConsentToggle.IsChecked = settings.OcrCloudConsent;
        RefreshOcrSummary();
        ImageSendModeBox.ItemsSource = ImageSendModeChoices;
        ImageSendModeBox.SelectedItem = ImageSendModeChoices.FirstOrDefault(item =>
            string.Equals(item.Mode, settings.ImageSendMode, StringComparison.OrdinalIgnoreCase)) ?? ImageSendModeChoices[1];
        AutoTargetBox.ItemsSource = TranslationTargets;
        var target = AnswerController.NormalizeTargetLanguage(settings.AutoTranslateTarget);
        AutoTargetBox.SelectedItem = TranslationTargets.Contains(target) ? target : TranslationTargets[0];
        _settingOutput = true;
        OutputOverlayRadio.IsChecked = HotkeyProfile.ParseOutputMode(settings.DefaultOutputMode) == SelectionOutputMode.Overlay;
        OutputCompareRadio.IsChecked = HotkeyProfile.ParseOutputMode(settings.DefaultOutputMode) == SelectionOutputMode.Compare;
        OutputPanelRadio.IsChecked = HotkeyProfile.ParseOutputMode(settings.DefaultOutputMode) == SelectionOutputMode.Panel;
        OutsideCloseToggle.IsChecked = string.Equals(settings.CloseMode, "outside", StringComparison.OrdinalIgnoreCase);
        DoubleOutsideCloseToggle.IsChecked = settings.DoubleClickOutsideClose;
        DoubleOutsideCloseToggle.IsEnabled = OutsideCloseToggle.IsChecked == true;
        ToolbarTooltipToggle.IsChecked = settings.ShowToolbarToolTips;
        AppearanceTooltipToggle.IsChecked = settings.ShowToolbarToolTips;
        TranslationAutoRadio.IsChecked = string.Equals(settings.TranslationMode, "auto", StringComparison.OrdinalIgnoreCase);
        TranslationManualRadio.IsChecked = !TranslationAutoRadio.IsChecked;
        _settingOutput = false;
        ThemePresetBox.ItemsSource = ThemePresetChoices;
        ThemePresetBox.SelectedItem = ThemePresetChoices.FirstOrDefault(item => item.Preset == settings.ThemePreset) ?? ThemePresetChoices[0];
        AutoThemeToggle.IsChecked = settings.AutoThemeEnabled;
        AutoThemeDayBox.Text = settings.AutoThemeDayStart;
        AutoThemeNightBox.Text = settings.AutoThemeNightStart;
        ThemeAccentBox.Text = settings.ThemeAccentDay;
        ThemeAccentNightBox.Text = settings.ThemeAccentNight;
        ThemeMainBox.Text = settings.ThemeMainOverride;
        ThemePanelBox.Text = settings.ThemePanelOverride;
        ThemeToolbarBox.Text = settings.ThemeToolbarOverride;
        RefreshColorSwatches();
        RefreshThemeLabel();
        LoadProviders();
        LoadGlossaries();
        LoadMcpServers();
        RefreshPricingList();
        _loading = false;
    }

    private void LoadGlossaries()
    {
        GlossaryListPanel.Children.Clear();
        var packs = _host.Settings.TranslationGlossaries;
        GlossaryEmptyText.Visibility = packs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var pack in packs)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var toggle = new ToggleButton
            {
                Style = (Style)FindResource("AstraToggle"),
                Width = 36,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = pack,
                IsChecked = pack.Enabled,
                ToolTip = "开启或关闭这个词库"
            };
            toggle.Checked += GlossaryToggle_Changed;
            toggle.Unchecked += GlossaryToggle_Changed;
            row.Children.Add(toggle);

            var label = new StackPanel
            {
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            label.Children.Add(new TextBlock
            {
                Text = pack.Name,
                FontSize = 13,
                Foreground = (Brush)FindResource("TextBrush")
            });
            label.Children.Add(new TextBlock
            {
                Text = pack.BuiltIn ? "内置词库 · " + pack.FileName : "自定义词库 · " + pack.FileName,
                Style = (Style)FindResource("DimText"),
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            if (!pack.BuiltIn)
            {
                var remove = new Button
                {
                    Content = "移除",
                    Style = (Style)FindResource("QuietButton"),
                    Height = 26,
                    Padding = new Thickness(8, 0, 8, 0),
                    FontSize = 11,
                    Tag = pack
                };
                remove.Click += RemoveGlossary_Click;
                Grid.SetColumn(remove, 2);
                row.Children.Add(remove);
            }

            GlossaryListPanel.Children.Add(row);
        }

        GlossaryStatusText.Text = "词库目录：" + _host.Glossaries.CustomDirectory;
    }

    private void GlossaryToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton { Tag: TranslationGlossaryPack pack } toggle)
        {
            return;
        }

        pack.Enabled = toggle.IsChecked == true;
        _host.SaveSettings();
        GlossaryStatusText.Text = pack.Enabled
            ? $"已启用「{pack.Name}」。下一次翻译生效。"
            : $"已关闭「{pack.Name}」。";
    }

    private void ImportGlossary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "词库文件 (*.tsv;*.csv;*.txt)|*.tsv;*.csv;*.txt|所有文件 (*.*)|*.*",
            Multiselect = false,
            Title = "导入翻译词库"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_host.Glossaries.CustomDirectory);
            var id = Guid.NewGuid().ToString("N");
            var extension = Path.GetExtension(dialog.FileName);
            if (string.IsNullOrWhiteSpace(extension))
            {
                extension = ".tsv";
            }

            var fileName = id + extension;
            File.Copy(dialog.FileName, Path.Combine(_host.Glossaries.CustomDirectory, fileName), overwrite: true);
            var pack = new TranslationGlossaryPack
            {
                Id = id,
                Name = Path.GetFileNameWithoutExtension(dialog.FileName),
                FileName = fileName,
                Enabled = true,
                BuiltIn = false
            };
            _host.Settings.TranslationGlossaries.Add(pack);
            _host.SaveSettings();
            LoadGlossaries();
            GlossaryStatusText.Text = $"已导入「{pack.Name}」，下一次翻译生效。";
        }
        catch (Exception ex)
        {
            GlossaryStatusText.Text = "导入失败：" + ex.Message;
        }
    }

    private void RemoveGlossary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TranslationGlossaryPack pack })
        {
            return;
        }

        _host.Settings.TranslationGlossaries.RemoveAll(item =>
            string.Equals(item.Id, pack.Id, StringComparison.OrdinalIgnoreCase));
        _host.SaveSettings();
        LoadGlossaries();
        GlossaryStatusText.Text = $"已移除「{pack.Name}」。";
    }

    private void RefreshGlossary_Click(object sender, RoutedEventArgs e) => LoadGlossaries();

    private void LoadProviders()
    {
        var activeId = _host.Settings.ActiveProviderId;
        var items = _host.Settings.Providers
            .Select(pair =>
            {
                var config = pair.Value;
                var definition = _host.FindProviderDefinition(pair.Key);
                if (definition is null || ProviderCatalog.IsLocal(definition))
                {
                    return null;
                }

                var hasKey = !string.IsNullOrWhiteSpace(config.KeyRef);
                var modelCount = config.Models?.Count ?? 0;
                if (!hasKey)
                {
                    return null;
                }

                var name = string.IsNullOrWhiteSpace(config.ApiKeyName)
                    ? (config.IsCustom && !string.IsNullOrWhiteSpace(config.DisplayName)
                        ? config.DisplayName
                        : definition.DisplayName)
                    : config.ApiKeyName;
                var activeMark = string.Equals(pair.Key, activeId, StringComparison.OrdinalIgnoreCase)
                    ? "当前 · "
                    : string.Empty;
                var status = hasKey ? "Key 已保存" : "未配置 Key";
                var detail = $"{activeMark}{definition.DisplayName} · {modelCount} 个模型 · {status}";
                return new ProviderListItem(pair.Key, name, detail);
            })
            .Where(item => item is not null)
            .Cast<ProviderListItem>()
            .OrderByDescending(item => string.Equals(item.Id, activeId, StringComparison.OrdinalIgnoreCase))
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        ProviderList.ItemsSource = items;
        var savedModels = _host.Settings.Providers.Values
            .Where(config => !string.IsNullOrWhiteSpace(config.KeyRef))
            .Sum(config => config.Models?.Count ?? (string.IsNullOrWhiteSpace(config.Model) ? 0 : 1));
        ProviderSummaryText.Text = items.Count == 0
            ? "尚未添加 API Key。"
            : $"已保存 {items.Count} 个 API Key · {savedModels} 个模型";
        RefreshModelSwitchChoices();
        var active = items.FirstOrDefault(i => i.Id == activeId) ?? items.FirstOrDefault();
        if (active is not null)
        {
            ProviderList.SelectedItem = active;
        }
        else
        {
            _selectedProviderId = null;
            SelectedProviderName.Text = "API KEY 配置";
            ProviderStatusText.Text = "选择左侧的 Key 查看配置。";
            PreviewNameText.Text = "—";
            PreviewBaseUrlText.Text = "—";
            PreviewModelText.Text = "—";
            PreviewPriceText.Text = "官方模型价格按 models.dev 实时估算。";
            ProviderModelsText.Text = "尚未添加 API Key。点击右上角“添加模型”开始。";
            KeyHint.Text = "尚未保存 Key";
            SetProviderActionsEnabled(false);
        }

        RefreshActiveModelSummary();
    }

    private void RefreshModelSwitchChoices()
    {
        if (ActiveModelSwitchBox is null || ActiveProfileSwitchBox is null)
        {
            return;
        }

        _loadingProfileEditor = true;
        try
        {
            var profiles = _host.GetModelProfiles();
            ActiveProfileSwitchBox.ItemsSource = profiles;
            var active = profiles.FirstOrDefault(profile => profile.Active) ?? profiles.FirstOrDefault();
            ActiveProfileSwitchBox.SelectedItem = active;
            if (active is null)
            {
                ActiveModelSwitchBox.ItemsSource = Array.Empty<string>();
            }
            else
            {
                PopulateProfileEditor(active.ProviderId, active);
            }

            if (SwitchModelTarget is not null)
            {
                SwitchModelTarget.IsEnabled = profiles.Count > 0;
            }
        }
        finally
        {
            _loadingProfileEditor = false;
        }
    }

    private void PopulateProfileEditor(string providerId, ModelProfileChoice? profile = null)
    {
        var resolved = profile ?? _host.GetModelProfiles()
            .FirstOrDefault(item => string.Equals(item.ProviderId, providerId, StringComparison.OrdinalIgnoreCase));
        if (resolved is null)
        {
            return;
        }

        var models = _host.GetModelsForProfile(providerId);
        ActiveModelSwitchBox.ItemsSource = models;
        ActiveModelSwitchBox.SelectedItem = models.Contains(resolved.DefaultModel, StringComparer.OrdinalIgnoreCase)
            ? resolved.DefaultModel
            : models.FirstOrDefault();
        ReasoningSlider.Value = resolved.ReasoningDepth;
        if (ReasoningValueText is not null)
        {
            ReasoningValueText.Text = AppHost.ReasoningLabel(resolved.ReasoningDepth);
        }
    }

    private void ActiveProfileSwitch_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _loadingProfileEditor || ActiveProfileSwitchBox.SelectedItem is not ModelProfileChoice profile)
        {
            return;
        }

        _loadingProfileEditor = true;
        try
        {
            PopulateProfileEditor(profile.ProviderId, profile);
        }
        finally
        {
            _loadingProfileEditor = false;
        }

        if (ProviderList.ItemsSource?.OfType<ProviderListItem>()
                .FirstOrDefault(item => string.Equals(item.Id, profile.ProviderId, StringComparison.OrdinalIgnoreCase)) is { } item)
        {
            ProviderList.SelectedItem = item;
        }
    }

    private void ActiveModelSwitch_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _loadingProfileEditor ||
            ActiveProfileSwitchBox.SelectedItem is not ModelProfileChoice profile ||
            ActiveModelSwitchBox.SelectedItem is not string model)
        {
            return;
        }

        if (_host.SetProfileDefaultModel(profile.ProviderId, model))
        {
            RefreshActiveModelSummary();
        }
    }

    private void RefreshActiveModelSummary()
    {
        if (ActiveModelNameText is null || ActiveModelDetailText is null || ActiveModelKeyText is null)
        {
            return;
        }

        var definition = _host.ActiveDefinition;
        if (!_host.HasConfiguredModel)
        {
            ActiveModelNameText.Text = "未配置模型";
            ActiveModelDetailText.Text = "添加 API Key 后，这里会显示 Base URL、模型和图片输入能力。";
            ActiveModelKeyText.Text = "未配置 Key";
            RefreshOcrSummary();
            return;
        }

        var config = _host.ActiveConfig;
        var model = string.IsNullOrWhiteSpace(config.Model) ? "未填写模型 ID" : config.Model;
        var name = string.IsNullOrWhiteSpace(config.ApiKeyName)
            ? (string.IsNullOrWhiteSpace(definition.DisplayName) ? "当前模型" : definition.DisplayName)
            : config.ApiKeyName;
        ActiveModelNameText.Text = $"{name} · {model}";
        var vision = (config.SupportsVision ?? definition.SupportsVision) ? "支持图片输入" : "不支持图片输入";
        ActiveModelDetailText.Text = $"{_host.ActiveEndpoint}  ·  {vision}";
        var hasKey = !string.IsNullOrWhiteSpace(config.KeyRef);
        ActiveModelKeyText.Text = hasKey ? "Key 已保存" : "未配置 Key";
        RefreshOcrSummary();
    }

    private void RefreshPricingList()
    {
        var prices = _host.Pricing.AllPrices
            .Take(300)
            .ToArray();
        PricingList.ItemsSource = prices;
        PricingStatusText.Text = _host.Pricing.ModelCount == 0
            ? "价格目录尚未载入；将自动联网更新。"
            : $"已载入 {_host.Pricing.ModelCount:N0} 个模型" +
              (_host.Pricing.UpdatedAt is { } updated ? $" · {updated.LocalDateTime:MM-dd HH:mm} 更新" : string.Empty) +
              " · 每 6 小时自动更新" +
              (prices.Length < _host.Pricing.ModelCount ? $" · 显示前 {prices.Length} 个" : string.Empty);
    }

    private void ReasoningSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _loadingProfileEditor)
        {
            return;
        }

        var depth = (int)Math.Round(e.NewValue);
        var profile = ActiveProfileSwitchBox.SelectedItem as ModelProfileChoice;
        if (profile is not null)
        {
            _host.SetProfileReasoningDepth(profile.ProviderId, depth);
        }
        else
        {
            _host.SetReasoningDepth(depth);
        }

        if (ReasoningValueText is not null)
        {
            ReasoningValueText.Text = AppHost.ReasoningLabel(depth);
        }
    }

    private void ProviderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProviderList.SelectedItem is not ProviderListItem item)
        {
            return;
        }

        _selectedProviderId = item.Id;
        var definition = _host.FindProviderDefinition(item.Id);
        if (definition is null || !_host.Settings.Providers.TryGetValue(item.Id, out var config))
        {
            return;
        }

        SelectedProviderName.Text = string.IsNullOrWhiteSpace(config.ApiKeyName)
            ? definition.DisplayName
            : config.ApiKeyName;
        var isActive = string.Equals(item.Id, _host.Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase);
        ProviderStatusText.Text = isActive ? "当前使用 · 配置预览" : "已保存 · 配置预览";
        PreviewNameText.Text = string.IsNullOrWhiteSpace(config.ApiKeyName)
            ? definition.DisplayName
            : config.ApiKeyName;
        PreviewBaseUrlText.Text = string.IsNullOrWhiteSpace(config.BaseUrl) ? definition.BaseUrl : config.BaseUrl;

        var models = config.Models ?? [];
        ProviderModelsText.Text = models.Count == 0
            ? "尚未保存模型；点击右上角“添加模型”读取该 Key 下可用的模型。"
            : $"已保存 {models.Count} 个模型：{string.Join("、", models.Select(model => model.Model).Take(10))}" +
              (models.Count > 10 ? "…" : string.Empty);

        var currentModel = models.FirstOrDefault(model =>
            string.Equals(model.Model, config.Model, StringComparison.OrdinalIgnoreCase)) ??
            models.FirstOrDefault();
        var modelLabel = currentModel?.Model ?? (string.IsNullOrWhiteSpace(config.Model) ? "未选择" : config.Model);
        var vision = currentModel?.SupportsVision ?? config.SupportsVision ?? definition.SupportsVision;
        PreviewModelText.Text = $"{modelLabel} · {(vision ? "支持图片输入" : "不支持图片输入")}";
        PreviewPriceText.Text = config.IsCustom
            ? $"自定义价格（每 1M Tokens）：输入 {config.InputPricePerMillion:0.####} / 输出 {config.OutputPricePerMillion:0.####} {config.PriceCurrency}"
            : "官方模型价格按 models.dev 实时估算，不需要手动填写。";

        KeyHint.Text = config.KeyRef is not null ? "Key 已保存，本机加密存储" : "尚未保存 Key";
        SetProviderActionsEnabled(true);
        TestStatus.Text = definition.Notes ?? definition.DocsUrl ?? string.Empty;
        SyncProfileEditorToProvider(item.Id);
    }

    private void SyncProfileEditorToProvider(string providerId)
    {
        if (_loading || _loadingProfileEditor || ActiveProfileSwitchBox is null)
        {
            return;
        }

        var profile = _host.GetModelProfiles()
            .FirstOrDefault(item => string.Equals(item.ProviderId, providerId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            return;
        }

        _loadingProfileEditor = true;
        try
        {
            ActiveProfileSwitchBox.SelectedItem = profile;
            PopulateProfileEditor(providerId, profile);
        }
        finally
        {
            _loadingProfileEditor = false;
        }
    }

    private void SetProviderActionsEnabled(bool enabled)
    {
        SetActiveProviderTarget.IsEnabled = enabled;
        TestProviderTarget.IsEnabled = enabled;
        EditApiKeyTarget.IsEnabled = enabled;
        DeleteApiKeyTarget.IsEnabled = enabled;
    }

    private void SwitchModel_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveProfileSwitchBox.SelectedItem is not ModelProfileChoice profile ||
            ActiveModelSwitchBox.SelectedItem is not string model)
        {
            return;
        }

        if (!_host.SetActiveModel(profile.ProviderId, model))
        {
            return;
        }

        LoadProviders();
        _host.SetStatus($"当前模型：{profile.KeyName} · {model}");
        ProviderActivated?.Invoke(this, EventArgs.Empty);
    }

    private static readonly ThemePresetChoice[] ThemePresetChoices =
    [
        new("paper", "纸墨朱砂"),
        new("galaxy", "银河星空"),
        new("graphite", "石墨冷金"),
        new("sand", "暖砂陶土")
    ];

    private void ThemePreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _settingTheme || ThemePresetBox.SelectedItem is not ThemePresetChoice choice)
        {
            return;
        }

        _host.ApplyThemePreset(choice.Preset, animate: true);
        RefreshThemeLabel();
        RefreshAccentPreview();
    }

    private void Jump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || FindName(name) is not FrameworkElement target)
        {
            return;
        }

        var scroll = FindAncestor<ScrollViewer>(target);
        if (scroll is null)
        {
            target.BringIntoView();
            return;
        }

        if (name == "McpSection")
        {
            scroll.ScrollToEnd();
            return;
        }

        if (name == "GeneralCard")
        {
            scroll.ScrollToTop();
            return;
        }

        var position = target.TransformToAncestor(scroll).Transform(new Point(0, 0));
        scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + position.Y - 20));
    }

    private static T? FindAncestor<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match)
            {
                return match;
            }

            child = System.Windows.Media.VisualTreeHelper.GetParent(child);
        }

        return null;
    }

    private void PickThemeColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target })
        {
            return;
        }

        var box = target switch
        {
            "accent" => ThemeAccentBox,
            "accentNight" => ThemeAccentNightBox,
            "main" => ThemeMainBox,
            "panel" => ThemePanelBox,
            "toolbar" => ThemeToolbarBox,
            _ => null
        };
        if (box is null)
        {
            return;
        }

        var picker = new ColorPickerWindow(box.Text) { Owner = Window.GetWindow(this) };
        if (picker.ShowDialog() == true)
        {
            box.Text = picker.SelectedHex;
            RefreshColorSwatches();
        }
    }

    private void RefreshColorSwatches()
    {
        SetSwatch(AccentSwatch, ThemeAccentBox.Text);
        SetSwatch(AccentNightSwatch, ThemeAccentNightBox.Text);
        SetSwatch(MainSwatch, ThemeMainBox.Text);
        SetSwatch(PanelSwatch, ThemePanelBox.Text);
        SetSwatch(ToolbarSwatch, ThemeToolbarBox.Text);
        RefreshAccentPreview();
    }

    private void RefreshAccentPreview()
    {
        var night = _host.Theme.IsNight;
        var raw = night ? ThemeAccentNightBox.Text : ThemeAccentBox.Text;
        var brush = string.IsNullOrWhiteSpace(raw)
            ? Application.Current?.TryFindResource("AccentBrush") as System.Windows.Media.SolidColorBrush
            : null;
        System.Windows.Media.Color color;
        if (brush is not null)
        {
            color = brush.Color;
        }
        else
        {
            try
            {
                color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(raw.Trim());
            }
            catch
            {
                color = System.Windows.Media.Colors.Transparent;
            }
        }

        AccentPreviewSwatch.Background = new System.Windows.Media.SolidColorBrush(color);
        var mode = night ? "夜间" : "白天";
        AccentPreviewText.Text = string.IsNullOrWhiteSpace(raw)
            ? $"{mode} · 跟随预设 · #{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"{mode} · {raw.Trim()}";
    }

    private static void SetSwatch(Button button, string value)
    {
        try
        {
            button.Background = string.IsNullOrWhiteSpace(value)
                ? (System.Windows.Media.Brush?)System.Windows.Application.Current?.TryFindResource("SurfaceBrush")
                  ?? System.Windows.Media.Brushes.Transparent
                : new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value.Trim()));
            button.ToolTip = string.IsNullOrWhiteSpace(value) ? "跟随当前预设" : value;
        }
        catch
        {
            button.Background = System.Windows.Media.Brushes.Transparent;
            button.ToolTip = "颜色格式无效";
        }
    }

    private void ThemeColors_Click(object sender, RoutedEventArgs e)
    {
        var values = new[]
        {
            ThemeAccentBox.Text, ThemeAccentNightBox.Text,
            ThemeMainBox.Text, ThemePanelBox.Text, ThemeToolbarBox.Text
        };
        if (values.Any(value => !string.IsNullOrWhiteSpace(value) && !LooksLikeHex(value)))
        {
            TestStatus.Text = "颜色请使用 HEX，例如 #C2452D；留空表示跟随预设。";
            return;
        }

        _host.ApplyThemeColors(values[0], values[1], values[2], values[3], values[4]);
        RefreshColorSwatches();
        RefreshThemeLabel();
    }

    private static bool LooksLikeHex(string value)
    {
        var text = value.Trim();
        return text.Length is 4 or 7 or 9 && text[0] == '#' &&
               text[1..].All(ch => Uri.IsHexDigit(ch));
    }

    private static string PresetLabel(string preset) => preset switch
    {
        "galaxy" => "银河星空",
        "graphite" => "冷灰金色",
        "sand" => "米色陶土",
        _ => "纸墨朱砂"
    };

    private void LoadMcpServers()
    {
        var servers = _host.Settings.ExternalMcpServers.ToList();
        McpServerList.ItemsSource = servers;
        var selected = servers.FirstOrDefault(server => server.Id == _selectedMcpId) ?? servers.FirstOrDefault();
        _selectedMcpId = selected?.Id;
        McpServerList.SelectedItem = selected;
        if (selected is not null)
        {
            FillMcpFields(selected);
        }
    }

    private void FillMcpFields(McpServerConfig server)
    {
        McpNameBox.Text = server.Name;
        McpCommandBox.Text = server.Command;
        McpArgumentsBox.Text = server.Arguments;
        McpToolBox.Text = server.DefaultTool;
    }

    private McpServerConfig? BuildMcpFromFields()
    {
        var command = McpCommandBox.Text.Trim();
        if (command.Length == 0)
        {
            McpStatusText.Text = "请填写外部 MCP 启动命令。";
            return null;
        }

        return new McpServerConfig
        {
            Id = _selectedMcpId ?? Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(McpNameBox.Text) ? "外部 MCP" : McpNameBox.Text.Trim(),
            Command = command,
            Arguments = McpArgumentsBox.Text.Trim(),
            DefaultTool = McpToolBox.Text.Trim(),
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    private void McpServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (McpServerList.SelectedItem is not McpServerConfig server)
        {
            return;
        }

        _selectedMcpId = server.Id;
        FillMcpFields(server);
        McpStatusText.Text = string.IsNullOrWhiteSpace(server.DefaultTool)
            ? "尚未指定默认工具；测试连接后会列出可用工具。"
            : "默认工具：" + server.DefaultTool;
    }

    private void McpAdd_Click(object sender, RoutedEventArgs e)
    {
        _selectedMcpId = null;
        McpServerList.SelectedItem = null;
        McpNameBox.Text = "外部 MCP";
        McpCommandBox.Text = string.Empty;
        McpArgumentsBox.Text = string.Empty;
        McpToolBox.Text = string.Empty;
        McpStatusText.Text = "填写命令后保存。";
    }

    private void McpSave_Click(object sender, RoutedEventArgs e)
    {
        var config = BuildMcpFromFields();
        if (config is null)
        {
            return;
        }

        var servers = _host.Settings.ExternalMcpServers;
        var existing = servers.FirstOrDefault(item => item.Id == config.Id);
        if (existing is null)
        {
            servers.Add(config);
        }
        else
        {
            existing.Name = config.Name;
            existing.Command = config.Command;
            existing.Arguments = config.Arguments;
            existing.DefaultTool = config.DefaultTool;
            existing.UpdatedAt = config.UpdatedAt;
        }

        _selectedMcpId = config.Id;
        _host.SaveSettings();
        LoadMcpServers();
        McpStatusText.Text = "外部 MCP 配置已保存。";
    }

    private void McpRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMcpId is null)
        {
            return;
        }

        _host.Settings.ExternalMcpServers.RemoveAll(item => item.Id == _selectedMcpId);
        _selectedMcpId = null;
        _host.SaveSettings();
        LoadMcpServers();
        if (McpServerList.Items.Count == 0)
        {
            McpNameBox.Text = string.Empty;
            McpCommandBox.Text = string.Empty;
            McpArgumentsBox.Text = string.Empty;
            McpToolBox.Text = string.Empty;
        }

        McpStatusText.Text = "外部 MCP 配置已删除。";
    }

    private async void McpTest_Click(object sender, RoutedEventArgs e)
    {
        var config = BuildMcpFromFields();
        if (config is null)
        {
            return;
        }

        McpStatusText.Text = "正在连接外部 MCP…";
        var result = await _host.TestExternalMcpAsync(config);
        if (!result.Ok)
        {
            McpStatusText.Text = result.Message;
            return;
        }

        var names = result.Tools.Count == 0
            ? "（没有工具）"
            : string.Join("、", result.Tools.Take(8).Select(tool => tool.Name));
        McpStatusText.Text = $"{result.Message} 工具：{names}";
        if (string.IsNullOrWhiteSpace(McpToolBox.Text) && result.Tools.Count > 0)
        {
            McpToolBox.Text = result.Tools[0].Name;
        }
    }

    private void AddApiKey_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApiKeyDialogOpened?.Invoke(this, EventArgs.Empty);
            var editor = new ApiKeyEditorWindow(_host)
            {
                Owner = Window.GetWindow(this)
            };
            if (editor.ShowDialog() != true)
            {
                return;
            }

            _selectedProviderId = editor.SavedProfileId;
            LoadProviders();
            var item = (ProviderList.ItemsSource as IEnumerable<ProviderListItem>)?
                .FirstOrDefault(entry => entry.Id == _selectedProviderId);
            if (item is not null)
            {
                ProviderList.SelectedItem = item;
            }

            TestStatus.Text = editor.ResultMessage;
            TestStatus.Foreground = (Brush)FindResource("OkBrush");
            ModelsChanged?.Invoke(this, EventArgs.Empty);
            ProviderSaved?.Invoke(this, EventArgs.Empty);
            if (editor.ActivatedModel)
            {
                ProviderActivated?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            TestStatus.Text = "无法打开添加模型窗口：" + ex.Message;
            TestStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
    }

    private void EditApiKey_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProviderId is null ||
            !_host.Settings.Providers.ContainsKey(_selectedProviderId))
        {
            return;
        }

        try
        {
            var editor = new ApiKeyEditorWindow(_host, _selectedProviderId)
            {
                Owner = Window.GetWindow(this)
            };
            if (editor.ShowDialog() != true)
            {
                return;
            }

            _selectedProviderId = editor.SavedProfileId;
            LoadProviders();
            var item = (ProviderList.ItemsSource as IEnumerable<ProviderListItem>)?
                .FirstOrDefault(entry => entry.Id == _selectedProviderId);
            if (item is not null)
            {
                ProviderList.SelectedItem = item;
            }

            TestStatus.Text = editor.ResultMessage;
            TestStatus.Foreground = (Brush)FindResource("OkBrush");
            ModelsChanged?.Invoke(this, EventArgs.Empty);
            ProviderSaved?.Invoke(this, EventArgs.Empty);
            if (editor.ActivatedModel)
            {
                ProviderActivated?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            TestStatus.Text = "无法打开编辑窗口：" + ex.Message;
            TestStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
    }

    private async void DeleteApiKey_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProviderId is null ||
            !_host.Settings.Providers.TryGetValue(_selectedProviderId, out var config))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(config.ApiKeyName) ? "这个模型" : config.ApiKeyName;
        if (!_host.Confirm(
                "删除模型",
                $"将删除「{name}」及其保存的 {config.Models?.Count ?? 0} 个模型。",
                "删除后当前模型会自动切换到下一个可用模型；此操作不可撤销。",
                "删除"))
        {
            return;
        }

        var deletingActive = string.Equals(_selectedProviderId, _host.Settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase);
        await _host.RemoveApiKeyAsync(_selectedProviderId);
        if (string.Equals(_host.Settings.AutoAnswerGrant?.ProviderId, _selectedProviderId, StringComparison.OrdinalIgnoreCase))
        {
            _host.Settings.AutoAnswerGrant = null;
        }
        if (string.Equals(_host.Settings.ImageConsent?.ProviderId, _selectedProviderId, StringComparison.OrdinalIgnoreCase))
        {
            _host.Settings.ImageConsent = null;
        }
        _host.Settings.Providers.Remove(_selectedProviderId);
        if (deletingActive)
        {
            var fallback = _host.Settings.Providers
                .FirstOrDefault(pair => !string.IsNullOrWhiteSpace(pair.Value.KeyRef) &&
                                        (pair.Value.Models?.Count ?? 0) > 0);
            if (fallback.Key is not null)
            {
                _host.Settings.ActiveProviderId = fallback.Key;
                fallback.Value.Model = fallback.Value.Models![0].Model;
            }
            else
            {
                _host.Settings.ActiveProviderId = string.Empty;
            }
        }

        _host.SaveSettings();
        _selectedProviderId = null;
        LoadProviders();
        _host.SetStatus($"已删除模型「{name}」。");
        ProviderSaved?.Invoke(this, EventArgs.Empty);
    }

    private void SetActiveProvider_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProviderId is null)
        {
            return;
        }

        var definition = _host.FindProviderDefinition(_selectedProviderId);
        if (definition is null)
        {
            return;
        }

        var config = _host.Settings.EnsureProvider(_selectedProviderId, definition.DefaultModel);
        var selectedProfile = ActiveProfileSwitchBox.SelectedItem as ModelProfileChoice;
        var selectedModel = ActiveModelSwitchBox.SelectedItem as string;
        var model = selectedProfile is not null &&
                    string.Equals(selectedProfile.ProviderId, _selectedProviderId, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(selectedModel)
            ? selectedModel
            : config.Model;
        if (string.IsNullOrWhiteSpace(model))
        {
            model = config.Models?.FirstOrDefault()?.Model ?? definition.DefaultModel;
        }

        if (!_host.SetActiveModel(_selectedProviderId, model))
        {
            return;
        }

        LoadProviders();
        _host.SetStatus($"当前模型：{definition.DisplayName} · {_host.ActiveModel}");
        ProviderActivated?.Invoke(this, EventArgs.Empty);
    }

    private async void TestProvider_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProviderId is null)
        {
            return;
        }

        TestStatus.Text = "测试中…";
        var config = _host.Settings.Providers.TryGetValue(_selectedProviderId, out var savedConfig)
            ? savedConfig
            : _host.Settings.EnsureProvider(_selectedProviderId, string.Empty);
        var definition = _host.FindProviderDefinition(_selectedProviderId);
        var key = await _host.GetApiKeyAsync(_selectedProviderId);
        var (ok, message) = await _host.TestProviderAsync(
            _selectedProviderId,
            string.IsNullOrWhiteSpace(config.BaseUrl) ? definition?.BaseUrl ?? string.Empty : config.BaseUrl,
            string.IsNullOrWhiteSpace(config.Model) ? definition?.DefaultModel ?? string.Empty : config.Model,
            key);
        TestStatus.Text = message;
        TestStatus.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "OkBrush" : "DangerBrush");
    }

    private async void Auto_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (AutoToggle.IsChecked == true)
        {
            var approved = _host.Confirm(
                "自动解答授权",
                $"接收方：{_host.ActiveDefinition.DisplayName}\n模型：{_host.ActiveModel}\n范围：仅当前选区文字\n\n接收方、端点、模型或 Key 变化后需要重新确认。",
                "开启后，下一次框选完成会自动发送识别文字。",
                "授权并开启");
            if (!approved)
            {
                _loading = true;
                AutoToggle.IsChecked = false;
                _loading = false;
                return;
            }

            _host.Settings.AutoAnswer = true;
            await _host.GrantAutoAnswerAsync();
        }
        else
        {
            _host.Settings.AutoAnswer = false;
            _host.Settings.AutoAnswerGrant = null;
        }

        _host.SaveSettings();
        _host.SetStatus(_host.Settings.AutoAnswer ? "已开启框选后自动解答。" : "已关闭自动解答。");
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            _host.Startup.SetEnabled(StartupToggle.IsChecked == true);
            _host.Settings.StartWithWindows = StartupToggle.IsChecked == true;
            _host.SaveSettings();
        }
        catch (Exception ex)
        {
            _loading = true;
            StartupToggle.IsChecked = !StartupToggle.IsChecked;
            _loading = false;
            _host.ShowMessage("自启设置失败", ex.Message);
        }
    }

    private void SelectOcrEngine(string engine)
    {
        var target = string.IsNullOrWhiteSpace(engine) ? "rapid" : engine.Trim().ToLowerInvariant();
        OcrRapidRadio.IsChecked = string.Equals(target, "rapid", StringComparison.OrdinalIgnoreCase);
        OcrWindowsRadio.IsChecked = string.Equals(target, "windows", StringComparison.OrdinalIgnoreCase);
        OcrCloudRadio.IsChecked = string.Equals(target, "cloud", StringComparison.OrdinalIgnoreCase);
    }

    private void OcrEngineChoice_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { IsChecked: true, Tag: string engine })
        {
            return;
        }

        _host.Settings.OcrEngine = engine;
        if (engine != "cloud")
        {
            OcrCloudConsentToggle.IsChecked = false;
            _host.Settings.OcrCloudConsent = false;
        }

        _host.SaveSettings();
        RefreshOcrSummary();
        _host.SetStatus(engine switch
        {
            "rapid" => "OCR 引擎：RapidOCR PP-OCRv5",
            "cloud" => "OCR 引擎：当前视觉模型",
            _ => "OCR 引擎：Windows 系统 OCR"
        });
    }

    private async void OcrCloudConsent_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var enabled = OcrCloudConsentToggle.IsChecked == true;
        _host.Settings.OcrCloudConsent = enabled;
        if (enabled)
        {
            try
            {
                // Bind the consent to the active provider/model/key, just like
                // the answer-image path. A later model switch fails closed.
                await _host.GrantImageConsentAsync();
            }
            catch (Exception ex)
            {
                _host.Settings.OcrCloudConsent = false;
                _loading = true;
                OcrCloudConsentToggle.IsChecked = false;
                _loading = false;
                _host.SetStatus("云端 OCR 授权失败：" + ex.Message, true);
                RefreshOcrSummary();
                return;
            }
        }

        _host.SaveSettings();
        RefreshOcrSummary();
        if (_host.Settings.OcrCloudConsent && !string.Equals(_host.Settings.OcrEngine, "cloud", StringComparison.OrdinalIgnoreCase))
        {
            _host.SetStatus("已允许当前模型的图片 OCR；请在识别引擎中选择“当前视觉模型”。");
        }
    }

    private void WebSearch_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var enabled = WebSearchToggle.IsChecked == true;
        _host.Settings.WebSearchEnabled = enabled;
        _host.SaveSettings();
        _host.SetStatus(enabled
            ? "已开启联网搜索：模型生成检索词，联网读取公开网页后综合解释。"
            : "已关闭联网搜索：只使用当前选区和模型，不发起网页检索。");
        _host.RequestRefresh();
    }

    private void Diagnostics_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _host.Settings.DiagnosticsEnabled = DiagnosticsToggle.IsChecked == true;
        _host.Diagnostics.Enabled = DiagnosticsToggle.IsChecked == true;
        _host.SaveSettings();
    }

    private void CaptureProtection_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var enabled = CaptureProtectionToggle.IsChecked == true;
        _host.Settings.ProtectWindowsFromCapture = enabled;
        WindowCapturePrivacy.SetEnabled(enabled);
        _host.SaveSettings();
        _host.SetStatus(enabled
            ? "已启用窗口捕获保护，其他应用的屏幕截图不会包含 Astra 窗口。"
            : "已关闭窗口捕获保护，其他应用可以截取 Astra 窗口。");
    }

    private async void Agent_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            await _host.SetAgentEnabledAsync(AgentToggle.IsChecked == true);
            var enabled = AgentToggle.IsChecked == true;
            EnableAgentButton.Content = enabled ? "已启用" : "启用本机";
            AgentLocalStatusText.Text = enabled
                ? "本机 MCP 服务已启用。复制配置给外部 Agent 后，仍需在对方端确认连接。"
                : "本机 MCP 服务已关闭，外部 Agent 无法再连接。";
        }
        catch (Exception ex)
        {
            _loading = true;
            AgentToggle.IsChecked = !AgentToggle.IsChecked;
            _loading = false;
            AgentLocalStatusText.Text = "启用失败：" + ex.Message;
            _host.ShowMessage("Agent 联动设置失败", ex.Message);
        }
    }

    private void OpenAppearance_Click(object sender, RoutedEventArgs e) => _host.ShowPage("skin");

    private sealed record AgentDescriptor(
        string Key,
        string Name,
        string Vendor,
        string Description,
        string? Command,
        string[] Paths,
        string[] Extensions);

    private readonly record struct AgentScanResult(AgentDescriptor Agent, bool Installed);

    private static readonly AgentDescriptor[] CommonAgents =
    [
        new("hermes", "Hermes", "Nous Research", "本机 Agent / MCP 工具", "hermes", [], []),
        new("claude", "Claude Code", "Anthropic", "终端 AI 编程 Agent", "claude", [], []),
        new("codex", "Codex", "OpenAI", "终端 AI 编程 Agent", "codex", [], []),
        new("gemini", "Gemini CLI", "Google", "终端 AI Agent", "gemini", [], []),
        new("opencode", "OpenCode", "OpenCode", "开源终端 AI Agent", "opencode", [], []),
        new("aider", "Aider", "Aider", "终端配对编程 Agent", "aider", [], []),
        new("qwen", "Qwen Code", "Alibaba", "终端 AI 编程 Agent", "qwen", [], [])
    ];

    private void RefreshAgentDetection_Click(object sender, RoutedEventArgs e) =>
        _ = RefreshAgentDetectionAsync(force: true);

    /// <summary>Starts the one automatic install scan without creating the settings page.</summary>
    public static void WarmAgentDetection()
    {
        _ = GetAgentScanAsync(force: false);
    }

    private static async Task<IReadOnlyList<AgentScanResult>> GetAgentScanAsync(bool force)
    {
        Task<IReadOnlyList<AgentScanResult>> task;
        lock (AgentScanLock)
        {
            if (!force && _agentScanCache is not null)
            {
                return _agentScanCache;
            }

            if (force || _agentScanTask is null)
            {
                _agentScanTask = Task.Run(ScanAgents);
            }

            task = _agentScanTask;
        }

        try
        {
            var result = await task.ConfigureAwait(false);
            lock (AgentScanLock)
            {
                if (ReferenceEquals(_agentScanTask, task))
                {
                    _agentScanTask = null;
                    _agentScanCache = result;
                }
            }

            return result;
        }
        catch
        {
            lock (AgentScanLock)
            {
                if (ReferenceEquals(_agentScanTask, task))
                {
                    _agentScanTask = null;
                }
            }

            throw;
        }
    }

    private static IReadOnlyList<AgentScanResult> ScanAgents() =>
        CommonAgents.Select(agent => new AgentScanResult(agent, IsAgentInstalled(agent))).ToArray();

    private async Task RefreshAgentDetectionAsync(bool force = false)
    {
        if (_agentScanBusy || AgentListPanel is null)
        {
            return;
        }

        _agentScanBusy = true;
        AgentScanStatusText.Text = force ? "正在重新检测本机安装…" : "正在读取本机安装结果…";
        try
        {
            var detected = await GetAgentScanAsync(force);
            RenderAgentDetection(detected);
            var count = detected.Count(item => item.Installed);
            AgentScanStatusText.Text = force
                ? $"已重新检测到 {count} / {CommonAgents.Length} 个常见 Agent；只检查本机安装，不联网。"
                : $"已检测到 {count} / {CommonAgents.Length} 个常见 Agent；启动时自动扫描，只检查本机安装，不联网。";
        }
        catch (Exception ex)
        {
            AgentScanStatusText.Text = "检测失败：" + ex.Message;
        }
        finally
        {
            _agentScanBusy = false;
        }
    }

    private void RenderAgentDetection(IReadOnlyList<AgentScanResult> detected)
    {
        AgentListPanel.Children.Clear();
        UndetectedAgentPanel.Children.Clear();

        var installed = detected.Where(item => item.Installed).ToArray();
        var missing = detected.Where(item => !item.Installed).ToArray();
        foreach (var item in installed)
        {
            AddAgentRow(item.Agent, installed: true, AgentListPanel);
        }

        foreach (var item in missing)
        {
            AddAgentRow(item.Agent, installed: false, UndetectedAgentPanel);
        }

        _undetectedAgentCount = missing.Length;
        UndetectedAgentPanel.Visibility = Visibility.Collapsed;
        UndetectedAgentsToggle.Visibility = missing.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndetectedAgentsToggle.Content = $"展开未检测到的 {missing.Length} 个 Agent";
    }

    private void ToggleUndetectedAgents_Click(object sender, RoutedEventArgs e)
    {
        if (UndetectedAgentPanel.Visibility == Visibility.Visible)
        {
            UndetectedAgentPanel.Visibility = Visibility.Collapsed;
            UndetectedAgentsToggle.Content = $"展开未检测到的 {_undetectedAgentCount} 个 Agent";
        }
        else
        {
            UndetectedAgentPanel.Visibility = Visibility.Visible;
            UndetectedAgentsToggle.Content = $"收起未检测到的 {_undetectedAgentCount} 个 Agent";
        }
    }

    private void AddAgentRow(AgentDescriptor agent, bool installed, Panel target)
    {
        var row = new Border
        {
            Style = (Style)FindResource("InsetCard"),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 6)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = (Brush)FindResource(installed ? "OkBrush" : "DimBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(dot);

        var info = new StackPanel { Margin = new Thickness(6, 0, 12, 0) };
        info.Children.Add(new TextBlock { Text = agent.Name, FontSize = 13, FontWeight = FontWeights.SemiBold });
        info.Children.Add(new TextBlock
        {
            Text = $"{agent.Vendor} · {agent.Description}",
            Style = (Style)FindResource("DimText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(new TextBlock
        {
            Text = installed ? "已安装" : "未检测到",
            Foreground = (Brush)FindResource(installed ? "OkBrush" : "DimBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        if (installed)
        {
            var connect = new Button
            {
                Style = (Style)FindResource("PrimaryButton"),
                Content = agent.Key is "hermes" or "claude" ? "一键接入" : "复制接入配置",
                Tag = agent.Key,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 12
            };
            connect.ToolTip = agent.Key is "hermes" or "claude"
                ? "注册并验证当前本机 Agent 的 MCP 连接"
                : "复制对应 Agent 的 MCP 配置；不会擅自修改其配置文件";
            connect.Click += ConnectDetectedAgent_Click;
            actions.Children.Add(connect);
        }
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        row.Child = grid;
        target.Children.Add(row);
    }

    private async void ConnectDetectedAgent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key })
        {
            return;
        }

        var agent = CommonAgents.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (agent is null)
        {
            return;
        }

        if (string.Equals(key, "hermes", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "claude", StringComparison.OrdinalIgnoreCase))
        {
            var proxy = new Button { Tag = key };
            QuickConnect_Click(proxy, new RoutedEventArgs());
            return;
        }

        var path = McpExecutablePath;
        var json = "{\n  \"mcpServers\": {\n    \"astra-search\": {\n      \"command\": " + JsonSerializer.Serialize(path) + ",\n      \"args\": []\n    }\n  }\n}";
        var command = key switch
        {
            "codex" => $"codex mcp add astra-search -- \"{path}\"",
            "claude" => $"claude mcp add astra-search -- \"{path}\"",
            _ => string.Empty
        };
        var instruction = $"请把 Astra Search 加入 {agent.Name} 的 MCP 配置，然后重启/重连并验证 astra_get_status：\n\n" +
                          (string.IsNullOrWhiteSpace(command) ? json : command + "\n\n" + json);
        CopyText(instruction, $"已复制 {agent.Name} 的 MCP 接入配置。");
    }

    private static bool IsAgentInstalled(AgentDescriptor agent)
    {
        if (!string.IsNullOrWhiteSpace(agent.Command) && CommandExists(agent.Command))
        {
            return true;
        }

        foreach (var path in agent.Paths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(path);
            if (File.Exists(expanded) || Directory.Exists(expanded))
            {
                return true;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new[]
        {
            Path.Combine(home, ".vscode", "extensions"),
            Path.Combine(home, ".cursor", "extensions"),
            Path.Combine(home, ".windsurf", "extensions"),
            Path.Combine(home, ".trae", "extensions")
        };
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                foreach (var directory in Directory.EnumerateDirectories(root))
                {
                    var name = Path.GetFileName(directory);
                    if (agent.Extensions.Any(id => name.StartsWith(id, StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // A locked extension directory does not make detection fail.
            }
        }

        return false;
    }

    private static bool CommandExists(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var extensions = new[] { ".exe", ".cmd", ".bat", ".ps1" };
        foreach (var directory in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                try
                {
                    if (File.Exists(Path.Combine(directory, command + extension)))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return false;
    }

    private async void EnableAstraAgent_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_host.Settings.AgentEnabled)
            {
                await _host.SetAgentEnabledAsync(true);
            }

            _loading = true;
            AgentToggle.IsChecked = true;
            _loading = false;
            EnableAgentButton.Content = "已启用";
            AgentLocalStatusText.Text = "本机 MCP 服务已启用。复制配置到外部 Agent，即可通过 MCP 调用 Astra。";
            McpStatusText.Text = "本机联动已启用。复制配置到外部 Agent，即可通过 MCP 调用 Astra。";
        }
        catch (Exception ex)
        {
            AgentLocalStatusText.Text = "启用失败：" + ex.Message;
            _host.ShowMessage("启用本机联动失败", ex.Message);
            McpStatusText.Text = "启用失败：" + ex.Message;
        }
    }

    private void CopyAstraMcpConfig_Click(object sender, RoutedEventArgs e)
    {
        var path = McpExecutablePath;
        var json = "{\n  \"mcpServers\": {\n    \"astra-search\": {\n      \"command\": " + JsonSerializer.Serialize(path) + ",\n      \"args\": []\n    }\n  }\n}";
        AgentLocalStatusText.Text = File.Exists(path)
            ? "MCP JSON 已复制。把它粘贴到外部 Agent 的 MCP 配置，重连后调用 astra_get_status 验证。"
            : "已复制 JSON，但没有找到 AstraSearch.Mcp.exe；请先使用完整安装包或修复安装。";
        CopyText(json, "MCP 配置已复制，可直接粘贴到 Agent 的 MCP 配置。");
    }

    private void CopyHarnessInstruction_Click(object sender, RoutedEventArgs e)
    {
        var path = McpExecutablePath;
        var harness = (HarnessPresetBox.SelectedItem as ComboBoxItem)?.Content as string ?? "通用 MCP 指令";
        var json = "{\n  \"mcpServers\": {\n    \"astra-search\": {\n      \"command\": " + JsonSerializer.Serialize(path) + ",\n      \"args\": []\n    }\n  }\n}";
        var instruction = harness switch
        {
            "Hermes" => "请在我的 Hermes MCP 配置中加入以下服务器，重连后调用 astra_get_status 验证，并把工具列表告诉我：\n\n" + json,
            "Claude Code" => "请用以下命令注册 Astra MCP，然后重连并验证：\nclaude mcp add astra-search -- " + JsonSerializer.Serialize(path) + "\n\n" + json,
            "Codex" => "请把以下命令加入 Codex 的 MCP 配置，重连后验证 astra_get_status：\ncodex mcp add astra-search -- " + JsonSerializer.Serialize(path) + "\n\n" + json,
            "Cursor" => "请把以下 JSON 合并到 Cursor 的 MCP 配置文件（通常为 .cursor/mcp.json），重载窗口后验证：\n\n" + json,
            "Cline" => "请把以下 MCP 服务器配置添加到 Cline 的 MCP 设置，保存后重连：\n\n" + json,
            "Continue" => "请把以下 MCP 服务器加入 Continue 的 MCP 配置，保存后重载并验证：\n\n" + json,
            "Windsurf" => "请把以下 JSON 合并到 Windsurf 的 mcp_config.json，重启后验证：\n\n" + json,
            _ => "请把下面这段 MCP 服务器配置加入你的 Harness。添加后重启或重连 MCP，调用 astra_get_status 验证；不要修改 command 路径：\n\n" + json
        };
        CopyText(instruction, $"已复制 {harness} 接入指令。");
    }

    private static string McpExecutablePath
    {
        get
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "mcp", "AstraSearch.Mcp.exe"),
                Path.Combine(AppContext.BaseDirectory, "AstraSearch.Mcp.exe"),
                Path.Combine(AppContext.BaseDirectory, "..", "mcp", "AstraSearch.Mcp.exe")
            };
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }

            return candidates[0];
        }
    }

    private void CopyText(string text, string status)
    {
        try
        {
            Clipboard.SetText(text);
            McpStatusText.Text = status;
        }
        catch (Exception ex)
        {
            McpStatusText.Text = "复制失败：" + ex.Message;
        }
    }

    private async void QuickConnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } || _agentBusy)
        {
            return;
        }

        var preset = key switch
        {
            "hermes" => new AgentPreset("Hermes", "hermes", "mcp serve"),
            "claude" => new AgentPreset("Claude Code", "cmd.exe", "/c claude mcp serve"),
            _ => null
        };
        if (preset is null)
        {
            return;
        }

        _agentBusy = true;
        McpStatusText.Text = $"正在连接 {preset.Name}…";
        try
        {
            var servers = _host.Settings.ExternalMcpServers;
            var config = servers.FirstOrDefault(item => string.Equals(item.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
            if (config is null)
            {
                config = new McpServerConfig
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = preset.Name,
                    Command = preset.Command,
                    Arguments = preset.Arguments,
                    Enabled = true,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                servers.Add(config);
            }
            else
            {
                config.Command = preset.Command;
                config.Arguments = preset.Arguments;
                config.Enabled = true;
                config.UpdatedAt = DateTimeOffset.UtcNow;
            }

            _selectedMcpId = config.Id;
            _host.SaveSettings();
            LoadMcpServers();
            var result = await _host.TestExternalMcpAsync(config);
            if (result.Ok)
            {
                if (string.IsNullOrWhiteSpace(config.DefaultTool) && result.Tools.Count > 0)
                {
                    config.DefaultTool = result.Tools[0].Name;
                    _host.SaveSettings();
                }

                var tools = result.Tools.Count == 0
                    ? "没有工具"
                    : string.Join("、", result.Tools.Take(5).Select(tool => tool.Name));
                McpStatusText.Text = $"已连接 {preset.Name} · {result.Tools.Count} 个工具：{tools}";
            }
            else
            {
                McpStatusText.Text = $"已保存 {preset.Name} 配置，但连接失败：{result.Message}。可展开高级设置检查命令。";
            }
        }
        catch (Exception ex)
        {
            McpStatusText.Text = $"连接 {preset.Name} 失败：{ex.Message}";
        }
        finally
        {
            _agentBusy = false;
        }
    }

    private void OpenModels_Click(object sender, RoutedEventArgs e)
    {
        var item = SettingsNav.Items.OfType<ListBoxItem>()
            .FirstOrDefault(entry => string.Equals(entry.Tag as string, "models", StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            SettingsNav.SelectedItem = item;
        }
    }

    private void RefreshOcrSummary()
    {
        if (OcrActivePathText is null || OcrActiveDetailText is null || _host.Settings is null)
        {
            return;
        }

        var engine = (_host.Settings.OcrEngine ?? "rapid").Trim().ToLowerInvariant();
        var cloud = string.Equals(engine, "cloud", StringComparison.OrdinalIgnoreCase);
        var consentCurrent = _host.Settings.OcrCloudConsent && _host.ImageConsentMatchesActive;
        OcrActiveKindText.Text = cloud ? "云端识别" : "本地识别";
        OcrActivePathText.Text = engine switch
        {
            "cloud" => $"当前视觉模型 · {_host.ActiveDefinition.DisplayName} · {_host.ActiveModel}",
            "windows" => "Windows OCR · 系统语言包",
            _ => "RapidOCR · PP-OCRv5 中文"
        };
        OcrActiveDetailText.Text = engine switch
        {
            "cloud" => consentCurrent
                ? "云端运行 · 已记录当前模型图片授权 · 切换模型后需重新确认"
                : _host.Settings.OcrCloudConsent
                    ? "云端运行 · 当前模型授权已失效，请重新确认图片授权"
                    : "云端运行 · 尚未允许上传图片；选择后请勾选下方授权",
            "windows" => "本机运行 · 不上传图片 · 不消耗模型 Token",
            _ => "本机运行 · 不上传图片 · 不消耗模型 Token"
        };
        OcrActiveModelText.Text = cloud
            ? $"{_host.ActiveDefinition.DisplayName} · {_host.ActiveModel}"
            : "不调用模型";
        OcrUploadText.Text = cloud
            ? (consentCurrent ? "已授权（当前模型）" : _host.Settings.OcrCloudConsent ? "授权已失效，需重新确认" : "未授权，不会发送")
            : "不发送";
        OcrLanguageSummaryText.Text = cloud
            ? "跟随当前视觉模型"
            : string.Equals(engine, "windows", StringComparison.OrdinalIgnoreCase)
                ? (_host.Settings.OcrLanguage ?? "系统默认")
                : "中文（固定）";
        OcrCloudConsentRow.Visibility = cloud ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenNewbieDocs_Click(object sender, RoutedEventArgs e) =>
        OpenDocs(DocsMode.Usage);

    private void OpenTechnicalDocs_Click(object sender, RoutedEventArgs e) =>
        OpenDocs(DocsMode.Technical);

    private void OpenLicenseDocs_Click(object sender, RoutedEventArgs e) =>
        OpenDocs(DocsMode.Licenses);

    private void OpenDocs(DocsMode mode)
    {
        var window = new DocsWindow(mode)
        {
            Owner = Window.GetWindow(this)
        };
        window.ShowDialog();
    }

    private void OpenProgramFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = Path.GetFullPath(AppContext.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _host.ShowMessage("无法打开程序目录", ex.Message);
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "检查中…";
        try
        {
            await _host.CheckForUpdatesAsync(silent: false, force: true);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
            RefreshUpdateStatus();
        }
    }

    private void AutoUpdate_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _host.Settings.AutoUpdateEnabled = AutoUpdateToggle.IsChecked == true;
        _host.SaveSettings();
        RefreshUpdateStatus();
        _host.SetStatus(_host.Settings.AutoUpdateEnabled
            ? "启动时将自动检查更新。"
            : "启动时不再自动检查更新。");
    }

    private void RefreshUpdateStatus()
    {
        if (CheckUpdateButton is null || UpdateStatusText is null || AutoUpdateToggle is null)
        {
            return;
        }

        var package = _host.AvailableUpdate;
        if (package is not null)
        {
            CheckUpdateButton.Content = $"有新版本 v{package.DisplayVersion} · 查看";
            CheckUpdateButton.Style = (Style)FindResource("PrimaryButton");
            UpdateStatusText.Text = $"发现 v{package.DisplayVersion}；下载前会校验安装包哈希。";
        }
        else
        {
            CheckUpdateButton.Content = "检查更新";
            CheckUpdateButton.Style = (Style)FindResource("SecondaryButton");
            UpdateStatusText.Text = _host.Settings.AutoUpdateEnabled
                ? "启动时自动检查更新"
                : "自动检查更新已关闭";
        }
    }

    private void ClearRuntimeCache_Click(object sender, RoutedEventArgs e)
    {
        var summary = RuntimeCacheCleaner.Inspect();
        var cleanCaptures = CleanupCapturesCheck.IsChecked == true;
        var captures = cleanCaptures
            ? RuntimeCacheCleaner.InspectCaptures(_host.Settings.CaptureDirectory)
            : new RuntimeCacheSummary(0, 0);
        if (summary.Files == 0 && captures.Files == 0)
        {
            CacheStatusText.Text = "运行缓存已经是干净的，没有需要清理的文件。";
            return;
        }

        var captureDirectory = CaptureStorage.Resolve(_host.Settings.CaptureDirectory);
        var captureLine = cleanCaptures
            ? $"同时删除保存目录中的 {captures.Files} 个 Astra 截图/录屏，约 {RuntimeCacheCleaner.FormatSize(captures.Bytes)}。\n目录：{captureDirectory}\n截图与录屏删除后不可恢复。"
            : "保留保存目录中的截图与录屏。";
        if (!_host.Confirm(
                "清除运行缓存",
                $"将删除 {summary.Files} 个临时文件，约 {RuntimeCacheCleaner.FormatSize(summary.Bytes)}。运行缓存只包含价格缓存、临时文件、日志和上下文图片；不会删除设置、模型 Key、用量记录、监看任务或词库。\n\n{captureLine}",
                cleanCaptures
                    ? "这是清理运行缓存和 Astra 生成的截图/录屏，不是删除整个文件夹。"
                    : "这是清理运行缓存，不是删除用户保存的截图。",
                "确认清除缓存"))
        {
            return;
        }

        var removed = RuntimeCacheCleaner.Clear();
        var removedCaptures = cleanCaptures
            ? RuntimeCacheCleaner.ClearCaptures(_host.Settings.CaptureDirectory)
            : new RuntimeCacheSummary(0, 0);
        var remaining = RuntimeCacheCleaner.Inspect();
        var captureSuffix = cleanCaptures
            ? $"；截图/录屏 {removedCaptures.Files} 个，{RuntimeCacheCleaner.FormatSize(removedCaptures.Bytes)}"
            : "；截图/录屏已保留";
        CacheStatusText.Text =
            $"已清除 {removed.Files} 个文件，释放 {RuntimeCacheCleaner.FormatSize(removed.Bytes)}{captureSuffix}；剩余 {remaining.Files} 个运行缓存文件。";
        _host.SetStatus(cleanCaptures ? "运行缓存和截图/录屏已清理。" : "运行缓存已清理。");
    }

    private void CleanupCaptures_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _host.Settings.ClearCapturesWithCache = CleanupCapturesCheck.IsChecked == true;
        _host.SaveSettings();
    }

    private void OpenLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri.Scheme is not ("http" or "https"))
        {
            e.Handled = true;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // The link is informational; do not break the About page if the
            // default browser cannot be started.
        }
        e.Handled = true;
    }

    private sealed record AgentPreset(string Name, string Command, string Arguments);

    private HotkeyProfile? FindProfile(string id) =>
        _host.Settings.HotkeyProfiles.FirstOrDefault(p =>
            string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    private bool TryApplyProfileHotkey(string profileId, string text, out string? error)
    {
        text = text.Trim();
        if (!HotkeyGesture.TryParse(text, out _, out error))
        {
            return false;
        }

        if (!_host.ReplaceProfileHotkey(profileId, text, out error))
        {
            return false;
        }

        error = null;
        return true;
    }

    private void ApplyProfileHotkey(string profileId, string text)
    {
        if (!TryApplyProfileHotkey(profileId, text, out var error))
        {
            ShowHotkeyError(error ?? "快捷键无法设置。");
            return;
        }

        ClearHotkeyError();
        _host.SetStatus("快捷键已更新。");
    }

    private bool TryApplyWatchHotkey(string text, out string? error)
    {
        text = text.Trim();
        if (!HotkeyGesture.TryParse(text, out _, out error))
        {
            return false;
        }

        if (!_host.ReplaceWatchHotkey(text, out error))
        {
            return false;
        }

        _host.Settings.WatchHotkey = text;
        _host.SaveSettings();
        error = null;
        return true;
    }

    private void ApplyWatchHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyWatchHotkey(WatchHotkeyBox.Text, out var error))
        {
            ShowHotkeyError(error ?? "持续监看快捷键无法设置。");
            return;
        }

        ClearHotkeyError();
        _host.SetStatus("持续监看快捷键已更新。");
    }

    private void ApplyManualHotkey_Click(object sender, RoutedEventArgs e) => ApplyProfileHotkey("manual", SelectHotkeyBox.Text);

    private void ApplyAnswerHotkey_Click(object sender, RoutedEventArgs e) => ApplyProfileHotkey("answer", AnswerHotkeyBox.Text);

    private void ApplyTranslateHotkey_Click(object sender, RoutedEventArgs e) => ApplyProfileHotkey("translate", TranslateHotkeyBox.Text);

    private void OutputMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _settingOutput || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _host.Settings.DefaultOutputMode = tag;
        _host.SaveSettings();
        _host.SetStatus("默认结果呈现已更新。");
    }

    private void CloseMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _host.Settings.CloseMode = OutsideCloseToggle.IsChecked == true ? "outside" : "explicit";
        DoubleOutsideCloseToggle.IsEnabled = OutsideCloseToggle.IsChecked == true;
        _host.SaveSettings();
        _host.SetStatus(OutsideCloseToggle.IsChecked == true ? "点击外部关闭。" : "需要显式关闭。");
    }

    private void DoubleOutsideClose_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _host.Settings.DoubleClickOutsideClose = DoubleOutsideCloseToggle.IsChecked == true;
        _host.SaveSettings();
        _host.SetStatus(DoubleOutsideCloseToggle.IsChecked == true
            ? "防误触已开启：连续点击框选外两次才退出。"
            : "防误触已关闭：点击框选外一次退出。");
    }

    private void ToolbarTooltip_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyToolTipPreference(ToolbarTooltipToggle.IsChecked == true);
    }

    private void AppearanceTooltip_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyToolTipPreference(AppearanceTooltipToggle.IsChecked == true);
    }

    private void ApplyToolTipPreference(bool enabled)
    {
        _host.Settings.ShowToolbarToolTips = enabled;
        _host.SaveSettings();
        if (!_loading)
        {
            ToolbarTooltipToggle.IsChecked = enabled;
            AppearanceTooltipToggle.IsChecked = enabled;
        }

        ToolTipPolicy.ApplyToOpenWindows(enabled);
        _host.SetStatus(enabled
            ? "按钮悬停提示已开启。"
            : "按钮悬停提示已关闭，功能栏和窗口按钮不再弹出悬停说明。");
    }

    private void ImageSendMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ImageSendModeBox.SelectedItem is not ImageSendModeChoice choice)
        {
            return;
        }

        _host.Settings.ImageSendMode = choice.Mode;
        _host.Settings.SendSelectionImage = string.Equals(choice.Mode, "always", StringComparison.OrdinalIgnoreCase);
        _host.Settings.AskUploadImage = !string.Equals(choice.Mode, "off", StringComparison.OrdinalIgnoreCase);
        _host.SaveSettings();
        _host.SetStatus(choice.Mode switch
        {
            "always" => "图片随请求自动发送；首次仍会确认当前模型。",
            "ask" => "图片每次发送前询问。",
            _ => "图片不上传，只发送识别文字。"
        });
    }

    private void TranslationMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _settingOutput)
        {
            return;
        }

        _host.Settings.TranslationMode = TranslationAutoRadio.IsChecked == true ? "auto" : "manual";
        _host.SaveSettings();
    }

    private void AutoTarget_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _settingOutput || AutoTargetBox.SelectedItem is not string target)
        {
            return;
        }

        _host.Settings.AutoTranslateTarget = target;
        _host.SaveSettings();
    }

    private void ApplyTripleTap_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyTripleTap("manual", out var error))
        {
            ShowHotkeyError(error ?? "组合触发设置失败。");
            return;
        }

        RefreshShortcutToggles();
        ClearHotkeyError();
        _host.SetStatus("组合触发按键已保存。");
    }

    private (TextBox Hold, TextBox Tap)? TripleBoxesFor(string id) =>
        TripleKeyBoxes()
            .Where(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            .Select(item => ((TextBox, TextBox)?)(item.Hold, item.Tap))
            .FirstOrDefault();

    private ToggleButton? TripleToggleFor(string id) => id switch
    {
        "answer" => AnswerTripleToggle,
        "translate" => TranslateTripleToggle,
        "watch" => WatchTripleToggle,
        _ => TripleTapToggle
    };

    private ToggleButton? NormalToggleFor(string id) => id switch
    {
        "answer" => AnswerHotkeyToggle,
        "translate" => TranslateHotkeyToggle,
        "watch" => WatchHotkeyToggle,
        _ => ManualHotkeyToggle
    };

    private bool TryApplyTripleTap(string id, out string? error)
    {
        var boxes = TripleBoxesFor(id);
        var toggle = TripleToggleFor(id);
        if (boxes is null || toggle is null)
        {
            error = "找不到组合触发配置。";
            return false;
        }

        return _host.ReplaceTripleTapProfile(
            id,
            toggle.IsChecked == true,
            boxes.Value.Hold.Text.Trim(),
            boxes.Value.Tap.Text.Trim(),
            out error);
    }

    private void TripleTapToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton { Tag: string id } toggle)
        {
            return;
        }

        if (!_host.SetTripleTapEnabled(id, toggle.IsChecked == true, out var error))
        {
            ShowHotkeyError(error ?? "组合触发设置失败。");
            RefreshShortcutToggles();
            return;
        }

        ClearHotkeyError();
        RefreshShortcutToggles();
    }

    private void NormalHotkeyToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton { Tag: string id } toggle)
        {
            return;
        }

        if (!_host.SetNormalHotkeyEnabled(id, toggle.IsChecked == true, out var error))
        {
            ShowHotkeyError(error ?? "快捷键设置失败。");
            RefreshShortcutToggles();
            return;
        }

        ClearHotkeyError();
        RefreshShortcutToggles();
    }

    private void RefreshShortcutToggles()
    {
        var wasLoading = _loading;
        _loading = true;
        ManualHotkeyToggle.IsChecked = FindProfile("manual")?.Enabled ?? true;
        AnswerHotkeyToggle.IsChecked = FindProfile("answer")?.Enabled ?? true;
        TranslateHotkeyToggle.IsChecked = FindProfile("translate")?.Enabled ?? true;
        WatchHotkeyToggle.IsChecked = _host.Settings.WatchHotkeyEnabled;

        foreach (var id in new[] { "manual", "answer", "translate", "watch" })
        {
            var toggle = TripleToggleFor(id);
            if (toggle is not null)
            {
                toggle.IsChecked = _host.FindTripleProfile(id)?.Enabled ?? false;
            }
        }

        _loading = wasLoading;
    }

    private bool TryApplyFillHotkey(string text, out string? error)
    {
        text = text.Trim();
        if (!_host.ValidateFillHotkey(text, out error))
        {
            return false;
        }

        _host.Settings.FillHotkey = text;
        _host.SaveSettings();
        error = null;
        return true;
    }

    private void ApplyFillHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyFillHotkey(FillHotkeyBox.Text, out var error))
        {
            ShowHotkeyError(error ?? "填入快捷键无法设置。");
            return;
        }

        ClearHotkeyError();
        _host.SetStatus("填入快捷键已保存，下次填入流程生效。");
    }

    private sealed record ThemePresetChoice(string Preset, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ImageSendModeChoice(string Mode, string Label)
    {
        public override string ToString() => Label;
    }

}

public sealed record ProviderListItem(string Id, string Name, string Detail)
{
    public override string ToString() => Name;
}
