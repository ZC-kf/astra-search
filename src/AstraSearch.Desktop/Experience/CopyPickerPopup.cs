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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AstraSearch.Core.Session;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Small two-step copy picker: choose original vs answer/translation, then
/// drag-select the exact text to copy. Before a result exists the caller copies
/// the original directly and never opens this popup.
/// </summary>
public sealed class CopyPickerPopup
{
    private readonly AppHost _host;
    private readonly Popup _popup;
    private readonly Border _root;
    private readonly Grid _header;
    private readonly StackPanel _options;
    private readonly StackPanel _selection;
    private readonly Border _selectionSurface;
    private readonly StackPanel _lines;
    private readonly TextBlock _title;
    private readonly TextBlock _hint;
    private readonly TextBlock _selectionCount;
    private readonly Button _copySelected;
    private readonly Button _copyAll;
    private readonly Button _selectAll;
    private readonly Button _clearAll;
    private readonly string _original;
    private readonly string _secondary;
    private readonly string _secondaryLabel;
    private readonly List<CharCell> _cells = [];
    private string _selectionText = string.Empty;
    private int _dragAnchor = -1;
    private bool _dragMode;
    private bool[] _dragOriginal = Array.Empty<bool>();
    private Brush _selectedBrush = Brushes.Transparent;

    public static bool IsOpen { get; private set; }

