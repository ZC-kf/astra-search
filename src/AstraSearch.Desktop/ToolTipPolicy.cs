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

namespace AstraSearch.Desktop;

/// <summary>
/// Applies the user's hover-hint preference to every currently open window.
/// WPF does not inherit ToolTipService.IsEnabled through a Window, so this
/// recursively updates the visual tree instead of setting only the root.
/// </summary>
public static class ToolTipPolicy
{
    public static void ApplyToOpenWindows(bool enabled)
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        foreach (Window window in application.Windows)
        {
            Apply(window, enabled);
        }
    }

    public static void Apply(DependencyObject root, bool enabled)
    {
        if (root is FrameworkElement element)
        {
            ToolTipService.SetIsEnabled(element, enabled);
        }

        if (root is not Visual && root is not System.Windows.Media.Media3D.Visual3D)
        {
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            Apply(VisualTreeHelper.GetChild(root, index), enabled);
        }
    }
}
