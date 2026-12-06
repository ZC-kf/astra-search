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
using System.Windows.Input;
using AstraSearch.Core.Watch;
using AstraSearch.Desktop.Experience;

namespace AstraSearch.Desktop.Watch;

public partial class WatchModelDialog : Window
{
    private readonly AppHost _host;
    private bool _loading;

    public WatchModelDialog(AppHost host, WatchTask? task = null)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        _host = host;
        _loading = true;
        try
        {
            var profiles = _host.GetModelProfiles()
                .Select(profile => new ProfileOption(
                    profile.ProviderId,
                    string.Equals(profile.ProviderName, profile.KeyName, StringComparison.OrdinalIgnoreCase)
                        ? profile.ProviderName
                        : $"{profile.ProviderName} · {profile.KeyName}",
                    profile.Detail,
                    profile.DefaultModel))
                .ToList();
            profiles.Insert(0, new ProfileOption(string.Empty, "跟随当前模型", "使用设置里的当前模型与思考强度", string.Empty));
            ProfileBox.ItemsSource = profiles;
            ReasoningBox.ItemsSource = new[]
            {
                new ReasoningOption(null, "跟随当前"),
                new ReasoningOption(0, "Min · 最少"),
                new ReasoningOption(16, "Low · 低"),
                new ReasoningOption(33, "Med · 中"),
                new ReasoningOption(50, "High · 高"),
                new ReasoningOption(66, "XHigh · 很高"),
                new ReasoningOption(83, "Max · 最大"),
                new ReasoningOption(100, "Ultra · 极限")
            };
            var taskProvider = task?.ModelProviderId ?? string.Empty;
            var selectedProfile = profiles.FirstOrDefault(profile =>
                string.Equals(profile.ProviderId, taskProvider, StringComparison.OrdinalIgnoreCase)) ?? profiles[0];
            ProfileBox.SelectedItem = selectedProfile;
            PopulateModels(selectedProfile, task?.Model ?? string.Empty);
            var depth = task?.ReasoningDepth;
            ReasoningBox.SelectedItem = ReasoningBox.Items.OfType<ReasoningOption>()
                .FirstOrDefault(option => option.Depth == depth) ?? ReasoningBox.Items.OfType<ReasoningOption>().First();
            if (profiles.Count == 1)
            {
                ErrorText.Text = "还没有保存模型；可以先跟随当前模型，或到“设置 → 模型与费用”添加 API Key。";
                ErrorText.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    public string SelectedProviderId { get; private set; } = string.Empty;
    public string SelectedModel { get; private set; } = string.Empty;
    public int? SelectedReasoningDepth { get; private set; }

    private void Profile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileBox.SelectedItem is not ProfileOption profile)
        {
            return;
        }

        PopulateModels(profile, string.Empty);
    }

    private void PopulateModels(ProfileOption profile, string preferred)
    {
        if (string.IsNullOrWhiteSpace(profile.ProviderId))
        {
            ModelBox.ItemsSource = new[] { "跟随当前模型" };
            ModelBox.SelectedIndex = 0;
            ModelBox.IsEnabled = false;
            return;
        }

        var models = _host.GetModelsForProfile(profile.ProviderId).ToList();
        if (models.Count == 0 && !string.IsNullOrWhiteSpace(profile.DefaultModel))
        {
            models.Add(profile.DefaultModel);
        }

        ModelBox.ItemsSource = models;
        ModelBox.IsEnabled = models.Count > 0;
        var selected = models.FirstOrDefault(model =>
                           string.Equals(model, preferred, StringComparison.OrdinalIgnoreCase))
                       ?? models.FirstOrDefault();
        ModelBox.SelectedItem = selected;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not ProfileOption profile)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(profile.ProviderId) && ModelBox.SelectedItem is not string model)
        {
            ErrorText.Text = "请选择一个模型。";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        SelectedProviderId = profile.ProviderId;
        SelectedModel = string.IsNullOrWhiteSpace(profile.ProviderId) ? string.Empty : (string)ModelBox.SelectedItem!;
        SelectedReasoningDepth = (ReasoningBox.SelectedItem as ReasoningOption)?.Depth;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            Close();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private sealed record ProfileOption(string ProviderId, string Label, string Detail, string DefaultModel);
    private sealed record ReasoningOption(int? Depth, string Label);
}
