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
using System.Windows.Media;
using AstraSearch.Core.Experience;
using AstraSearch.Desktop.Overlay;

namespace AstraSearch.Desktop.Tray;

public partial class TrayMenuWindow : Window
{
    private readonly AppHost _host;

    public TrayMenuWindow(AppHost host)
    {
        InitializeComponent();
        _host = host;
        Deactivated += (_, _) => Hide();
    }

    public void ShowMenu()
    {
        RefreshMenu();
        Show();
        UpdateLayout();

        var point = System.Windows.Forms.Cursor.Position;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var screen = System.Windows.Forms.Screen.FromPoint(point);
        var x = point.X - width;
        var y = point.Y - height;
        x = Math.Clamp(x, screen.WorkingArea.Left + 4, Math.Max(screen.WorkingArea.Left + 4, screen.WorkingArea.Right - width - 4));
        y = Math.Clamp(y, screen.WorkingArea.Top + 4, Math.Max(screen.WorkingArea.Top + 4, screen.WorkingArea.Bottom - height - 4));
        WindowPositioner.SetLocationPhysical(this, x, y, noActivate: false);
        Activate();
    }

    private void RefreshMenu()
    {
        MonitorItem.Content = _host.Watch.IsRunning
            ? (_host.Watch.IsPaused ? "继续监看" : "暂停监看")
            : "监看任务库";
        MonitorItem.IsEnabled = true;

        var mode = HotkeyProfile.ParseOutputMode(_host.Settings.DefaultOutputMode);
        OutputOverlayButton.Content = (mode == SelectionOutputMode.Overlay ? "· " : "  ") + "叠加";
        OutputCompareButton.Content = (mode == SelectionOutputMode.Compare ? "· " : "  ") + "对照";
        OutputPanelButton.Content = (mode == SelectionOutputMode.Panel ? "· " : "  ") + "小窗";
    }

    private void OutputMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var mode = HotkeyProfile.ParseOutputMode(tag);
        _host.Settings.DefaultOutputMode = HotkeyProfile.OutputValue(mode);
        _host.SaveSettings();
        if (_host.Selection.ExperienceOpen)
        {
            _host.Selection.SetOutputMode(mode);
        }

        RefreshMenu();
        Hide();
    }

    private void Workspace_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ShowPage("home");
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _ = _host.Selection.BeginAsync();
    }

    private void Result_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ShowPage("result");
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        if (_host.Watch.IsRunning)
        {
            if (_host.Watch.IsPaused)
            {
                _host.Watch.Resume();
            }
            else
            {
                _host.Watch.Pause("用户暂停");
            }
        }
        else
        {
            _host.ShowPage("watch");
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ShowPage("settings");
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => _host.ExitApp();
}
