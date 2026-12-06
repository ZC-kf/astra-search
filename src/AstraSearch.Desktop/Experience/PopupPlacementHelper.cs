// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Keeps toolbar-owned flyouts inside the same monitor as their anchor.
/// A popup opened from the model/copy button near a screen edge otherwise
/// extends under the taskbar or onto the neighbouring monitor.
/// </summary>
internal static class PopupPlacementHelper
{
    private const double EdgeMargin = 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

    public static void Clamp(Popup popup, FrameworkElement anchor, double gap = 6)
    {
        if (popup.Child is null)
        {
            return;
        }

        var window = Window.GetWindow(anchor);
        if (window is null || !GetWindowRect(new WindowInteropHelper(window).Handle, out var windowRect))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(anchor);
        var scale = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        var local = anchor.TransformToAncestor(window).Transform(new Point(0, 0));
        var anchorLeft = windowRect.Left + (int)Math.Round(local.X * scale);
        var anchorTop = windowRect.Top + (int)Math.Round(local.Y * scale);
        var anchorHeight = (int)Math.Ceiling(anchor.ActualHeight * scale);

        popup.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var popupWidth = (int)Math.Ceiling(popup.Child.DesiredSize.Width * scale);
        var popupHeight = (int)Math.Ceiling(popup.Child.DesiredSize.Height * scale);
        if (popupWidth <= 0 || popupHeight <= 0)
        {
            return;
        }

        var monitor = MonitorService.FromPoint(anchorLeft, anchorTop);
        var work = monitor.WorkingArea;
        var gapPx = (int)Math.Ceiling(gap * scale);
        var belowTop = windowRect.Bottom + gapPx;
        var aboveTop = windowRect.Top - popupHeight - gapPx;
        var belowFits = belowTop + popupHeight <= work.Bottom - EdgeMargin;
        var aboveFits = aboveTop >= work.Top + EdgeMargin;
        var preferAbove = window is SelectionToolbarWindow toolbar && toolbar.PreferFlyoutAbove();
        var useAbove = preferAbove ? aboveFits || !belowFits : !belowFits && aboveFits;

        popup.Placement = useAbove ? PlacementMode.Top : PlacementMode.Bottom;
        popup.VerticalOffset = useAbove
            ? (double)(windowRect.Top - gapPx - anchorTop) / scale
            : (double)(windowRect.Bottom + gapPx - anchorTop - anchorHeight) / scale;

        var minLeft = work.Left + EdgeMargin;
        var maxLeft = Math.Max(minLeft, work.Right - popupWidth - EdgeMargin);
        var desiredLeft = Math.Clamp(anchorLeft, minLeft, maxLeft);
        popup.HorizontalOffset = (desiredLeft - anchorLeft) / scale;
    }

    public static void PlaceContextMenu(ContextMenu menu, FrameworkElement anchor, double gap = 6)
    {
        if (Window.GetWindow(anchor) is not SelectionToolbarWindow toolbar)
        {
            return;
        }

        var local = anchor.TransformToAncestor(toolbar).Transform(new Point(0, 0));
        menu.PlacementTarget = toolbar;
        menu.Placement = toolbar.PreferFlyoutAbove() ? PlacementMode.Top : PlacementMode.Bottom;
        menu.HorizontalOffset = local.X;
        menu.VerticalOffset = toolbar.PreferFlyoutAbove() ? -gap : gap;
    }
}
