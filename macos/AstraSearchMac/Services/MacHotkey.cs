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

namespace AstraSearch.Mac.Services;

/// <summary>
/// Registers the Carbon global hotkey Option+Command+A. Carbon's hotkey API
/// still works in current macOS and does not require an event tap; the app
/// must be running for the shortcut to be delivered.
/// </summary>
public static class MacHotkey
{
    private const uint CmdKey = 0x0100;
    private const uint OptionKey = 0x0800;
    private const uint KeyA = 0;

    public static IDisposable? TryRegister(Action pressed, out string error)
    {
        error = string.Empty;
        if (!OperatingSystem.IsMacOS())
        {
            error = "全局快捷键仅在 macOS 上启用。";
            return null;
        }

        try
        {
            var registration = new Registration(pressed);
            if (!registration.Register())
            {
                registration.Dispose();
                error = "无法注册 ⌥⌘A，可能已被其他应用占用。";
                return null;
            }

            return registration;
        }
        catch (Exception ex)
        {
            error = "无法注册全局快捷键：" + ex.GetType().Name;
            return null;
        }
    }

    private sealed class Registration : IDisposable
    {
        private readonly Action _pressed;
        private readonly EventHandlerProc _handler;
        private IntPtr _hotKeyRef;
        private IntPtr _handlerRef;
        private bool _registered;

        public Registration(Action pressed)
        {
            _pressed = pressed;
            _handler = OnEvent;
        }

        public bool Register()
        {
            var target = GetApplicationEventTarget();
            if (target == IntPtr.Zero)
            {
                return false;
            }

            var type = new EventTypeSpec
            {
                EventClass = 0x6B657962, // 'keyb'
                EventKind = 5            // kEventHotKeyPressed
            };
            var status = InstallEventHandler(
                target,
                _handler,
                1,
                [type],
                IntPtr.Zero,
                out _handlerRef);
            if (status != 0)
            {
                return false;
            }

            var hotKeyId = new EventHotKeyID
            {
                Signature = 0x41535452, // 'ASTR'
                Id = 1
            };
            status = RegisterEventHotKey(
                KeyA,
                CmdKey | OptionKey,
                hotKeyId,
                target,
                0,
                out _hotKeyRef);
            if (status != 0)
            {
                RemoveEventHandler(_handlerRef);
                _handlerRef = IntPtr.Zero;
                return false;
            }

            _registered = true;
            return true;
        }

        private int OnEvent(IntPtr nextHandler, IntPtr theEvent, IntPtr userData)
        {
            try
            {
                _pressed();
            }
            catch
            {
                // The hotkey callback must not throw through the native event
                // loop. The UI surface reports any capture error separately.
            }

            return 0;
        }

        public void Dispose()
        {
            if (_registered && _hotKeyRef != IntPtr.Zero)
            {
                UnregisterEventHotKey(_hotKeyRef);
                _hotKeyRef = IntPtr.Zero;
                _registered = false;
            }

            if (_handlerRef != IntPtr.Zero)
            {
                RemoveEventHandler(_handlerRef);
                _handlerRef = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHotKeyID
    {
        public uint Signature;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTypeSpec
    {
        public uint EventClass;
        public uint EventKind;
    }

    private delegate int EventHandlerProc(IntPtr nextHandler, IntPtr theEvent, IntPtr userData);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern IntPtr GetApplicationEventTarget();

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int InstallEventHandler(
        IntPtr target,
        EventHandlerProc handler,
        uint numTypes,
        EventTypeSpec[] typeList,
        IntPtr userData,
        out IntPtr handlerRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int RemoveEventHandler(IntPtr handlerRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int RegisterEventHotKey(
        uint keyCode,
        uint modifiers,
        EventHotKeyID hotKeyId,
        IntPtr target,
        uint options,
        out IntPtr hotKeyRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);
}
