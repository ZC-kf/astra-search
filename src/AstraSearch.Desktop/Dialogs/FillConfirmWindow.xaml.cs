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
using System.Windows.Threading;
using AstraSearch.Core.Contracts;
using AstraSearch.Desktop.Controllers;

namespace AstraSearch.Desktop.Dialogs;

public partial class FillConfirmWindow : Window
{
    private readonly FillController _controller;
    private readonly DispatcherTimer _timer;

    public FillConfirmWindow(FillController controller, FillTarget target, string text)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _controller = controller;
        TargetText.Text = target.DisplayName;
        PreviewText.Text = text;
        HintText.Text = "再按一次填入快捷键确认；15 秒内有效。写入后会自动回读。";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _controller.Expired();
        };
    }

    public void ShowConfirmation()
    {
        Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left + 12, area.Right - ActualWidth - 16);
        Top = Math.Max(area.Top + 12, area.Bottom - ActualHeight - 16);
        _timer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
