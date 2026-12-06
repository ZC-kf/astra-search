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
using AstraSearch.Windows.Win32;

namespace AstraSearch.Windows.Hotkeys;

public sealed class HotkeyPressedEventArgs(int id) : EventArgs
{
    public int Id { get; } = id;
}

public sealed class GlobalHotkeyService : IDisposable
{
    private readonly MessageWindow _window;
    private readonly Dictionary<int, HotkeyGesture> _registered = [];
    private int _nextId = 0x4000;

    public GlobalHotkeyService()
    {
        _window = new MessageWindow(this);
        _window.CreateHandle(new CreateParams { Caption = "AstraSearch.HotkeyWindow" });
    }

    public event EventHandler<HotkeyPressedEventArgs>? Pressed;

    public int Register(string gestureText, out string? error)
    {
        if (!HotkeyGesture.TryParse(gestureText, out var gesture, out error) || gesture is null)
        {
            return 0;
        }

        var id = _nextId++;
        if (!NativeMethods.RegisterHotKey(_window.Handle, id, gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey))
        {
            error = "热键冲突：该组合已被系统或其他程序占用。";
            return 0;
        }

        _registered[id] = gesture;
        error = null;
        return id;
    }

    /// <summary>
    /// Tests a gesture with the OS without keeping a binding. Used by settings
    /// for the fill hotkey, which is only registered during an active fill.
    /// </summary>
    public bool Probe(string gestureText, out string? error)
    {
        if (!HotkeyGesture.TryParse(gestureText, out var gesture, out error) || gesture is null)
        {
            return false;
        }

        var id = _nextId++;
        if (!NativeMethods.RegisterHotKey(_window.Handle, id, gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey))
        {
            error = "热键冲突：该组合已被系统或其他程序占用。";
            return false;
        }

        NativeMethods.UnregisterHotKey(_window.Handle, id);
        error = null;
        return true;
    }

    /// <summary>Registers the new gesture first; on failure the old binding is kept.</summary>
    public bool TryReplace(ref int currentId, string gestureText, out string? error)
    {
        var newId = Register(gestureText, out error);
        if (newId == 0)
        {
            return false;
        }

        if (currentId != 0)
        {
            Unregister(currentId);
        }

        currentId = newId;
        return true;
    }

    public void Unregister(int id)
    {
        if (id == 0)
        {
            return;
        }

        NativeMethods.UnregisterHotKey(_window.Handle, id);
        _registered.Remove(id);
    }

    public string? GetDisplay(int id) => _registered.TryGetValue(id, out var gesture) ? gesture.Display : null;

    public void Dispose()
    {
        foreach (var id in _registered.Keys.ToArray())
        {
            NativeMethods.UnregisterHotKey(_window.Handle, id);
        }

        _registered.Clear();
        _window.DestroyHandle();
    }

    private void OnHotkey(int id) => Pressed?.Invoke(this, new HotkeyPressedEventArgs(id));

    private sealed class MessageWindow(GlobalHotkeyService owner) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                owner.OnHotkey(m.WParam.ToInt32());
            }

            base.WndProc(ref m);
        }
    }
}

public sealed record HotkeyGesture(uint Modifiers, uint VirtualKey, string Display)
{
    public static bool TryParse(string text, out HotkeyGesture? gesture, out string? error)
    {
        gesture = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "快捷键不能为空。";
            return false;
        }

        var parts = text.Split(['+', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            error = "快捷键至少需要一个修饰键和一个主键，例如 Ctrl+Shift+F8。";
            return false;
        }

        uint modifiers = 0;
        var keyText = parts[^1];
        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "shift":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "alt":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "win":
                case "meta":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                default:
                    error = $"无法识别修饰键：{parts[i]}";
                    return false;
            }
        }

        if (modifiers == 0)
        {
            error = "快捷键至少需要一个修饰键。";
            return false;
        }

        if (keyText.Length == 1 && char.IsDigit(keyText[0]))
        {
            keyText = "D" + keyText;
        }

        if (!Enum.TryParse<Keys>(keyText, ignoreCase: true, out var key) ||
            key is Keys.None or Keys.Control or Keys.Shift or Keys.Alt)
        {
            error = $"无法识别主键：{keyText}";
            return false;
        }

        gesture = new HotkeyGesture(modifiers, (uint)key, NormalizeDisplay(parts));
        return true;
    }

    private static string NormalizeDisplay(string[] parts) =>
        string.Join("+", parts.Select(p => p.Length == 1 ? p.ToUpperInvariant() : p[..1].ToUpperInvariant() + p[1..].ToLowerInvariant()));
}
