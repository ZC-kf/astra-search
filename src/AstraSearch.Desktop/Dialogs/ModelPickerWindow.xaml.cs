// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AstraSearch.Desktop.Dialogs;

public partial class ModelPickerWindow : Window
{
    private readonly List<ModelOption> _options;

    public ModelPickerWindow(string providerName, string message, IEnumerable<string> models)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        var candidates = models
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(model => model, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _options = candidates.Select(model => new ModelOption(model)).ToList();
        TitleText.Text = $"添加 {providerName} 的模型";
        MessageText.Text = message;
        HintText.Text = $"共 {_options.Count} 个候选模型。勾选后只保存到本机；之后可在“已保存的模型”中切换。";
        ModelList.ItemsSource = _options;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
            }
        };
        Loaded += (_, _) => Activate();
    }

    public IReadOnlyList<string> SelectedModels { get; private set; } = [];

    private void SelectAll_Changed(object sender, RoutedEventArgs e)
    {
        var selected = SelectAllBox.IsChecked == true;
        foreach (var option in _options)
        {
            option.IsSelected = selected;
        }

        UpdateSelection();
    }

    private void ModelCheck_Changed(object sender, RoutedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var count = _options.Count(option => option.IsSelected);
        SelectionText.Text = count == 0 ? "尚未选择模型" : $"已选择 {count} 个模型";
        AddButton.IsEnabled = count > 0;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        SelectedModels = _options
            .Where(option => option.IsSelected)
            .Select(option => option.Model)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (SelectedModels.Count == 0)
        {
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    public sealed class ModelOption : INotifyPropertyChanged
    {
        private bool _isSelected;

        public ModelOption(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                {
                    return;
                }

                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
