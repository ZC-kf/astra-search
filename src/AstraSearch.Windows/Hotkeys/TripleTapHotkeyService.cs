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
using System.Windows.Forms;
using AstraSearch.Core.Settings;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Windows.Hotkeys;

/// <summary>
/// Detects the alternate gesture per action: hold one key, then tap a second
/// key three times inside a two-second window. The hook is passive; it never
/// swallows the keys used for the gesture.
/// </summary>
public sealed class TripleTapHotkeyService : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(2);
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly List<BindingState> _bindings = [];
    private IntPtr _hook;
    private bool _paused;
    private bool _disposed;

    public TripleTapHotkeyService()
    {
        _proc = HookCallback;
        try
        {
            _hook = NativeMethods.SetWindowsHookEx(
                NativeMethods.WH_KEYBOARD_LL,
                _proc,
                NativeMethods.GetModuleHandle(null),
                0);
            if (_hook == IntPtr.Zero)
            {
                LastError = "组合触发键盘钩子安装失败，可能被安全软件阻止。";
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    public event EventHandler<TripleTapTriggeredEventArgs>? Triggered;
    public string? LastError { get; private set; }
    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>Temporarily stop detecting while a settings field records a key.</summary>
    public void DisableForCapture()
    {
        _paused = true;
        ResetAll();
    }

    public bool Configure(IEnumerable<TripleTapProfile> profiles, out string? error)
    {
        error = null;
        var next = new List<BindingState>();
        foreach (var profile in profiles)
        {
            if (!profile.Enabled)
            {
                continue;
            }

            if (!TryParseKey(profile.HoldKey, out var hold, out var holdError))
            {
                error = $"{profile.Name} 的按住键无法识别：{holdError}";
                return false;
            }

            if (!TryParseKey(profile.TapKey, out var tap, out var tapError))
            {
                error = $"{profile.Name} 的连点键无法识别：{tapError}";
                return false;
            }

            if (hold == tap)
            {
                error = $"{profile.Name} 的按住键和连点键不能相同。";
                return false;
            }

            if (next.Any(item => item.HoldKey == hold && item.TapKey == tap))
            {
                error = $"{profile.Name} 与另一个组合触发重复，请换一组按键。";
                return false;
            }

            next.Add(new BindingState(profile.Clone(), hold, tap));
        }

        _bindings.Clear();
        _bindings.AddRange(next);
        _paused = false;
        ResetAll();
        return true;
    }

    /// <summary>Legacy single-gesture entry used by older callers.</summary>
    public bool Configure(bool enabled, string holdKey, string tapKey, out string? error) =>
        Configure(
            [
                new TripleTapProfile
                {
                    Id = "default",
                    Name = "组合触发",
                    HoldKey = holdKey,
                    TapKey = tapKey,
                    Enabled = enabled
                }
            ],
            out error);

    public static bool TryParseKey(string? text, out int virtualKey, out string? error)
    {
        virtualKey = 0;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "按键不能为空。";
            return false;
        }

        var value = text.Trim();
        if (value.Equals("ctrl", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("control", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x11;
            return true;
        }

        if (value.Equals("shift", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x10;
            return true;
        }

        if (value.Equals("alt", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x12;
            return true;
        }

        if (value.Equals("win", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("meta", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x5B;
            return true;
        }

        if (value.Length == 1 && char.IsDigit(value[0]))
        {
            value = "D" + value;
        }

        if (Enum.TryParse<Keys>(value, ignoreCase: true, out var key) &&
            key is not Keys.None and not Keys.Control and not Keys.Shift and not Keys.Alt)
        {
            virtualKey = (int)key;
            return true;
        }

        error = "请填写 Ctrl、Shift、Alt、Win 或一个按键名，例如 Q、F8。";
        return false;
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && !_paused && !_disposed && _bindings.Count > 0)
            {
                var data = System.Runtime.InteropServices.Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var down = wParam.ToInt32() is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
                var up = wParam.ToInt32() is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;
                if (down || up)
                {
                    OnKey((int)data.vkCode, down);
                }
            }
        }
        catch
        {
            // A low-level hook must never let an exception cross the OS boundary.
        }

        return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void OnKey(int virtualKey, bool down)
    {
        var matched = false;
        foreach (var binding in _bindings)
        {
            if (IsHoldKey(binding.HoldKey, virtualKey))
            {
                matched = true;
                binding.HoldDown = down;
                if (!down)
                {
                    Reset(binding);
                }

                continue;
            }

            if (virtualKey != binding.TapKey)
            {
                continue;
            }

            matched = true;
            if (down)
            {
                if (binding.TapDown)
                {
                    continue;
                }

                binding.TapDown = true;
                if (!binding.HoldDown || binding.Fired)
                {
                    continue;
                }

                var now = Stopwatch.GetTimestamp();
                if (binding.TapCount == 0 || Stopwatch.GetElapsedTime(binding.WindowStarted, now) > Window)
                {
                    binding.WindowStarted = now;
                    binding.TapCount = 0;
                }

                binding.TapCount++;
                if (binding.TapCount < 3)
                {
                    continue;
                }

                binding.Fired = true;
                binding.TapCount = 0;
                RaiseTriggered(binding);
            }
            else
            {
                binding.TapDown = false;
            }
        }

        if (down && !matched)
        {
            // An unrelated key breaks the sequence for every binding.
            foreach (var binding in _bindings)
            {
                Reset(binding);
            }
        }
    }

    private void RaiseTriggered(BindingState binding)
    {
        try
        {
            Triggered?.Invoke(this, new TripleTapTriggeredEventArgs(binding.Profile.Id, binding.Profile.Name));
        }
        catch
        {
            // Ignore subscriber failures.
        }
    }

    private static bool IsHoldKey(int holdKey, int virtualKey)
    {
        if (holdKey == 0x11)
        {
            return virtualKey is 0x11 or 0xA2 or 0xA3;
        }

        if (holdKey == 0x10)
        {
            return virtualKey is 0x10 or 0xA0 or 0xA1;
        }

        if (holdKey == 0x12)
        {
            return virtualKey is 0x12 or 0xA4 or 0xA5;
        }

        if (holdKey == 0x5B)
        {
            return virtualKey is 0x5B or 0x5C;
        }

        return virtualKey == holdKey;
    }

    private void ResetAll()
    {
        foreach (var binding in _bindings)
        {
            Reset(binding);
        }
    }

    private static void Reset(BindingState binding)
    {
        binding.HoldDown = false;
        binding.TapDown = false;
        binding.TapCount = 0;
        binding.Fired = false;
        binding.WindowStarted = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _paused = true;
        _bindings.Clear();
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private sealed class BindingState(TripleTapProfile profile, int holdKey, int tapKey)
    {
        public TripleTapProfile Profile { get; } = profile;
        public int HoldKey { get; } = holdKey;
        public int TapKey { get; } = tapKey;
        public bool HoldDown { get; set; }
        public bool TapDown { get; set; }
        public int TapCount { get; set; }
        public long WindowStarted { get; set; }
        public bool Fired { get; set; }
    }
}

public sealed record TripleTapTriggeredEventArgs(string Id, string Name);
