// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Export;
using AstraSearch.Core.Research;
using AstraSearch.Core.Session;
using AstraSearch.Core.Usage;
using AstraSearch.Desktop.Agents;
using AstraSearch.Desktop.Export;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Desktop.Storage;
using AstraSearch.Windows.Win32;
using Microsoft.Win32;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Compact action strip used when answers are rendered in the selection
/// (overlay/compare). It deliberately contains no answer body; only actions,
/// state and usage telemetry.
/// </summary>
public partial class SelectionToolbarWindow : Window
{
    private static readonly string[] TranslationLanguages =
    {
        "简体中文", "繁體中文", "English", "日本語", "한국어",
        "Français", "Deutsch", "Español", "Русский", "العربية"
    };

    private readonly AppHost _host;
    private PixelRect _selection;
    private int _resultBottom;
    private bool _closing;
    private DateTimeOffset? _lastUsageAt;
    private CancellationTokenSource? _usageAnimation;
    private DispatcherTimer? _todayTimer;
    private bool _usageAnimating;
    private bool _followUpOpen;
    private bool _emptyAskConfirm;
    private bool _askLongPressTriggered;
    private DateTime _askRightDownAt;
    private DateTime? _lastAskRightUpAt;
    private DispatcherTimer? _askRightHoldTimer;
    private Popup? _askUploadPopup;
    private Popup? _morePopup;
    private ContextMenu? _contextMenu;
    private FrameworkElement? _lastMenuTarget;
    private DateTime _lastMenuClosedAt;
    private ExternalAgentDefinition? _summonAgent;
    private bool _agentPopupOpen;
    private bool _agentLaunching;
    private DateTime _todayStarted;
    private decimal _todayFrom;
    private decimal _todayTo;
    private bool _composerSizing;

    public event EventHandler<string>? ActionInvoked;

    public FrameworkElement AskTarget => AskButton;
    public FrameworkElement TranslateTarget => TranslateButton;
    public FrameworkElement CopyTarget => CopyButton;
    public FrameworkElement SaveTarget => SaveButton;
    public FrameworkElement WatchTarget => WatchButton;
    public FrameworkElement MoreTarget => MoreButton;
    public FrameworkElement AgentTarget => AgentButton;
    public FrameworkElement ModelTarget => ModelButton;
    public FrameworkElement StateTarget => StateText;

