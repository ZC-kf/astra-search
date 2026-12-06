// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace AstraSearch.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var uninstall = e.Args.Any(arg => string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase))
            || string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "Uninstall", StringComparison.OrdinalIgnoreCase);
        string? updateTarget = null;
        for (var index = 0; index < e.Args.Length; index++)
        {
            if (string.Equals(e.Args[index], "--update", StringComparison.OrdinalIgnoreCase) &&
                index + 1 < e.Args.Length)
            {
                updateTarget = e.Args[index + 1];
                break;
            }
        }

        MainWindow = new MainWindow(uninstall, updateTarget);
        MainWindow.Show();
    }
}
