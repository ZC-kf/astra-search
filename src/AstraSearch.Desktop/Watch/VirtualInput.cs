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
using System.Windows.Automation;
using AstraSearch.Core.Model;

namespace AstraSearch.Desktop.Watch;

/// <summary>
/// Sends input to the window under a point with window messages instead of
/// moving the system cursor or using the foreground keyboard. This keeps the
/// user's physical mouse and keyboard usable while the watch Agent operates.
/// </summary>
public static class VirtualInput
{
    public static bool Click(int screenX, int screenY)
    {
        return Click(screenX, screenY, nint.Zero);
    }

    /// <summary>
    /// Click at a screen point, preferring the automation tree of
    /// <paramref name="preferredWindow"/>. A topmost Astra panel must not be
    /// picked as the target when it happens to overlap the watched region.
    /// </summary>
    public static bool Click(int screenX, int screenY, nint preferredWindow)
    {
        preferredWindow = preferredWindow != nint.Zero
            ? preferredWindow
            : FindUnderlyingWindow(screenX, screenY);
        if (TryUiaClick(screenX, screenY, preferredWindow))
        {
            Thread.Sleep(90);
            return true;
        }

        var target = TargetAt(screenX, screenY, preferredWindow);
        if (target == nint.Zero)
        {
            return false;
        }

        var client = ToClient(target, screenX, screenY);
        var point = MakePoint(client.X, client.Y);
        Post(target, WmMouseMove, 0, point);
        Thread.Sleep(24);
        Post(target, WmLButtonDown, MkLButton, point);
        Thread.Sleep(35);
        Post(target, WmLButtonUp, 0, point);
        Thread.Sleep(90);
        return true;
    }

    public static bool Type(int screenX, int screenY, string text)
    {
        return Type(screenX, screenY, text, null, nint.Zero);
    }

    public static bool Type(int screenX, int screenY, string text, PixelRect? searchBounds)
    {
        return Type(screenX, screenY, text, searchBounds, nint.Zero);
    }

    public static bool Type(int screenX, int screenY, string text, PixelRect? searchBounds, nint preferredWindow)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        preferredWindow = preferredWindow != nint.Zero
            ? preferredWindow
            : FindUnderlyingWindow(screenX, screenY);
        if (TryUiaSetText(screenX, screenY, text, preferredWindow) ||
            TryUiaSetTextNear(screenX, screenY, text, searchBounds, preferredWindow))
        {
            Thread.Sleep(60);
            return true;
        }

        var target = TargetAt(screenX, screenY, preferredWindow);
        if (target == nint.Zero)
        {
            return false;
        }

        // Fallback for windows that do not expose a UIA value pattern.
        // No clipboard and no global keyboard hook are involved.
        var ok = true;
        foreach (var character in text)
        {
            ok &= Post(target, WmChar, character, 1);
            Thread.Sleep(8);
        }

