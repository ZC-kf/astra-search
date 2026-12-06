// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;
using AstraSearch.Core.Settings;
using AstraSearch.Desktop.Experience;
using AstraSearch.Desktop.Imaging;
using AstraSearch.Windows.Uia;
using AstraSearch.Windows.Win32;

namespace AstraSearch.Desktop.Overlay;

public partial class SelectionOverlay : Window
{
    private readonly MonitorSnapshot _monitor;
    private readonly bool _night;
    private readonly string _lineStyle;
    private readonly SelectionDimSettings _dimSettings;
    private readonly Border _sizeLabel;
    private readonly Border _topDim;
    private readonly Border _bottomDim;
    private readonly Border _leftDim;
    private readonly Border _rightDim;
    private readonly Rectangle _selectionGlow;
    private readonly Rectangle _selectionFrame;
    private readonly Rectangle _hoverFrame;
    private readonly UiaHoverProbe _hoverProbe = new();
    private readonly Line[] _cornerTicks = new Line[8];
    private readonly Cursor _reticle;
    private readonly Cursor _dragCursor;
    private Image? _blurBackdrop;

    private Point _start;
    private bool _dragging;
    private bool _closing;
    private bool _resultMode;
    private bool _closeOnOutside = true;
    private bool _requireDoubleClickOutside;
    private DateTime _lastOutsideClickAt;
    private Point _lastOutsideClickPoint;
    private PixelRect? _resultSelection;
    private readonly List<UIElement> _resultVisuals = [];
    private readonly List<Rect> _resultHitRects = [];
    private readonly Rectangle[] _resizeHandles = new Rectangle[8];
    private readonly List<Rect> _resizeHitRects = [];
    private bool _resultResizing;
    private int _resizeHandle = -1;
    private Point _resizeStart;
    private Rect _resizeOriginal;
    private CancellationTokenSource? _hoverCts;
    private UiaHoverTarget? _hoverCandidate;
    private UiaHoverTarget? _pressedHover;
    private DateTime _lastHoverAt;

    public SelectionOverlay(
        MonitorSnapshot monitor,
        string cursorStyle,
        string lineStyle,
        bool night,
        CapturedImage? frozenBackdrop,
        SelectionDimSettings? dimSettings = null)
    {
        InitializeComponent();
        _dimSettings = dimSettings ?? new SelectionDimSettings();
        _dimSettings.Normalize();
        Closing += (_, e) =>
        {
            if (_closing)
            {
                return;
            }

            // Do not let the OS close the overlay behind the controller's
            // back. Route the close through the same path as Esc so _busy,
            // frozen frames and the toolbar/panel are cleaned up together.
            e.Cancel = true;
            // Close/visibility changes are not allowed inside Closing. Let
            // the current closing pass unwind, then route through Esc.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_resultMode)
                {
                    DismissRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    Cancel();
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        };
        _monitor = monitor;
        _night = night;
        _lineStyle = NormalizeLine(lineStyle);
        Width = monitor.Bounds.Width * 96.0 / monitor.Dpi;
        Height = monitor.Bounds.Height * 96.0 / monitor.Dpi;

        // Freeze the desktop before the overlay is shown. The selected area stays
        // full-colour; the four dim rectangles tint everything outside it. A
        // blurred copy of the frozen frame is shown outside the selection when
        // the user enables blur, while the selected area remains sharp.
        if (frozenBackdrop is { IsEmpty: false })
        {
            var snapshot = new Image
            {
                Source = BitmapSourceFactory.FromCaptured(frozenBackdrop),
                Width = Width,
                Height = Height,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(snapshot, 0);
            Canvas.SetTop(snapshot, 0);
            Layer.Children.Add(snapshot);

            if (_dimSettings.Enabled && _dimSettings.Blur > 0)
            {
                _blurBackdrop = new Image
                {
                    Source = snapshot.Source,
                    Width = Width,
                    Height = Height,
                    Stretch = Stretch.Fill,
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed,
                    Effect = new BlurEffect
                    {
                        Radius = _dimSettings.Blur,
                        KernelType = KernelType.Gaussian,
                        RenderingBias = RenderingBias.Performance
                    }
                };
                Canvas.SetLeft(_blurBackdrop, 0);
                Canvas.SetTop(_blurBackdrop, 0);
                Layer.Children.Add(_blurBackdrop);
            }
        }

        var dimBrush = new SolidColorBrush(ParseDimColor(_dimSettings.Color))
        {
            Opacity = _dimSettings.Enabled ? _dimSettings.Opacity : 0
        };
        _topDim = MakeDim(dimBrush);
        _bottomDim = MakeDim(dimBrush);
        _leftDim = MakeDim(dimBrush);
        _rightDim = MakeDim(dimBrush);
        Layer.Children.Add(_topDim);
        Layer.Children.Add(_bottomDim);
        Layer.Children.Add(_leftDim);
        Layer.Children.Add(_rightDim);
        SetRect(_topDim, 0, 0, Width, Height);
        if (!_dimSettings.Enabled)
        {
            _topDim.Visibility = Visibility.Collapsed;
        }

        var (lineColor, dash, thickness) = ResolveLineStyle(_lineStyle, _night);
        _selectionGlow = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromArgb(70, lineColor.R, lineColor.G, lineColor.B)),
            StrokeThickness = 6,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        _selectionFrame = new Rectangle
        {
            Stroke = new SolidColorBrush(lineColor),
            StrokeThickness = thickness,
            StrokeDashArray = dash,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            SnapsToDevicePixels = true
        };
        Layer.Children.Add(_selectionGlow);
        Layer.Children.Add(_selectionFrame);

        for (var i = 0; i < _cornerTicks.Length; i++)
        {
            var tick = new Line
            {
                Stroke = new SolidColorBrush(lineColor),
                StrokeThickness = Math.Max(1.5, thickness),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                SnapsToDevicePixels = true
            };
            _cornerTicks[i] = tick;
            Layer.Children.Add(tick);
        }

        for (var i = 0; i < _resizeHandles.Length; i++)
        {
            var handle = new Rectangle
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(lineColor),
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _resizeHandles[i] = handle;
            Layer.Children.Add(handle);
        }

        _sizeLabel = new Border
        {
            Background = night ? new SolidColorBrush(Color.FromRgb(0x17, 0x15, 0x12)) : new SolidColorBrush(Color.FromRgb(0xF2, 0xF0, 0xEA)),
            BorderBrush = new SolidColorBrush(lineColor),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 3, 8, 3),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11,
                Foreground = night ? new SolidColorBrush(Color.FromRgb(0xF3, 0xEF, 0xE6)) : new SolidColorBrush(Color.FromRgb(0x14, 0x13, 0x11))
            }
        };
        Layer.Children.Add(_sizeLabel);

