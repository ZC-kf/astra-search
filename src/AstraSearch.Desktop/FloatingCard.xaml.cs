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
using AstraSearch.Core.Model;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop;

public partial class FloatingCard : Window
{
    private readonly AppHost _host;

    public FloatingCard(AppHost host)
    {
        InitializeComponent();
        _host = host;
        RefreshContent();
    }

    public void RefreshContent()
    {
        var session = _host.Session;
        if (session is null)
        {
            CardText.Text = "还没有选区。";
            SourceTagText.Text = "空";
            FooterText.Text = "本次选区 · 仅本地";
            return;
        }

        CardText.Text = session.Text;
        SourceTagText.Text = session.AnswerState == AstraSearch.Core.Session.AnswerState.Generating
            ? "生成中"
            : "本地 OCR";
        FooterText.Text = $"本次选区 · {_host.ActiveDefinition.DisplayName}";
    }

    public void ShowNear(PixelRect selection)
    {
        RefreshContent();
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        var monitor = MonitorService.FromPoint(selection.Left, selection.Top);
        var scale = monitor.Dpi / 96.0;
        var widthPx = (int)Math.Ceiling(ActualWidth * scale);
        var heightPx = (int)Math.Ceiling(ActualHeight * scale);

        var x = selection.Right + 12;
        var y = selection.Top;
        if (x + widthPx > monitor.WorkingArea.Right)
        {
            x = selection.Left - widthPx - 12;
        }

        if (x < monitor.WorkingArea.Left + 8)
        {
            x = selection.Left;
            var below = selection.Bottom + 12;
            y = below + heightPx <= monitor.WorkingArea.Bottom ? below : selection.Top - heightPx - 12;
        }

        x = Math.Clamp(x, monitor.WorkingArea.Left + 8, Math.Max(monitor.WorkingArea.Left + 8, monitor.WorkingArea.Right - widthPx - 8));
        y = Math.Clamp(y, monitor.WorkingArea.Top + 8, Math.Max(monitor.WorkingArea.Top + 8, monitor.WorkingArea.Bottom - heightPx - 8));

        WindowPositioner.SetLocationPhysical(this, x, y, noActivate: true);
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Session is null)
        {
            return;
        }

        try
        {
            await _host.Clipboard.SetTextAsync(_host.Session.Text);
            _host.SetStatus("已复制选区原文。");
        }
        catch (System.Exception ex)
        {
            _host.SetStatus(ex.Message, true);
        }
    }

    private void Ask_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ShowPage("result");
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ShowPage("result");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();
}
