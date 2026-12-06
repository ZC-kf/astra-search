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
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AstraSearch.Desktop.Export;
using AstraSearch.Desktop.Storage;
using Microsoft.Win32;

using Path = System.Windows.Shapes.Path;

namespace AstraSearch.Desktop.Dialogs;

/// <summary>
/// Lightweight preview/editor for the selected image. It works on the original
/// pixel canvas and renders annotations at export resolution, so the preview can
/// be scaled down without making the exported PNG blurry.
/// </summary>
public partial class ImageEditorWindow : Window
{
    private readonly BitmapSource _source;
    private readonly string? _captureDirectory;
    private readonly List<EditorMark> _marks = [];
    private readonly Stack<EditorMark> _undo = [];
    private readonly Stack<EditorMark> _redo = [];
    private EditorTool _tool = EditorTool.Select;
    private EditorMark? _selected;
    private EditorMark? _dragMark;
    private EditorMark? _activeArrow;
    private EditorMark? _activePen;
    private Point _dragStart;
    private Point _dragOrigin;
    private bool _dragging;
    private bool _updatingText;
    private string _status = string.Empty;
    private EditorMark? _resizeMark;
    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private double _resizeAspect = 1;

    public ImageEditorWindow(BitmapSource source, string? captureDirectory = null)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _source = source;
        _captureDirectory = captureDirectory;
        BaseImage.Source = source;
        EditorCanvas.Width = source.PixelWidth;
        EditorCanvas.Height = source.PixelHeight;
        BaseImage.Width = source.PixelWidth;
        BaseImage.Height = source.PixelHeight;
        RenderOptions.SetBitmapScalingMode(EditorCanvas, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => EditorCanvas.Focus();
        EditorStatus.Text = "原图预览 · 选择工具开始编辑";
    }

    private Color CurrentColor
    {
        get
        {
            if (ColorBox.SelectedItem is ComboBoxItem item &&
                item.Tag is string value &&
                ColorConverter.ConvertFromString(value) is Color color)
            {
                return color;
            }

            return Colors.White;
        }
    }

