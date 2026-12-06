// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Collections.Concurrent;
using System.Windows.Automation;
using AstraSearch.Core.Contracts;

namespace AstraSearch.Windows.Uia;

/// <summary>
/// All UIA calls run on one dedicated MTA thread. The write path re-reads the
/// focused element immediately before SetValue and reads it back afterwards.
/// </summary>
public sealed class UiaFillService : IFillService, IDisposable
{
    private readonly BlockingCollection<Action> _jobs = new();
    private readonly Thread _thread;
    private bool _disposed;

    public UiaFillService()
    {
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "AstraSearch.UIA"
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public Task<FillTarget?> GetFocusedTargetAsync(CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<FillTarget?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            try
            {
                completion.TrySetResult(ReadFocusedTarget());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        return completion.Task.WaitAsync(cancellationToken);
    }

    public Task<FillWriteResult> WriteAsync(
        FillTarget target,
        string text,
        CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<FillWriteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            try
            {
                completion.TrySetResult(WriteCore(target, text));
            }
            catch (Exception ex)
            {
                completion.TrySetResult(new FillWriteResult(false, true, ex.Message));
            }
        });
        return completion.Task.WaitAsync(cancellationToken);
    }

    private FillWriteResult WriteCore(FillTarget expected, string text)
    {
        var focused = ReadFocusedTarget();
        if (focused is null)
        {
            return new FillWriteResult(false, false, "没有可写入的焦点控件。");
        }

        if (focused.WindowHandle != expected.WindowHandle ||
            focused.ProcessId != expected.ProcessId ||
            !focused.RuntimeId.SequenceEqual(expected.RuntimeId))
        {
            return new FillWriteResult(false, false, "焦点或控件已变化，未写入。");
        }

        if (!focused.IsWritableEmptySingleLine)
        {
            return new FillWriteResult(false, false, "目标已不可写或不再为空。");
        }

        var element = AutomationElement.FocusedElement;
        if (element is null)
        {
            return new FillWriteResult(false, false, "无法读取焦点控件。");
        }

        if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject) ||
            patternObject is not ValuePattern valuePattern)
        {
            return new FillWriteResult(false, false, "目标控件不支持 ValuePattern。");
        }

        if (valuePattern.Current.IsReadOnly || !string.IsNullOrEmpty(valuePattern.Current.Value))
        {
            return new FillWriteResult(false, false, "目标控件已只读或已有内容。");
        }

        valuePattern.SetValue(text);
        Thread.Sleep(40);

        try
        {
            var after = AutomationElement.FocusedElement;
            if (after is null || !after.TryGetCurrentPattern(ValuePattern.Pattern, out var afterObject) ||
                afterObject is not ValuePattern afterPattern)
            {
                return new FillWriteResult(false, true, "写入后无法回读。");
            }

            var actual = afterPattern.Current.Value;
            return string.Equals(actual, text, StringComparison.Ordinal)
                ? new FillWriteResult(true, false, null)
                : new FillWriteResult(false, true, "回读内容与预期不一致。");
        }
        catch (ElementNotAvailableException)
        {
            return new FillWriteResult(false, true, "写入后控件已消失，结果待核实。");
        }
    }

    private static FillTarget? ReadFocusedTarget()
    {
        AutomationElement? element;
        try
        {
            element = AutomationElement.FocusedElement;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }

        if (element is null)
        {
            return null;
        }

        try
        {
            var current = element.Current;
            var value = string.Empty;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject) &&
                patternObject is ValuePattern valuePattern)
            {
                value = valuePattern.Current.Value ?? string.Empty;
            }

            return new FillTarget(
                (nint)current.NativeWindowHandle,
                current.ProcessId,
                current.ProcessId > 0 ? SafeProcessName(current.ProcessId) : "unknown",
                SafeWindowTitle((nint)current.NativeWindowHandle),
                element.GetRuntimeId() ?? [],
                current.ControlType?.ProgrammaticName ?? "unknown",
                current.Name ?? string.Empty,
                current.IsEnabled,
                current.IsOffscreen,
                current.IsPassword,
                element.TryGetCurrentPattern(ValuePattern.Pattern, out var p) && p is ValuePattern vp && vp.Current.IsReadOnly,
                element.TryGetCurrentPattern(ValuePattern.Pattern, out _),
                value,
                IsSingleLineControl(current));
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static bool IsSingleLineControl(AutomationElement.AutomationElementInformation current)
    {
        // UIA does not expose a multiline flag consistently. Restrict to Edit
        // controls and let the two-step confirmation guard the actual write.
        return current.ControlType == ControlType.Edit;
    }

    private static string SafeProcessName(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch
        {
            return "unknown";
        }
    }

    private static string SafeWindowTitle(nint hwnd)
    {
        try
        {
            var element = AutomationElement.FromHandle(hwnd);
            return element?.Current.Name ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private void Enqueue(Action action)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(UiaFillService));
        }

        _jobs.Add(action);
    }

    private void Run()
    {
        foreach (var job in _jobs.GetConsumingEnumerable())
        {
            job();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _jobs.CompleteAdding();
    }
}
