// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AstraSearch.Setup;

public partial class SetupDialog : Window
{
    public SetupDialog(string title, string message, bool yesNo, bool warning)
    {
        InitializeComponent();
        Title = title;
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        DialogMark.Text = warning ? "!" : "i";
        DialogMarkBorder.Background = warning
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("StrongBorderBrush");

        if (yesNo)
        {
            NoButton.Visibility = Visibility.Visible;
            YesButton.Content = "是";
        }

        SourceInitialized += (_, _) => ApplyDarkTitleBar();
    }

    public static bool Show(Window owner, string title, string message, bool yesNo = false, bool warning = false)
    {
        var dialog = new SetupDialog(title, message, yesNo, warning)
        {
            Owner = owner
        };
        return dialog.ShowDialog() == true;
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void No_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var enabled = 1;
            var result = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
            if (result != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
            }

            var caption = 0x001A140F;
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            var text = 0x00DCE7ED;
            DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
            var border = 0x0042362B;
            DwmSetWindowAttribute(handle, 34, ref border, sizeof(int));
        }
        catch
        {
            // Older Windows builds may not support dark caption attributes.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