    public SelectionToolbarWindow(AppHost host)
    {
        InitializeComponent();
        _host = host;
        TokenToastPopup.PlacementTarget = ModelButton;
        ComposerPopup.PlacementTarget = this;
        ComposerPopup.Closed += (_, _) =>
        {
            _followUpOpen = false;
            FollowUpBox.Text = string.Empty;
        };
        AskButton.MouseMove += (_, _) =>
        {
            if (_askRightHoldTimer is not null && Mouse.RightButton != MouseButtonState.Pressed)
            {
                StopAskRightHold();
            }
        };
        AskButton.MouseLeave += (_, _) => StopAskRightHold();
        ToolbarRoot.PreviewMouseDown += (_, e) =>
        {
            // Clicking another toolbar control should dismiss a pinned model
            // flyout, but clicks inside the popup itself are not routed here.
            if (ModelButton.Tag is Popup popup && popup.IsOpen && !ModelButton.IsMouseOver)
            {
                popup.IsOpen = false;
                ModelButton.Tag = null;
            }

            if (_agentPopupOpen &&
                e.OriginalSource is DependencyObject source &&
                !ReferenceEquals(source, AgentButton) &&
                !AgentButton.IsAncestorOf(source))
            {
                HideAgentComposer();
            }
        };
        ToolbarRoot.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            // A mouse click leaves WPF keyboard focus on the clicked button,
            // which makes the base button template draw its focus border. Keep
            // keyboard focus for Tab navigation, but release it after a mouse
            // click so the strip does not show a persistent white box.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (Keyboard.FocusedElement is Button focused && ToolbarRoot.IsAncestorOf(focused))
                {
                    Keyboard.ClearFocus();
                }
            }), DispatcherPriority.Background);
        };
        _lastUsageAt = _host.Usage.Entries.LastOrDefault()?.At;
        FollowUpBox.TextChanged += (_, _) => FollowUpPlaceholder_Update();
        AgentPromptBox.TextChanged += (_, _) => AgentPromptPlaceholder_Update();
        AttachComposerAutoSize(FollowUpBox);
        AttachComposerAutoSize(AgentPromptBox);
        ToolbarRoot.SizeChanged += (_, _) => UpdateComposerWidths();
        UpdateComposerWidths();
        PreviewTextInput += AgentPreviewTextInput;
        PreviewKeyDown += AgentPreviewKeyDown;
        AgentComposerPopup.Closed += (_, _) =>
        {
            _agentPopupOpen = false;
            AgentPromptBox.Text = string.Empty;
        };
        _summonAgent = ResolveSummonAgent();
        UpdateAgentButton();
        _host.Changed += OnHostChanged;
        _host.Usage.Changed += OnUsageChanged;
        Closed += (_, _) =>
        {
            _host.Changed -= OnHostChanged;
            _host.Usage.Changed -= OnUsageChanged;
            StopUsageAnimation();
            StopAskRightHold();
            _askUploadPopup?.IsOpen = false;
            AgentComposerPopup.IsOpen = false;
        };
        UpdateTodayText(_host.GetTodayUsageSummary().Cost ?? 0);
        ApplyToolbarPreferences();
    }

    public void ShowFor(PixelRect selection)
    {
        _selection = selection;
        _resultBottom = 0;
        _emptyAskConfirm = false;
        HideFollowUpComposer(updatePosition: false);
        WindowPlacement.FitInsideWorkArea(this, MonitorService.FromPoint(selection.Left, selection.Top), 600, 48);
        if (!IsVisible)
        {
            UpdateTodayText(_host.GetTodayUsageSummary().Cost ?? 0);
        }

        Refresh();
        var appearing = !IsVisible;
        if (appearing)
        {
            ToolbarRoot.Opacity = 0;
            Show();
        }

        UpdateLayout();
        if (appearing)
        {
            UiMotion.Enter(ToolbarRoot, 4, 160);
        }
        PositionBelowSelection();
        Activate();
    }

    public void UpdateSelection(PixelRect selection, int resultBottom = 0)
    {
        _selection = selection;
        _resultBottom = resultBottom;
        PositionBelowSelection();
    }

    public void Refresh()
    {
        var session = _host.Session;
        var hasText = session is not null && !string.IsNullOrWhiteSpace(session.Text);
        if (hasText && _emptyAskConfirm)
        {
            _emptyAskConfirm = false;
        }

        var generating = session?.AnswerState == AnswerState.Generating;
        var canFollowUp = session is { Action: SelectionAction.Answer, AnswerState: AnswerState.Complete } &&
                          session.Result is { IsEmpty: false };
        var webSearchEnabled = _host.Settings.WebSearchEnabled;
        var searchMode = canFollowUp == false && IsSearchMode(session);
        AskButton.Content = generating ? "生成中…" : _emptyAskConfirm ? "确认" : canFollowUp ? "追问" : searchMode ? "搜索" : "解答";
        AskButton.ToolTip = !webSearchEnabled
            ? "联网搜索已关闭；左键直接解答，可在设置 → 识别与隐私中开启"
            : searchMode
                ? "当前选区没有题目：左键联网检索并解释；长按右键两秒可输入问题"
                : _host.Settings.ImageSendMode switch
                {
                    "always" => "左键解答（会随请求上传框选图片）；长按右键两秒可输入问题",
                    "ask" => "左键解答（每次发送前询问是否上传框选图片）；长按右键两秒可输入问题",
                    _ => "左键解答（只发送识别文字）；长按右键两秒可输入问题"
                };
        AskButton.IsEnabled = session is not null && !generating;
        SearchButton.Visibility = webSearchEnabled && !searchMode ? Visibility.Visible : Visibility.Collapsed;
        SearchButton.IsEnabled = webSearchEnabled && session is not null && !generating && (hasText || session.Image is not null);
        TranslateButton.IsEnabled = hasText && !generating;
        CopyButton.IsEnabled = session is not null && (hasText || session.Image is not null);
        SaveButton.IsEnabled = session is not null;
        WatchButton.IsEnabled = session is not null;
        MoreButton.IsEnabled = session is not null;
        TranslateButton.ToolTip = "左键翻译为 " + CurrentLanguageDisplay() + "；右键选择目标语言";
        var canToggleTranslation = _host.Selection.CanToggleTranslation;
        SourceToggleButton.Visibility = canToggleTranslation ? Visibility.Visible : Visibility.Collapsed;
        SourceToggleButton.Content = _host.Selection.TranslationHidden ? "译文" : "原文";
        SourceToggleButton.IsEnabled = canToggleTranslation;
        StateText.Text = ShortStatus(_host.StatusText);
        StateText.ToolTip = _host.StatusText;
        TodayPanel.ToolTip = "按 models.dev 联网价格目录与实时汇率估算；实际账单以厂商为准。";
        UpdateModelButton();
        if (!_usageAnimating && _todayTimer is null)
        {
            UpdateTodayText(_host.GetTodayUsageSummary().Cost ?? 0);
        }

        ApplyToolbarPreferences();

        // Content changes (source toggle, model name, status) can change the
        // strip width after the initial placement. Re-run the anchored layout
        // while it is visible so the left/right decision stays correct.
        if (IsVisible)
        {
            UpdateLayout();
            PositionBelowSelection();
        }
    }

    private void ApplyToolbarPreferences()
    {
        var enabled = _host.Settings.ShowToolbarToolTips;
        ToolTipService.SetIsEnabled(this, enabled);
        if (ToolbarRoot is not null)
        {
            ToolTipService.SetIsEnabled(ToolbarRoot, enabled);
            ApplyToolTipEnabled(ToolbarRoot, enabled);
        }
    }

    private static void ApplyToolTipEnabled(DependencyObject root, bool enabled)
    {
        if (root is FrameworkElement element)
        {
            ToolTipService.SetIsEnabled(element, enabled);
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            ApplyToolTipEnabled(VisualTreeHelper.GetChild(root, index), enabled);
        }
    }

    private void UpdateModelButton()
    {
        var model = _host.ActiveModel;
        if (model.Length > 24)
        {
            model = model[..24] + "…";
        }

        ModelButton.Content = model;
        ModelButton.ToolTip = _host.ActiveModelSummary;
        ModelButton.MaxWidth = 180;
    }

    private ExternalAgentDefinition? ResolveSummonAgent()
    {
        // Do not auto-select the first installed agent. The toolbar must show
        // the neutral "Agent" label until the user explicitly chooses an agent
        // from the right-click menu; otherwise a machine with Hermes installed
        // looks connected before the user has selected or connected anything.
        var selected = ExternalAgentCatalog.Find(_host.Settings.SummonAgentKey);
        if (selected is null)
        {
            return null;
        }

        return ExternalAgentCatalog.Installed().Any(item =>
            string.Equals(item.Key, selected.Key, StringComparison.OrdinalIgnoreCase))
            ? selected
            : null;
    }

    private void UpdateAgentButton()
    {
        AgentButton.Content = _summonAgent is null ? "Agent" : "Agent · " + _summonAgent.Name;
        AgentButton.ToolTip = _summonAgent is null
            ? "先选择一个已安装的 Agent；左键选择，右键也可切换"
            : $"左键召唤 {_summonAgent.Name}；右键选择其他已安装 Agent";
        AgentButton.Opacity = _summonAgent is null ? 0.82 : 1.0;
    }

    private void Agent_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "agent");
        if (_agentPopupOpen)
        {
            HideAgentComposer();
            return;
        }

        if (_summonAgent is null)
        {
            ShowAgentSelectionMenu();
            return;
        }

        ShowAgentComposer();
    }

    private void Agent_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_agentPopupOpen)
        {
            HideAgentComposer();
            return;
        }

        ShowAgentSelectionMenu();
    }

    private void ShowAgentSelectionMenu()
    {
        var installed = ExternalAgentCatalog.Installed();
        var menu = BuildMenu(AgentButton);
        menu.Items.Add(new MenuItem
        {
            Header = _summonAgent is null ? "先选择一个 Agent" : "切换 Agent",
            IsEnabled = false,
            Foreground = (Brush)FindResource("MutedBrush"),
            Background = (Brush)FindResource("SurfaceBrush"),
            Padding = new Thickness(10, 6, 18, 6)
        });
        if (installed.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = "未检测到已安装的可召唤 Agent",
                IsEnabled = false,
                Foreground = (Brush)FindResource("MutedBrush"),
                Background = (Brush)FindResource("SurfaceBrush"),
                Padding = new Thickness(10, 6, 18, 6)
            });
        }
        else
        {
            foreach (var agent in installed)
            {
                var item = new MenuItem
                {
                    Header = agent.SupportsAutoInput ? agent.Name : agent.Name + "（仅打开）",
                    IsCheckable = true,
                    IsChecked = _summonAgent is not null &&
                        string.Equals(_summonAgent.Key, agent.Key, StringComparison.OrdinalIgnoreCase),
                    Foreground = (Brush)FindResource("TextBrush"),
                    Background = (Brush)FindResource("SurfaceBrush"),
                    Padding = new Thickness(10, 6, 18, 6)
                };
                item.Click += (_, _) =>
                {
                    _summonAgent = agent;
                    _host.Settings.SummonAgentKey = agent.Key;
                    _host.SaveSettings();
                    UpdateAgentButton();
                    _host.SetStatus($"Agent 已选择：{agent.Name}");
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "打开外部 Agent 设置", () => _host.ShowPage("settings"));
        ToggleToolbarMenu(menu, AgentButton);
    }

    private void ShowAgentComposer()
    {
        var agent = _summonAgent ?? ResolveSummonAgent();
        if (agent is null)
        {
            _host.SetStatus("没有检测到可召唤的外部 Agent，请先在设置中安装或启用一个。", true);
            return;
        }

        CloseToolbarMenu();
        _morePopup?.IsOpen = false;
        HideFollowUpComposer();
        _summonAgent = agent;
        UpdateAgentButton();
        AgentPromptPlaceholder.Text = $"让 {agent.Name} 做什么…";
        AgentPromptBox.Text = string.Empty;
        _agentPopupOpen = true;
        UpdateComposerWidths();
        // Keep the composer inside the toolbar's own width. Anchoring it to
        // the Agent button makes a long input extend past the right edge of
        // the strip even when its width is capped.
        AgentComposerPopup.PlacementTarget = ToolbarRoot;
        AgentComposerPopup.IsOpen = true;
        PopupPlacementHelper.Clamp(AgentComposerPopup, ToolbarRoot);
        FocusAgentPrompt();
    }

    private void AttachComposerAutoSize(TextBox box)
    {
        box.TextChanged += (_, _) => ResizeComposer(box);
        box.SizeChanged += (_, _) => ResizeComposer(box);
        box.Loaded += (_, _) => ResizeComposer(box);
    }

    /// <summary>
    /// Keep the popup composers within the toolbar width and let them grow
    /// vertically as the wrapped text needs more lines. Width is capped in
    /// UpdateComposerWidths; this method only animates the measured height,
    /// clamped to 32–160 DIP so a long prompt never covers the desktop.
    /// </summary>
    private void ResizeComposer(TextBox box)
    {
        if (_composerSizing || !box.IsLoaded || box.ActualWidth <= 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(box);
        var typeface = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
        var text = string.IsNullOrEmpty(box.Text) ? " " : box.Text;
        var horizontalChrome = box.Padding.Left + box.Padding.Right
            + box.BorderThickness.Left + box.BorderThickness.Right;
        var availableWidth = Math.Max(20, box.ActualWidth - horizontalChrome - 2);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            box.FontSize,
            Brushes.Black,
            dpi.PixelsPerDip)
        {
            MaxTextWidth = availableWidth
        };

        var verticalChrome = box.Padding.Top + box.Padding.Bottom
            + box.BorderThickness.Top + box.BorderThickness.Bottom + 2;
        var min = double.IsNaN(box.MinHeight) ? 32 : box.MinHeight;
        var max = double.IsNaN(box.MaxHeight) ? 160 : box.MaxHeight;
        var target = Math.Clamp(formatted.Height + verticalChrome, min, max);

        _composerSizing = true;
        try
        {
            if (Math.Abs(box.Height - target) > 0.5)
            {
                box.Height = target;
            }
        }
        finally
        {
            _composerSizing = false;
        }
    }

    private void UpdateComposerWidths()
    {
        if (ToolbarRoot.ActualWidth <= 0)
        {
            return;
        }

        // The popup border is inset from the toolbar edge by 8 DIP; use the
        // remaining width as the hard ceiling so the composer never draws a
        // wider strip than the function bar itself.
        var available = Math.Max(0, ToolbarRoot.ActualWidth - 16);
        FollowUpComposerCard.Width = Math.Min(620, available);
        AgentComposerCard.Width = Math.Min(680, available);
    }

    private void FocusAgentPrompt()
    {
        // A Popup is a separate HWND. Focusing its TextBox before the popup
        // content has finished loading leaves keyboard input on the toolbar
        // window, so retry once after the visual tree is ready.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_agentPopupOpen || !AgentComposerPopup.IsOpen)
            {
                return;
            }

            AgentPromptBox.Focus();
            Keyboard.Focus(AgentPromptBox);
            AgentPromptBox.CaretIndex = AgentPromptBox.Text.Length;
            ActivatePopupInput();
        }), DispatcherPriority.Loaded);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_agentPopupOpen || !AgentComposerPopup.IsOpen)
            {
                return;
            }

            AgentPromptBox.Focus();
            Keyboard.Focus(AgentPromptBox);
            AgentPromptBox.CaretIndex = AgentPromptBox.Text.Length;
            ActivatePopupInput();
        }), DispatcherPriority.ApplicationIdle);
    }

    private void ActivatePopupInput()
    {
        try
        {
            if (PresentationSource.FromVisual(AgentPromptBox) is HwndSource source &&
                source.Handle != IntPtr.Zero)
            {
                SetForegroundWindow(source.Handle);
                SetFocus(source.Handle);
            }
        }
        catch
        {
            // WPF still keeps logical focus if the OS refuses activation.
        }
    }

    private void HideAgentComposer()
    {
        _agentPopupOpen = false;
        AgentComposerPopup.IsOpen = false;
    }

    private void AgentPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!_agentPopupOpen || AgentPromptBox.IsKeyboardFocusWithin || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        // A WPF Popup owns a separate HWND; when the toolbar window still owns
        // keyboard focus, character events arrive here instead of the popup's
        // TextBox. Forward them so the promised auto-focused input works even
        // before the popup window is activated.
        var start = AgentPromptBox.SelectionStart;
        var length = AgentPromptBox.SelectionLength;
        var text = AgentPromptBox.Text;
        AgentPromptBox.Text = text.Remove(start, length).Insert(start, e.Text);
        AgentPromptBox.CaretIndex = start + e.Text.Length;
        e.Handled = true;
    }

    private void AgentPreviewKeyDown(object sender, KeyEventArgs e)
    {

        if (!_agentPopupOpen || AgentPromptBox.IsKeyboardFocusWithin)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            HideAgentComposer();
            e.Handled = true;
            return;
        }

        var enter = e.Key == Key.Enter ||
                    (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter);
        if (enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendAgentTaskAsync();
            return;
        }

        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (control && e.Key == Key.V)
        {
            try
            {
                var paste = Clipboard.GetText();
                if (!string.IsNullOrEmpty(paste))
                {
                    var start = AgentPromptBox.SelectionStart;
                    var length = AgentPromptBox.SelectionLength;
                    var text = AgentPromptBox.Text;
                    AgentPromptBox.Text = text.Remove(start, length).Insert(start, paste);
                    AgentPromptBox.CaretIndex = start + paste.Length;
                }
            }
            catch
            {
                // Clipboard can be briefly locked by another process.
            }

            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.A)
        {
            AgentPromptBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Back)
        {
            var start = AgentPromptBox.SelectionStart;
            var length = AgentPromptBox.SelectionLength;
            if (length > 0)
            {
                AgentPromptBox.Text = AgentPromptBox.Text.Remove(start, length);
                AgentPromptBox.CaretIndex = start;
            }
            else if (start > 0)
            {
                AgentPromptBox.Text = AgentPromptBox.Text.Remove(start - 1, 1);
                AgentPromptBox.CaretIndex = start - 1;
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete)
        {
            var start = AgentPromptBox.SelectionStart;
            var length = AgentPromptBox.SelectionLength;
            if (length > 0)
            {
                AgentPromptBox.Text = AgentPromptBox.Text.Remove(start, length);
                AgentPromptBox.CaretIndex = start;
            }
            else if (start < AgentPromptBox.Text.Length)
            {
                AgentPromptBox.Text = AgentPromptBox.Text.Remove(start, 1);
                AgentPromptBox.CaretIndex = start;
            }

            e.Handled = true;
        }
    }

    private void AgentPromptPlaceholder_Update()
    {
        if (AgentPromptPlaceholder is null)
        {
            return;
        }

        AgentPromptPlaceholder.Visibility = string.IsNullOrEmpty(AgentPromptBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void AgentPromptBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideAgentComposer();
            e.Handled = true;
        }
        else if ((e.Key == Key.Enter ||
                  (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter)) &&
                 !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendAgentTaskAsync();
        }
    }

    private void AgentSend_Click(object sender, RoutedEventArgs e) => _ = SendAgentTaskAsync();

    private void AgentCancel_Click(object sender, RoutedEventArgs e) => HideAgentComposer();

    private async Task SendAgentTaskAsync()
    {
        if (_agentLaunching)
        {
            return;
        }

        var task = AgentPromptBox.Text.Trim();
        if (task.Length == 0)
        {
            AgentPromptBox.Focus();
            return;
        }

        var agent = _summonAgent ?? ResolveSummonAgent();
        if (agent is null)
        {
            _host.SetStatus("没有可用的外部 Agent。", true);
            return;
        }

        _agentLaunching = true;
        AgentSendButton.IsEnabled = false;
        AgentSendButton.Content = "召唤中…";
        try
        {
            var contextImage = SaveAgentContextImage();
            var result = await ExternalAgentLauncher.LaunchAsync(
                agent, task, _host.Session, contextImage, CancellationToken.None);
            if (!result.AutoSent && !string.IsNullOrWhiteSpace(result.Prompt))
            {
                try
                {
                    await _host.Clipboard.SetTextAsync(result.Prompt);
                }
                catch
                {
                    // The status below still tells the user the prompt is ready.
                }
            }

            HideAgentComposer();
            _host.SetStatus(result.Message, !result.Ok);
        }
        finally
        {
            _agentLaunching = false;
            AgentSendButton.IsEnabled = true;
            AgentSendButton.Content = "发送";
        }
    }

    private string? SaveAgentContextImage()
    {
        var session = _host.Session;
        var bitmap = _host.Selection.GetExportImage(SelectionExportImageKind.Current, out _);
        if (bitmap is null)
        {
            return null;
        }

        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AstraSearch",
                "agent-context");
            Directory.CreateDirectory(directory);
            foreach (var old in Directory.EnumerateFiles(directory, "selection-*.png"))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromDays(7))
                    {
                        File.Delete(old);
                    }
                }
                catch
                {
                    // A previously summoned agent may still hold the image.
                }
            }

            var path = Path.Combine(directory, $"selection-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            SelectionExportService.SaveImage(bitmap, path);
            return path;
        }
        catch
        {
            return null;
        }
    }

    private void Model_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "model");
        CloseToolbarMenu();
        CloseMoreFlyout();
        ModelSwitcherPopup.Show(ModelButton, _host, () =>
        {
            UpdateModelButton();
            Refresh();
        });
    }

    private string CurrentLanguageDisplay()
    {
        var target = _host.Session?.TargetLanguage;
        if (string.IsNullOrWhiteSpace(target))
        {
            target = _host.Settings.AutoTranslateTarget;
        }

        return DisplayLanguage(target);
    }

    private static string DisplayLanguage(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) ||
            target.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return "跟随设置";
        }

        var value = target.ToLowerInvariant();
        if (value.Contains("english") || value.Contains("英文")) return "English";
        if (value.Contains("日本") || value.Contains("日语")) return "日本語";
        if (value.Contains("한국") || value.Contains("韩语")) return "한국어";
        if (value.Contains("繁体") || value.Contains("traditional")) return "繁體中文";
        if (value.Contains("简体") || value.Contains("中文") || value.Contains("chinese")) return "简体中文";
        if (value.Contains("fran")) return "Français";
        if (value.Contains("deutsch") || value.Contains("german")) return "Deutsch";
        if (value.Contains("espa")) return "Español";
        if (value.Contains("рус")) return "Русский";
        if (value.Contains("arab") || value.Contains("阿拉伯")) return "العربية";
        return target;
    }

    private void UpdateTodayText(decimal value)
    {
        TodayText.Text = _host.FormatMoney(value);
    }

    private void OnUsageChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnUsageChanged(sender, e)));
            return;
        }

        if (_closing)
        {
            return;
        }

        var entries = _host.Usage.Entries;
        var latest = entries.LastOrDefault();
        var today = _host.GetTodayUsageSummary();
        if (latest is null)
        {
            _lastUsageAt = null;
            _todayTimer?.Stop();
            _todayTimer = null;
            UpdateTodayText(0);
            if (TokenToastPopup is not null)
            {
                TokenToastPopup.IsOpen = false;
            }

            return;
        }

        if (_lastUsageAt is { } previous && latest.At <= previous)
        {
            if (!_usageAnimating && _todayTimer is null)
            {
                UpdateTodayText(today.Cost ?? 0);
            }

            return;
        }

        _lastUsageAt = latest.At;
        var entryCost = _host.EstimateCost(latest);
        var newCost = today.Cost ?? 0;
        var oldCost = entryCost is { } cost ? Math.Max(0, newCost - cost) : newCost;
        StartUsageAnimation(latest, entryCost, oldCost, newCost);
    }

    private void StartUsageAnimation(UsageEntry entry, decimal? entryCost, decimal oldCost, decimal newCost)
    {
        StopUsageAnimation();
        _usageAnimation = new CancellationTokenSource();
        _usageAnimating = true;
        _ = RunUsageAnimationAsync(entry, entryCost, oldCost, newCost, _usageAnimation.Token);
    }

    private async Task RunUsageAnimationAsync(
        UsageEntry entry,
        decimal? entryCost,
        decimal oldCost,
        decimal newCost,
        CancellationToken cancellationToken)
    {
        try
        {
            TokenToastPopup.IsOpen = true;
            UsageToast.Text = $"≈ {entry.TotalTokens:N0} tok";
            UsageToast.Visibility = Visibility.Visible;
            UsageToast.Opacity = 1;
            UsageToastTransform.Y = 0;
            UpdateTodayText(oldCost);

            await Task.Delay(900, cancellationToken);

            UsageToast.Text = entryCost is { } cost
                ? "-" + _host.FormatMoney(cost)
                : "-未定价";
            var duration = TimeSpan.FromMilliseconds(500);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
            UsageToast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration)
            {
                EasingFunction = ease
            });
            UsageToastTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -4, duration)
            {
                EasingFunction = ease
            });
            AnimateToday(oldCost, newCost);

            await Task.Delay(520, cancellationToken);
            UsageToast.Visibility = Visibility.Collapsed;
            UsageToast.Opacity = 0;
            UsageToastTransform.Y = 0;
            TokenToastPopup.IsOpen = false;
            _usageAnimating = false;
        }
        catch (OperationCanceledException)
        {
            // A newer request replaced this transient.
        }
    }

    private void AnimateToday(decimal from, decimal to)
    {
        _todayTimer?.Stop();
        _todayFrom = from;
        _todayTo = to;
        _todayStarted = DateTime.UtcNow;
        _todayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
        _todayTimer.Tick += TodayTimer_Tick;
        _todayTimer.Start();
    }

    private void TodayTimer_Tick(object? sender, EventArgs e)
    {
        var progress = Math.Clamp((DateTime.UtcNow - _todayStarted).TotalMilliseconds / 560.0, 0, 1);
        var eased = 1 - Math.Pow(1 - progress, 2);
        var value = _todayFrom + (_todayTo - _todayFrom) * (decimal)eased;
        UpdateTodayText(value);
        if (progress >= 1)
        {
            _todayTimer?.Stop();
            _todayTimer = null;
            UpdateTodayText(_todayTo);
            UsageToast.Visibility = Visibility.Collapsed;
        }
    }

    private void StopUsageAnimation()
    {
        _usageAnimation?.Cancel();
        _usageAnimation?.Dispose();
        _usageAnimation = null;
        _usageAnimating = false;
        _todayTimer?.Stop();
        _todayTimer = null;
        if (UsageToast is not null)
        {
            UsageToast.BeginAnimation(OpacityProperty, null);
            UsageToastTransform.BeginAnimation(TranslateTransform.YProperty, null);
            UsageToast.Visibility = Visibility.Collapsed;
            UsageToast.Opacity = 0;
            UsageToastTransform.Y = 0;
        }

        if (TokenToastPopup is not null)
        {
            TokenToastPopup.IsOpen = false;
        }
    }

    private static string ShortStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "就绪";
        }

        if (status.Contains("已完成", StringComparison.Ordinal))
        {
            return "已完成";
        }

        if (status.StartsWith("正在请求", StringComparison.Ordinal))
        {
            return "请求中…";
        }

        if (status.StartsWith("正在识别", StringComparison.Ordinal))
        {
            return "识别中…";
        }

        if (status.Contains("已识别", StringComparison.Ordinal))
        {
            return "识别完成";
        }

        if (status.StartsWith("未识别到可读文字", StringComparison.Ordinal))
        {
            return "未识别到文字，可重框";
        }

        if (status.StartsWith("未识别内容", StringComparison.Ordinal))
        {
            return "未识别到文字";
        }

        if (status.Contains("翻译", StringComparison.Ordinal) && status.Contains("完成", StringComparison.Ordinal))
        {
            return "翻译完成";
        }

        return status.Length <= 18 ? status : status[..17] + "…";
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (!_closing && IsVisible)
        {
            Refresh();
        }
    }

    private bool IsSearchMode(SelectionSession? session)
    {
        if (session is null ||
            session.AnswerState == AnswerState.Generating ||
            _emptyAskConfirm ||
            !_host.Settings.WebSearchEnabled)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(session.Text))
        {
            return QuestionDetector.ShouldSearch(session.Text, hasImage: false);
        }

        var canSearchImage = _host.Image is { IsEmpty: false } &&
                              !string.Equals(_host.Settings.ImageSendMode, "off", StringComparison.OrdinalIgnoreCase);
        return QuestionDetector.ShouldSearch(null, canSearchImage);
    }

    private void Ask_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "ask");
        var session = _host.Session;
        if (session is null || session.AnswerState == AnswerState.Generating)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(session.Text))
        {
            _emptyAskConfirm = false;
            if (session is { Action: SelectionAction.Answer, AnswerState: AnswerState.Complete } &&
                session.Result is { IsEmpty: false })
            {
                ShowFollowUpComposer();
                return;
            }

            if (IsSearchMode(session))
            {
                _ = _host.Answer.SearchAsync(BuildAskImage(), auto: false);
                return;
            }

            _ = _host.Answer.AskAsync(null, BuildAskImage(), auto: false);
            return;
        }

        if (IsSearchMode(session))
        {
            _ = _host.Answer.SearchAsync(BuildAskImage(), auto: false);
            return;
        }

        if (!_emptyAskConfirm)
        {
            _emptyAskConfirm = true;
            _host.SetStatus("未识别内容，是否上传图片解答？");
            Refresh();
            return;
        }

        _emptyAskConfirm = false;
        _ = _host.Answer.AskAsync(null, BuildAskImage(force: true), auto: false);
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "search");
        var session = _host.Session;
        if (session is null || session.AnswerState == AnswerState.Generating)
        {
            return;
        }

        _ = _host.Answer.SearchAsync(BuildAskImage(), auto: false);
    }

    private ImageAttachment? BuildAskImage(bool force = false)
    {
        if (_host.Image is null ||
            string.Equals(_host.Settings.ImageSendMode, "off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return ImageAttachmentFactory.FromCaptured(_host.Image);
    }

    private void Ask_RightDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        e.Handled = true;
        StopAskRightHold();
        _askLongPressTriggered = false;
        _askRightDownAt = DateTime.UtcNow;
        _askRightHoldTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _askRightHoldTimer.Tick += AskRightHoldTimer_Tick;
        _askRightHoldTimer.Start();
    }

    private void Ask_RightUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        e.Handled = true;
        StopAskRightHold();
        if (_askUploadPopup?.IsOpen == true)
        {
            _askUploadPopup.IsOpen = false;
            _lastAskRightUpAt = null;
            return;
        }

        if (_askLongPressTriggered)
        {
            _askLongPressTriggered = false;
            return;
        }

        var now = DateTime.UtcNow;
        if (_lastAskRightUpAt is { } previous &&
            (now - previous).TotalMilliseconds <= System.Windows.Forms.SystemInformation.DoubleClickTime)
        {
            _lastAskRightUpAt = null;
            ShowAskMenu();
            return;
        }

        _lastAskRightUpAt = now;
    }

    private void AskRightHoldTimer_Tick(object? sender, EventArgs e)
    {
        StopAskRightHold();
        if (_askRightDownAt == default)
        {
            return;
        }

        // A button's right-down event can arrive while the pointer is already
        // over the strip. Only fire the composer while the right button is
        // actually held on the answer button, never on hover.
        if (Mouse.RightButton != MouseButtonState.Pressed || !AskButton.IsMouseOver)
        {
            _askRightDownAt = default;
            return;
        }

        _askLongPressTriggered = true;
        ShowQuestionComposer();
    }

    private void StopAskRightHold()
    {
        if (_askRightHoldTimer is not null)
        {
            _askRightHoldTimer.Stop();
            _askRightHoldTimer.Tick -= AskRightHoldTimer_Tick;
            _askRightHoldTimer = null;
        }
    }


    private void ShowAskMenu()
    {
        var surface = (Brush)FindResource("PanelSurfaceBrush");
        var stroke = (Brush)FindResource("StrokeBrush");
        var text = (Brush)FindResource("TextBrush");
        var accent = (Brush)FindResource("AccentBrush");
        var accentInk = (Brush)FindResource("AccentInkBrush");

        var uploadEnabled = !string.Equals(_host.Settings.ImageSendMode, "off", StringComparison.OrdinalIgnoreCase);
        var row = new Grid { Margin = new Thickness(10, 8, 10, 8), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var box = new Border
        {
            Width = 14,
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = uploadEnabled ? accent : stroke,
            BorderThickness = new Thickness(1),
            Background = uploadEnabled ? accent : Brushes.Transparent
        };
        var check = new TextBlock
        {
            Text = "✓",
            FontSize = 10,
            Foreground = accentInk,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = uploadEnabled ? Visibility.Visible : Visibility.Collapsed
        };
        box.Child = check;
        row.Children.Add(box);
        var label = new TextBlock
        {
            Text = "随解答上传框选图片",
            FontSize = 12,
            Foreground = text,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0)
        };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);

        var card = new Border
        {
            Width = 196,
            Background = surface,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2),
            Child = row,
            Opacity = 0
        };
        var popup = new Popup
        {
            PlacementTarget = AskButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            Child = card
        };
        popup.Opened += (_, _) => UiMotion.PopIn(card, 3, 130);
        row.MouseLeftButtonUp += (_, _) =>
        {
            var next = uploadEnabled ? "off" : "ask";
            _host.Settings.ImageSendMode = next;
            _host.Settings.AskUploadImage = next != "off";
            _host.Settings.SendSelectionImage = next == "always";
            _host.SaveSettings();
            _host.SetStatus(next == "off"
                ? "解答只发送识别文字，不上传框选图片。"
                : "图片每次发送前询问；可在设置中改为总是上传。");
            Refresh();
        };
        popup.Closed += (_, _) =>
        {
            AskButton.Tag = null;
            if (ReferenceEquals(_askUploadPopup, popup))
            {
                _askUploadPopup = null;
            }
        };
        _askUploadPopup?.IsOpen = false;
        _askUploadPopup = popup;
        AskButton.Tag = popup;
        popup.IsOpen = true;
        PopupPlacementHelper.Clamp(popup, AskButton);
    }

    private void Translate_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenLanguageMenu();
    }

    private void OpenLanguageMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = TranslateButton,
            Placement = PlacementMode.Bottom,
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1)
        };
        PopupPlacementHelper.PlaceContextMenu(menu, TranslateButton);
        var current = _host.Session?.TargetLanguage;
        var follow = new MenuItem
        {
            Header = "跟随设置",
            IsChecked = string.IsNullOrWhiteSpace(current),
            Foreground = (Brush)FindResource("TextBrush"),
            Background = (Brush)FindResource("SurfaceBrush"),
            Padding = new Thickness(10, 6, 18, 6)
        };
        follow.Click += (_, _) =>
        {
            if (_host.Session is { } session)
            {
                session.TargetLanguage = string.Empty;
            }

            _host.SetStatus("翻译目标：跟随设置");
            Refresh();
        };
        menu.Items.Add(follow);
        menu.Items.Add(new Separator());
        foreach (var language in TranslationLanguages)
        {
            var item = new MenuItem
            {
                Header = language,
                IsChecked = string.Equals(CurrentLanguageDisplay(), language, StringComparison.OrdinalIgnoreCase),
                Foreground = (Brush)FindResource("TextBrush"),
                Background = (Brush)FindResource("SurfaceBrush"),
                Padding = new Thickness(10, 6, 18, 6)
            };
            item.Click += (_, _) =>
            {
                if (_host.Session is { } session)
                {
                    session.TargetLanguage = language;
                }

                _host.SetStatus("翻译目标：" + language);
                Refresh();
            };
            menu.Items.Add(item);
        }

        ToggleToolbarMenu(menu, TranslateButton);
    }

    private void SourceToggle_Click(object sender, RoutedEventArgs e)
    {
        _host.Selection.ToggleTranslationSource();
        Refresh();
    }

    private void Translate_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "translate");
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var target = string.IsNullOrWhiteSpace(session.TargetLanguage)
            ? _host.Settings.AutoTranslateTarget
            : session.TargetLanguage;
        _ = _host.Answer.TranslateAsync(target, null, auto: false);
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "copy");
        var session = _host.Session;
        if (session is null || string.IsNullOrWhiteSpace(session.Text))
        {
            return;
        }

        if (CopyPickerPopup.HasChoices(session))
        {
            CopyPickerPopup.Create(_host, CopyButton, session).Show();
            return;
        }

        try
        {
            await _host.Clipboard.SetTextAsync(session.Text);
            _host.SetStatus("原文已复制。");
        }
        catch
        {
            _host.SetStatus("剪贴板暂时不可用。", true);
        }
    }

    private void Copy_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var menu = BuildMenu(CopyButton);
        var text = new MenuItem { Header = "选取文字" };
        text.Click += (_, _) =>
        {
            if (CopyPickerPopup.HasChoices(session))
            {
                CopyPickerPopup.Create(_host, CopyButton, session).Show();
            }
            else
            {
                _ = CopyTextAsync(session);
            }
        };
        menu.Items.Add(text);

        // Keep "复制图片" a direct action. With a submenu WPF opens the
        // child menu on click and never runs a parent action, so the previous
        // implementation left the old clipboard contents (often an MCP JSON
        // snippet) in place. The variants stay as separate direct actions.
        menu.Items.Add(MakeAction("复制图片（当前视图）", () => CopyImage(SelectionExportImageKind.Current)));
        menu.Items.Add(MakeAction("复制原图", () => CopyImage(SelectionExportImageKind.Original)));
        menu.Items.Add(MakeAction("复制答案", () => CopyImage(SelectionExportImageKind.Answer)));
        ToggleToolbarMenu(menu, CopyButton);
    }

    private async Task CopyTextAsync(SelectionSession session)
    {
        try
        {
            await _host.Clipboard.SetTextAsync(session.Text);
            _host.SetStatus("原文已复制。");
        }
        catch
        {
            _host.SetStatus("剪贴板暂时不可用。", true);
        }
    }

    private void CopyImage(SelectionExportImageKind kind)
    {
        try
        {
            var bitmap = _host.Selection.GetExportImage(kind, out var error);
            if (bitmap is null)
            {
                _host.SetStatus(error ?? "没有可复制的图片。", true);
                return;
            }

            // SetImage can throw when another process briefly owns the
            // clipboard. Retry once, then verify the image really landed so a
            // stale text payload cannot masquerade as a successful copy.
            var copied = false;
            for (var attempt = 0; attempt < 2 && !copied; attempt++)
            {
                try
                {
                    System.Windows.Clipboard.SetImage(bitmap);
                    copied = System.Windows.Clipboard.ContainsImage();
                }
                catch when (attempt == 0)
                {
                    System.Threading.Thread.Sleep(40);
                }
            }

            if (!copied)
            {
                var data = new DataObject();
                data.SetImage(bitmap);
                System.Windows.Clipboard.SetDataObject(data, true);
                copied = System.Windows.Clipboard.ContainsImage();
            }

            if (!copied)
            {
                _host.SetStatus("复制图片失败：剪贴板未接受图片。", true);
                return;
            }

            _host.SetStatus(kind switch
            {
                SelectionExportImageKind.Original => "已复制选区原图。",
                SelectionExportImageKind.Answer => "已复制答案图片。",
                _ => "已复制当前选区图片。"
            });
        }
        catch (Exception ex)
        {
            _host.SetStatus("复制图片失败：" + ex.Message, true);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "save");
        OpenImageEditor(SelectionExportImageKind.Current);
    }

    private void Save_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowSaveMenu();
    }

    private void Watch_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = BuildMenu(WatchButton);
        AddMenuItem(menu, "开始 / 继续监看", () => Watch_Click(WatchButton, new RoutedEventArgs()));
        AddMenuItem(menu, "打开监看结果", () => _host.ShowPage("watch"));
        ToggleToolbarMenu(menu, WatchButton);
    }

    private void More_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_morePopup?.IsOpen == true)
        {
            e.Handled = true;
            _morePopup.IsOpen = false;
            _morePopup = null;
        }
    }

    private void ShowSaveMenu()
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var menu = BuildMenu(SaveButton);
        menu.Items.Add(MakeAction("图片预览 / 编辑", () => OpenImageEditor(SelectionExportImageKind.Current)));
        menu.Items.Add(MakeAction("直接保存原图", () => SaveImage(SelectionExportImageKind.Original)));
        menu.Items.Add(MakeAction("直接保存答案图", () => SaveImage(SelectionExportImageKind.Answer)));

        var content = new MenuItem { Header = "保存内容" };
        content.Items.Add(MakeContentItem("完整内容（原文 + 答案/译文）", SelectionExportContentKind.Full));
        content.Items.Add(MakeContentItem("原文", SelectionExportContentKind.Original));
        content.Items.Add(MakeContentItem("答案", SelectionExportContentKind.Answer));
        menu.Items.Add(content);
        ToggleToolbarMenu(menu, SaveButton);
    }

    private MenuItem MakeContentItem(string header, SelectionExportContentKind kind)
    {
        var item = new MenuItem { Header = header };
        item.Items.Add(MakeAction("TXT", () => SaveContent(kind, SelectionExportFormat.Txt)));
        item.Items.Add(MakeAction("Markdown", () => SaveContent(kind, SelectionExportFormat.Markdown)));
        item.Items.Add(MakeAction("Word", () => SaveContent(kind, SelectionExportFormat.Docx)));
        item.Items.Add(MakeAction("PDF", () => SaveContent(kind, SelectionExportFormat.Pdf)));
        return item;
    }

    private void OpenImageEditor(SelectionExportImageKind kind)
    {
        var bitmap = _host.Selection.GetExportImage(kind, out var error);
        if (bitmap is null)
        {
            _host.SetStatus(error ?? "图片不可用。", true);
            return;
        }

        _ = CloseToolbarSurfacesForDialog();
        var editor = new AstraSearch.Desktop.Dialogs.ImageEditorWindow(
            bitmap,
            _host.Settings.CaptureDirectory)
        {
            Owner = this,
            Topmost = true
        };
        editor.Closed += (_, _) => Activate();
        editor.Show();
        editor.Activate();
        _host.SetStatus("图片预览已打开，可添加文字、箭头、画笔或导入图片。");
    }

    private async Task CloseToolbarSurfacesForDialog()
    {
        CloseToolbarMenu();
        HideAgentComposer();
        HideFollowUpComposer();
        await Task.CompletedTask;
    }

    private void SaveImage(SelectionExportImageKind kind)
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            InitialDirectory = CaptureStorage.Resolve(_host.Settings.CaptureDirectory),
            FileName = $"Astra-{DateTime.Now:yyyyMMdd-HHmmss}-{KindLabel(kind)}.png"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var bitmap = _host.Selection.GetExportImage(kind, out var error);
        if (bitmap is null)
        {
            _host.SetStatus(error ?? "图片不可用。", true);
            return;
        }

        try
        {
            SelectionExportService.SaveImage(bitmap, dialog.FileName);
            _host.SetStatus("已保存图片：" + Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            _host.SetStatus("保存图片失败：" + ex.Message, true);
        }
    }

    private void SaveContent(SelectionExportContentKind kind, SelectionExportFormat format)
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = SelectionExportService.Filter(format),
            DefaultExt = SelectionExportService.Extension(format),
            AddExtension = true,
            InitialDirectory = CaptureStorage.Resolve(_host.Settings.CaptureDirectory),
            FileName = $"Astra-{DateTime.Now:yyyyMMdd-HHmmss}-{KindLabel(kind)}{SelectionExportService.Extension(format)}"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            SelectionExportService.SaveContent(session, kind, format, dialog.FileName);
            _host.SetStatus("已保存内容：" + Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            _host.SetStatus("保存内容失败：" + ex.Message, true);
        }
    }

    private static string KindLabel(SelectionExportImageKind kind) => kind switch
    {
        SelectionExportImageKind.Original => "原图",
        SelectionExportImageKind.Answer => "答案",
        _ => "当前"
    };

    private static string KindLabel(SelectionExportContentKind kind) => kind switch
    {
        SelectionExportContentKind.Original => "原文",
        SelectionExportContentKind.Answer => "答案",
        _ => "完整"
    };

    private ContextMenu BuildMenu(FrameworkElement target)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1)
        };
        PopupPlacementHelper.PlaceContextMenu(menu, target);
        return menu;
    }

    private static MenuItem MakeAction(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowQuestionComposer() => ShowComposer("针对框选内容提问…");

    private void ShowFollowUpComposer() => ShowComposer("继续追问…");

    private void ShowComposer(string placeholder)
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        _followUpOpen = true;
        FollowUpPlaceholder.Text = placeholder;
        FollowUpBox.Text = string.Empty;
        FollowUpPlaceholder.Visibility = Visibility.Visible;
        UpdateComposerWidths();
        ComposerPopup.IsOpen = true;
        UpdateLayout();
        PositionComposerPopup();
        Dispatcher.BeginInvoke(new Action(FocusComposer), DispatcherPriority.Input);
    }

    private void PositionComposerPopup()
    {
        if (ComposerPopup.Child is null)
        {
            return;
        }

        var monitor = MonitorService.FromPoint(_selection.Left, _selection.Top);
        var scale = monitor.Dpi / 96.0;
        var work = monitor.WorkingArea;
        ComposerPopup.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var popupWidthPx = (int)Math.Ceiling(ComposerPopup.Child.DesiredSize.Width * scale);
        var popupHeightPx = (int)Math.Ceiling(ComposerPopup.Child.DesiredSize.Height * scale);
        if (popupWidthPx <= 0)
        {
            popupWidthPx = (int)Math.Ceiling(520 * scale);
        }

        if (popupHeightPx <= 0)
        {
            popupHeightPx = (int)Math.Ceiling(56 * scale);
        }

        if (!TryGetToolbarWindowRect(out var rect))
        {
            return;
        }

        var gap = 6;
        var belowFits = rect.Bottom + gap * scale + popupHeightPx <= work.Bottom - 8;
        var aboveFits = rect.Top - gap * scale - popupHeightPx >= work.Top + 8;
        var toolbarIsAboveSelection = rect.Bottom <= _selection.Top;

        // The composer belongs on the side of the strip away from the
        // selection. If the strip was flipped above a bottom-edge selection,
        // putting the composer below it would cover the selected text.
        var useAbove = toolbarIsAboveSelection ? aboveFits : !belowFits && aboveFits;
        ComposerPopup.PlacementTarget = this;
        ComposerPopup.Placement = useAbove ? PlacementMode.Top : PlacementMode.Bottom;
        ComposerPopup.VerticalOffset = useAbove ? -gap : gap;

        // Keep the composer inside the same monitor. Its normal left edge is
        // the toolbar's left edge plus the same 8-DIP inset used by the strip.
        var inset = 8 * scale;
        var left = rect.Left + inset;
        var horizontalOffset = 8;
        if (left + popupWidthPx > work.Right - 8)
        {
            horizontalOffset = (int)Math.Round(((work.Right - 8 - popupWidthPx) - rect.Left) / scale);
        }
        else if (left < work.Left + 8)
        {
            horizontalOffset = (int)Math.Round(((work.Left + 8) - rect.Left) / scale);
        }

        ComposerPopup.HorizontalOffset = horizontalOffset;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct ToolbarRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out ToolbarRect rect);

    private bool TryGetToolbarWindowRect(out ToolbarRect rect)
    {
        return GetWindowRect(new WindowInteropHelper(this).Handle, out rect);
    }

    internal bool PreferFlyoutAbove()
    {
        return TryGetToolbarWindowRect(out var rect) && rect.Bottom <= _selection.Top;
    }

    private void FocusComposer()
    {
        try
        {
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
        }
        catch
        {
            // Activation can fail when the foreground lock is held.
        }

        FocusManager.SetFocusedElement(this, FollowUpBox);
        FollowUpBox.Focus();
        Keyboard.Focus(FollowUpBox);
    }

    private void HideFollowUpComposer(bool updatePosition = true)
    {
        _followUpOpen = false;
        FollowUpBox.Text = string.Empty;
        ComposerPopup.IsOpen = false;
        FollowUpPlaceholder.Visibility = Visibility.Visible;
    }

    private void FollowUpBox_KeyDown(object sender, KeyEventArgs e)
    {
        var enter = e.Key == Key.Enter ||
                    (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter);
        if (enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendFollowUpAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideFollowUpComposer();
        }
    }

    private void FollowUpPlaceholder_Update()
    {
        if (FollowUpPlaceholder is not null && FollowUpBox is not null)
        {
            FollowUpPlaceholder.Visibility = string.IsNullOrEmpty(FollowUpBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private async Task SendFollowUpAsync()
    {
        var question = FollowUpBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(question))
        {
            return;
        }

        HideFollowUpComposer();
        var forceImage = string.IsNullOrWhiteSpace(_host.Session?.Text);
        await _host.Answer.AskAsync(question, BuildAskImage(force: forceImage), auto: false);
    }

    private void FollowUpSend_Click(object sender, RoutedEventArgs e) => _ = SendFollowUpAsync();

    private void FollowUpCancel_Click(object sender, RoutedEventArgs e) => HideFollowUpComposer();

    private async void Watch_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "watch");
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        await _host.Watch.BeginSetupAsync(session);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "more");
        CloseToolbarMenu();
        CloseModelFlyout();
        if (_morePopup?.IsOpen == true)
        {
            _morePopup.IsOpen = false;
            _morePopup = null;
            return;
        }

        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        var surface = (Brush)FindResource("SurfaceBrush");
        var stroke = (Brush)FindResource("StrokeBrush");
        var panel = new StackPanel();
        void AddItem(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource("QuietButton"),
                Height = 30,
                MinHeight = 0,
                Padding = new Thickness(10, 0, 10, 0),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 1)
            };
            button.Click += (_, _) =>
            {
                if (_morePopup is not null)
                {
                    _morePopup.IsOpen = false;
                    _morePopup = null;
                }

                action();
            };
            panel.Children.Add(button);
        }

        AddItem("打开结果页", () =>
        {
            _host.Selection.CloseExperience(clearSession: false);
            _host.ShowPage("result");
        });
        if (session.AnswerState == AnswerState.Complete && !string.IsNullOrWhiteSpace(session.CurrentAnswer))
        {
            AddItem("填入预览", () => _host.Fill.Begin(session.CurrentAnswer, session.AnswerVersion));
        }

        panel.Children.Add(new Border { Height = 1, Background = stroke, Margin = new Thickness(0, 4, 0, 4) });
        AddItem("结果呈现：叠加", () => _host.Selection.SetOutputMode(SelectionOutputMode.Overlay));
        if (session.Action == SelectionAction.Translate)
        {
            AddItem("结果呈现：对照（复制到下方）", () => _host.Selection.SetOutputMode(SelectionOutputMode.Compare));
        }

        AddItem("结果呈现：仅小窗", () => _host.Selection.SetOutputMode(SelectionOutputMode.Panel));
        panel.Children.Add(new Border { Height = 1, Background = stroke, Margin = new Thickness(0, 4, 0, 4) });
        AddItem("任务库", () =>
        {
            _host.Selection.CloseExperience(clearSession: false);
            _host.ShowPage("watch");
        });
        AddItem("设置", () =>
        {
            _host.Selection.CloseExperience();
            _host.ShowPage("settings");
        });
        panel.Children.Add(new Border { Height = 1, Background = stroke, Margin = new Thickness(0, 4, 0, 4) });
        AddItem("关闭本次体验", () => _host.Selection.CloseExperience());

        var moreCard = new Border
        {
            Width = 232,
            Background = surface,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = panel
            },
            Opacity = 0
        };
        var popup = new Popup
        {
            PlacementTarget = MoreButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 24,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            Child = moreCard
        };
        popup.Opened += (_, _) => UiMotion.PopIn(moreCard, 3, 130);
        _morePopup = popup;
        popup.IsOpen = true;
    }

    /// <summary>
    /// Toolbar context menus are toggleable: right-clicking the same button while
    /// its menu is open closes it, and a right-click that arrives immediately
    /// after WPF closed the menu (the menu can consume the first click) does not
    /// reopen it. Only one toolbar menu is kept alive at a time.
    /// </summary>
    private void CloseModelFlyout()
    {
        if (ModelButton.Tag is Popup popup && popup.IsOpen)
        {
            popup.IsOpen = false;
        }

        ModelButton.Tag = null;
    }

    private void CloseMoreFlyout()
    {
        if (_morePopup?.IsOpen == true)
        {
            _morePopup.IsOpen = false;
        }

        _morePopup = null;
    }

    private void ToggleToolbarMenu(ContextMenu menu, FrameworkElement target)
    {
        CloseModelFlyout();
        CloseMoreFlyout();
        var now = DateTime.UtcNow;
        var sameTarget = ReferenceEquals(_lastMenuTarget, target);
        if (sameTarget && _contextMenu?.IsOpen == true)
        {
            CloseToolbarMenu();
            return;
        }

        if (sameTarget &&
            _lastMenuClosedAt != default &&
            (now - _lastMenuClosedAt).TotalMilliseconds <= 320)
        {
            // The menu was just dismissed by the same physical right-click.
            // Do not immediately open it again.
            _lastMenuClosedAt = default;
            return;
        }

        CloseToolbarMenu();
        _contextMenu = menu;
        _lastMenuTarget = target;
        // A ContextMenu normally keeps its popup alive while the user moves
        // around the strip. Allowing an outside click to close it is what lets
        // a second right-click on the same toolbar button dismiss the menu.
        menu.StaysOpen = false;
        // Set the first frame before the popup is created; setting it in
        // Opened() shows one fully-opaque frame and reads as a flash.
        menu.Opacity = 0;
        UiMotion.AttachMenu(menu);
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_contextMenu, menu))
            {
                _contextMenu = null;
            }

            _lastMenuClosedAt = DateTime.UtcNow;
        };
        menu.IsOpen = true;
    }

    private void CloseToolbarMenu()
    {
        var menu = _contextMenu;
        if (menu is null)
        {
            return;
        }

        _contextMenu = null;
        if (menu.IsOpen)
        {
            menu.IsOpen = false;
        }
    }

    private void AddMenuItem(ContextMenu menu, string header, Action action)
    {
        var item = new MenuItem
        {
            Header = header,
            Foreground = (Brush)FindResource("TextBrush"),
            Background = (Brush)FindResource("SurfaceBrush"),
            Padding = new Thickness(10, 6, 18, 6)
        };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_agentPopupOpen)
            {
                HideAgentComposer();
            }
            else if (_morePopup?.IsOpen == true || _contextMenu is not null || ModelButton.Tag is Popup)
            {
                CloseToolbarMenu();
                CloseMoreFlyout();
                CloseModelFlyout();
            }
            else if (_followUpOpen)
            {
                HideFollowUpComposer();
            }
            else
            {
                _closing = true;
                _host.Selection.CloseExperience();
            }
        }
    }

    private void PositionBelowSelection()
    {
        var monitor = MonitorService.FromPoint(_selection.Left, _selection.Top);
        var scale = monitor.Dpi / 96.0;
        var work = monitor.WorkingArea;
        var widthPx = (int)Math.Ceiling(ActualWidth * scale);
        var heightPx = (int)Math.Ceiling(ActualHeight * scale);
        var margin = 8;

        // Prefer aligning the strip with the selection's left edge. Only when
        // the right side lacks room do we switch to right-edge alignment.
        // The clamp is the final guard for multi-monitor work areas and small
        // screens, so the strip can never be pushed underneath a screen edge.
        var minX = work.Left + margin;
        var maxX = Math.Max(minX, work.Right - widthPx - margin);
        var x = _selection.Left;
        if (x + widthPx > work.Right - margin)
        {
            x = _selection.Right - widthPx;
        }

        var y = Math.Max(_selection.Bottom, _resultBottom) + 10;
        if (y + heightPx > work.Bottom)
        {
            y = _selection.Top - heightPx - 10;
        }

        x = Math.Clamp(x, minX, maxX);
        y = Math.Clamp(y, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - heightPx - margin));
        WindowPositioner.SetLocationPhysical(this, x, y, noActivate: false);
        if (ComposerPopup?.IsOpen == true)
        {
            PositionComposerPopup();
        }
    }
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

}
