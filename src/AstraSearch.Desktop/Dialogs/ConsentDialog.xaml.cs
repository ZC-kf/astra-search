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
using System.Windows.Input;

namespace AstraSearch.Desktop.Dialogs;

public partial class ConsentDialog : Window
{
    private bool _confirmed;

    public ConsentDialog()
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    public static bool Show(Window? owner, string title, string body, string preview, string confirmText)
    {
        var dialog = new ConsentDialog();
        dialog.TitleText.Text = title;
        dialog.BodyText.Text = body;
        dialog.PreviewText.Text = preview;
        dialog.ConfirmButton.Content = confirmText;
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.ShowDialog();
        return dialog._confirmed;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
