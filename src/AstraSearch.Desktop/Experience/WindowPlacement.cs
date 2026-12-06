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
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Keeps borderless panels inside the monitor that owns their anchor. The
/// windows are deliberately small; this guard prevents a 150% display, a
/// secondary monitor, or a very short work area from clipping the footer.
/// </summary>
public static class WindowPlacement
{
    public static void FitInsideWorkArea(Window window, MonitorSnapshot monitor, double minWidth = 320, double minHeight = 260)
    {
        const double margin = 12;
        var scale = monitor.Dpi / 96.0;
        var availableWidth = Math.Max(minWidth, (monitor.WorkingArea.Width - margin * 2) / scale);
        var availableHeight = Math.Max(minHeight, (monitor.WorkingArea.Height - margin * 2) / scale);

        if (window.Width > availableWidth)
        {
            window.Width = availableWidth;
        }

        if (window.Height > availableHeight)
        {
            window.Height = availableHeight;
        }

        window.MaxWidth = Math.Max(window.MinWidth, availableWidth);
        window.MaxHeight = Math.Max(window.MinHeight, availableHeight);
    }
}