    private CopyPickerPopup(
        AppHost host,
        FrameworkElement target,
        string original,
        string secondary,
        string secondaryLabel)
    {
        _host = host;
        _original = original;
        _secondary = secondary;
        _secondaryLabel = secondaryLabel;

        _popup = new Popup
        {
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            Child = null
        };

        _root = new Border
        {
            Opacity = 0,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Width = 180
        };
        _root.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        _root.SetResourceReference(Border.BorderBrushProperty, "StrongStrokeBrush");

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _header = new Grid { Visibility = Visibility.Collapsed };
        _title = new TextBlock
        {
            Text = "复制",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _header.Children.Add(_title);

        var close = new Button
        {
            Content = "×",
            FontSize = 16,
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        ApplyStyle(close, "IconButton");
        close.Click += (_, _) => Close();
        _header.Children.Add(close);
        content.Children.Add(_header);

        _options = new StackPanel { Margin = new Thickness(0) };
        Grid.SetRow(_options, 1);
        var originalButton = MakeOptionButton("原文");
        originalButton.Click += (_, _) => ShowSelection(_original, "原文");
        _options.Children.Add(originalButton);

        var secondaryButton = MakeOptionButton(_secondaryLabel);
        secondaryButton.Margin = new Thickness(0, 3, 0, 0);
        secondaryButton.Click += (_, _) => ShowSelection(_secondary, _secondaryLabel);
        _options.Children.Add(secondaryButton);
        content.Children.Add(_options);

        _selection = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        Grid.SetRow(_selection, 2);

        _selectionSurface = new Border
        {
            Background = FindBrush("InsetBrush"),
            BorderBrush = FindBrush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Focusable = true,
            FocusVisualStyle = null,
            ClipToBounds = true
        };
        _selectionSurface.PreviewMouseLeftButtonDown += SelectionSurface_MouseDown;
        _selectionSurface.PreviewMouseMove += SelectionSurface_MouseMove;
        _selectionSurface.PreviewMouseLeftButtonUp += SelectionSurface_MouseUp;
        _selectionSurface.PreviewKeyDown += SelectionSurface_KeyDown;

        _lines = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = _lines,
            Height = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _selectionSurface.Child = scroll;
        _selection.Children.Add(_selectionSurface);

        var meta = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _hint = new TextBlock
        {
            Text = "拖选文字；点已选字可取消。",
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap
        };
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "DimBrush");
        _selectionCount = new TextBlock
        {
            FontSize = 10,
            Margin = new Thickness(8, 0, 0, 0)
        };
        _selectionCount.SetResourceReference(TextBlock.ForegroundProperty, "DimBrush");
        Grid.SetColumn(_selectionCount, 1);
        meta.Children.Add(_hint);
        meta.Children.Add(_selectionCount);
        _selection.Children.Add(meta);

        var actions = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftActions = new StackPanel { Orientation = Orientation.Horizontal };
        _selectAll = MakeTinyButton("全选");
        _selectAll.Click += (_, _) => SetAll(true);
        leftActions.Children.Add(_selectAll);
        _clearAll = MakeTinyButton("清空");
        _clearAll.Margin = new Thickness(4, 0, 0, 0);
        _clearAll.Click += (_, _) => SetAll(false);
        leftActions.Children.Add(_clearAll);
        Grid.SetColumn(leftActions, 0);
        actions.Children.Add(leftActions);

        var copyActions = new StackPanel { Orientation = Orientation.Horizontal };
        _copyAll = new Button
        {
            Content = "复制全文",
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ApplyStyle(_copyAll, "QuietButton");
        _copyAll.Click += async (_, _) => await CopyAsync(_selectionText, "已复制全文。");
        copyActions.Children.Add(_copyAll);

        _copySelected = new Button
        {
            Content = "复制所选",
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            IsEnabled = false
        };
        ApplyStyle(_copySelected, "PrimaryButton");
        _copySelected.Click += async (_, _) => await CopyAsync(BuildSelectedText(), "已复制所选。");
        copyActions.Children.Add(_copySelected);
        Grid.SetColumn(copyActions, 1);
        actions.Children.Add(copyActions);

        _selection.Children.Add(actions);
        content.Children.Add(_selection);

        _root.Child = content;
        _popup.Child = _root;
        _popup.Opened += (_, _) => UiMotion.PopIn(_root, 3, 130);
        _popup.Closed += (_, _) => IsOpen = false;
    }

    public static bool HasChoices(SelectionSession session)
    {
        var result = session.Result;
        if (result is { IsEmpty: false } &&
            result.Items.Any(item => !string.IsNullOrWhiteSpace(item.DisplayText)))
        {
            return true;
        }

        var fallback = session.CurrentAnswer;
        return !string.IsNullOrWhiteSpace(fallback) &&
               !fallback.TrimStart().StartsWith('{');
    }

    public static CopyPickerPopup Create(
        AppHost host,
        FrameworkElement target,
        SelectionSession session,
        string? originalOverride = null)
    {
        var result = session.Result;
        var isTranslation = string.Equals(result?.Kind, "translation", StringComparison.OrdinalIgnoreCase) ||
                            result?.Items.Any(item => item.HasTranslation) == true;
        var secondary = result is { IsEmpty: false }
            ? string.Join("\n\n", result.Items
                .Select(item => item.DisplayText)
                .Where(text => !string.IsNullOrWhiteSpace(text)))
            : string.Empty;

        if (string.IsNullOrWhiteSpace(secondary))
        {
            var fallback = session.CurrentAnswer ?? string.Empty;
            secondary = fallback.TrimStart().StartsWith('{') ? string.Empty : fallback;
        }

        if (string.IsNullOrWhiteSpace(secondary) && result is { IsEmpty: false })
        {
            secondary = result.Summary;
        }

        var label = isTranslation ? "译文" : string.IsNullOrWhiteSpace(secondary) ? "结果" : "答案";
        return new CopyPickerPopup(
            host,
            target,
            originalOverride ?? session.Text ?? string.Empty,
            secondary,
            label);
    }

    public void Show()
    {
        IsOpen = true;
        _root.Opacity = 0;
        _popup.IsOpen = true;
        // Popup.Opened normally starts the fade; this fallback keeps the
        // picker visible if the popup opens before its template is loaded.
        if (_root.Opacity <= 0.01)
        {
            UiMotion.PopIn(_root, 3, 130);
        }
        PopupPlacementHelper.Clamp(_popup, (FrameworkElement)_popup.PlacementTarget);
    }

    private void ShowSelection(string text, string label)
    {
        _root.Width = 360;
        _root.Padding = new Thickness(14);
        _header.Visibility = Visibility.Visible;
        _options.Visibility = Visibility.Collapsed;
        _selection.Visibility = Visibility.Visible;
        _title.Text = "复制 · " + label;
        _selectionText = text ?? string.Empty;
        _selectedBrush = CreateSelectedBrush();
        BuildCharacterGrid(_selectionText);
        PopupPlacementHelper.Clamp(_popup, (FrameworkElement)_popup.PlacementTarget);
        _selectionSurface.Dispatcher.BeginInvoke(new Action(() => _selectionSurface.Focus()),
            System.Windows.Threading.DispatcherPriority.Input);
    }

    private void BuildCharacterGrid(string text)
    {
        _cells.Clear();
        _lines.Children.Clear();

        var normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var index = 0;
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            var wrap = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 1)
            };

            if (line.Length == 0)
            {
                wrap.Children.Add(new Border { Height = 18, Width = 1 });
            }

            foreach (var character in line)
            {
                var cellLabel = new TextBlock
                {
                    Text = character.ToString(),
                    FontSize = 13,
                    FontWeight = FontWeights.Normal,
                    LineHeight = 18,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (character == ' ')
                {
                    cellLabel.MinWidth = 8;
                }

                cellLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var box = new Border
                {
                    Padding = new Thickness(0, 2, 0, 2),
                    Margin = new Thickness(0),
                    Background = Brushes.Transparent,
                    Child = cellLabel,
                    Cursor = Cursors.Hand
                };
                var cell = new CharCell(index++, lineIndex, character, box);
                box.Tag = cell;
                _cells.Add(cell);
                wrap.Children.Add(box);
            }

            _lines.Children.Add(wrap);
        }

        UpdateSelectionCount();
    }

