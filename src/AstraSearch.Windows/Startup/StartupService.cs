// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.IO;
using System.Reflection;
using AstraSearch.Core.Contracts;

namespace AstraSearch.Windows.Startup;

public sealed class StartupService : IStartupService
{
    private readonly string _shortcutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        "AstraSearch.lnk");

    public bool IsEnabled => File.Exists(_shortcutPath);

    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            if (File.Exists(_shortcutPath))
            {
                File.Delete(_shortcutPath);
            }

            return;
        }

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("无法确定当前程序路径。");
        }

        var shellType = Type.GetTypeFromProgID("WScript.Shell")
                        ?? throw new InvalidOperationException("WScript.Shell 不可用。");
        var shell = Activator.CreateInstance(shellType) ?? throw new InvalidOperationException("无法创建快捷方式服务。");
        try
        {
            dynamic dynamicShell = shell;
            dynamic shortcut = dynamicShell.CreateShortcut(_shortcutPath);
            shortcut.TargetPath = exePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty;
            shortcut.Description = "Astra Search";
            shortcut.IconLocation = exePath + ",0";
            shortcut.Save();
        }
        finally
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(shell))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
        }
    }
}
