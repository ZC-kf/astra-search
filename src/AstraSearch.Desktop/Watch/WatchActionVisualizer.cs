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
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using AstraSearch.Desktop.Overlay;

namespace AstraSearch.Desktop.Watch;

/// <summary>
/// Short-lived, click-through feedback for an Agent action. It is deliberately
/// a separate topmost window and is hidden before every capture, so the
/// resulting screenshots contain only the target application.
/// </summary>
public sealed class WatchActionVisualizer
{
    public const string WindowTag = "AstraWatchActionVisualizer";
    private static readonly HashSet<nint> Handles = [];

    private Window? _window;
    private Canvas? _canvas;
    private DispatcherTimer? _closeTimer;

    public void ShowClick(int screenX, int screenY, string label = "点击") =>
        Show(screenX, screenY, label, "●");

    public void ShowType(int screenX, int screenY) =>
        Show(screenX, screenY, "输入", "⌨");

    public void ShowScroll(int screenX, int screenY, double amount) =>
        Show(screenX, screenY, amount >= 0 ? "向下滚动" : "向上滚动", "↕");

    public void ShowKey(int screenX, int screenY, string key) =>
        Show(screenX, screenY, key, "⌘");

    public void HideForCapture()
    {
        Invoke(() => _window?.Hide());
    }

    public void Close()
    {
        Invoke(() =>
        {
            _closeTimer?.Stop();
            _closeTimer = null;
            if (_window is not null)
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
                if (handle != nint.Zero)
                {
                    Handles.Remove(handle);
                }

                _window.Close();
            }

            _window = null;
            _canvas = null;
        });
    }

    public static bool IsVisualizerHandle(nint hwnd) => Handles.Contains(hwnd);

    private void Show(int screenX, int screenY, string label, string glyph)
    {
        Invoke(() =>
        {
            EnsureWindow();
            if (_window is null || _canvas is null)
            {
                return;
            }

            _closeTimer?.Stop();
            _canvas.Children.Clear();

            var ring = new Ellipse
            {
                Width = 28,
                Height = 28,
                Stroke = (Brush)Application.Current.FindResource("AccentBrush"),
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(28, 224, 96, 63)),
                Opacity = 0.9
            };
            var scale = new ScaleTransform(0.6, 0.6, 14, 14);
            ring.RenderTransform = scale;
            Canvas.SetLeft(ring, 70);
            Canvas.SetTop(ring, 31);
            _canvas.Children.Add(ring);

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 22, 20, 19)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Opacity = 0.92
            };
            var text = new TextBlock
            {
                Text = glyph + "  " + label,
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            badge.Child = text;
            Canvas.SetLeft(badge, 88);
            Canvas.SetTop(badge, 18);
            _canvas.Children.Add(badge);

            WindowPositioner.SetLocationPhysical(
                _window,
                Math.Max(0, screenX - 70),
                Math.Max(0, screenY - 35),
                noActivate: true);
            if (!_window.IsVisible)
            {
                _window.Show();
            }

            _window.Topmost = true;
            var grow = new DoubleAnimation(0.6, 1.5, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var fade = new DoubleAnimation(0.9, 0, TimeSpan.FromMilliseconds(700))
            {
                BeginTime = TimeSpan.FromMilliseconds(120)
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(UIElement.OpacityProperty, fade);

            _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _closeTimer.Tick += (_, _) =>
            {
                _closeTimer?.Stop();
                _window?.Hide();
            };
            _closeTimer.Start();
        });
    }

    private void EnsureWindow()
    {
        if (_window is not null)
        {
            return;
        }

        _canvas = new Canvas { Background = Brushes.Transparent };
        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            Tag = WindowTag,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            Width = 300,
            Height = 92,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = _canvas
        };
        _window.SourceInitialized += (_, _) =>
        {
            if (new System.Windows.Interop.WindowInteropHelper(_window).Handle is var handle && handle != nint.Zero)
            {
                Handles.Add(handle);
                var style = GetWindowLong(handle, GwlExStyle);
                SetWindowLong(handle, GwlExStyle,
                    style | WsExTransparent | WsExNoActivate | WsExToolWindow);
            }
        };
    }

    private static void Invoke(Action action)
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        if (application.Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            application.Dispatcher.BeginInvoke(action);
        }
    }

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hwnd, int index, int value);
}