        _hoverFrame = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromArgb(150, lineColor.R, lineColor.G, lineColor.B)),
            StrokeThickness = 1.1,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            SnapsToDevicePixels = true
        };
        Layer.Children.Add(_hoverFrame);

        _reticle = cursorStyle == "star" ? LoadCursor("star-reticle.cur") : LoadCursor("reticle.cur");
        _dragCursor = cursorStyle == "star" ? LoadCursor("star-dragging.cur") : LoadCursor("dragging.cur");
        Cursor = _reticle;

        KeyDown += OnKeyDown;
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += OnLostCapture;
    }

    public MonitorSnapshot Monitor => _monitor;
    public Action<string>? Trace { get; set; }

    public void ShowHint()
    {
        HintMode.Text = _lineStyle switch
        {
            "solid" => "框选 · 朱砂",
            "ink" => "框选 · 墨白",
            "dash" => "框选 · 虚线",
            _ => "框选 · 自动"
        };
        Hint.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closing || _resultMode)
            {
                return;
            }

            var cursor = System.Windows.Forms.Cursor.Position;
            RequestHover(PointFromScreen(new Point(cursor.X, cursor.Y)));
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    public event EventHandler<PixelRect>? Completed;
    public event EventHandler? Cancelled;
    public event EventHandler? DismissRequested;
    public event EventHandler? ResultInteraction;
    public event EventHandler<PixelRect>? Resized;

    public bool IsShowingResult => _resultMode;

    /// <summary>
    /// Stops the selection visuals but keeps the frozen frame on screen. The
    /// result cards are drawn above the original selection; the desktop remains
    /// frozen until the experience closes.
    /// </summary>
    public void EnterResultMode(PixelRect selection, bool closeOnOutside, bool requireDoubleClickOutside = false)
    {
        _resultMode = true;
        _resultSelection = selection;
        _closeOnOutside = closeOnOutside;
        _requireDoubleClickOutside = requireDoubleClickOutside;
        _lastOutsideClickAt = default;
        _dragging = false;
        Cursor = Cursors.Arrow;
        Hint.Visibility = Visibility.Collapsed;
        _topDim.Visibility = Visibility.Collapsed;
        _bottomDim.Visibility = Visibility.Collapsed;
        _leftDim.Visibility = Visibility.Collapsed;
        _rightDim.Visibility = Visibility.Collapsed;
        _hoverFrame.Visibility = Visibility.Collapsed;
        if (_blurBackdrop is not null)
        {
            _blurBackdrop.Visibility = Visibility.Collapsed;
            _blurBackdrop.Clip = null;
        }

        _selectionGlow.Visibility = Visibility.Collapsed;
        _selectionFrame.Visibility = Visibility.Visible;
        Panel.SetZIndex(_selectionFrame, 40);
        _selectionFrame.StrokeThickness = 1.5;
        _selectionFrame.StrokeDashArray = null;
        foreach (var tick in _cornerTicks)
        {
            tick.Visibility = Visibility.Collapsed;
        }

        _sizeLabel.Visibility = Visibility.Collapsed;
        UpdateResizeHandles();
    }

    /// <summary>Updates the result frame after the selection was re-cropped.</summary>
    public void UpdateResultSelection(PixelRect selection)
    {
        _resultSelection = selection;
        if (!_resultMode)
        {
            return;
        }

        _selectionFrame.Visibility = Visibility.Visible;
        var dip = ToDipRect(selection);
        SetRect(_selectionFrame, dip.X, dip.Y, dip.Width, dip.Height);
        UpdateResizeHandles();
    }

    public void ShowResult(SelectionSession session)
    {
        ClearResult();
        if (!_resultMode)
        {
            return;
        }

        // The frozen overlay is a single-result surface. History belongs to
        // the result page/panel; stacking previous answers here made source,
        // translation and older answers overlap into unreadable fragments.
        var results = session.Result is { IsEmpty: false } current
            ? new[] { current }
            : Array.Empty<SelectionResult>();
        if (results.Length == 0)
        {
            // A truncated JSON translation can leave an empty parsed result
            // while the stream still contains usable text. Show that text in
            // the same overlay instead of failing silently.
            if (session.Action == SelectionAction.Translate &&
                !string.IsNullOrWhiteSpace(session.CurrentAnswer))
            {
                var fallbackItem = new SelectionResultItem(
                    "translation-fallback",
                    Array.Empty<int>(),
                    null,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    session.CurrentAnswer,
                    null);
                results =
                [
                    new SelectionResult(
                        "translation",
                        session.CurrentAnswer,
                        [fallbackItem],
                        session.CurrentAnswer,
                        session.TargetLanguage)
                ];
            }
            else
            {
                return;
            }
        }

        var selection = ToDipRect(session.Rect);
        Trace?.Invoke($"stage selection={session.Rect} dip={selection} window={Width}x{Height} monitor={_monitor.Bounds} turns={results.Length}");

        if (session.OutputMode == SelectionOutputMode.Compare &&
            session.Action == SelectionAction.Translate)
        {
            AddCompareTranslation(session, selection, results);
            return;
        }

        if (session.Action == SelectionAction.Translate)
        {
            ShowTranslation(session, selection, results);
            return;
        }

        var answerItems = new List<SelectionResultItem>();
        var translationBackdropAdded = false;
        foreach (var result in results)
        {
            foreach (var item in result.Items)
            {
                // Translation is an in-place replacement: no card, no border.
                // Answer cards are placed outside the selection where the
                // original text cannot fit a long explanation.
                if (item.HasTranslation)
                {
                    if (!translationBackdropAdded)
                    {
                        AddTranslationBackdrop(session, selection);
                        translationBackdropAdded = true;
                    }

                    AddInlineTranslation(item, session, selection);
                }
                else if (!string.IsNullOrWhiteSpace(item.Answer) ||
                         !string.IsNullOrWhiteSpace(item.Question) ||
                         !string.IsNullOrWhiteSpace(item.SourceText))
                {
                    answerItems.Add(item);
                }
            }
        }

        if (answerItems.Count > 0)
        {
            AddAnswerPanel(answerItems, selection);
        }
    }

    /// <summary>
    /// Translation rendering keeps the stage to one clean layer: an opaque
    /// backdrop over the source plus only translated text. When the model did
    /// not provide reliable line bounds, render one wrapped block instead of
    /// scattering overlapping line fragments.
    /// </summary>
    private void ShowTranslation(
        SelectionSession session,
        Rect selection,
        IReadOnlyList<SelectionResult> results)
    {
        var items = results
            .SelectMany(result => result.Items)
            .Where(item => item.HasTranslation && !string.IsNullOrWhiteSpace(item.Translation))
            .OrderBy(item => (item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines))?.Top ?? double.MaxValue)
            .ThenBy(item => (item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines))?.Left ?? double.MaxValue)
            .ToArray();
        if (items.Length == 0)
        {
            return;
        }

        var hasAllBounds = items.All(item =>
            (item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines)) is { IsEmpty: false });
        var anchors = items.Select(item => ResolveAnchor(item, session, selection)).ToArray();
        var hasOverlap = false;
        for (var index = 0; index < anchors.Length && !hasOverlap; index++)
        {
            for (var other = index + 1; other < anchors.Length; other++)
            {
                if (anchors[index].IntersectsWith(anchors[other]))
                {
                    hasOverlap = true;
                    break;
                }
            }
        }
        if (!hasAllBounds || hasOverlap)
        {
            AddTranslationBlock(session, selection, items);
            return;
        }

        AddTranslationBackdrop(session, selection);
        foreach (var item in items)
        {
            AddInlineTranslation(item, session, selection);
        }
    }

    private void AddTranslationBlock(
        SelectionSession session,
        Rect selection,
        IReadOnlyList<SelectionResultItem> items)
    {
        AddTranslationBackdrop(session, selection);
        var background = SampleBackground(session.Image, null);
        var scale = 96.0 / _monitor.Dpi;
        var sourceLineHeight = items
            .Select(item => (item.SourceBounds?.Height ?? 0) * scale)
            .Where(height => height > 0)
            .DefaultIfEmpty(selection.Height / Math.Max(1, items.Count))
            .Average();
        var fontSize = TranslationFontSize(sourceLineHeight);
        var text = new TextBlock
        {
            Text = string.Join("\n", items.Select(item => item.Translation.Trim())),
            FontFamily = (FontFamily)FindResource("UiFont"),
            FontSize = fontSize,
            LineHeight = fontSize * 1.25,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            Foreground = new SolidColorBrush(ReadableInk(background)),
            IsHitTestVisible = true,
            Cursor = Cursors.Arrow,
            ClipToBounds = false
        };
        var width = Math.Max(80, selection.Width - 20);
        text.Width = width;
        text.Measure(new Size(width, double.PositiveInfinity));
        var height = Math.Max(24, text.DesiredSize.Height + 2);
        var rect = new Rect(
            selection.Left + 10,
            selection.Top + 8,
            width,
            height);
        Canvas.SetLeft(text, rect.X);
        Canvas.SetTop(text, rect.Y);
        Panel.SetZIndex(text, 30);
        Layer.Children.Add(text);
        _resultVisuals.Add(text);
        _resultHitRects.Add(rect);
    }

    /// <summary>
    /// Youdao-style comparison for translation: duplicate the frozen selection
    /// below itself and paint the translated lines over the duplicate. The
    /// original selection stays untouched.
    /// </summary>
    private void AddCompareTranslation(
        SelectionSession session,
        Rect selection,
        IReadOnlyList<SelectionResult> results)
    {
        if (session.Image is null || session.Image.IsEmpty)
        {
            return;
        }

        const double gap = 12;
        var copyWidth = Math.Max(1, selection.Width);
        var copyHeight = Math.Max(1, selection.Height);
        var copyTop = selection.Bottom + gap;
        if (copyTop + copyHeight > Height - 8)
        {
            var above = selection.Top - copyHeight - gap;
            copyTop = above >= 8 ? above : Math.Max(8, Height - copyHeight - 8);
        }

        var copyRect = new Rect(selection.Left, copyTop, copyWidth, copyHeight);
        var copy = new Image
        {
            Source = BitmapSourceFactory.FromCaptured(session.Image),
            Width = copyWidth,
            Height = copyHeight,
            Stretch = Stretch.Fill,
            IsHitTestVisible = true,
            Cursor = Cursors.Arrow
        };
        Canvas.SetLeft(copy, copyRect.Left);
        Canvas.SetTop(copy, copyRect.Top);
        Panel.SetZIndex(copy, 10);
        Layer.Children.Add(copy);
        _resultVisuals.Add(copy);
        _resultHitRects.Add(copyRect);

        var outline = new Border
        {
            Width = copyWidth,
            Height = copyHeight,
            BorderBrush = new SolidColorBrush(_night ? Color.FromRgb(0xE0, 0x60, 0x3F) : Color.FromRgb(0xC2, 0x45, 0x2D)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(outline, copyRect.Left);
        Canvas.SetTop(outline, copyRect.Top);
        Panel.SetZIndex(outline, 20);
        Layer.Children.Add(outline);
        _resultVisuals.Add(outline);

        var label = new TextBlock
        {
            Text = "对照译文",
            FontFamily = (FontFamily)FindResource("MonoFont"),
            FontSize = 9,
            Foreground = new SolidColorBrush(_night ? Color.FromRgb(0xF7, 0xF2, 0xE8) : Color.FromRgb(0x14, 0x13, 0x11)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(label, copyRect.Left + 6);
        Canvas.SetTop(label, copyRect.Top + 4);
        Panel.SetZIndex(label, 35);
        Layer.Children.Add(label);
        _resultVisuals.Add(label);

        var translationItems = results
            .SelectMany(result => result.Items)
            .Where(item => item.HasTranslation)
            .ToArray();
        if (translationItems.Length == 0)
        {
            return;
        }

        var scale = 96.0 / _monitor.Dpi;
        foreach (var item in translationItems)
        {
            var local = item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines);
            Rect target;
            if (local is { IsEmpty: false } bounds)
            {
                var left = copyRect.Left + bounds.Left * scale;
                var top = copyRect.Top + bounds.Top * scale;
                var width = Math.Max(80, copyRect.Right - left - 4);
                var lineHeight = Math.Max(14, bounds.Height * scale);
                target = new Rect(left, top, width, lineHeight);
            }
            else
            {
                target = new Rect(
                    copyRect.Left + 4,
                    copyRect.Top + 18,
                    Math.Max(80, copyRect.Width - 8),
                    Math.Max(40, copyRect.Height - 22));
            }

            var availableWidth = Math.Max(20, copyRect.Right - target.Left - 4);
            target = new Rect(
                Math.Clamp(target.Left, copyRect.Left + 2, Math.Max(copyRect.Left + 2, copyRect.Right - Math.Min(availableWidth, copyRect.Width - 4) - 2)),
                Math.Clamp(target.Top, copyRect.Top + 18, Math.Max(copyRect.Top + 18, copyRect.Bottom - 18)),
                Math.Min(target.Width, availableWidth),
                Math.Max(14, target.Height));

            var background = SampleBackground(session.Image, local);
            var foreground = ReadableInk(background);
            var fontFamily = (FontFamily)FindResource("UiFont");
            var lineText = item.Translation
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .DefaultIfEmpty(item.Translation.Trim())
                .Aggregate((left, right) => left + " " + right);
            var maxWidth = Math.Max(20, target.Width - 2);
            var fontSize = FitSingleLineFontSize(lineText, fontFamily, foreground, maxWidth, TranslationFontSize(target.Height));
            var height = Math.Max(14, target.Height);
            var text = new TextBlock
            {
                Text = lineText,
                FontFamily = fontFamily,
                FontSize = fontSize,
                LineHeight = height,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None,
                Foreground = new SolidColorBrush(foreground),
                IsHitTestVisible = false,
                Width = maxWidth,
                Height = height,
                ClipToBounds = true
            };
            var rect = new Rect(target.Left, target.Top, maxWidth, height);

            var mask = new Border
            {
                Background = new SolidColorBrush(background),
                Width = rect.Width,
                Height = rect.Height,
                IsHitTestVisible = true,
                Cursor = Cursors.Arrow
            };
            Canvas.SetLeft(mask, rect.Left);
            Canvas.SetTop(mask, rect.Top);
            Panel.SetZIndex(mask, 25);
            Layer.Children.Add(mask);
            _resultVisuals.Add(mask);

            Canvas.SetLeft(text, rect.Left + 1);
            Canvas.SetTop(text, rect.Top + 1);
            Panel.SetZIndex(text, 35);
            Layer.Children.Add(text);
            _resultVisuals.Add(text);
            _resultHitRects.Add(rect);
        }

        Trace?.Invoke($"compare.translation copy={copyRect} items={translationItems.Length}");
    }

    /// <summary>
    /// OCR line bounds are line boxes, not glyph sizes. WPF font size is
    /// roughly 1.25 line boxes, so derive the translation size from the source
    /// line instead of using one fixed size for every screenshot.
    /// </summary>
    private static double TranslationFontSize(double lineHeight) =>
        Math.Clamp(lineHeight / 1.22, 9, 32);

    private void AddTranslationBackdrop(SelectionSession session, Rect selection)
    {
        var background = SampleBackground(session.Image, null);
        var mask = new Rectangle
        {
            Fill = new SolidColorBrush(background),
            Width = Math.Max(1, selection.Width - 2),
            Height = Math.Max(1, selection.Height - 2),
            IsHitTestVisible = true,
            Cursor = Cursors.Arrow
        };
        var rect = new Rect(
            selection.Left + 1,
            selection.Top + 1,
            Math.Max(1, selection.Width - 2),
            Math.Max(1, selection.Height - 2));
        Canvas.SetLeft(mask, rect.X);
        Canvas.SetTop(mask, rect.Y);
        Panel.SetZIndex(mask, 12);
        Layer.Children.Add(mask);
        _resultVisuals.Add(mask);
        _resultHitRects.Add(rect);
    }

    private void AddInlineTranslation(SelectionResultItem item, SelectionSession session, Rect selection)
    {
        var sourceIds = item.SourceLineIds
            .Where(id => id > 0 && id <= session.OcrLines.Count)
            .ToArray();
        var translatedLines = item.Translation
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
        if (translatedLines.Length == 0)
        {
            return;
        }

        // One item per OCR line is the normal path. If a provider grouped
        // several source lines into one item, map its translated lines back to
        // the original line boxes so the shape of the selection is preserved.
        if (sourceIds.Length > 1 && translatedLines.Length == sourceIds.Length)
        {
            for (var index = 0; index < sourceIds.Length; index++)
            {
                var line = session.OcrLines[sourceIds[index] - 1];
                AddInlineTextLine(translatedLines[index], BoundsToDips(line.Bounds, selection), selection, session);
            }
            return;
        }

        // A translation that contains extra line breaks must not create extra
        // visual lines in a source line. Keep it on one row; reduce the type
        // size just enough to stay inside the same source-line width.
        var text = translatedLines.Length == 1
            ? translatedLines[0]
            : string.Join(" ", translatedLines);
        AddInlineTextLine(text, ResolveAnchor(item, session, selection), selection, session);
    }

    private Rect BoundsToDips(PixelRect bounds, Rect selection)
    {
        var scale = 96.0 / _monitor.Dpi;
        return new Rect(
            selection.Left + bounds.Left * scale,
            selection.Top + bounds.Top * scale,
            Math.Max(1, bounds.Width * scale),
            Math.Max(1, bounds.Height * scale));
    }

    private void AddInlineTextLine(string text, Rect anchor, Rect selection, SelectionSession session)
    {
        if (anchor.Width < 8 || anchor.Height < 10)
        {
            return;
        }

        // Sampling the full selection keeps all translated lines on the same
        // colour. The background was already painted by AddTranslationBackdrop.
        var foreground = ReadableInk(SampleBackground(session.Image, null));
        var fontFamily = (FontFamily)FindResource("UiFont");
        var maxWidth = Math.Max(20, Math.Min(anchor.Width, selection.Right - anchor.Left - 2));
        var fontSize = FitSingleLineFontSize(text, fontFamily, foreground, maxWidth, TranslationFontSize(anchor.Height));
        var height = Math.Max(anchor.Height, fontSize * 1.3);
        var left = Math.Clamp(anchor.Left + 1, selection.Left + 1, Math.Max(selection.Left + 1, selection.Right - maxWidth - 1));
        var top = Math.Clamp(anchor.Top, selection.Top + 1, Math.Max(selection.Top + 1, selection.Bottom - height - 1));
        var textBlock = new TextBlock
        {
            Text = text,
            FontFamily = fontFamily,
            FontSize = fontSize,
            LineHeight = height,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            TextAlignment = TextAlignment.Left,
            Foreground = new SolidColorBrush(foreground),
            Cursor = Cursors.Arrow,
            Width = maxWidth,
            Height = height,
            ClipToBounds = true
        };
        Canvas.SetLeft(textBlock, left);
        Canvas.SetTop(textBlock, top);
        Panel.SetZIndex(textBlock, 30);
        Layer.Children.Add(textBlock);
        _resultVisuals.Add(textBlock);
        _resultHitRects.Add(new Rect(left, top, maxWidth, height));
    }

    private double FitSingleLineFontSize(string text, FontFamily family, Color foreground, double maxWidth, double preferred)
    {
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var size = preferred;
        while (size > 7)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                size,
                new SolidColorBrush(foreground),
                dpi);
            if (formatted.WidthIncludingTrailingWhitespace <= maxWidth)
            {
                return size;
            }
            size -= 0.5;
        }
        return 7;
    }

    private void AddAnswerPanel(IReadOnlyList<SelectionResultItem> items, Rect selection)
    {
        const double margin = 10;
        double x;
        double y;
        double width;
        double maxHeight;

        if (selection.Left - margin * 2 >= 240)
        {
            width = Math.Min(420, selection.Left - margin * 2);
            x = selection.Left - width - margin;
            y = selection.Top;
            maxHeight = Math.Max(120, Height - y - margin);
        }
        else if (Height - selection.Bottom - margin * 2 >= 140)
        {
            width = Math.Min(420, Width - selection.Left - margin);
            x = selection.Left;
            y = selection.Bottom + margin;
            maxHeight = Math.Max(120, Height - y - margin);
        }
        else if (selection.Top - margin * 2 >= 140)
        {
            width = Math.Min(420, Width - selection.Left - margin);
            x = selection.Left;
            maxHeight = Math.Min(420, selection.Top - margin * 2);
            y = selection.Top - maxHeight - margin;
        }
        else
        {
            width = Math.Min(420, Math.Max(180, Width - selection.Right - margin * 2));
            x = selection.Right + margin;
            y = selection.Top;
            maxHeight = Math.Max(120, Height - y - margin);
        }

        var card = BuildAnswerCard(items, maxHeight);
        card.Width = Math.Max(180, width);
        card.Measure(new Size(card.Width, double.PositiveInfinity));
        var height = Math.Min(maxHeight, card.DesiredSize.Height);
        var rect = new Rect(
            Math.Clamp(x, margin, Math.Max(margin, Width - card.Width - margin)),
            Math.Clamp(y, margin, Math.Max(margin, Height - height - margin)),
            card.Width,
            height);
        card.Height = height;

        Canvas.SetLeft(card, rect.X);
        Canvas.SetTop(card, rect.Y);
        Panel.SetZIndex(card, 30);
        Layer.Children.Add(card);
        _resultVisuals.Add(card);
        _resultHitRects.Add(rect);
        Trace?.Invoke($"answer-panel x={rect.X} y={rect.Y} size={rect.Width}x{rect.Height} items={items.Count}");
    }

    private FrameworkElement BuildAnswerCard(IReadOnlyList<SelectionResultItem> items, double maxHeight)
    {
        var panel = new StackPanel();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (index > 0)
            {
                panel.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.FromArgb(0x40, 0xF3, 0xEF, 0xE6)),
                    Margin = new Thickness(0, 8, 0, 8)
                });
            }

            if (!string.IsNullOrWhiteSpace(item.Question) || !string.IsNullOrWhiteSpace(item.SourceText))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(item.Question) ? item.SourceText : item.Question,
                    FontSize = 11,
                    LineHeight = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC1, 0xB4)),
                    Margin = new Thickness(0, 0, 0, 5)
                });
            }

            var answer = new TextBlock
            {
                FontSize = 13,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xEF, 0xE6))
            };
            AnswerTextRenderer.Fill(
                answer,
                item.Answer,
                new SolidColorBrush(Color.FromRgb(0xE0, 0x60, 0x3F)));
            panel.Children.Add(answer);
        }

        var scroll = new ScrollViewer
        {
            MaxHeight = Math.Max(100, maxHeight - 24),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel
        };
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x17, 0x15, 0x12)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x60, 0x3F)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(12, 10, 12, 10),
            Child = scroll,
            Cursor = Cursors.Arrow
        };
    }

    private Color SampleBackground(CapturedImage? image, PixelRect? localBounds)
    {
        if (image is null || image.IsEmpty)
        {
            return _night
                ? Color.FromRgb(0x17, 0x15, 0x12)
                : Color.FromRgb(0xF2, 0xF0, 0xEA);
        }

        var bounds = localBounds is { IsEmpty: false } selected
            ? selected
            : new PixelRect(0, 0, image.Width, image.Height);

        var left = Math.Clamp(bounds.Left, 0, image.Width - 1);
        var top = Math.Clamp(bounds.Top, 0, image.Height - 1);
        var right = Math.Clamp(bounds.Right, left + 1, image.Width);
        var bottom = Math.Clamp(bounds.Bottom, top + 1, image.Height);
        long blue = 0;
        long green = 0;
        long red = 0;
        var count = 0;
        var stepX = Math.Max(1, (right - left) / 24);
        var stepY = Math.Max(1, (bottom - top) / 4);
        for (var y = top; y < bottom; y += stepY)
        {
            for (var x = left; x < right; x += stepX)
            {
                var offset = y * image.Stride + x * 4;
                blue += image.Bgra[offset];
                green += image.Bgra[offset + 1];
                red += image.Bgra[offset + 2];
                count++;
            }
        }

        if (count == 0)
        {
            return _night ? Color.FromRgb(0x17, 0x15, 0x12) : Color.FromRgb(0xF2, 0xF0, 0xEA);
        }

        return Color.FromArgb(
            0xFF,
            (byte)(red / count),
            (byte)(green / count),
            (byte)(blue / count));
    }

    private static Color ReadableInk(Color background)
    {
        var luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
        return luminance < 0.55
            ? Color.FromRgb(0xF7, 0xF2, 0xE8)
            : Color.FromRgb(0x14, 0x13, 0x11);
    }

    public int ResultBottomPhysical
    {
        get
        {
            if (_resultHitRects.Count == 0)
            {
                return 0;
            }

            var bottomDip = _resultHitRects.Max(rect => rect.Bottom);
            return _monitor.Bounds.Top + (int)Math.Ceiling(bottomDip * _monitor.Dpi / 96.0);
        }
    }

    /// <summary>
    /// Renders exactly what the frozen selection currently shows (original
    /// pixels plus inline translations) into a standalone bitmap. Interactive
    /// frame, handles and labels are hidden for the snapshot.
    /// </summary>
    public BitmapSource? RenderSelectionImage()
    {
        if (_resultSelection is not { IsEmpty: false } selection)
        {
            return null;
        }

        var hidden = new List<UIElement>();
        void Hide(UIElement? element)
        {
            if (element is { Visibility: Visibility.Visible })
            {
                hidden.Add(element);
                element.Visibility = Visibility.Collapsed;
            }
        }

        Hide(_selectionFrame);
        Hide(_selectionGlow);
        Hide(_sizeLabel);
        foreach (var tick in _cornerTicks)
        {
            Hide(tick);
        }

        foreach (var handle in _resizeHandles)
        {
            Hide(handle);
        }

        try
        {
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var fullWidth = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
            var fullHeight = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
            var full = new RenderTargetBitmap(fullWidth, fullHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            full.Render(Root);
            var dip = ToDipRect(selection);
            foreach (var hitRect in _resultHitRects)
            {
                dip = Rect.Union(dip, hitRect);
            }

            dip.Inflate(2, 2);
            var x = Math.Clamp((int)Math.Round(dip.X * dpi.DpiScaleX), 0, fullWidth - 1);
            var y = Math.Clamp((int)Math.Round(dip.Y * dpi.DpiScaleY), 0, fullHeight - 1);
            var w = Math.Clamp((int)Math.Round(dip.Width * dpi.DpiScaleX), 1, fullWidth - x);
            var h = Math.Clamp((int)Math.Round(dip.Height * dpi.DpiScaleY), 1, fullHeight - y);
            var cropped = new CroppedBitmap(full, new Int32Rect(x, y, w, h));
            cropped.Freeze();
            return cropped;
        }
        catch (Exception ex)
        {
            Trace?.Invoke("render.selection_failed " + ex.GetType().Name);
            return null;
        }
        finally
        {
            foreach (var element in hidden)
            {
                element.Visibility = Visibility.Visible;
            }
        }
    }

    public void ClearResult()
    {
        foreach (var visual in _resultVisuals)
        {
            Layer.Children.Remove(visual);
        }

        _resultVisuals.Clear();
        _resultHitRects.Clear();
    }

    public void PositionOnMonitor() => WindowPositioner.SetBoundsPhysical(this, _monitor.Bounds, noActivate: false);

    public void CloseWithoutNotify()
    {
        _closing = true;
        Close();
    }

    private Rect ToDipRect(PixelRect physical)
    {
        var scale = 96.0 / _monitor.Dpi;
        return new Rect(
            (physical.Left - _monitor.Bounds.Left) * scale,
            (physical.Top - _monitor.Bounds.Top) * scale,
            physical.Width * scale,
            physical.Height * scale);
    }

    private PixelRect ClipToMonitor(PixelRect physical)
    {
        var left = Math.Max(physical.Left, _monitor.Bounds.Left);
        var top = Math.Max(physical.Top, _monitor.Bounds.Top);
        var right = Math.Min(physical.Right, _monitor.Bounds.Right);
        var bottom = Math.Min(physical.Bottom, _monitor.Bounds.Bottom);
        return right - left < 2 || bottom - top < 2
            ? PixelRect.Empty
            : PixelRect.FromEdges(left, top, right, bottom);
    }

    private Rect ResolveAnchor(SelectionResultItem item, SelectionSession session, Rect selection)
    {
        var local = item.SourceBounds ?? SelectionResultParser.ResolveBounds(item, session.OcrLines);
        if (local is not { IsEmpty: false } bounds)
        {
            return new Rect(selection.Left + 8, selection.Top + selection.Height * 0.6, Math.Max(1, selection.Width - 16), 1);
        }

        var scale = 96.0 / _monitor.Dpi;
        return new Rect(
            selection.Left + bounds.Left * scale,
            selection.Top + bounds.Top * scale,
            Math.Max(1, bounds.Width * scale),
            Math.Max(1, bounds.Height * scale));
    }

    private static string NormalizeLine(string? value) =>
        value is "solid" or "ink" or "dash" ? value : "auto";

    private static (Color Color, DoubleCollection? Dash, double Thickness) ResolveLineStyle(string style, bool night) =>
        style switch
        {
            "solid" => (Color.FromRgb(0xD1, 0x4A, 0x30), null, 2.0),
            "ink" => (Color.FromRgb(0xF3, 0xEF, 0xE6), null, 1.5),
            "dash" => (Color.FromRgb(0xE0, 0x60, 0x3F), new DoubleCollection { 5, 3 }, 2.0),
            _ => (night ? Color.FromRgb(0xE0, 0x60, 0x3F) : Color.FromRgb(0xC2, 0x45, 0x2D), null, 2.0)
        };

    private static Border MakeDim(Brush brush) => new() { Background = brush, IsHitTestVisible = false };

    private static Color ParseDimColor(string? text)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(SelectionDimSettings.NormalizeColor(text));
        }
        catch
        {
            return Color.FromRgb(0x6B, 0x72, 0x80);
        }
    }

    private void RequestHover(Point point)
    {
        if (_resultMode || _dragging || _closing)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastHoverAt).TotalMilliseconds < 90)
        {
            return;
        }

        _lastHoverAt = now;
        _hoverCts?.Cancel();
        _hoverCts?.Dispose();
        var cts = new CancellationTokenSource();
        _hoverCts = cts;
        _ = ProbeHoverAsync(point, cts.Token);
    }

    private async Task ProbeHoverAsync(Point point, CancellationToken cancellationToken)
    {
        try
        {
            var scale = _monitor.Dpi / 96.0;
            var screenX = _monitor.Bounds.Left + (int)Math.Round(point.X * scale);
            var screenY = _monitor.Bounds.Top + (int)Math.Round(point.Y * scale);
            var target = await _hoverProbe.ProbeAsync(screenX, screenY, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    ApplyHover(target);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // A newer pointer position superseded this probe.
        }
        catch
        {
            // UIA is best-effort; the user can still drag a rectangle.
        }
    }

    private void ApplyHover(UiaHoverTarget? target)
    {
        if (_closing || _resultMode || _dragging)
        {
            return;
        }

        if (target is null)
        {
            _hoverCandidate = null;
            HideHover();
            _pressedHover = null;
            return;
        }

        var dip = ToDipRect(target.Bounds);
        var left = Math.Max(0, dip.Left);
        var top = Math.Max(0, dip.Top);
        var right = Math.Min(Width, dip.Right);
        var bottom = Math.Min(Height, dip.Bottom);
        if (right - left < 6 || bottom - top < 6)
        {
            _hoverCandidate = null;
            HideHover();
            return;
        }

        _hoverCandidate = target;
        _hoverFrame.Visibility = Visibility.Visible;
        SetRect(_hoverFrame, left, top, right - left, bottom - top);
        _hoverFrame.ToolTip = string.IsNullOrWhiteSpace(target.Name)
            ? target.Role
            : $"{target.Role} · {target.Name}";
    }

    private void HideHover()
    {
        _hoverFrame.Visibility = Visibility.Collapsed;
    }

    private static Cursor LoadCursor(string name)
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/Cursors/" + name, UriKind.Absolute);
            using var stream = Application.GetResourceStream(uri)?.Stream;
            if (stream is not null)
            {
                return new Cursor(stream);
            }
        }
        catch
        {
            // Fall back to the system crosshair.
        }

        return Cursors.Cross;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        if (_resultMode)
        {
            var point = e.GetPosition(Layer);
            var handle = HitResizeHandle(point);
            if (handle >= 0)
            {
                _resultResizing = true;
                _resizeHandle = handle;
                _resizeStart = point;
                _resizeOriginal = _resultSelection is { } original ? ToDipRect(original) : Rect.Empty;
                ClearResult();
                CaptureMouse();
                Cursor = Cursors.SizeNWSE;
                e.Handled = true;
                return;
            }

            var selection = _resultSelection is { } rect ? ToDipRect(rect) : Rect.Empty;
            var onCard = _resultHitRects.Any(hit => hit.Contains(point));
            if (_closeOnOutside && !selection.Contains(point) && !onCard)
            {
                if (ShouldDismissOnOutsideClick(point))
                {
                    DismissRequested?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                _lastOutsideClickAt = default;
                ResultInteraction?.Invoke(this, EventArgs.Empty);
            }

            e.Handled = true;
            return;
        }

        _start = e.GetPosition(Layer);
        _pressedHover = _hoverCandidate;
        HideHover();
        _hoverCts?.Cancel();
        _dragging = true;
        CaptureMouse();
        Cursor = _dragCursor;
        UpdateSelection(_start, _start);
        e.Handled = true;
    }

    private bool ShouldDismissOnOutsideClick(Point point)
    {
        if (!_requireDoubleClickOutside)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        var elapsed = _lastOutsideClickAt == default
            ? double.MaxValue
            : (now - _lastOutsideClickAt).TotalMilliseconds;
        var nearby = Math.Abs(point.X - _lastOutsideClickPoint.X) <= 24 &&
                     Math.Abs(point.Y - _lastOutsideClickPoint.Y) <= 24;
        if (elapsed <= System.Windows.Forms.SystemInformation.DoubleClickTime && nearby)
        {
            _lastOutsideClickAt = default;
            return true;
        }

        _lastOutsideClickAt = now;
        _lastOutsideClickPoint = point;
        return false;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(Layer);
        if (_resultMode && !_resultResizing && _resultSelection is not null)
        {
            Cursor = HitResizeHandle(point) >= 0 ? Cursors.SizeNWSE : Cursors.Arrow;
            return;
        }

        if (_resultResizing)
        {
            UpdateResize(point);
            return;
        }

        if (_dragging)
        {
            UpdateSelection(_start, point);
        }
        else
        {
            RequestHover(point);
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_resultMode && _resultResizing)
        {
            var point = e.GetPosition(Layer);
            UpdateResize(point);
            _resultResizing = false;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            if (_resultSelection is { } selection)
            {
                Resized?.Invoke(this, selection);
            }

            e.Handled = true;
            return;
        }

        if (_resultMode)
        {
            return;
        }

        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleaseMouseCapture();
        Cursor = _reticle;

        var end = e.GetPosition(Layer);
        var x = Math.Min(_start.X, end.X);
        var y = Math.Min(_start.Y, end.Y);
        var w = Math.Abs(end.X - _start.X);
        var h = Math.Abs(end.Y - _start.Y);

        var moved = Math.Abs(end.X - _start.X) + Math.Abs(end.Y - _start.Y);
        if (moved < 6 &&
            _pressedHover is { } hover &&
            ToDipRect(hover.Bounds).Contains(end))
        {
            _pressedHover = null;
            HideHover();
            var clicked = ClipToMonitor(hover.Bounds);
            if (!clicked.IsEmpty)
            {
                Completed?.Invoke(this, clicked);
                return;
            }
        }

        _pressedHover = null;
        HideHover();

        var rect = ToPhysical(x, y, w, h);
        if (rect.Width < 24 || rect.Height < 16)
        {
            SetLabel("范围太小，请重新拖选", x, y);
            return;
        }

        Completed?.Invoke(this, rect);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (_resultMode)
        {
            DismissRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            Cancel();
        }
    }

    private void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (_resultResizing)
        {
            _resultResizing = false;
            Cursor = Cursors.Arrow;
            UpdateResizeHandles();
        }

        if (_dragging)
        {
            _dragging = false;
            Cancel();
        }

        HideHover();
    }

    private void Cancel()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        _hoverCts?.Cancel();
        HideHover();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSelection(Point a, Point b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        var w = Math.Abs(b.X - a.X);
        var h = Math.Abs(b.Y - a.Y);

        _selectionGlow.Visibility = Visibility.Visible;
        _selectionFrame.Visibility = Visibility.Visible;
        SetRect(_selectionGlow, x, y, w, h);
        SetRect(_selectionFrame, x, y, w, h);

        var tickLength = 13.0;
        SetTick(0, x, y, x + tickLength, y);
        SetTick(1, x, y, x, y + tickLength);
        SetTick(2, x + w - tickLength, y, x + w, y);
        SetTick(3, x + w, y, x + w, y + tickLength);
        SetTick(4, x, y + h - tickLength, x, y + h);
        SetTick(5, x, y + h, x + tickLength, y + h);
        SetTick(6, x + w - tickLength, y + h, x + w, y + h);
        SetTick(7, x + w, y + h - tickLength, x + w, y + h);

        var totalW = Width;
        var totalH = Height;
        SetRect(_topDim, 0, 0, totalW, y);
        SetRect(_bottomDim, 0, y + h, totalW, Math.Max(0, totalH - y - h));
        SetRect(_leftDim, 0, y, x, h);
        SetRect(_rightDim, x + w, y, Math.Max(0, totalW - x - w), h);

        var dimVisible = _dimSettings.Enabled && _dimSettings.Opacity > 0;
        var dimVisibility = dimVisible ? Visibility.Visible : Visibility.Collapsed;
        _topDim.Visibility = dimVisibility;
        _bottomDim.Visibility = dimVisibility;
        _leftDim.Visibility = dimVisibility;
        _rightDim.Visibility = dimVisibility;

        if (_blurBackdrop is not null)
        {
            if (_dimSettings.Enabled && _dimSettings.Blur > 0 && w > 0 && h > 0)
            {
                var outside = new GeometryGroup { FillRule = FillRule.EvenOdd };
                outside.Children.Add(new RectangleGeometry(new Rect(0, 0, totalW, totalH)));
                outside.Children.Add(new RectangleGeometry(new Rect(x, y, w, h)));
                _blurBackdrop.Clip = outside;
                _blurBackdrop.Visibility = Visibility.Visible;
            }
            else
            {
                _blurBackdrop.Clip = null;
                _blurBackdrop.Visibility = Visibility.Collapsed;
            }
        }

        var physicalW = (int)Math.Round(w * _monitor.Dpi / 96.0);
        var physicalH = (int)Math.Round(h * _monitor.Dpi / 96.0);
        SetLabel($"{physicalW} × {physicalH} px", x, y);
    }

    private void SetTick(int index, double x1, double y1, double x2, double y2)
    {
        var tick = _cornerTicks[index];
        tick.X1 = x1;
        tick.Y1 = y1;
        tick.X2 = x2;
        tick.Y2 = y2;
        tick.Visibility = Visibility.Visible;
    }

    private void SetLabel(string text, double x, double y)
    {
        _sizeLabel.Visibility = Visibility.Visible;
        if (_sizeLabel.Child is TextBlock textBlock)
        {
            textBlock.Text = text;
        }

        _sizeLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var labelWidth = _sizeLabel.DesiredSize.Width;
        var labelHeight = _sizeLabel.DesiredSize.Height;
        var top = y - labelHeight - 8;
        if (top < 4)
        {
            top = y + 8;
        }

        var left = Math.Max(4, x - 1);
        if (left + labelWidth > Width - 4)
        {
            left = Math.Max(4, Width - labelWidth - 4);
        }

        Canvas.SetLeft(_sizeLabel, left);
        Canvas.SetTop(_sizeLabel, top);
        _sizeLabel.Width = double.NaN;
    }

    private int HitResizeHandle(Point point)
    {
        for (var i = _resizeHitRects.Count - 1; i >= 0; i--)
        {
            if (_resizeHitRects[i].Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateResizeHandles()
    {
        _resizeHitRects.Clear();
        if (!_resultMode || _resultSelection is not { } physical)
        {
            foreach (var handle in _resizeHandles)
            {
                handle.Visibility = Visibility.Collapsed;
            }

            return;
        }

        var r = ToDipRect(physical);
        var xs = new[] { r.Left, r.Left + r.Width / 2, r.Right };
        var ys = new[] { r.Top, r.Top + r.Height / 2, r.Bottom };
        var position = 0;
        foreach (var y in ys)
        {
            foreach (var x in xs)
            {
                // Skip the centre; 3x3 positions minus the centre map to 8
                // handles: TL,T,TR,L,R,BL,B,BR.
                if (position == 4)
                {
                    position++;
                    continue;
                }

                var handleIndex = position < 4 ? position : position - 1;
                if (handleIndex >= _resizeHandles.Length)
                {
                    break;
                }

                var handle = _resizeHandles[handleIndex];
                Canvas.SetLeft(handle, x - 4);
                Canvas.SetTop(handle, y - 4);
                handle.Visibility = Visibility.Visible;
                Panel.SetZIndex(handle, 40);
                _resizeHitRects.Add(new Rect(x - 7, y - 7, 14, 14));
                position++;
            }
        }
    }

    private void UpdateResize(Point point)
    {
        if (!_resultResizing || _resultSelection is null)
        {
            return;
        }

        var dx = point.X - _resizeStart.X;
        var dy = point.Y - _resizeStart.Y;
        var original = _resizeOriginal;
        var left = original.Left;
        var top = original.Top;
        var right = original.Right;
        var bottom = original.Bottom;

        if (_resizeHandle is 0 or 3 or 5)
        {
            left = Math.Clamp(original.Left + dx, 0, original.Right - 24);
        }

        if (_resizeHandle is 2 or 4 or 7)
        {
            right = Math.Clamp(original.Right + dx, original.Left + 24, Width);
        }

        if (_resizeHandle is 0 or 1 or 2)
        {
            top = Math.Clamp(original.Top + dy, 0, original.Bottom - 16);
        }

        if (_resizeHandle is 5 or 6 or 7)
        {
            bottom = Math.Clamp(original.Bottom + dy, original.Top + 16, Height);
        }

        _resultSelection = ToPhysical(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        var dip = ToDipRect(_resultSelection.Value);
        SetRect(_selectionFrame, dip.X, dip.Y, dip.Width, dip.Height);
        UpdateResizeHandles();
    }

    private PixelRect ToPhysical(double x, double y, double w, double h)
    {
        var scale = _monitor.Dpi / 96.0;
        var px = _monitor.Bounds.Left + (int)Math.Round(x * scale);
        var py = _monitor.Bounds.Top + (int)Math.Round(y * scale);
        var pw = (int)Math.Round(w * scale);
        var ph = (int)Math.Round(h * scale);
        return PixelRect.FromEdges(px, py, px + pw, py + ph).Intersect(_monitor.Bounds);
    }

    private static void SetRect(FrameworkElement element, double x, double y, double w, double h)
    {
        element.Width = Math.Max(0, w);
        element.Height = Math.Max(0, h);
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }
}
