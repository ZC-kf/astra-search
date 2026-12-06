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
using System.Windows.Media;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Desktop.Experience;
using AstraSearch.Desktop.Imaging;

namespace AstraSearch.Desktop.Views;

public partial class ResultView : UserControl, IRefreshable
{
    private readonly AppHost _host;
    private Guid _loadedSession = Guid.Empty;
    private int _loadedRevision = -1;
    private bool _dirty;

    public ResultView(AppHost host)
    {
        InitializeComponent();
        _host = host;
        Refresh();
    }

    public void Refresh()
    {
        var session = _host.Session;
        EmptyPanel.Visibility = session is null ? Visibility.Visible : Visibility.Collapsed;
        ContentGrid.Visibility = session is null ? Visibility.Collapsed : Visibility.Visible;
        BottomActions.Visibility = session is null ? Visibility.Collapsed : Visibility.Visible;

        if (session is null)
        {
            Subtitle.Text = string.Empty;
            var manualProfile = _host.Settings.HotkeyProfiles
                .FirstOrDefault(item => string.Equals(item.Id, "manual", StringComparison.OrdinalIgnoreCase));
            var gesture = manualProfile is { Enabled: false }
                ? "未启用"
                : string.IsNullOrWhiteSpace(manualProfile?.Gesture) ? _host.Settings.Hotkey : manualProfile.Gesture;
            EmptyHotkeyHint.Text = gesture is "未启用" or ""
                ? "当前未启用全局快捷键，可从工作台开始框选。"
                : $"按 {gesture} 框选一块区域，识别结果会出现在这里。";
            return;
        }

        Subtitle.Text = string.IsNullOrWhiteSpace(session.WindowTitle)
            ? $"第 {session.Revision} 修订 · 本地 OCR"
            : $"{session.WindowTitle} · 第 {session.Revision} 修订";

        var isNewRevision = session.Id != _loadedSession || session.Revision != _loadedRevision;
        if (isNewRevision && !SourceBox.IsKeyboardFocusWithin)
        {
            SourceBox.Text = session.Text;
            _dirty = false;
        }

        _loadedSession = session.Id;
        _loadedRevision = session.Revision;

        ProviderLabel.Text = $"{_host.ActiveDefinition.DisplayName} · {_host.ActiveModel}";
        CopyButton.Content = CopyPickerPopup.HasChoices(session) ? "复制" : "复制原文";
        AnswerText.Text = session.AnswerState switch
        {
            AnswerState.Generating when string.IsNullOrEmpty(session.CurrentAnswer) => "正在生成…",
            AnswerState.Failed when string.IsNullOrEmpty(session.CurrentAnswer) => "本次生成失败。",
            _ => string.IsNullOrWhiteSpace(session.CurrentAnswer)
                ? "选择这段文字，问一个问题。答案会显示在这里。"
                : session.CurrentAnswer
        };

        AnswerText.Foreground = string.IsNullOrWhiteSpace(session.CurrentAnswer) && session.AnswerState is AnswerState.None
            ? (Brush)FindResource("MutedBrush")
            : (Brush)FindResource("TextBrush");

        AskButton.IsEnabled = session.AnswerState != AnswerState.Generating;
        CancelButton.IsEnabled = session.AnswerState == AnswerState.Generating;
        SourceTag.Child = new TextBlock
        {
            Text = _dirty ? "未保存校对" : (session.IsCorrected ? "已校对" : "可校对"),
            FontSize = 11,
            Foreground = (Brush)FindResource(_dirty ? "DangerBrush" : "OkBrush")
        };

        if (session.Image is not null)
        {
            SourceImageBrush.ImageSource = BitmapSourceFactory.FromCaptured(session.Image);
        }
        else
        {
            SourceImageBrush.ImageSource = null;
        }

        var includedTurns = Math.Min(session.Turns.Count, Math.Max(0, _host.Settings.MaxHistoryTurns));
        FooterHint.Text = $"发送范围：{_host.ActiveDefinition.DisplayName} · 会附带最近 {includedTurns} 轮问答";
    }

    private void SourceBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_host.Session is null || !IsLoaded)
        {
            return;
        }

        _dirty = !string.Equals(SourceBox.Text, _host.Session.Text, StringComparison.Ordinal);
        if (SourceTag.Child is TextBlock tag)
        {
            tag.Text = _dirty ? "未保存校对" : "可校对";
            tag.Foreground = (Brush)FindResource(_dirty ? "DangerBrush" : "OkBrush");
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        if (CopyPickerPopup.HasChoices(session))
        {
            CopyPickerPopup.Create(_host, CopyButton, session, SourceBox.Text).Show();
            return;
        }

        _ = CopyAsync();
    }

    private async Task CopyAsync()
    {
        try
        {
            await _host.Clipboard.SetTextAsync(SourceBox.Text);
            _host.SetStatus("已复制当前文本。");
        }
        catch (Exception ex)
        {
            _host.SetStatus(ex.Message, true);
        }
    }

    private void SaveCorrection_Click(object sender, RoutedEventArgs e)
    {
        var session = _host.Session;
        if (session is null)
        {
            return;
        }

        if (session.ApplyCorrection(SourceBox.Text, DateTimeOffset.UtcNow))
        {
            _dirty = false;
            _host.SetStatus("已保存校对，问答上下文已切换到新修订。");
            _host.RequestRefresh();
        }
    }

    private void Recapture_Click(object sender, RoutedEventArgs e) => _ = _host.Selection.BeginAsync(fromMainWindow: true);

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Session is null)
        {
            return;
        }

        await _host.Answer.AskAsync(QuestionBox.Text);
    }

    private async void QuestionBox_KeyDown(object sender, KeyEventArgs e)
    {
        var enter = e.Key == Key.Enter ||
                    (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter);
        if (enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            if (_host.Session is not null)
            {
                await _host.Answer.AskAsync(QuestionBox.Text);
            }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _host.Answer.Cancel();

    private void Fill_Click(object sender, RoutedEventArgs e)
    {
        var session = _host.Session;
        if (session is null || session.AnswerState != AnswerState.Complete || string.IsNullOrWhiteSpace(session.CurrentAnswer))
        {
            _host.ShowMessage("还没有可填入的答案", "请先完成一次解答。未完成的流式内容不能进入填入流程。");
            return;
        }

        _host.Fill.Begin(session.CurrentAnswer, session.AnswerVersion);
    }

    private async void SendImage_Click(object sender, RoutedEventArgs e)
    {
        var session = _host.Session;
        if (session?.Image is null)
        {
            _host.ShowMessage("没有可发送的图片", "先框选一块区域。");
            return;
        }

        if (!_host.ActiveSupportsVision)
        {
            _host.ShowMessage("当前模型未声明视觉能力", $"{_host.ActiveDefinition.DisplayName} · {_host.ActiveModel} 的预设不支持图片。可以在设置中为支持视觉的模型打开开关。");
            return;
        }

        var attachment = ImageAttachmentFactory.FromCaptured(session.Image);
        if (attachment is null)
        {
            return;
        }

        await _host.Answer.AskAsync(QuestionBox.Text, attachment);
    }

    private async void Watch_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Session is { } session)
        {
            await _host.Watch.BeginSetupAsync(session);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!_host.Confirm("清除会话", "将丢弃当前原文、答案与追问记录。此操作不可恢复。", _host.Session?.Text ?? string.Empty, "清除会话"))
        {
            return;
        }

        _host.ClearSession();
        _host.ShowPage("home");
        _host.SetStatus("已清除当前会话。");
    }
}
