// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows.Forms;
using AstraSearch.Core.Model;

namespace AstraSearch.Windows.Win32;

public sealed record MonitorSnapshot(string DeviceName, PixelRect Bounds, PixelRect WorkingArea, uint Dpi)
{
    public double Scale => Dpi / 96.0;
}

public static class MonitorService
{
    public static IReadOnlyList<MonitorSnapshot> GetAll()
    {
        var result = new List<MonitorSnapshot>();
        foreach (var screen in Screen.AllScreens)
        {
            var bounds = PixelRect.FromEdges(
                screen.Bounds.Left,
                screen.Bounds.Top,
                screen.Bounds.Right,
                screen.Bounds.Bottom);
            var work = PixelRect.FromEdges(
                screen.WorkingArea.Left,
                screen.WorkingArea.Top,
                screen.WorkingArea.Right,
                screen.WorkingArea.Bottom);

            var point = new NativeMethods.POINT { X = bounds.Left + 1, Y = bounds.Top + 1 };
            var monitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var dpi = 96u;
            if (monitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 &&
                dpiX > 0)
            {
                dpi = dpiX;
            }

            result.Add(new MonitorSnapshot(screen.DeviceName, bounds, work, dpi));
        }

        return result;
    }

    public static MonitorSnapshot FromPoint(int x, int y)
    {
        var point = new NativeMethods.POINT { X = x, Y = y };
        var monitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST);
        foreach (var snapshot in GetAll())
        {
            if (snapshot.Bounds.Contains(x, y))
            {
                return snapshot;
            }
        }

        if (monitor != IntPtr.Zero)
        {
            var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(monitor, ref info))
            {
                var bounds = PixelRect.FromEdges(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
                NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _);
                return new MonitorSnapshot("unknown", bounds, bounds, dpiX == 0 ? 96 : dpiX);
            }
        }

        return GetAll().First();
    }
}
