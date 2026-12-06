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
using System.Windows;
using System.Windows.Input;

namespace AstraSearch.Desktop.Update;

public partial class UpdateDialog : Window
{
    private readonly AppHost _host;
    private readonly UpdatePackage _package;

    public UpdateDialog(AppHost host, UpdatePackage package)
    {
        InitializeComponent();
        _host = host;
        _package = package;
        VersionTitle.Text = "发现新版本 v" + package.DisplayVersion;
        NotesText.Text = string.IsNullOrWhiteSpace(package.Notes) ? "暂无更新说明。" : package.Notes.Trim();
        var main = Application.Current.MainWindow;
        if (main is { IsVisible: true })
        {
            Owner = main;
        }
        else
        {
            // Startup-in-tray mode has no visible owner; make the prompt
            // discoverable instead of opening an owner-less hidden window.
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Later_Click(sender, e);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Later_Click(sender, e);

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        // "稍后" means this session, not "never show this version again".
        // The old code wrote the version into SkippedUpdateVersion, so the
        // startup check silently stopped telling the user about it.
        Close();
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        InstallButton.IsEnabled = false;
        LaterButton.IsEnabled = false;
        StatusText.Text = "正在准备安装包…";
        try
        {
            var prepared = await AppUpdateService.PrepareAsync(_package);
            StatusText.Text = prepared.UsedCachedDownload
                ? "已找到本机缓存的安装包，校验通过，正在启动安装程序…"
                : "安装包已下载并校验，正在启动安装程序…";
            await Task.Delay(350);
            var installDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Process.Start(new ProcessStartInfo
            {
                FileName = prepared.Path,
                Arguments = $"--update \"{installDirectory}\"",
                WorkingDirectory = Path.GetDirectoryName(prepared.Path),
                UseShellExecute = true
            });
            _host.SetStatus("已启动更新安装程序。");
            // Close Astra so the installer can replace its files. Settings live
            // under %LOCALAPPDATA% and are intentionally outside the install dir.
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = "更新失败：" + ex.Message;
            InstallButton.IsEnabled = true;
            LaterButton.IsEnabled = true;
        }
    }
}