    private void SelectionSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var cell = FindCell(e.GetPosition(_selectionSurface));
        if (cell is null)
        {
            return;
        }

        _selectionSurface.Focus();
        _dragAnchor = cell.Index;
        _dragMode = !cell.Selected;
        _dragOriginal = _cells.Select(item => item.Selected).ToArray();
        _selectionSurface.CaptureMouse();
        ApplyRange(cell.Index, cell.Index, _dragMode);
        e.Handled = true;
    }

    private void SelectionSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragAnchor < 0 || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var cell = FindCell(e.GetPosition(_selectionSurface));
        if (cell is null)
        {
            return;
        }

        ApplyRange(_dragAnchor, cell.Index, _dragMode);
        e.Handled = true;
    }

    private void SelectionSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragAnchor < 0)
        {
            return;
        }

        _dragAnchor = -1;
        _dragOriginal = Array.Empty<bool>();
        _selectionSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void SelectionSurface_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SetAll(true);
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = CopyAsync(BuildSelectedText(), "已复制所选。");
        }
    }

    private CharCell? FindCell(Point point)
    {
        if (_selectionSurface.InputHitTest(point) is not DependencyObject hit)
        {
            return null;
        }

        while (hit is not null && !ReferenceEquals(hit, _selectionSurface))
        {
            if (hit is FrameworkElement { Tag: CharCell cell })
            {
                return cell;
            }

            hit = VisualTreeHelper.GetParent(hit);
        }

        return null;
    }

    private void ApplyRange(int start, int end, bool selected)
    {
        var from = Math.Min(start, end);
        var to = Math.Max(start, end);
        for (var i = 0; i < _cells.Count; i++)
        {
            // While the mouse is still down, cells that leave the current
            // range must return to their pre-drag state. Without this, dragging
            // back over a run of lit characters leaves the tail selected.
            var inRange = i >= from && i <= to;
            var target = inRange ? selected : (i < _dragOriginal.Length && _dragOriginal[i]);
            var cell = _cells[i];
            if (cell.Selected == target)
            {
                continue;
            }

            cell.Selected = target;
            cell.Box.Background = target ? _selectedBrush : Brushes.Transparent;
        }

        UpdateSelectionCount();
    }

    private void SetAll(bool selected)
    {
        foreach (var cell in _cells)
        {
            cell.Selected = selected;
            cell.Box.Background = selected ? _selectedBrush : Brushes.Transparent;
        }

        UpdateSelectionCount();
    }

    private string BuildSelectedText()
    {
        var lines = _cells
            .Where(cell => cell.Selected)
            .GroupBy(cell => cell.LineIndex)
            .OrderBy(group => group.Key)
            .Select(group => new string(group.Select(cell => cell.Character).ToArray()));

        return string.Join("\n", lines);
    }

    private void UpdateSelectionCount()
    {
        var count = _cells.Count(cell => cell.Selected);
        _selectionCount.Text = $"已选 {count} / {_cells.Count} 字";
        _copySelected.IsEnabled = count > 0;
    }

    private async Task CopyAsync(string text, string status)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            await _host.Clipboard.SetTextAsync(text);
            _host.SetStatus(status);
            Close();
        }
        catch (Exception ex)
        {
            _host.SetStatus("复制失败：" + ex.Message, true);
        }
    }

    private void Close()
    {
        _popup.IsOpen = false;
        _popup.Child = null;
        IsOpen = false;
    }

    private Button MakeOptionButton(string text)
    {
        var button = new Button
        {
            Content = text,
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(8, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ApplyStyle(button, "SecondaryButton");
        return button;
    }

    private Button MakeTinyButton(string text)
    {
        var button = new Button
        {
            Content = text,
            Height = 26,
            MinHeight = 0,
            Padding = new Thickness(4, 0, 4, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ApplyStyle(button, "QuietButton");
        return button;
    }

    private static Brush CreateSelectedBrush()
    {
        if (Application.Current.TryFindResource("AccentBrush") is SolidColorBrush accent)
        {
            var color = accent.Color;
            var wash = new SolidColorBrush(Color.FromArgb(0x45, color.R, color.G, color.B));
            wash.Freeze();
            return wash;
        }

        return Brushes.LightCoral;
    }

    private static Brush FindBrush(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Transparent;

    private static void ApplyStyle(FrameworkElement element, string key)
    {
        if (Application.Current.TryFindResource(key) is Style style)
        {
            if (element is Button button)
            {
                button.Style = style;
            }
            else if (element is TextBox textBox)
            {
                textBox.Style = style;
            }
        }
    }

    private sealed class CharCell(
        int index,
        int lineIndex,
        char character,
        Border box)
    {
        public int Index { get; } = index;
        public int LineIndex { get; } = lineIndex;
        public char Character { get; } = character;
        public Border Box { get; } = box;
        public bool Selected { get; set; }
    }
}