    private double CurrentThickness
    {
        get
        {
            if (ThicknessBox.SelectedItem is ComboBoxItem item &&
                item.Tag is string value &&
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
            {
                return result;
            }

            return 3;
        }
    }

    private double CurrentFontSize
    {
        get
        {
            if (FontSizeBox.SelectedItem is ComboBoxItem item &&
                item.Tag is string value &&
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
            {
                return result;
            }

            return 24;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            e.Key == Key.Z &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Redo();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Z)
        {
            Undo();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Y)
        {
            Redo();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && _selected is not null)
        {
            RemoveMark(_selected);
            e.Handled = true;
        }
    }

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (EditorCanvas is null || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _tool = tag switch
        {
            "text" => EditorTool.Text,
            "arrow" => EditorTool.Arrow,
            "pen" => EditorTool.Pen,
            _ => EditorTool.Select
        };
        EditorCanvas.Cursor = _tool switch
        {
            EditorTool.Text => Cursors.IBeam,
            EditorTool.Arrow => Cursors.Cross,
            EditorTool.Pen => Cursors.Pen,
            _ => Cursors.Arrow
        };
        CanvasHint.Text = _tool switch
        {
            EditorTool.Text => "点击画面放置文字；Enter 完成，Esc 取消",
            EditorTool.Arrow => "从起点拖到终点绘制箭头",
            EditorTool.Pen => "按住左键自由绘制，松开后完成",
            _ => "选择工具后可拖动文字或图片；Delete 删除选中元素"
        };
        UpdateOverlayControls();
    }

    private void Color_Changed(object sender, SelectionChangedEventArgs e)
    {
        // The color is read at draw time; an existing selection is intentionally
        // not recolored so each mark keeps the color it was drawn with.
    }

    private void OverlayOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OverlayValueText is null)
        {
            return;
        }

        OverlayValueText.Text = $"{e.NewValue * 100:0}%";
        if (_updatingText || _selected is not { Kind: EditorMarkKind.Image } mark ||
            mark.Element is not Image image)
        {
            return;
        }

        image.Opacity = e.NewValue;
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var point = e.GetPosition(EditorCanvas);
        switch (_tool)
        {
            case EditorTool.Text:
                if (FindMark(point) is { Kind: EditorMarkKind.Text } existing &&
                    existing.Element is TextBox existingBox)
                {
                    _selected = existing;
                    existingBox.Focus();
                    existingBox.SelectAll();
                }
                else
                {
                    AddText(point);
                }

                e.Handled = true;
                return;
            case EditorTool.Arrow:
                StartArrow(point);
                e.Handled = true;
                return;
            case EditorTool.Pen:
                StartPen(point);
                e.Handled = true;
                return;
        }

        var hit = FindMark(point);
        SelectMark(hit);
        if (hit is not null)
        {
            _dragMark = hit;
            _dragStart = point;
            _dragOrigin = GetOffset(hit.Element);
            _dragging = true;
            EditorCanvas.CaptureMouse();
        }

        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(EditorCanvas);
        if (_dragging && _dragMark is not null)
        {
            SetOffset(_dragMark.Element,
                _dragOrigin.X + point.X - _dragStart.X,
                _dragOrigin.Y + point.Y - _dragStart.Y);
            if (_dragMark.Kind == EditorMarkKind.Image && _dragMark.Element is Image movedImage)
            {
                PositionResizeHandle(movedImage);
            }

            return;
        }

        if (_activeArrow is { Kind: EditorMarkKind.Arrow } arrow &&
            arrow.Element is Path path)
        {
            path.Data = ArrowGeometry(arrow.Start, point, arrow.Thickness);
            arrow.End = point;
            return;
        }

        if (_activePen is { Kind: EditorMarkKind.Pen } pen &&
            pen.Element is Polyline line)
        {
            line.Points.Add(point);
        }
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeArrow is not null || _activePen is not null)
        {
            _activeArrow = null;
            _activePen = null;
            EditorCanvas.ReleaseMouseCapture();
            UpdateUndoButtons();
            return;
        }

