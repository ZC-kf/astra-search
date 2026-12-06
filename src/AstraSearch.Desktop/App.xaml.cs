// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace AstraSearch.Desktop;

public partial class App : Application
{
    private const string MutexName = @"Local\AstraSearch.SingleInstance.v1";
    private const string ShowEventName = @"Local\AstraSearch.ShowWindow.v1";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _registeredWait;

    public AppHost? Host { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Use hardware rendering when available. The old process-wide software
        // switch made the full-screen frozen overlay and page transitions stutter
        // badly on 2x 2560x1600 displays. Layered WPF windows still render through
        // DWM; if a machine has no usable GPU, WPF falls back on its own.
        RenderOptions.ProcessRenderMode = RenderMode.Default;
        base.OnStartup(e);
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                EventWaitHandle.OpenExisting(ShowEventName).Set();
            }
            catch
            {
                // The first instance may be shutting down.
            }

            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(() => Host?.ShowPage("home"))),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        Host = new AppHost();
        AstraSearch.Desktop.Privacy.WindowCapturePrivacy.Install();
        AstraSearch.Desktop.Privacy.WindowCapturePrivacy.SetEnabled(Host.Settings.ProtectWindowsFromCapture);
        // The workspace is created on demand. A tray-only start must not
        // decode page backgrounds or build the full XAML tree just to sit
        // idle in the tray; the selection path never needs MainWindow.

        SystemEvents.SessionSwitch += OnSessionSwitch;
        if (Host.IsFirstRun)
        {
            // A fresh install opens the workspace and the offline new-user
            // document once; later launches stay tray-first.
            Host.ShowPage("home");
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Host?.ShowNewbieDocs();
            }));
        }
        else if (e.Args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase)))
        {
            Host.ShowPage("home");
        }
        else
        {
            var page = e.Args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
            if (page is not null && page.Length > 7)
            {
                Host.ShowPage(page[7..]);
            }
            else
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    if (Host?.Main is null)
                    {
                        AppHost.TrimWorkingSet();
                    }
                }));
            }
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Host?.Diagnostics.Write("ui.unhandled", new { error = args.Exception.GetType().Name });
            Host?.ShowMessage("出现未处理的错误", args.Exception.Message);
            args.Handled = true;
        };
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            Host?.Watch.Stop("锁屏，监看已停止");
            Host?.ClearSession();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _registeredWait?.Unregister(null);
        _showEvent?.Dispose();
        Host?.Dispose();
        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
            // Not the owner.
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
