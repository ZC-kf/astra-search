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
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraSearch.Desktop;

/// <summary>
/// Small, consistent motion primitives for WPF surfaces. The app deliberately
/// stays quiet: short fades and a few pixels of travel, never bouncing cards
/// or long delays that get in the way of repeated keyboard workflows.
/// </summary>
public static class UiMotion
{
    public static void Enter(FrameworkElement element, double fromY = 6, int milliseconds = 180)
    {
        if (element is null)
        {
            return;
        }

        var transform = element.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }

        element.Opacity = 0;
        transform.Y = fromY;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        transform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, duration) { EasingFunction = ease });
    }

    /// <summary>
    /// Translate-only entrance for large page surfaces. A full-page opacity
    /// animation forces WPF to composite the entire visual tree into an
    /// intermediate surface on every frame; the few-pixel slide keeps the
    /// motion cue without that cost.
    /// </summary>
    public static void Slide(FrameworkElement element, double fromY = 5, int milliseconds = 150)
    {
        if (element is null)
        {
            return;
        }

        var transform = element.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }

        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1;
        transform.Y = fromY;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        transform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, duration) { EasingFunction = ease });
    }

    public static void Fade(FrameworkElement element, double from, double to, int milliseconds = 180)
    {
        if (element is null)
        {
            return;
        }

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }
    public static void PrepareWindow(Window window)
    {
        if (window is null)
        {
            return;
        }

        window.Opacity = 0;
        window.Loaded += (_, _) => WindowIn(window);
    }

    public static void WindowIn(Window window, int milliseconds = 180)
    {
        if (window is null)
        {
            return;
        }

        window.BeginAnimation(
            Window.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    /// <summary>
    /// Small pop-in for custom popup cards. The caller sets the card opacity to
    /// zero before opening the popup, so the first frame never flashes.
    /// </summary>
    public static void PopIn(FrameworkElement element, double fromY = 4, int milliseconds = 140)
    {
        if (element is null)
        {
            return;
        }

        var transform = element.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }

        element.Opacity = 0;
        transform.Y = fromY;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, duration) { EasingFunction = ease });
    }

    /// <summary>
    /// Attach the shared opening motion to a ContextMenu. The menu template
    /// names its root border MenuRoot, so the motion is clipped safely inside
    /// the popup instead of moving the popup HWND itself.
    /// </summary>
    public static void AttachMenu(ContextMenu menu)
    {
        if (menu is null)
        {
            return;
        }

        menu.Opened += (_, _) => MenuIn(menu);
    }

    public static void MenuIn(ContextMenu menu)
    {
        if (menu is null)
        {
            return;
        }

        // Do not animate the ContextMenu's own Opacity: WPF creates a separate
        // popup for it and that animation is frequently lost on the first frame.
        menu.BeginAnimation(UIElement.OpacityProperty, null);
        menu.Opacity = 1;

        if (menu.Template?.FindName("MenuRoot", menu) is FrameworkElement root)
        {
            var transform = root.RenderTransform as TranslateTransform;
            if (transform is null)
            {
                transform = new TranslateTransform();
                root.RenderTransform = transform;
            }

            root.Opacity = 0;
            transform.Y = -3;
            var duration = TimeSpan.FromMilliseconds(130);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            root.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            transform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-3, 0, duration) { EasingFunction = ease });
        }
        else
        {
            menu.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        // A short stagger makes the dropdown feel open without making the user
        // wait for a menu item to become clickable.
        var index = 0;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.BeginAnimation(UIElement.OpacityProperty, null);
            item.Opacity = 0;
            var delay = TimeSpan.FromMilliseconds(Math.Min(index * 8, 40));
            item.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(105))
                {
                    BeginTime = delay,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            index++;
        }
    }

}
