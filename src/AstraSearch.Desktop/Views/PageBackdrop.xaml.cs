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

namespace AstraSearch.Desktop.Views;

public partial class PageBackdrop : UserControl
{
    private ThemeService? _theme;

    public PageBackdrop()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _theme = ThemeService.Current;
        if (_theme is null)
        {
            return;
        }

        _theme.Changed += OnThemeChanged;
        Apply(_theme.IsNight);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_theme is not null)
        {
            _theme.Changed -= OnThemeChanged;
            _theme = null;
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Apply(_theme?.IsNight == true);

    private void Apply(bool night)
    {
        Paper.Visibility = night ? Visibility.Collapsed : Visibility.Visible;
        Night.Visibility = night ? Visibility.Visible : Visibility.Collapsed;
    }
}
