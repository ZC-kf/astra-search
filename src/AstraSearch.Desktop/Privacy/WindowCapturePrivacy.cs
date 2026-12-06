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

namespace AstraSearch.Desktop.Privacy;

/// <summary>
/// Applies Windows' display-affinity protection to Astra's own top-level
/// windows. The OS then omits those windows from screen captures, desktop
/// recordings and Windows Recall-style capture surfaces. This is a privacy
/// control, not process hiding: the executable, window list and data files
/// remain visible to the signed-in user and to administrators.
/// </summary>
public static class WindowCapturePrivacy
{
    private const uint WdaNone = 0;
    private const uint WdaMonitor = 1;
    private const uint WdaExcludeFromCapture = 0x11;

    private static bool _installed;
    private static bool _enabled = true;

    public static bool IsSupported =>
        Environment.OSVersion.Platform == PlatformID.Win32NT &&
        Environment.OSVersion.Version.Build >= 19041;

    public static bool Enabled => _enabled;

    /// <summary>
    /// Registers one window-class hook so every WPF window gets the affinity
    /// after its native handle exists. Safe to call more than once.
    /// </summary>
    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window)
                {
                    Apply(window);
                }
            }));
    }

    /// <summary>
    /// Applies or removes the protection for all windows currently alive.
    /// New windows pick up the current setting through the class hook.
    /// </summary>
    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (enabled)
        {
            ApplyAll();
        }
        else
        {
            ClearAll();
        }
    }

    public static void ApplyAll()
    {
        if (!_enabled || !IsSupported)
        {
            return;
        }

        foreach (var window in CurrentWindows())
        {
            Apply(window);
        }
    }

    public static void ClearAll()
    {
        foreach (var window in CurrentWindows())
        {
            Clear(window);
        }
    }

    private static IEnumerable<Window> CurrentWindows()
    {
        var application = Application.Current;
        if (application is null)
        {
            yield break;
        }

        foreach (Window window in application.Windows)
        {
            yield return window;
        }
    }

    private static void Apply(Window window)
    {
        if (!_enabled || !IsSupported)
        {
            return;
        }

        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == nint.Zero)
            {
                window.SourceInitialized += (_, _) => Apply(window);
                return;
            }

            if (!SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture))
            {
                // WDA_MONITOR is the pre-2004 fallback and still keeps the
                // normal screen-copy path from reading the window content.
                SetWindowDisplayAffinity(hwnd, WdaMonitor);
            }
        }
        catch
        {
            // A layered/transparent window can reject both affinities. The
            // window remains usable; capture exclusion is best effort.
        }
    }

    private static void Clear(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == nint.Zero)
            {
                return;
            }

            SetWindowDisplayAffinity(hwnd, WdaNone);
        }
        catch
        {
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
}
