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
using System.Windows.Automation;
using AstraSearch.Core.Model;
using AstraSearch.Core.Watch;

namespace AstraSearch.Windows.Uia;

/// <summary>
/// Reads a small, filtered UI Automation tree from the watched window. This is
/// a structured read-only channel: it does not focus the source, move the
/// pointer or inject input. It is meant to supplement OCR with real control
/// names, roles and bounds, which makes button/edit targeting both faster and
/// more accurate for Win32 and Chromium windows.
/// </summary>
public sealed class UiaSnapshotService
{
    private const int MaxNodes = 900;
    private const int MaxAnchors = 160;
    private const int MaxTextLength = 24_000;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(650);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private WatchUiSnapshot _last = WatchUiSnapshot.Empty;

    public async Task<WatchUiSnapshot> CaptureAsync(
        nint hwnd,
        PixelRect region,
        CancellationToken cancellationToken = default)
    {
        if (hwnd == 0 || region.IsEmpty)
        {
            return WatchUiSnapshot.Empty;
        }

        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return _last;
        }

        try
        {
            var started = Stopwatch.StartNew();
            var task = Task.Run(() => Read(hwnd, region, cancellationToken), CancellationToken.None);
            try
            {
                var snapshot = await task.WaitAsync(ReadTimeout, cancellationToken).ConfigureAwait(false);
                _last = snapshot with { ElapsedMs = started.ElapsedMilliseconds };
                return _last;
            }
            catch (TimeoutException)
            {
                // A large browser tree can exceed the budget. Keep the watch
                // loop moving; the next sample will try again.
                return _last with { Error = "控件树读取超时" };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return _last with { Error = ex.GetType().Name };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static WatchUiSnapshot Read(nint hwnd, PixelRect region, CancellationToken cancellationToken)
    {
        var root = AutomationElement.FromHandle(hwnd);
        if (root is null)
        {
            return WatchUiSnapshot.Empty with { Error = "找不到来源窗口的控件树" };
        }

        var walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        var first = SafeFirstChild(walker, root);
        while (first is not null)
        {
            queue.Enqueue((first, 1));
            first = SafeNextSibling(walker, first);
        }

        var anchors = new List<WatchTextAnchor>();
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visited = 0;
        var matches = 0;
        while (queue.Count > 0 && visited < MaxNodes && matches < MaxAnchors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (element, depth) = queue.Dequeue();
            visited++;
            try
            {
                var current = element.Current;
                if (current.IsOffscreen)
                {
                    // Still walk its children: some web controls report the
                    // container as offscreen while their visible descendants
                    // are on screen.
                }
                else
                {
                    var bounds = current.BoundingRectangle;
                    if (!bounds.IsEmpty && bounds.Width > 1 && bounds.Height > 1)
                    {
                        var left = (int)Math.Round(bounds.Left);
                        var top = (int)Math.Round(bounds.Top);
                        var width = (int)Math.Round(bounds.Width);
                        var height = (int)Math.Round(bounds.Height);
                        var elementRect = new PixelRect(left, top, width, height);
                        var visible = elementRect.Intersect(region);
                        if (!visible.IsEmpty)
                        {
                            var role = RoleName(current.ControlType);
                            var name = Clean(current.Name);
                            var value = TryGetValue(element);
                            var label = !string.IsNullOrWhiteSpace(value) ? value : name;
                            if (label.Length > 0)
                            {
                                var clipped = label.Length > 120 ? label[..120] : label;
                                var key = $"{role}|{clipped}|{left / 4}|{top / 4}";
                                if (seen.Add(key))
                                {
                                    var x = Math.Clamp(
                                        (elementRect.Left + elementRect.Width / 2.0 - region.Left) / region.Width, 0, 1);
                                    var y = Math.Clamp(
                                        (elementRect.Top + elementRect.Height / 2.0 - region.Top) / region.Height, 0, 1);
                                    anchors.Add(new WatchTextAnchor(
                                        clipped,
                                        x,
                                        y,
                                        Math.Clamp(elementRect.Width / (double)region.Width, 0, 1),
                                        Math.Clamp(elementRect.Height / (double)region.Height, 0, 1))
                                    {
                                        Role = role,
                                        AutomationId = string.IsNullOrWhiteSpace(current.AutomationId)
                                            ? null
                                            : current.AutomationId
                                    });
                                    lines.Add($"- [{role}] {clipped} → x≈{x:0.##}, y≈{y:0.##}");
                                    matches++;
                                }
                            }
                        }
                    }
                }

                if (depth < 24)
                {
                    var child = SafeFirstChild(walker, element);
                    while (child is not null)
                    {
                        queue.Enqueue((child, depth + 1));
                        child = SafeNextSibling(walker, child);
                    }
                }
            }
            catch (ElementNotAvailableException)
            {
                // The tree changed while walking; drop this branch.
            }
            catch (InvalidOperationException)
            {
                // Some providers invalidate cached properties mid-walk.
            }
        }

        var text = string.Join("\n", lines);
        if (text.Length > MaxTextLength)
        {
            text = text[..MaxTextLength];
        }

        return new WatchUiSnapshot(text, anchors, matches, 0);
    }

    private static string? TryGetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                pattern is ValuePattern valuePattern)
            {
                return Clean(valuePattern.Current.Value);
            }
        }
        catch (ElementNotAvailableException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        return null;
    }

    private static AutomationElement? SafeFirstChild(TreeWalker walker, AutomationElement element)
    {
        try
        {
            return walker.GetFirstChild(element);
        }
        catch
        {
            return null;
        }
    }

    private static AutomationElement? SafeNextSibling(TreeWalker walker, AutomationElement element)
    {
        try
        {
            return walker.GetNextSibling(element);
        }
        catch
        {
            return null;
        }
    }

    private static string RoleName(ControlType controlType) =>
        controlType?.ProgrammaticName.Replace("ControlType.", string.Empty, StringComparison.Ordinal)
        ?? "控件";

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(
                " ",
                value.Replace("\r", " ", StringComparison.Ordinal)
                    .Replace("\n", " ", StringComparison.Ordinal)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
