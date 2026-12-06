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
using System.Windows.Media.Animation;
using AstraSearch.Desktop;

namespace AstraSearch.Desktop.Experience;

/// <summary>
/// Small model picker used by both the floating panel and the selection
/// toolbar. A saved API-key profile is the first level; its models are the
/// second level, and both levels keep a per-profile reasoning depth.
/// </summary>
public static class ModelSwitcherPopup
{
    public static void Show(FrameworkElement anchor, AppHost host, Action? changed = null)
    {
        // A toolbar flyout is deliberately pinned: the previous transient
        // popup disappeared as soon as the pointer left the button, which made
        // the reasoning slider nearly impossible to use. A second click on the
        // same button closes it; clicking another toolbar button also closes it.
        if (anchor.Tag is Popup existing && existing.IsOpen)
        {
            existing.IsOpen = false;
            anchor.Tag = null;
            return;
        }

        var surface = (Brush)anchor.FindResource("PanelSurfaceBrush");
        var stroke = (Brush)anchor.FindResource("StrokeBrush");
        var text = (Brush)anchor.FindResource("TextBrush");
        var dim = (Brush)anchor.FindResource("DimBrush");
        var accent = (Brush)anchor.FindResource("AccentBrush");
        var inset = surface;

        var root = new StackPanel { Margin = new Thickness(14, 12, 14, 14) };
        root.Children.Add(new TextBlock
        {
            Text = "模型配置",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = text
        });
        root.Children.Add(new TextBlock
        {
            Text = "先选择配置，再选择该配置保存的模型与思考程度。",
            FontSize = 11,
            Foreground = dim,
            Margin = new Thickness(0, 4, 0, 10),
            TextWrapping = TextWrapping.Wrap
        });

        var profiles = host.GetModelProfiles();
        if (profiles.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = "还没有已连接的模型。请到设置 → 模型与费用添加。",
                FontSize = 11,
                Foreground = dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 4)
            });

            var emptyCard = new Border
            {
                Width = 350,
                Background = surface,
                BorderBrush = stroke,
                BorderThickness = new Thickness(1),
                Child = root,
                Opacity = 0
            };
            var emptyPopup = new Popup
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Bottom,
                StaysOpen = true,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.None,
                Child = emptyCard
            };
            emptyPopup.Opened += (_, _) => UiMotion.PopIn(emptyCard, 3, 130);
            emptyPopup.Closed += (_, _) => anchor.Tag = null;
            anchor.Tag = emptyPopup;
            emptyPopup.IsOpen = true;
            PopupPlacementHelper.Clamp(emptyPopup, anchor);
            return;
        }

        var profileList = new StackPanel();
        var profileRows = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        var profileDetails = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        var activeProfileId = host.Settings.ActiveProviderId;
        if (!profiles.Any(profile =>
                string.Equals(profile.ProviderId, activeProfileId, StringComparison.OrdinalIgnoreCase)))
        {
            activeProfileId = profiles[0].ProviderId;
        }

        // Declared here because the profile-row click handlers call
        // LoadProfileEditor below. The controls are created after the profile
        // list so they can appear beneath it in the visual tree.
        ComboBox modelCombo = null!;
        TextBlock emptyModels = null!;
        ToggleButton depthToggle = null!;
        TextBlock depthValue = null!;
        Grid sliderHost = null!;
        Border fill = null!;
        Border thumb = null!;
        double currentDepth = 0;
        var updatingModel = false;
        var dragging = false;

        void RefreshProfileRows()
        {
            foreach (var profile in profiles)
            {
                if (!profileRows.TryGetValue(profile.ProviderId, out var row))
                {
                    continue;
                }

                var active = string.Equals(profile.ProviderId, activeProfileId, StringComparison.OrdinalIgnoreCase);
                row.Background = active ? inset : Brushes.Transparent;
                row.BorderBrush = active ? accent : stroke;
                row.BorderThickness = new Thickness(active ? 3 : 0, 0, 0, 1);
                if (profileDetails.TryGetValue(profile.ProviderId, out var detail))
                {
                    detail.Foreground = active ? accent : dim;
                    detail.Text = profile.Subtitle + " · " + (active ? "当前配置" : "已保存");
                }
            }
        }

        foreach (var profile in profiles)
        {
            var row = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = stroke,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 7, 8, 7),
                Cursor = Cursors.Hand,
                Tag = profile.ProviderId
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = profile.KeyName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = text
            });
            var detail = new TextBlock
            {
                Text = profile.Subtitle,
                FontSize = 10,
                Foreground = dim,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(detail);
            row.Child = stack;
            row.MouseUp += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left)
                {
                    return;
                }

                if (!host.SetActiveProfile(profile.ProviderId))
                {
                    return;
                }

                activeProfileId = profile.ProviderId;
                RefreshProfileRows();
                LoadProfileEditor(profile.ProviderId);
                changed?.Invoke();
            };
            profileRows[profile.ProviderId] = row;
            profileDetails[profile.ProviderId] = detail;
            profileList.Children.Add(row);
        }

        root.Children.Add(new Border
        {
            Background = inset,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2),
            MaxHeight = 170,
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = profileList
            }
        });

        root.Children.Add(new Border
        {
            Height = 1,
            Background = stroke,
            Margin = new Thickness(0, 12, 0, 10)
        });

        root.Children.Add(new TextBlock
        {
            Text = "选择模型",
            FontSize = 11,
            Foreground = text,
            Margin = new Thickness(0, 0, 0, 4)
        });

        modelCombo = new ComboBox
        {
            Height = 30,
            FontSize = 11,
            Padding = new Thickness(8, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (anchor.TryFindResource("AstraComboBox") is Style comboStyle)
        {
            modelCombo.Style = comboStyle;
        }

        root.Children.Add(modelCombo);
        emptyModels = new TextBlock
        {
            Text = "这个配置还没有保存模型，请先在设置中编辑模型。",
            FontSize = 10,
            Foreground = dim,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
            Visibility = Visibility.Collapsed
        };
        root.Children.Add(emptyModels);

        root.Children.Add(new Border
        {
            Height = 1,
            Background = stroke,
            Margin = new Thickness(0, 12, 0, 10)
        });

        var depthHeader = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        depthHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        depthHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var depthLabel = new TextBlock
        {
            Text = "思考深度",
            FontSize = 11,
            Foreground = text,
            VerticalAlignment = VerticalAlignment.Center
        };
        depthHeader.Children.Add(depthLabel);
        depthToggle = new ToggleButton
        {
            Style = (Style)anchor.FindResource("AstraToggle"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(depthToggle, 1);
        depthHeader.Children.Add(depthToggle);
        root.Children.Add(depthHeader);

        depthValue = new TextBlock
        {
            Text = "关闭 · Min",
            FontSize = 10,
            Foreground = dim,
            Margin = new Thickness(0, 0, 0, 5)
        };
        root.Children.Add(depthValue);

        sliderHost = new Grid
        {
            Height = 24,
            Margin = new Thickness(0, 2, 0, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            IsEnabled = false,
            Opacity = 0.45
        };
        var track = new Border
        {
            Height = 3,
            Background = stroke,
            CornerRadius = new CornerRadius(1.5),
            VerticalAlignment = VerticalAlignment.Center
        };
        fill = new Border
        {
            Height = 3,
            Background = accent,
            CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 0
        };
        thumb = new Border
        {
            Width = 12,
            Height = 12,
            Background = accent,
            BorderBrush = surface,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        sliderHost.Children.Add(track);
        sliderHost.Children.Add(fill);
        sliderHost.Children.Add(thumb);
        root.Children.Add(sliderHost);

        void UpdateDepthValue(int value)
        {
            depthValue.Text = value <= 0
                ? "关闭 · Min"
                : "深度思考 · " + AppHost.ReasoningLabel(value);
        }

        void RenderDepth(bool animate)
        {
            var usable = Math.Max(0, sliderHost.ActualWidth - 12);
            var x = Math.Clamp(currentDepth / 100.0 * usable, 0, usable);
            var fillAnimation = new DoubleAnimation(x, TimeSpan.FromMilliseconds(animate ? 140 : 0))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var thumbAnimation = new ThicknessAnimation(new Thickness(x, 0, 0, 0), TimeSpan.FromMilliseconds(animate ? 140 : 0))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fill.BeginAnimation(FrameworkElement.WidthProperty, fillAnimation);
            thumb.BeginAnimation(FrameworkElement.MarginProperty, thumbAnimation);
            UpdateDepthValue((int)Math.Round(currentDepth));
        }

        void ApplyDepthState()
        {
            var enabled = currentDepth > 0;
            depthToggle.IsChecked = enabled;
            sliderHost.IsEnabled = enabled;
            sliderHost.Opacity = enabled ? 1 : 0.45;
            RenderDepth(false);
        }

        void SetFromPoint(double x)
        {
            var usable = Math.Max(1, sliderHost.ActualWidth - 12);
            currentDepth = Math.Clamp(x / usable * 100.0, 0, 100);
            RenderDepth(false);
        }

        void LoadProfileEditor(string providerId)
        {
            var profile = host.GetModelProfiles()
                .FirstOrDefault(item => string.Equals(item.ProviderId, providerId, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                return;
            }

            updatingModel = true;
            var models = host.GetModelsForProfile(providerId);
            modelCombo.ItemsSource = models;
            modelCombo.SelectedItem = models.Contains(profile.DefaultModel, StringComparer.OrdinalIgnoreCase)
                ? profile.DefaultModel
                : models.FirstOrDefault();
            modelCombo.IsEnabled = models.Count > 0;
            emptyModels.Visibility = models.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            updatingModel = false;

            currentDepth = profile.ReasoningDepth;
            ApplyDepthState();
        }

        modelCombo.SelectionChanged += (_, _) =>
        {
            if (updatingModel || modelCombo.SelectedItem is not string model ||
                string.IsNullOrWhiteSpace(activeProfileId))
            {
                return;
            }

            if (host.SetActiveModel(activeProfileId, model))
            {
                changed?.Invoke();
            }
        };

        sliderHost.SizeChanged += (_, _) => RenderDepth(false);
        sliderHost.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!sliderHost.IsEnabled)
            {
                return;
            }

            dragging = true;
            sliderHost.CaptureMouse();
            SetFromPoint(e.GetPosition(sliderHost).X);
            e.Handled = true;
        };
        sliderHost.PreviewMouseMove += (_, e) =>
        {
            if (dragging)
            {
                SetFromPoint(e.GetPosition(sliderHost).X);
                e.Handled = true;
            }
        };
        sliderHost.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!dragging)
            {
                return;
            }

            dragging = false;
            sliderHost.ReleaseMouseCapture();
            var step = 100.0 / 6.0;
            currentDepth = Math.Clamp(Math.Round(currentDepth / step, MidpointRounding.AwayFromZero) * step, 0.0, 100.0);
            if (host.SetProfileReasoningDepth(activeProfileId, (int)Math.Round(currentDepth)))
            {
                RenderDepth(true);
                changed?.Invoke();
            }

            e.Handled = true;
        };
        depthToggle.Click += (_, _) =>
        {
            var enabled = depthToggle.IsChecked == true;
            if (!host.SetProfileReasoningEnabled(activeProfileId, enabled))
            {
                return;
            }

            var profile = host.GetModelProfiles()
                .FirstOrDefault(item =>
                    string.Equals(item.ProviderId, activeProfileId, StringComparison.OrdinalIgnoreCase));
            currentDepth = profile?.ReasoningDepth ?? 0;
            ApplyDepthState();
            changed?.Invoke();
        };

        var labels = new UniformGrid { Columns = 7, Margin = new Thickness(0, 3, 0, 0) };
        foreach (var label in new[] { "Min", "Low", "Med", "High", "XHigh", "Max", "Ultra" })
        {
            labels.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 9,
                Foreground = dim,
                HorizontalAlignment = HorizontalAlignment.Left
            });
        }

        root.Children.Add(labels);

        RefreshProfileRows();
        LoadProfileEditor(activeProfileId);

        var card = new Border
        {
            Width = 350,
            Background = surface,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Child = root,
            Opacity = 0
        };
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            StaysOpen = true,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            Child = card
        };
        popup.Opened += (_, _) => UiMotion.PopIn(card, 3, 130);
        popup.Closed += (_, _) => anchor.Tag = null;
        anchor.Tag = popup;
        popup.IsOpen = true;
        PopupPlacementHelper.Clamp(popup, anchor);
    }
}
