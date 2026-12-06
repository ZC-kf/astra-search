// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Research;
using AstraSearch.Core.Session;
using AstraSearch.Desktop.Controllers;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Experience;

public partial class SelectionPanelWindow : Window
{
    private static readonly string[] Languages =
    [
        "简体中文", "繁體中文", "English", "日本語", "한국어",
        "Français", "Deutsch", "Español", "Русский", "العربية"
    ];
    private readonly AppHost _host;
    private bool _closing;
    private PixelRect _selection;
    private string _targetLanguage = "简体中文";

    public event EventHandler<string>? ActionInvoked;

    public FrameworkElement AskTarget => AskButton;
    public FrameworkElement TranslateTarget => TranslateButton;
    public FrameworkElement CopyTarget => CopyButton;
    public FrameworkElement FollowUpTarget => FollowUpButton;
    public FrameworkElement WatchTarget => WatchButton;
    public FrameworkElement CloseTarget => CloseButton;
    public FrameworkElement ResultsTarget => ResultsPanel;

    public SelectionPanelWindow(AppHost host)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _host = host;
        _host.Changed += OnHostChanged;
        Deactivated += OnDeactivated;
        Closed += OnClosed;
    }

    public void ShowFor(PixelRect selection)
    {
        _selection = selection;
        _host.Diagnostics.Write("panel.show_for", new { selection = selection.ToString() });
        WindowPlacement.FitInsideWorkArea(this, MonitorService.FromPoint(selection.Left, selection.Top), 360, 380);
        RefreshContent();
        var appearing = !IsVisible;
        if (appearing)
        {
            Show();
        }

        UpdateLayout();
        PositionBesideSelection();

        Activate();
    }

    public void RefreshContent()
    {
        UpdateModelButton();
        var session = _host.Session;
        if (session is null)
        {
            SourceTagText.Text = "本次选区";
            SourceStateText.Text = "已关闭";
            CharCountText.Text = string.Empty;
            ResultHintText.Text = "已关闭";
            ResultCountText.Text = string.Empty;
            ResultsPanel.Children.Clear();
            EmptyTitle.Text = "选区已关闭";
            EmptyHint.Text = "重新按快捷键框选一块区域。";
            EmptyState.Visibility = Visibility.Visible;
            EmptyScroll.Visibility = Visibility.Visible;
            StatusText.Text = _host.StatusText;
        UsageText.Text = _host.UsageDisplayText;
            return;
        }

        SourceTagText.Text = string.IsNullOrWhiteSpace(session.WindowTitle)
            ? "本次选区"
            : session.WindowTitle!.Length > 32 ? session.WindowTitle![..32] + "…" : session.WindowTitle!;
        SourceStateText.Text = string.IsNullOrWhiteSpace(session.Text) ? "未识别到文字" : "识别完成";
        CharCountText.Text = string.IsNullOrWhiteSpace(session.Text) ? string.Empty : $"{session.Text.Length} 字";
        StatusText.Text = _host.StatusText;

        var target = session.TargetLanguage ?? _host.Settings.AutoTranslateTarget;
        var normalized = AnswerController.NormalizeTargetLanguage(target);
        _targetLanguage = Languages.Contains(normalized) ? normalized : Languages[0];
        TargetLanguageButton.Content = "译为 " + _targetLanguage;

        ResultsPanel.Children.Clear();
        var results = session.PreviousResults
            .Where(previous => !previous.IsEmpty)
            .Concat(session.Result is { IsEmpty: false } current ? new[] { current } : Array.Empty<SelectionResult>())
            .ToArray();
        if (results.Length > 0)
        {
            foreach (var result in results)
            {
                var resultKind = result.Kind;
                foreach (var item in result.Items)
                {
                    ResultsPanel.Children.Add(BuildPanelCard(item, resultKind));
                }
            }

            var last = results[^1];
            ResultHintText.Text = last.Kind.Equals("translation", StringComparison.OrdinalIgnoreCase)
                ? "译文"
                : last.Kind.Equals("search", StringComparison.OrdinalIgnoreCase)
                    ? "联网解释"
                    : "解答";
            ResultCountText.Text = $"{results.Sum(result => result.Items.Count)} 条";
            EmptyState.Visibility = Visibility.Collapsed;
            EmptyScroll.Visibility = Visibility.Collapsed;
        }
        else if (session.AnswerState == AnswerState.Generating)
        {
            ResultHintText.Text = "生成中";
            ResultCountText.Text = string.Empty;
            EmptyTitle.Text = "正在生成";
            EmptyHint.Text = "答案会回到选区对应位置，完成后这里也会保留一份。";
            EmptyState.Visibility = Visibility.Visible;
            EmptyScroll.Visibility = Visibility.Visible;
        }
        else if (session.AnswerState == AnswerState.Failed && !string.IsNullOrWhiteSpace(session.CurrentAnswer))
        {
            ResultHintText.Text = "生成失败";
            ResultCountText.Text = string.Empty;
            EmptyTitle.Text = "没有拿到结果";
            EmptyHint.Text = session.CurrentAnswer;
            EmptyState.Visibility = Visibility.Visible;
            EmptyScroll.Visibility = Visibility.Visible;
        }
        else if (!string.IsNullOrWhiteSpace(session.CurrentAnswer) &&
                 !session.CurrentAnswer.TrimStart().StartsWith('{'))
        {
            ResultHintText.Text = "已生成";
            ResultCountText.Text = string.Empty;
            EmptyTitle.Text = "结果";
            EmptyHint.Text = session.CurrentAnswer;
            EmptyState.Visibility = Visibility.Visible;
            EmptyScroll.Visibility = Visibility.Visible;
        }
        else
        {
            ResultHintText.Text = "等待解答";
            ResultCountText.Text = string.Empty;
            var hasImageOnly = string.IsNullOrWhiteSpace(session.Text) && _host.Image is { IsEmpty: false };
            EmptyTitle.Text = hasImageOnly
                ? "可以解释这张选区"
                : string.IsNullOrWhiteSpace(session.Text) ? "没有可读文字" : "等待结果";
            EmptyHint.Text = hasImageOnly
                ? "点主按钮，没有题目时会联网检索并解释选区图片。"
                : string.IsNullOrWhiteSpace(session.Text)
                    ? "可以关闭后重新框选一块更清晰的区域。"
                    : "点主按钮或“翻译”，结果会回到选区对应位置。";
            EmptyState.Visibility = Visibility.Visible;
            EmptyScroll.Visibility = Visibility.Visible;
        }

        var hasText = !string.IsNullOrWhiteSpace(session.Text);
        var hasImage = _host.Image is { IsEmpty: false };
        var webSearchEnabled = _host.Settings.WebSearchEnabled;
        var searchMode = IsSearchMode(session);
        AskButton.Content = searchMode ? "搜索" : "解答";
        AskButton.ToolTip = !webSearchEnabled
            ? "联网搜索已关闭；左键直接解答，可在设置 → 识别与隐私中开启"
            : searchMode
                ? "当前选区没有题目：联网检索并解释内容"
                : "有题目时解答；选区没有题目时自动联网检索并解释内容";
        SearchButton.Visibility = webSearchEnabled && !searchMode ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.Content = CopyPickerPopup.HasChoices(session) ? "复制" : "复制原文";
        AskButton.IsEnabled = hasText || hasImage;
        SearchButton.IsEnabled = webSearchEnabled && (hasText || hasImage);
        TranslateButton.IsEnabled = hasText;
        CopyButton.IsEnabled = hasText;
        TargetLanguageButton.IsEnabled = hasText;
        FollowUpBox.IsEnabled = hasText;
        SendButton.IsEnabled = hasText;
        FollowUpPlaceholder.Visibility = string.IsNullOrEmpty(FollowUpBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        // The controller owns the stage and calls RefreshContent when a result
        // changes. Calling RefreshOutput from here would bounce back into this
        // method in Panel mode and recurse until the process overflows.
        WatchButton.IsEnabled = hasText || _host.Session is not null;
    }

    private void UpdateModelButton()
    {
        var model = _host.ActiveModel;
        if (model.Length > 18)
        {
            model = model[..18] + "…";
        }

        ModelButton.Content = model;
        ModelButton.ToolTip = _host.ActiveModelSummary;
        ModelButton.MaxWidth = 150;
    }

    private void Model_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ModelSwitcherPopup.Show(ModelButton, _host, () =>
        {
            UpdateModelButton();
            RefreshContent();
        });
    }

    private void Model_Click(object sender, RoutedEventArgs e)
    {
        ModelSwitcherPopup.Show(ModelButton, _host, () =>
        {
            UpdateModelButton();
            RefreshContent();
        });
    }

    private FrameworkElement BuildPanelCard(SelectionResultItem item, string resultKind)
    {
        var isSearch = resultKind.Equals("search", StringComparison.OrdinalIgnoreCase);
        var body = new StackPanel();
        var source = string.IsNullOrWhiteSpace(item.Question) ? item.SourceText : item.Question;
        if (!string.IsNullOrWhiteSpace(source))
        {
            body.Children.Add(new TextBlock
            {
                Text = isSearch ? "框选内容" : item.HasTranslation ? "原文" : "题目",
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("DimBrush"),
                Margin = new Thickness(0, 0, 0, 3)
            });
            body.Children.Add(new TextBlock
            {
                Text = source,
                FontSize = 11,
                LineHeight = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("DimBrush"),
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        body.Children.Add(new TextBlock
        {
            Text = isSearch ? "综合解释" : item.HasTranslation ? "译文" : "答案",
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("AccentBrush"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        var answer = new TextBlock
        {
            FontSize = 13,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextBrush")
        };
        AnswerTextRenderer.Fill(answer, item.HasTranslation ? item.Translation : item.Answer, (Brush)FindResource("AccentBrush"));
        body.Children.Add(answer);

        var accent = new Border
        {
            Width = 2,
            Background = (Brush)FindResource("AccentBrush"),
            Margin = new Thickness(0, 1, 10, 1)
        };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(body, 1);
        row.Children.Add(accent);
        row.Children.Add(body);

        return new Border
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 8),
            Child = row
        };
    }

    private void PositionBesideSelection()
    {
        var monitor = MonitorService.FromPoint(_selection.Left, _selection.Top);
        var scale = monitor.Dpi / 96.0;
        var widthPx = (int)Math.Ceiling(ActualWidth * scale);
        var heightPx = (int)Math.Ceiling(ActualHeight * scale);
        var x = _selection.Right + 12;
        var y = _selection.Top;
        if (x + widthPx > monitor.WorkingArea.Right)
        {
            x = _selection.Left - widthPx - 12;
        }

        if (x < monitor.WorkingArea.Left + 8)
        {
            x = _selection.Left;
            var below = _selection.Bottom + 12;
            y = below + heightPx <= monitor.WorkingArea.Bottom ? below : _selection.Top - heightPx - 12;
        }

        x = Math.Clamp(x, monitor.WorkingArea.Left + 8, Math.Max(monitor.WorkingArea.Left + 8, monitor.WorkingArea.Right - widthPx - 8));
        y = Math.Clamp(y, monitor.WorkingArea.Top + 8, Math.Max(monitor.WorkingArea.Top + 8, monitor.WorkingArea.Bottom - heightPx - 8));
        WindowPositioner.SetLocationPhysical(this, x, y, noActivate: false);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (!_closing && IsVisible)
        {
            RefreshContent();
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        _host.Diagnostics.Write("panel.deactivated", new { closeMode = _host.Settings.CloseMode });
        if (_closing || CopyPickerPopup.IsOpen ||
            !string.Equals(_host.Settings.CloseMode, "outside", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closing)
            {
                return;
            }

            var foreground = WindowInfoService.GetForeground();
            if (foreground is null || foreground.ProcessId != Environment.ProcessId)
            {
                _host.Selection.CloseExperience(clearSession: false);
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _host.Changed -= OnHostChanged;
        Deactivated -= OnDeactivated;
    }

    public void CloseWithoutNotify()
    {
        _closing = true;
        Close();
    }

    private ImageAttachment? BuildImage()
    {
        return string.Equals(_host.Settings.ImageSendMode, "off", StringComparison.OrdinalIgnoreCase)
            ? null
            : ImageAttachmentFactory.FromCaptured(_host.Image);
    }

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

    private bool IsSearchMode(SelectionSession? session)
    {
        if (session is null ||
            session.AnswerState == AnswerState.Generating ||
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

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "ask");
        if (IsSearchMode(_host.Session))
        {
            await _host.Answer.SearchAsync(BuildImage(), auto: false);
            return;
        }

        await _host.Answer.AskAsync(null, BuildImage(), auto: false);
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "search");
        await _host.Answer.SearchAsync(BuildImage(), auto: false);
    }

    private async void Translate_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "translate");
        await _host.Answer.TranslateAsync(_targetLanguage, BuildImage(), auto: false);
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
            _host.SetStatus("已复制选区原文。");
        }
        catch (Exception ex)
        {
            _host.SetStatus(ex.Message, true);
        }
    }

    private void FocusInput_Click(object sender, RoutedEventArgs e)
    {
        FollowUpBox.Focus();
        FollowUpBox.CaretIndex = FollowUpBox.Text.Length;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        await SendFollowUpAsync();
    }

    private void FollowUpBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FollowUpPlaceholder.Visibility = string.IsNullOrEmpty(FollowUpBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void FollowUpBox_KeyDown(object sender, KeyEventArgs e)
    {
        var enter = e.Key == Key.Enter ||
                    (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter);
        if (enter && !Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
        {
            e.Handled = true;
            await SendFollowUpAsync();
        }
    }

    private async Task SendFollowUpAsync()
    {
        var question = FollowUpBox.Text.Trim();
        if (question.Length == 0)
        {
            return;
        }

        FollowUpBox.Text = string.Empty;
        await _host.Answer.AskAsync(question, BuildImage(), auto: false);
    }

    private void TargetLanguage_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = TargetLanguageButton,
            Placement = PlacementMode.Bottom,
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1)
        };
        foreach (var language in Languages)
        {
            var item = new MenuItem
            {
                Header = language,
                Tag = language,
                Foreground = (Brush)FindResource("TextBrush"),
                Background = (Brush)FindResource("SurfaceBrush"),
                Padding = new Thickness(10, 6, 18, 6)
            };
            item.Click += (_, _) =>
            {
                _targetLanguage = language;
                TargetLanguageButton.Content = "译为 " + language;
                if (_host.Session is { } session)
                {
                    session.TargetLanguage = language;
                }
            };
            menu.Items.Add(item);
        }

        menu.Opacity = 0;
        UiMotion.AttachMenu(menu);
        menu.IsOpen = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _host.Selection.CloseExperience(clearSession: false);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, "close");
        _host.Selection.CloseExperience(clearSession: false);
    }
}
