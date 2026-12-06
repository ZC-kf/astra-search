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

namespace AstraSearch.Desktop.Overlay;

public static class WindowPositioner
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    public static void SetBoundsPhysical(Window window, PixelRect bounds, bool noActivate)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var flags = SwpShowWindow | (noActivate ? SwpNoActivate : 0);
        SetWindowPos(handle, HwndTopmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
    }

    public static void SetLocationPhysical(Window window, int x, int y, bool noActivate)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var flags = SwpNoSize | SwpShowWindow | (noActivate ? SwpNoActivate : 0);
        SetWindowPos(handle, HwndTopmost, x, y, 0, 0, flags);
    }
}
