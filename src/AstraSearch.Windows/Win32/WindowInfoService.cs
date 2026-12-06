// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.Text;
using AstraSearch.Core.Model;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Windows.Win32;

public sealed record WindowSnapshot(
    nint Handle,
    int ProcessId,
    string ProcessName,
    string Title,
    PixelRect Bounds,
    PixelRect MonitorBounds,
    uint Dpi);

public static class WindowInfoService
{
    public static WindowSnapshot? GetForeground() => FromHandle(NativeMethods.GetForegroundWindow());

    public static WindowSnapshot? GetRootWindowUnderCursor()
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            return null;
        }

        return GetRootWindowUnderPoint(point.X, point.Y);
    }

    public static WindowSnapshot? GetRootWindowUnderPoint(
        int x,
        int y,
        int excludeProcessId = 0,
        bool skipAuxiliary = false)
    {
        // Scan top-level windows in z-order instead of starting at
        // WindowFromPoint. IME windows, overlays and shell helpers can sit
        // above the real app and make a watch task bind to the wrong process.
        var hwnd = NativeMethods.GetTopWindow(IntPtr.Zero);
        while (hwnd != IntPtr.Zero)
        {
            if (NativeMethods.IsWindowVisible(hwnd) &&
                !NativeMethods.IsIconic(hwnd) &&
                NativeMethods.GetWindowRect(hwnd, out var rect) &&
                x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom)
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                if (excludeProcessId == 0 || pid != excludeProcessId)
                {
                    var snapshot = FromHandle(hwnd);
                    if (!skipAuxiliary || snapshot is null || !IsAuxiliary(snapshot))
                    {
                        return snapshot;
                    }
                }
            }

            hwnd = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDNEXT);
        }

        return null;
    }

    private static bool IsAuxiliary(WindowSnapshot snapshot)
    {
        // IME/text-service and shell surfaces sit above the real application
        // and would otherwise become the watch source when a selection lands
        // over an edit field.
        var process = snapshot.ProcessName;
        var title = snapshot.Title;
        return process.Contains("MSCTFIME", StringComparison.OrdinalIgnoreCase)
               || process.Contains("TextInputHost", StringComparison.OrdinalIgnoreCase)
               || process.Contains("WindowsInputExperience", StringComparison.OrdinalIgnoreCase)
               || title.Contains("MSCTFIME", StringComparison.OrdinalIgnoreCase)
               || title.Contains("TextInputHost", StringComparison.OrdinalIgnoreCase)
               || title.Contains("Default IME", StringComparison.OrdinalIgnoreCase)
               || title.EndsWith(" IME", StringComparison.OrdinalIgnoreCase)
               || process.Contains("ctfmon", StringComparison.OrdinalIgnoreCase)
               || string.Equals(title, "Program Manager", StringComparison.OrdinalIgnoreCase);
    }

    public static WindowSnapshot? FromHandle(nint hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        var processName = "unknown";
        try
        {
            using var process = Process.GetProcessById(processId);
            processName = process.ProcessName;
        }
        catch
        {
            // Access denied or the process exited.
        }

        var length = NativeMethods.GetWindowTextLength(hwnd);
        var builder = new StringBuilder(Math.Max(0, length) + 1);
        NativeMethods.GetWindowText(hwnd, builder, builder.Capacity);

        NativeMethods.GetWindowRect(hwnd, out var rect);
        var bounds = PixelRect.FromEdges(rect.Left, rect.Top, rect.Right, rect.Bottom);

        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        var monitorBounds = bounds;
        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            monitorBounds = PixelRect.FromEdges(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        if (dpi == 0 && monitor != IntPtr.Zero && NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0)
        {
            dpi = dpiX;
        }

        return new WindowSnapshot(hwnd, processId, processName, builder.ToString(), bounds, monitorBounds, dpi == 0 ? 96u : dpi);
    }

    public static bool IsForeground(nint hwnd) => NativeMethods.GetForegroundWindow() == hwnd;

    public static PixelRect GetVirtualScreenBounds()
    {
        const int smXVirtualScreen = 76;
        const int smYVirtualScreen = 77;
        const int smCxVirtualScreen = 78;
        const int smCyVirtualScreen = 79;
        return new PixelRect(
            NativeMethods.GetSystemMetrics(smXVirtualScreen),
            NativeMethods.GetSystemMetrics(smYVirtualScreen),
            NativeMethods.GetSystemMetrics(smCxVirtualScreen),
            NativeMethods.GetSystemMetrics(smCyVirtualScreen));
    }
}
