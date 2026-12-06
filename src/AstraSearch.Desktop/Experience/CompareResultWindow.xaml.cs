// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Desktop.Experience;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Desktop.Overlay;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Mode 2: a copy of the frozen selection below the original. The copy has the
/// same annotation anchors, so the user can compare source and answer without
/// covering the original.
/// </summary>
public partial class CompareResultWindow : Window
{
    private readonly AppHost _host;
    private PixelRect _selection;
    private double _imageScale = 1;

    public int BottomPhysical { get; private set; }

    public event EventHandler? CloseRequested;

    public CompareResultWindow(AppHost host)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _host = host;
    }

    public void ShowFor(SelectionSession session, PixelRect selection)
    {
        _selection = selection;
        BottomPhysical = 0;
        var image = session.Image;
        if (image is null || image.IsEmpty)
        {
            Hide();
            return;
        }

        var monitor = MonitorService.FromPoint(selection.Left, selection.Top);
        var scale = 96.0 / monitor.Dpi;
        var maxWidth = Math.Min(640, monitor.Bounds.Width * scale * 0.55);
        var displayWidth = Math.Min(maxWidth, Math.Max(340, selection.Width * scale));
        _imageScale = displayWidth / image.Width;
        var displayHeight = image.Height * _imageScale;

        // A tall selection must not make the comparison window taller than the
        // monitor. Keep the whole window reachable, preserving aspect ratio.
        var maxDisplayHeight = Math.Max(180, (monitor.WorkingArea.Height / scale) - 68);
        if (displayHeight > maxDisplayHeight)
        {
            var fit = maxDisplayHeight / displayHeight;
            displayHeight = maxDisplayHeight;
            displayWidth *= fit;
            _imageScale *= fit;
        }

        PreviewImage.Source = BitmapSourceFactory.FromCaptured(image);
        PreviewImage.Width = displayWidth;
        PreviewImage.Height = displayHeight;
        PreviewImage.Stretch = Stretch.Fill;
        ResultLayer.Width = displayWidth;
        ResultLayer.Height = displayHeight;
        Width = displayWidth + 24;
        Height = displayHeight + 64;
        WindowPlacement.FitInsideWorkArea(this, monitor, 340, 280);

        RefreshResult(session);
        var appearing = !IsVisible;
        if (appearing)
        {
            Show();
        }

        UpdateLayout();
        PositionNearSelection(monitor, displayWidth, displayHeight);
    }

    private void RefreshResult(SelectionSession session)
    {
        ResultLayer.Children.Clear();
        var results = session.PreviousResults
            .Where(previous => !previous.IsEmpty)
            .Concat(session.Result is { IsEmpty: false } current ? new[] { current } : Array.Empty<SelectionResult>())
            .ToArray();
        if (results.Length == 0)
        {
            return;
        }

        var cards = new List<Rect>();
        foreach (var result in results)
        {
            foreach (var item in result.Items)
            {
                var local = item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines);
                var source = local is { IsEmpty: false } bounds
                    ? new Rect(bounds.Left * _imageScale, bounds.Top * _imageScale, Math.Max(1, bounds.Width * _imageScale), Math.Max(1, bounds.Height * _imageScale))
                    : new Rect(6, ResultLayer.Height * 0.6, Math.Max(1, ResultLayer.Width - 12), 1);

                var card = BuildCard(item, source.Height, result.Kind);
                var width = Math.Min(380, Math.Max(250, ResultLayer.Width - 16));
                card.Width = width;
                card.Measure(new Size(width, double.PositiveInfinity));
                var height = Math.Min(card.DesiredSize.Height, 210);
                var x = Math.Clamp(source.Left, 6, Math.Max(6, ResultLayer.Width - width - 6));
                var y = source.Bottom + 6;
                if (y + height > ResultLayer.Height - 6)
                {
                    y = Math.Max(6, source.Top - height - 6);
                }

                foreach (var previous in cards)
                {
                    if (new Rect(x, y, width, height).IntersectsWith(previous))
                    {
                        y = Math.Min(ResultLayer.Height - height - 6, previous.Bottom + 6);
                    }
                }

                Canvas.SetLeft(card, x);
                Canvas.SetTop(card, y);
                ResultLayer.Children.Add(card);
                cards.Add(new Rect(x, y, width, height));
            }
        }
    }

    private FrameworkElement BuildCard(SelectionResultItem item, double sourceLineHeight, string resultKind)
    {
        var panel = new StackPanel();
        var translationFontSize = Math.Clamp(sourceLineHeight / 1.22, 9, 32);
        if (!string.IsNullOrWhiteSpace(item.SourceText) || !string.IsNullOrWhiteSpace(item.Question))
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Question) ? item.SourceText : item.Question,
                FontSize = 10,
                LineHeight = 14,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("InkMutedBrush"),
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        if (item.HasTranslation)
        {
            // Keep one source line as one visual line. If the translation is
            // longer than the card, reduce the type slightly instead of
            // introducing a new line that no longer matches the source shape.
            var text = item.Translation
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .DefaultIfEmpty(item.Translation.Trim())
                .Aggregate((left, right) => left + " " + right);
            const double maxTextWidth = 330;
            var translation = new TextBlock
            {
                Text = text,
                FontSize = translationFontSize,
                LineHeight = translationFontSize * 1.25,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None,
                Foreground = (Brush)FindResource("InkTextBrush"),
                ClipToBounds = true
            };
            translation.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            while (translation.FontSize > 8 && translation.DesiredSize.Width > maxTextWidth)
            {
                translation.FontSize -= 0.5;
                translation.LineHeight = translation.FontSize * 1.25;
                translation.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }
            translation.Width = maxTextWidth;
            panel.Children.Add(translation);
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text = item.Answer,
                FontSize = 12,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xEF, 0xE6))
            });
        }

        return new Border
        {
            Background = (Brush)FindResource("InkSurfaceRaisedBrush"),
            BorderBrush = (Brush)FindResource("InkAccentBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(9, 7, 9, 7),
            Child = new ScrollViewer
            {
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = panel
            }
        };
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) =>
        CloseRequested?.Invoke(this, EventArgs.Empty);

    private void PositionNearSelection(MonitorSnapshot monitor, double displayWidth, double displayHeight)
    {
        var scale = monitor.Dpi / 96.0;
        var widthPx = (int)Math.Ceiling(ActualWidth * scale);
        var heightPx = (int)Math.Ceiling(ActualHeight * scale);
        var x = _selection.Left;
        var y = _selection.Bottom + 10;
        if (y + heightPx > monitor.WorkingArea.Bottom)
        {
            y = _selection.Top - heightPx - 10;
        }

        x = Math.Clamp(x, monitor.WorkingArea.Left + 8, Math.Max(monitor.WorkingArea.Left + 8, monitor.WorkingArea.Right - widthPx - 8));
        y = Math.Clamp(y, monitor.WorkingArea.Top + 8, Math.Max(monitor.WorkingArea.Top + 8, monitor.WorkingArea.Bottom - heightPx - 8));
        WindowPositioner.SetLocationPhysical(this, x, y, noActivate: true);
        BottomPhysical = y + heightPx;
    }
}
