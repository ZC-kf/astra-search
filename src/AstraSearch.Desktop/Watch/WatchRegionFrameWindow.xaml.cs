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
using System.Windows.Interop;
using AstraSearch.Core.Model;
using AstraSearch.Desktop.Overlay;

namespace AstraSearch.Desktop.Watch;

/// <summary>
/// A click-through outline drawn just outside the watched region. The border
/// is deliberately outside the captured pixels so it can never become part of
/// a screenshot or an Agent result.
/// </summary>
public sealed partial class WatchRegionFrameWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    public WatchRegionFrameWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == nint.Zero)
            {
                return;
            }

            var style = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExNoActivate | WsExToolWindow);
        };
    }

    public void ShowFor(PixelRect region)
    {
        if (!IsVisible)
        {
            Show();
        }

        Update(region);
    }

    public void Update(PixelRect region)
    {
        if (region.IsEmpty)
        {
            return;
        }

        // Keep the outline outside the selected pixels. It remains a pure
        // visual hint and does not intercept mouse or keyboard input.
        WindowPositioner.SetBoundsPhysical(
            this,
            new PixelRect(region.Left - 2, region.Top - 2, region.Width + 4, region.Height + 4),
            noActivate: true);
    }

    public void CloseWithoutNotify()
    {
        try
        {
            Close();
        }
        catch
        {
            // The window can already be closing during shutdown.
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hwnd, int index, int value);
}