        return ok;
    }

    public static bool Scroll(int screenX, int screenY, double notches)
    {
        return Scroll(screenX, screenY, notches, nint.Zero);
    }

    public static bool Scroll(int screenX, int screenY, double notches, nint preferredWindow)
    {
        preferredWindow = preferredWindow != nint.Zero
            ? preferredWindow
            : FindUnderlyingWindow(screenX, screenY);
        if (TryUiaScroll(screenX, screenY, notches, preferredWindow))
        {
            Thread.Sleep(120);
            return true;
        }

        var target = TargetAt(screenX, screenY, preferredWindow);
        if (target == nint.Zero)
        {
            return false;
        }

        var delta = (int)Math.Round(Math.Clamp(notches, -5, 5) * 120);
        var packed = (nint)(delta << 16);
        var ok = Post(target, WmMouseWheel, packed, MakePoint(screenX, screenY));
        Thread.Sleep(120);
        return ok;
    }

    public static bool Key(int screenX, int screenY, ushort virtualKey)
    {
        return Key(screenX, screenY, virtualKey, nint.Zero);
    }

    public static bool Key(int screenX, int screenY, ushort virtualKey, nint preferredWindow)
    {
        preferredWindow = preferredWindow != nint.Zero
            ? preferredWindow
            : FindUnderlyingWindow(screenX, screenY);
        var target = TargetAt(screenX, screenY, preferredWindow);
        if (target == nint.Zero)
        {
            return false;
        }

        var ok = Post(target, WmKeyDown, virtualKey, 1);
        Thread.Sleep(35);
        ok &= Post(target, WmKeyUp, virtualKey, unchecked((nint)0xC0000001));
        Thread.Sleep(35);
        return ok;
    }

    private static bool TryUiaClick(int screenX, int screenY, nint preferredWindow)
    {
        try
        {
            var element = preferredWindow != nint.Zero
                ? FindInWindow(preferredWindow, screenX, screenY, IsClickable)
                : AutomationElement.FromPoint(new System.Windows.Point(screenX, screenY));
            if (element is null)
            {
                return false;
            }

            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invokeObject) && invokeObject is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }

            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggleObject) && toggleObject is TogglePattern toggle)
            {
                toggle.Toggle();
                return true;
            }

            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selectObject) && selectObject is SelectionItemPattern select)
            {
                select.Select();
                return true;
            }

            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expandObject) && expandObject is ExpandCollapsePattern expand)
            {
                if (expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                {
                    expand.Expand();
                    return true;
                }
            }

            // A text field has no invoke action, but focusing it is enough for
            // a following `type` action. Focus changes only the input target;
            // the physical mouse position stays untouched.
            if (element.Current.ControlType == ControlType.Edit ||
                element.Current.ControlType == ControlType.Document)
            {
                element.SetFocus();
                return true;
            }
        }
        catch
        {
            // UIA is best-effort; fall through to window messages.
        }

        return false;
    }

    private static bool IsClickable(AutomationElement element)
    {
        try
        {
            if (element.Current.IsOffscreen ||
                !element.Current.IsEnabled ||
                element.Current.BoundingRectangle.IsEmpty)
            {
                return false;
            }

            return element.TryGetCurrentPattern(InvokePattern.Pattern, out _) ||
                   element.TryGetCurrentPattern(TogglePattern.Pattern, out _) ||
                   element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _) ||
                   element.Current.ControlType == ControlType.Edit ||
                   element.Current.ControlType == ControlType.Document;
        }
        catch
        {
            // Transient web elements can disappear while walking the tree.
        }

        return false;
    }

    /// <summary>
    /// Find the smallest actionable descendant of one source window that
    /// contains the point. Unlike AutomationElement.FromPoint this cannot pick
    /// up a topmost Astra overlay sitting over the watched region.
    /// </summary>
    private static AutomationElement? FindInWindow(
        nint hwnd,
        int screenX,
        int screenY,
        Func<AutomationElement, bool> predicate)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null)
            {
                return null;
            }

            var candidates = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            AutomationElement? best = null;
            var bestArea = double.MaxValue;
            foreach (AutomationElement candidate in candidates)
            {
                try
                {
                    var rect = candidate.Current.BoundingRectangle;
                    if (rect.IsEmpty ||
                        screenX < rect.Left ||
                        screenX > rect.Right ||
                        screenY < rect.Top ||
                        screenY > rect.Bottom ||
                        !predicate(candidate))
                    {
                        continue;
                    }

                    var area = rect.Width * rect.Height;
                    if (area < bestArea)
                    {
                        bestArea = area;
                        best = candidate;
                    }
                }
                catch
                {
                    // Skip elements that changed while the tree was walked.
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryUiaSetText(int screenX, int screenY, string text, nint preferredWindow)
    {
        try
        {
            var element = preferredWindow != nint.Zero
                ? FindInWindow(preferredWindow, screenX, screenY, IsEditable)
                : AutomationElement.FromPoint(new System.Windows.Point(screenX, screenY));
            if (element is null)
            {
                return false;
            }

            if (element.Current.ControlType != ControlType.Edit || element.Current.IsPassword)
            {
                // Never write into a password field, and do not write a whole
                // Document; only real non-secret edit controls are safe targets.
                return false;
            }

            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valueObject) && valueObject is ValuePattern value &&
                !value.Current.IsReadOnly)
            {
                value.SetValue(text);
                return true;
            }
        }
        catch
        {
            // Read-only or transient elements fall through to messages.
        }

        return false;
    }

    private static bool IsEditable(AutomationElement element)
    {
        try
        {
            return !element.Current.IsOffscreen &&
                   element.Current.IsEnabled &&
                   element.Current.ControlType == ControlType.Edit &&
                   !element.Current.IsPassword;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryUiaSetTextNear(int screenX, int screenY, string text, PixelRect? searchBounds, nint preferredWindow)
    {
        if (searchBounds is not { IsEmpty: false } bounds)
        {
            return false;
        }

        try
        {
            var targetProcess = TargetProcessAt(screenX, screenY, preferredWindow);
            var root = preferredWindow != nint.Zero
                ? AutomationElement.FromHandle(preferredWindow)
                : AutomationElement.RootElement;
            if (root is null)
            {
                return false;
            }

            var edits = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            AutomationElement? best = null;
            var bestDistance = double.MaxValue;
            foreach (AutomationElement candidate in edits)
            {
                try
                {
                    if (candidate.Current.IsOffscreen || !candidate.Current.IsEnabled || candidate.Current.IsPassword)
                    {
                        continue;
                    }

                    if (targetProcess != 0 && candidate.Current.ProcessId != targetProcess)
                    {
                        continue;
                    }

                    var rect = candidate.Current.BoundingRectangle;
                    if (rect.IsEmpty ||
                        rect.Right <= bounds.Left ||
                        rect.Left >= bounds.Right ||
                        rect.Bottom <= bounds.Top ||
                        rect.Top >= bounds.Bottom)
                    {
                        continue;
                    }

                    if (!candidate.TryGetCurrentPattern(ValuePattern.Pattern, out var valueObject) ||
                        valueObject is not ValuePattern value ||
                        value.Current.IsReadOnly)
                    {
                        continue;
                    }

                    var centerX = rect.Left + rect.Width / 2;
                    var centerY = rect.Top + rect.Height / 2;
                    var distance = Math.Pow(centerX - screenX, 2) + Math.Pow(centerY - screenY, 2);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = candidate;
                    }
                }
                catch
                {
                    // Skip transient UIA elements.
                }
            }

            if (best is not null &&
                best.TryGetCurrentPattern(ValuePattern.Pattern, out var bestObject) &&
                bestObject is ValuePattern bestValue &&
                !bestValue.Current.IsReadOnly)
            {
                bestValue.SetValue(text);
                return true;
            }
        }
        catch
        {
            // UIA search is best-effort; callers fall back to WM_CHAR.
        }

        return false;
    }

    private static uint TargetProcessAt(int screenX, int screenY, nint preferredWindow)
    {
        var target = preferredWindow != nint.Zero
            ? preferredWindow
            : TargetAt(screenX, screenY, nint.Zero);
        if (target == nint.Zero)
        {
            return 0;
        }

        GetWindowThreadProcessId(target, out var processId);
        return processId;
    }

    private static bool TryUiaScroll(int screenX, int screenY, double notches, nint preferredWindow)
    {
        try
        {
            var element = preferredWindow != nint.Zero
                ? FindInWindow(preferredWindow, screenX, screenY, HasScrollPattern)
                : AutomationElement.FromPoint(new System.Windows.Point(screenX, screenY));
            if (element is null || !element.TryGetCurrentPattern(ScrollPattern.Pattern, out var scrollObject) || scrollObject is not ScrollPattern scroll)
            {
                return false;
            }

            var direction = notches >= 0 ? ScrollAmount.LargeIncrement : ScrollAmount.LargeDecrement;
            var times = Math.Clamp((int)Math.Ceiling(Math.Abs(notches)), 1, 5);
            for (var i = 0; i < times; i++)
            {
                scroll.Scroll(ScrollAmount.NoAmount, direction);
                Thread.Sleep(80);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasScrollPattern(AutomationElement element)
    {
        try
        {
            return !element.Current.IsOffscreen &&
                   element.TryGetCurrentPattern(ScrollPattern.Pattern, out _);
        }
        catch
        {
            return false;
        }
    }

    private static nint TargetAt(int screenX, int screenY, nint preferredWindow)
    {
        if (preferredWindow != nint.Zero)
        {
            return preferredWindow;
        }

        var point = new POINT { X = screenX, Y = screenY };
        var target = WindowFromPoint(point);
        if (target == nint.Zero)
        {
            return nint.Zero;
        }

        // A disabled or invisible child cannot process input; use its root
        // window as a safe fallback.
        if (!IsWindowEnabled(target) || !IsWindowVisible(target))
        {
            var root = GetAncestor(target, GaRoot);
            return root != nint.Zero && IsWindowVisible(root) ? root : nint.Zero;
        }

        return target;
    }

    /// <summary>
    /// Find the first non-Astra window below the point. This is used for fixed
    /// screen regions where the watch panel may overlap the watched area; the
    /// panel itself must never become the click target.
    /// </summary>
    private static nint FindUnderlyingWindow(int screenX, int screenY)
    {
        var point = new POINT { X = screenX, Y = screenY };
        var current = WindowFromPoint(point);
        current = current != nint.Zero ? GetAncestor(current, GaRoot) : nint.Zero;
        for (var guard = 0; guard < 12 && current != nint.Zero; guard++)
        {
            GetWindowThreadProcessId(current, out var processId);
            if (processId != (uint)Environment.ProcessId)
            {
                return current;
            }

            current = GetWindow(current, GwHwndNext);
        }

        return nint.Zero;
    }

    private static POINT ToClient(nint window, int screenX, int screenY)
    {
        var point = new POINT { X = screenX, Y = screenY };
        ScreenToClient(window, ref point);
        return point;
    }

    private static nint MakePoint(int x, int y) =>
        (nint)((uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16));

    private static bool Post(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            return PostMessage(window, message, wParam, lParam);
        }
        catch
        {
            return false;
        }
    }

    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmMouseWheel = 0x020A;
    private const uint WmChar = 0x0102;
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const nint MkLButton = 0x0001;
    private const uint GaRoot = 2;
    private const uint GwHwndNext = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint window, ref POINT point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
