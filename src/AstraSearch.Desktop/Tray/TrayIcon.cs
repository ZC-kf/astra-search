// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AstraSearch.Desktop.Tray;

public sealed class TrayIcon : IDisposable
{
    private readonly AppHost _host;
    private readonly NotifyIcon _icon;
    private readonly TrayMenuWindow _menu;
    private readonly Icon _dayIcon;
    private readonly Icon _nightIcon;
    private readonly Icon _starDayIcon;
    private readonly Icon _starNightIcon;
    private readonly EventHandler _themeChanged;
    private readonly EventHandler _appearanceChanged;

    public TrayIcon(AppHost host)
    {
        _host = host;
        _menu = new TrayMenuWindow(host);
        _dayIcon = LoadIcon("Assets/app.ico");
        _nightIcon = LoadIcon("Assets/app-night.ico");
        _starDayIcon = LoadIcon("Assets/app-star.ico");
        _starNightIcon = LoadIcon("Assets/app-star-night.ico");
        _icon = new NotifyIcon
        {
            Icon = SelectIcon(host),
            Text = "Astra Search",
            Visible = true
        };
        _themeChanged = (_, _) => ApplyTheme();
        _appearanceChanged = (_, _) => ApplyTheme();
        host.Theme.Changed += _themeChanged;
        host.AppearanceChanged += _appearanceChanged;
        _icon.MouseUp += (_, args) =>
        {
            if (args.Button is MouseButtons.Left or MouseButtons.Right)
            {
                ShowMenu();
            }
        };
        _icon.DoubleClick += (_, _) => _host.ShowPage("home");
    }

    public void ShowMenu() => _menu.ShowMenu();

    public void Notify(string title, string message)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => Notify(title, message)));
            return;
        }

        try
        {
            _icon.ShowBalloonTip(5000, title, message, ToolTipIcon.Info);
        }
        catch
        {
            // Notifications are optional; never let them break a watch run.
        }
    }

    private void ApplyTheme()
    {
        try
        {
            _icon.Icon = SelectIcon(_host);
        }
        catch
        {
            // The tray icon is decorative; never let a theme change break it.
        }
    }

    private Icon SelectIcon(AppHost host)
    {
        var star = string.Equals(host.Settings.CursorStyle, "star", StringComparison.OrdinalIgnoreCase);
        if (star)
        {
            return host.Theme.IsNight ? _starNightIcon : _starDayIcon;
        }

        return host.Theme.IsNight ? _nightIcon : _dayIcon;
    }

    private static Icon LoadIcon(string resource)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/{resource}", UriKind.Absolute);
            var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (stream is not null)
            {
                using (stream)
                {
                    return new Icon(stream);
                }
            }
        }
        catch
        {
            // Fall through to the executable icon.
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var icon = Icon.ExtractAssociatedIcon(exe);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
            // Fall through.
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        _host.Theme.Changed -= _themeChanged;
        _host.AppearanceChanged -= _appearanceChanged;
        _icon.Visible = false;
        _icon.Dispose();
        _dayIcon.Dispose();
        _nightIcon.Dispose();
        _starDayIcon.Dispose();
        _starNightIcon.Dispose();
        _menu.Close();
    }
}