        if (_dragging)
        {
            _dragging = false;
            _dragMark = null;
            EditorCanvas.ReleaseMouseCapture();
        }
    }

    private void Canvas_MouseLeave(object sender, MouseEventArgs e)
    {
        // Mouse capture keeps drawing alive when the pointer briefly leaves the
        // canvas; do not finalize here.
    }

    private void AddText(Point point)
    {
        var color = CurrentColor;
        var box = new TextBox
        {
            Text = "输入文字",
            Foreground = new SolidColorBrush(color),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            FontSize = CurrentFontSize,
            FontFamily = (FontFamily)FindResource("UiFont"),
            AcceptsReturn = false,
            MinWidth = 80,
            FocusVisualStyle = null,
            Tag = null
        };
        var mark = new EditorMark(EditorMarkKind.Text, box, color, CurrentThickness);
        box.Tag = mark;
        Canvas.SetLeft(box, point.X);
        Canvas.SetTop(box, point.Y);
        AddMark(mark);
        _selected = mark;
        box.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                Keyboard.ClearFocus();
                args.Handled = true;
            }
            else if (args.Key == Key.Escape)
            {
                RemoveMark(mark);
                args.Handled = true;
            }
        };
        box.LostKeyboardFocus += (_, _) => UpdateOverlayControls();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            box.Focus();
            box.SelectAll();
        }), System.Windows.Threading.DispatcherPriority.Input);
        EditorStatus.Text = "输入文字后按 Enter 完成";
    }

    private void StartArrow(Point point)
    {
        var path = new Path
        {
            Stroke = new SolidColorBrush(CurrentColor),
            Fill = new SolidColorBrush(CurrentColor),
            StrokeThickness = CurrentThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = true
        };
        var mark = new EditorMark(EditorMarkKind.Arrow, path, CurrentColor, CurrentThickness)
        {
            Start = point,
            End = point
        };
        path.Tag = mark;
        path.Data = ArrowGeometry(point, point, CurrentThickness);
        AddMark(mark);
        _activeArrow = mark;
        _selected = mark;
        EditorCanvas.CaptureMouse();
        EditorStatus.Text = "拖动到终点后松开";
    }

    private void StartPen(Point point)
    {
        var line = new Polyline
        {
            Stroke = new SolidColorBrush(CurrentColor),
            StrokeThickness = CurrentThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = true
        };
        line.Points.Add(point);
        var mark = new EditorMark(EditorMarkKind.Pen, line, CurrentColor, CurrentThickness);
        line.Tag = mark;
        AddMark(mark);
        _activePen = mark;
        _selected = mark;
        EditorCanvas.CaptureMouse();
        EditorStatus.Text = "按住左键绘制，松开完成";
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(dialog.FileName, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            var maxWidth = Math.Max(1, _source.PixelWidth * 0.55);
            var scale = Math.Min(1, maxWidth / Math.Max(1, bitmap.PixelWidth));
            var width = Math.Max(24, bitmap.PixelWidth * scale);
            var height = Math.Max(24, bitmap.PixelHeight * scale);
            var image = new Image
            {
                Source = bitmap,
                Width = width,
                Height = height,
                Stretch = Stretch.Fill,
                Opacity = 0.85,
                IsHitTestVisible = true
            };
            var mark = new EditorMark(EditorMarkKind.Image, image, Colors.White, 1);
            image.Tag = mark;
            Canvas.SetLeft(image, (_source.PixelWidth - width) / 2);
            Canvas.SetTop(image, (_source.PixelHeight - height) / 2);
            AddMark(mark);
            SelectMark(mark);
            _updatingText = true;
            OverlayOpacity.Value = image.Opacity;
            _updatingText = false;
            UpdateOverlayControls();
            EditorStatus.Text = "已导入图片；用选择工具拖动，滑块调整叠加浓度";
        }
        catch (Exception ex)
        {
            EditorStatus.Text = "导入图片失败：" + ex.Message;
        }
    }

    private void AddMark(EditorMark mark)
    {
        _marks.Add(mark);
        _redo.Clear();
        _undo.Push(mark);
        if (!EditorCanvas.Children.Contains(mark.Element))
        {
            EditorCanvas.Children.Add(mark.Element);
        }

        UpdateUndoButtons();
    }

    private void RemoveMark(EditorMark mark)
    {
        if (!_marks.Remove(mark))
        {
            return;
        }

        EditorCanvas.Children.Remove(mark.Element);
        if (ReferenceEquals(_selected, mark))
        {
            _selected = null;
        }

        if (ReferenceEquals(_dragMark, mark))
        {
            _dragMark = null;
            _dragging = false;
        }

        UpdateUndoButtons();
    }

    private void SelectMark(EditorMark? mark)
    {
        _selected = mark;
        UpdateOverlayControls();
        if (mark is not null)
        {
            EditorStatus.Text = mark.Kind switch
            {
                EditorMarkKind.Text => "拖动可移动文字；Delete 删除",
                EditorMarkKind.Arrow => "拖动可移动箭头；Delete 删除",
                EditorMarkKind.Pen => "拖动可移动画笔；Delete 删除",
                EditorMarkKind.Image => "拖动可移动图片；滑块调整叠加浓度",
                _ => string.Empty
            };
        }
    }

    private EditorMark? FindMark(Point point)
    {
        var hit = VisualTreeHelper.HitTest(EditorCanvas, point)?.VisualHit as DependencyObject;
        while (hit is not null && !ReferenceEquals(hit, EditorCanvas))
        {
            if (hit is FrameworkElement { Tag: EditorMark mark })
            {
                return mark;
            }

            hit = VisualTreeHelper.GetParent(hit);
        }

        return null;
    }

    private static Geometry ArrowGeometry(Point start, Point end, double thickness)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.LineTo(end, true, true);
            var angle = Math.Atan2(end.Y - start.Y, end.X - start.X);
            var arrowLength = Math.Max(10, thickness * 4.2);
            var spread = Math.PI / 7;
            var left = new Point(
                end.X - arrowLength * Math.Cos(angle - spread),
                end.Y - arrowLength * Math.Sin(angle - spread));
            var right = new Point(
                end.X - arrowLength * Math.Cos(angle + spread),
                end.Y - arrowLength * Math.Sin(angle + spread));
            context.BeginFigure(end, true, true);
            context.LineTo(left, true, true);
            context.LineTo(right, true, true);
            context.LineTo(end, true, true);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point GetOffset(FrameworkElement element)
    {
        if (element.RenderTransform is TranslateTransform transform)
        {
            return new Point(transform.X, transform.Y);
        }

        return new Point();
    }

    private static void SetOffset(FrameworkElement element, double x, double y)
    {
        if (element.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }

        transform.X = x;
        transform.Y = y;
    }

    private void UpdateOverlayControls()
    {
        if (ImageControlsPanel is null || OverlayOpacity is null || ResizeHandle is null)
        {
            return;
        }

        var imageMark = _selected is { Kind: EditorMarkKind.Image } ? _selected : null;
        var enabled = imageMark?.Element is Image;
        ImageControlsPanel.IsEnabled = enabled;
        OverlayOpacity.IsEnabled = enabled;
        ResizeHandle.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (enabled && imageMark?.Element is Image image)
        {
            _updatingText = true;
            OverlayOpacity.Value = image.Opacity;
            ImageWidthBox.Text = $"{image.Width:0}";
            ImageHeightBox.Text = $"{image.Height:0}";
            OverlayValueText.Text = $"{image.Opacity * 100:0}%";
            _updatingText = false;
            PositionResizeHandle(image);
            ImageControlsHint.Text = "拖动图片右下角控制点，或输入尺寸后应用；默认等比，取消等比可自由拉伸。";
        }
        else
        {
            ImageControlsHint.Text = "选中导入图片后，可在这里改尺寸和叠加浓度。";
        }
    }

    private void PositionResizeHandle(Image image)
    {
        var left = Canvas.GetLeft(image);
        var top = Canvas.GetTop(image);
        if (double.IsNaN(left))
        {
            left = 0;
        }

        if (double.IsNaN(top))
        {
            top = 0;
        }

        if (image.RenderTransform is TranslateTransform translate)
        {
            left += translate.X;
            top += translate.Y;
        }

        Canvas.SetLeft(ResizeHandle, left + Math.Max(0, image.Width) - ResizeHandle.Width / 2);
        Canvas.SetTop(ResizeHandle, top + Math.Max(0, image.Height) - ResizeHandle.Height / 2);
    }

    private void ResizeHandle_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_selected is not { Kind: EditorMarkKind.Image } mark || mark.Element is not Image image)
        {
            return;
        }

        _resizeMark = mark;
        _resizeStartWidth = Math.Max(1, image.Width);
        _resizeStartHeight = Math.Max(1, image.Height);
        _resizeAspect = _resizeStartWidth / _resizeStartHeight;
    }

    private void ResizeHandle_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_resizeMark?.Element is not Image image || !ReferenceEquals(_resizeMark, _selected))
        {
            return;
        }

        var width = Math.Max(24, _resizeStartWidth + e.HorizontalChange);
        var height = KeepRatioToggle.IsChecked == true
            ? Math.Max(24, width / Math.Max(0.01, _resizeAspect))
            : Math.Max(24, _resizeStartHeight + e.VerticalChange);
        image.Width = width;
        image.Height = height;
        ImageWidthBox.Text = $"{width:0}";
        ImageHeightBox.Text = $"{height:0}";
        PositionResizeHandle(image);
        EditorStatus.Text = $"图片尺寸 {width:0} × {height:0}";
    }

    private void ResizeHandle_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _resizeMark = null;
        EditorStatus.Text = "尺寸已更新；可继续拖动或点击应用尺寸。";
    }

    private void ApplyImageSize_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Kind: EditorMarkKind.Image } mark || mark.Element is not Image image)
        {
            EditorStatus.Text = "先选中一张导入图片，再调整大小。";
            return;
        }

        var currentWidth = Math.Max(1, image.Width);
        var currentHeight = Math.Max(1, image.Height);
        if (!TryReadSize(ImageWidthBox.Text, out var width) || !TryReadSize(ImageHeightBox.Text, out var height))
        {
            EditorStatus.Text = "宽高需为大于 0 的数字。";
            ImageWidthBox.Text = $"{currentWidth:0}";
            ImageHeightBox.Text = $"{currentHeight:0}";
            return;
        }

        if (KeepRatioToggle.IsChecked == true)
        {
            var aspect = currentWidth / currentHeight;
            if (Math.Abs(width - currentWidth) > 0.5)
            {
                height = Math.Max(24, width / aspect);
            }
            else
            {
                width = Math.Max(24, height * aspect);
            }
        }

        width = Math.Clamp(width, 24, 20000);
        height = Math.Clamp(height, 24, 20000);
        image.Width = width;
        image.Height = height;
        ImageWidthBox.Text = $"{width:0}";
        ImageHeightBox.Text = $"{height:0}";
        PositionResizeHandle(image);
        EditorStatus.Text = KeepRatioToggle.IsChecked == true
            ? $"已等比调整为 {width:0} × {height:0}"
            : $"已自由调整为 {width:0} × {height:0}";
    }

    private static bool TryReadSize(string text, out double value)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
               double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var mark = _undo.Pop();
        if (_marks.Remove(mark))
        {
            EditorCanvas.Children.Remove(mark.Element);
        }

        _redo.Push(mark);
        if (ReferenceEquals(_selected, mark))
        {
            _selected = null;
        }

        UpdateOverlayControls();
        UpdateUndoButtons();
    }

    private void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }

        var mark = _redo.Pop();
        if (!_marks.Contains(mark))
        {
            _marks.Add(mark);
            EditorCanvas.Children.Add(mark.Element);
        }

        _undo.Push(mark);
        _selected = mark;
        UpdateOverlayControls();
        UpdateUndoButtons();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_marks.Count == 0)
        {
            return;
        }

        foreach (var mark in _marks.ToArray())
        {
            EditorCanvas.Children.Remove(mark.Element);
        }

        _marks.Clear();
        _undo.Clear();
        _redo.Clear();
        _selected = null;
        UpdateOverlayControls();
        UpdateUndoButtons();
        EditorStatus.Text = "已清除全部标注";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var bitmap = RenderComposite();
            try
            {
                Clipboard.SetImage(bitmap);
            }
            catch
            {
                Clipboard.SetDataObject(bitmap, true);
            }

            EditorStatus.Text = "已复制编辑后的图片";
        }
        catch (Exception ex)
        {
            EditorStatus.Text = "复制失败：" + ex.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            InitialDirectory = CaptureStorage.Resolve(_captureDirectory),
            FileName = $"Astra-{DateTime.Now:yyyyMMdd-HHmmss}-edit.png"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var bitmap = RenderComposite();
            SelectionExportService.SaveImage(bitmap, dialog.FileName);
            EditorStatus.Text = "已保存：" + System.IO.Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            EditorStatus.Text = "保存失败：" + ex.Message;
        }
    }

    private BitmapSource RenderComposite()
    {
        Keyboard.ClearFocus();
        var handleVisibility = ResizeHandle.Visibility;
        ResizeHandle.Visibility = Visibility.Collapsed;
        EditorCanvas.UpdateLayout();
        var width = Math.Max(1, _source.PixelWidth);
        var height = Math.Max(1, _source.PixelHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(EditorCanvas);
        bitmap.Freeze();
        ResizeHandle.Visibility = handleVisibility;
        return bitmap;
    }

    private enum EditorTool
    {
        Select,
        Text,
        Arrow,
        Pen
    }

    private enum EditorMarkKind
    {
        Text,
        Arrow,
        Pen,
        Image
    }

    private sealed class EditorMark(
        EditorMarkKind kind,
        FrameworkElement element,
        Color color,
        double thickness)
    {
        public EditorMarkKind Kind { get; } = kind;
        public FrameworkElement Element { get; } = element;
        public Color Color { get; } = color;
        public double Thickness { get; } = thickness;
        public Point Start { get; set; }
        public Point End { get; set; }
    }
}
