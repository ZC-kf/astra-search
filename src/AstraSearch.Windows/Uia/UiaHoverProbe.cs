// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows.Automation;
using AstraSearch.Core.Model;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Windows.Uia;

/// <summary>One hover candidate under the physical pointer.</summary>
public sealed record UiaHoverTarget(
    PixelRect Bounds,
    string Role,
    string Name,
    nint WindowHandle);

/// <summary>
/// Finds the smallest UI Automation element under a screen point without
/// touching the source window's focus or input queue. The selection overlay
/// is topmost, so this intentionally starts from the underlying top-level
/// window instead of AutomationElement.FromPoint, which would return Astra's
/// own overlay.
/// </summary>
public sealed class UiaHoverProbe
{
    private const int MaxNodes = 900;
    private const int MaxDepth = 18;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(220);

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<UiaHoverTarget?> ProbeAsync(
        int screenX,
        int screenY,
        CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var task = Task.Run(
                () => Probe(screenX, screenY, cancellationToken),
                CancellationToken.None);
            try
            {
                return await task.WaitAsync(ReadTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static UiaHoverTarget? Probe(int screenX, int screenY, CancellationToken cancellationToken)
    {
        var window = WindowInfoService.GetRootWindowUnderPoint(
            screenX,
            screenY,
            Environment.ProcessId,
            skipAuxiliary: true);
        if (window is null || window.Handle == 0 || window.Bounds.IsEmpty)
        {
            return null;
        }

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(window.Handle);
        }
        catch
        {
            return null;
        }

        if (root is null)
        {
            return null;
        }

        var walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        AutomationElement? best = null;
        System.Windows.Rect bestBounds = System.Windows.Rect.Empty;
        var visited = 0;
        while (queue.Count > 0 && visited < MaxNodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (element, depth) = queue.Dequeue();
            visited++;

            System.Windows.Rect bounds;
            try
            {
                var current = element.Current;
                if (current.IsOffscreen)
                {
                    continue;
                }

                bounds = current.BoundingRectangle;
                if (bounds.IsEmpty || bounds.Width < 4 || bounds.Height < 4)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            if (!Contains(bounds, screenX, screenY))
            {
                continue;
            }

            if (best is null || Area(bounds) < Area(bestBounds))
            {
                best = element;
                bestBounds = bounds;
            }

            if (depth >= MaxDepth)
            {
                continue;
            }

            AutomationElement? child;
            try
            {
                child = walker.GetFirstChild(element);
            }
            catch
            {
                child = null;
            }

            while (child is not null)
            {
                queue.Enqueue((child, depth + 1));
                try
                {
                    child = walker.GetNextSibling(child);
                }
                catch
                {
                    child = null;
                }
            }
        }

        if (best is null)
        {
            return null;
        }

        // Tiny text nodes are usually glyphs. Climb to a meaningful component
        // before presenting the hover frame; a paragraph/group is easier to
        // recognize and select with one click.
        for (var i = 0; i < 4 && (bestBounds.Width < 24 || bestBounds.Height < 16); i++)
        {
            try
            {
                var parent = walker.GetParent(best);
                if (parent is null)
                {
                    break;
                }

                var parentBounds = parent.Current.BoundingRectangle;
                if (parentBounds.IsEmpty || !Contains(parentBounds, screenX, screenY))
                {
                    break;
                }

                best = parent;
                bestBounds = parentBounds;
            }
            catch
            {
                break;
            }
        }

        if (bestBounds.Width < 8 || bestBounds.Height < 6)
        {
            return null;
        }

        var role = "Element";
        var name = string.Empty;
        try
        {
            var current = best.Current;
            role = NormalizeRole(current.ControlType?.ProgrammaticName);
            name = Truncate(current.Name, 48);
        }
        catch
        {
            // The element can disappear while the overlay is moving.
        }

        var left = (int)Math.Round(bestBounds.Left);
        var top = (int)Math.Round(bestBounds.Top);
        var right = (int)Math.Round(bestBounds.Right);
        var bottom = (int)Math.Round(bestBounds.Bottom);
        if (right <= left || bottom <= top)
        {
            return null;
        }

        return new UiaHoverTarget(
            PixelRect.FromEdges(left, top, right, bottom),
            role,
            name,
            window.Handle);
    }

    private static bool Contains(System.Windows.Rect bounds, int x, int y) =>
        x >= bounds.Left && x < bounds.Right && y >= bounds.Top && y < bounds.Bottom;

    private static double Area(System.Windows.Rect bounds) =>
        Math.Max(0, bounds.Width) * Math.Max(0, bounds.Height);

    private static string NormalizeRole(string? programmaticName)
    {
        if (string.IsNullOrWhiteSpace(programmaticName))
        {
            return "Element";
        }

        var dot = programmaticName.LastIndexOf('.');
        return dot >= 0 && dot < programmaticName.Length - 1
            ? programmaticName[(dot + 1)..]
            : programmaticName;
    }

    private static string Truncate(string? value, int max)
    {
        var text = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= max ? text : text[..max] + "…";
    }
}
