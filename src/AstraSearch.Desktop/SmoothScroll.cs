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
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AstraSearch.Desktop;

/// <summary>
/// Gives the settings page a short, eased wheel scroll. WPF's default wheel
/// step jumps several lines at a time at 150% DPI; a small interpolated step
/// makes long forms easier to scan while nested lists keep their own wheel.
/// </summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScroll),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private sealed class ScrollState
    {
        public DispatcherTimer? Timer;
        public double Target;
    }

    private static readonly Dictionary<ScrollViewer, ScrollState> States = [];

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer scroll)
        {
            return;
        }

        scroll.PreviewMouseWheel -= OnPreviewMouseWheel;
        scroll.PreviewMouseLeftButtonDown -= OnPreviewMouseDown;
        scroll.Unloaded -= OnUnloaded;
        if (e.NewValue is true)
        {
            scroll.PreviewMouseWheel += OnPreviewMouseWheel;
            scroll.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
            scroll.Unloaded += OnUnloaded;
            EnsureState(scroll);
        }
        else
        {
            Stop(scroll);
            States.Remove(scroll);
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll || e.Handled || scroll.ScrollableHeight <= 0)
        {
            return;
        }

        // Let an inner list scroll itself first. Only the outer settings
        // surface uses the eased path.
        for (DependencyObject? current = e.OriginalSource as DependencyObject;
             current is not null && !ReferenceEquals(current, scroll);
             current = GetParent(current))
        {
            if (current is ScrollViewer)
            {
                return;
            }
        }

        var state = EnsureState(scroll);
        var step = e.Delta / 120.0 * 64.0;
        if (state.Timer is null)
        {
            // A guide or a page switch may have moved the scrollbar without
            // going through the wheel path; anchor the next step to the real
            // offset instead of an old target.
            state.Target = scroll.VerticalOffset;
        }

        state.Target = Math.Clamp(state.Target - step, 0, scroll.ScrollableHeight);
        state.Timer ??= CreateTimer(scroll, state);
        if (!state.Timer.IsEnabled)
        {
            state.Timer.Start();
        }

        e.Handled = true;
    }

    private static DependencyObject? GetParent(DependencyObject current) =>
        current is Visual
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);

    private static DispatcherTimer CreateTimer(ScrollViewer scroll, ScrollState state)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        timer.Tick += (_, _) =>
        {
            if (!scroll.IsVisible)
            {
                Stop(scroll);
                return;
            }

            var remaining = state.Target - scroll.VerticalOffset;
            if (Math.Abs(remaining) < 0.5)
            {
                scroll.ScrollToVerticalOffset(state.Target);
                Stop(scroll);
                return;
            }

            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + remaining * 0.32);
        };
        return timer;
    }

    private static ScrollState EnsureState(ScrollViewer scroll)
    {
        if (!States.TryGetValue(scroll, out var state))
        {
            state = new ScrollState();
            States[scroll] = state;
        }

        return state;
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ScrollViewer scroll)
        {
            Stop(scroll);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer scroll)
        {
            Stop(scroll);
            // The static dictionary otherwise keeps the whole visual tree
            // alive after SettingsView is released and rebuilt.
            States.Remove(scroll);
        }
    }

    private static void Stop(ScrollViewer scroll)
    {
        if (!States.TryGetValue(scroll, out var state))
        {
            return;
        }

        state.Timer?.Stop();
        state.Timer = null;
        state.Target = scroll.VerticalOffset;
    }
}
