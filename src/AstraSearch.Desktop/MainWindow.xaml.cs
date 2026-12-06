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
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AstraSearch.Desktop.Views;

namespace AstraSearch.Desktop;

public partial class MainWindow : Window
{
    private readonly AppHost _host;
    private readonly EventHandler _themeChanged;
    private readonly EventHandler _appearanceChanged;
    private readonly EventHandler _hostChanged;
    private readonly Dictionary<string, UserControl> _pageCache = new(StringComparer.OrdinalIgnoreCase);
    private UserControl? _view;
    private string? _viewPage;
    private string _currentPage = "home";
    private bool _navigating;
    private bool _initializing = true;
    private bool _released;
    private readonly DispatcherTimer _idleRelease;
    private readonly DispatcherTimer _hiddenRelease;

    public MainWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        AppVersionText.Text = "v" + _host.CurrentAppVersion.ToString(3);
        _initializing = false;
        DataContext = host;
        ApplyBrandIcon();
        _themeChanged = (_, _) => ApplyBrandIcon();
        _appearanceChanged = (_, _) => ApplyBrandIcon();
        _hostChanged = (_, _) => RefreshCurrent();
        host.Theme.Changed += _themeChanged;
        host.AppearanceChanged += _appearanceChanged;
        host.Changed += _hostChanged;
        _idleRelease = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(5)
        };
        _idleRelease.Tick += (_, _) => ReleaseIdleWorkspace();
        _hiddenRelease = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _hiddenRelease.Tick += (_, _) =>
        {
            _hiddenRelease.Stop();
            if (IsVisible || _host.IsExiting)
            {
                return;
            }

            ReleaseView();
            TrimIdleMemory();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _idleRelease.Stop();
                _hiddenRelease.Stop();
                if (_view is null)
                {
                    Navigate(_currentPage);
                }
                else
                {
                    RefreshCurrent();
                }
            }
            else
            {
                // Keep the page tree warm for a short while so reopening the
                // workspace does not rebuild Settings/Home synchronously. The
                // five-minute idle path still closes the window and releases
                // everything; the shorter timer keeps idle memory bounded.
                _hiddenRelease.Stop();
                _hiddenRelease.Start();
                StartIdleRelease();
            }
        };
        Closed += (_, _) =>
        {
            _hiddenRelease.Stop();
            host.Theme.Changed -= _themeChanged;
            host.AppearanceChanged -= _appearanceChanged;
            host.Changed -= _hostChanged;
            ReleaseView();
        };
        Loaded += (_, _) =>
        {
            RefreshCurrent();
            ToolTipPolicy.Apply(this, _host.Settings.ShowToolbarToolTips);
            PositionOnPrimary();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var none = 1;
            DwmSetWindowAttribute(hwnd, 38, ref none, sizeof(int)); // DWMWA_SYSTEMBACKDROP_TYPE = None
            var margins = new MARGINS();
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    public string CurrentPage => _currentPage;
    public UserControl? CurrentView => _view;
    public SettingsView? CurrentSettings => _view as SettingsView;
    public WatchView? CurrentWatch => _view as WatchView;

    /// <summary>Height of the custom title strip; the guide overlay leaves
    /// this strip clickable so the user can still move the window.</summary>
    public double HeaderBarHeight => HeaderBar.ActualHeight;
    public FrameworkElement SettingsNavTarget => NavSettings;
    public FrameworkElement HomeNavTarget => NavHome;
    public FrameworkElement ResultNavTarget => NavResult;
    public FrameworkElement WatchNavTarget => NavWatch;
    public FrameworkElement UsageNavTarget => NavUsage;
    public FrameworkElement SkinNavTarget => NavSkin;

    public event EventHandler<string>? PageChanged;

    public void Navigate(string page)
    {
        if (string.IsNullOrWhiteSpace(page))
        {
            page = "home";
        }

        _currentPage = page;
        var pageChanged = !string.Equals(_viewPage, page, StringComparison.OrdinalIgnoreCase);
        if (pageChanged)
        {
            // Keep pages alive while the workspace window is open. Rebuilding
            // SettingsView (a large XAML tree) on every tab switch was the main
            // source of the "slow / janky" feeling. All cached pages are still
            // disposed as soon as the window is hidden, so idle memory stays low.
            if (!_pageCache.TryGetValue(page, out var view))
            {
                view = page switch
                {
                    "result" => new ResultView(_host),
                    "watch" => new WatchView(_host),
                    "usage" => new UsageView(_host),
                    "skin" => new CursorView(_host),
                    "settings" => new SettingsView(_host),
                    _ => new HomeView(_host)
                };
                _pageCache[page] = view;
            }

            _view = view;
            _viewPage = page;
            PageHost.Content = view;
        }

        Crumb.Text = page switch
        {
            "result" => "选区结果",
            "watch" => "持续监看",
            "usage" => "用量",
            "skin" => "光标外观",
            "settings" => "应用设置",
            _ => "工作台"
        };

        _navigating = true;
        var radio = page switch
        {
            "result" => NavResult,
            "watch" => NavWatch,
            "usage" => NavUsage,
            "skin" => NavSkin,
            "settings" => NavSettings,
            _ => NavHome
        };
        radio.IsChecked = true;
        _navigating = false;

        if (_view is IRefreshable refreshable)
        {
            refreshable.Refresh();
        }

        PageChanged?.Invoke(this, page);

        if (pageChanged)
        {
            // Start the motion only after the page has built its content.
            // Refreshing a heavy page inside the animation interval made the
            // first frame of navigation look frozen even though the slide was
            // running.
            UiMotion.Slide(PageHost, 7, 160);
        }

        RefreshStatus();
    }

    private void ReleaseView()
    {
        PageHost.Content = null;
        foreach (var page in _pageCache.Values)
        {
            if (page is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        _pageCache.Clear();
        _view = null;
        _viewPage = null;
    }

    private void ApplyBrandIcon()
    {
        var night = _host.Theme.IsNight;
        var star = string.Equals(_host.Settings.CursorStyle, "star", StringComparison.OrdinalIgnoreCase);
        BrandMarkDay.Visibility = !night && !star ? Visibility.Visible : Visibility.Collapsed;
        BrandMarkStarDay.Visibility = !night && star ? Visibility.Visible : Visibility.Collapsed;
        BrandMarkNight.Visibility = night && !star ? Visibility.Visible : Visibility.Collapsed;
        BrandMarkStarNight.Visibility = night && star ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var name = star
                ? (night ? "Assets/app-star-night.ico" : "Assets/app-star.ico")
                : (night ? "Assets/app-night.ico" : "Assets/app.ico");
            Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/" + name, UriKind.Absolute));
        }
        catch
        {
            // Keep the default application icon if the resource is unavailable.
        }
    }

    private void RefreshCurrent()
    {
        if (!IsVisible)
        {
            // A tray/hidden window must not rebuild every page on each stream
            // delta. The page refreshes when it becomes visible or is selected.
            return;
        }

        RefreshStatus();
        if (_view is IRefreshable refreshable)
        {
            refreshable.Refresh();
        }
    }

    private void RefreshStatus()
    {
        StatusText.Text = _host.StatusText;
        StatusText.Foreground = _host.StatusIsError
            ? (System.Windows.Media.Brush)FindResource("DangerBrush")
            : (System.Windows.Media.Brush)FindResource("DimBrush");
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializing || _navigating || sender is not RadioButton { Tag: string page })
        {
            return;
        }

        Navigate(page);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var page = e.Key switch
            {
                Key.D1 or Key.NumPad1 => "home",
                Key.D2 or Key.NumPad2 => "result",
                Key.D3 or Key.NumPad3 => "watch",
                Key.D4 or Key.NumPad4 => "usage",
                Key.D5 or Key.NumPad5 => "skin",
                Key.D6 or Key.NumPad6 => "settings",
                _ => null
            };
            if (page is not null)
            {
                Navigate(page);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F1)
        {
            Shortcut_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The window may have changed state between mouse down and drag.
        }
    }

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
        }
        else
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (MaximizeGlyph is not null)
        {
            MaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => Hide();

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    private void TrayMenu_Click(object sender, RoutedEventArgs e) => _host.Tray.ShowMenu();

    private void Shortcut_Click(object sender, RoutedEventArgs e)
    {
        _host.ShowMessage("快捷键", BuildShortcutHelp());
    }

    private string BuildShortcutHelp()
    {
        var settings = _host.Settings;
        string ProfileHotkey(string id, string fallback)
        {
            var profile = settings.HotkeyProfiles.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                return fallback;
            }

            return profile.Enabled && !string.IsNullOrWhiteSpace(profile.Gesture)
                ? profile.Gesture
                : "已关闭";
        }

        var lines = new List<string>
        {
            $"框选区域　{ProfileHotkey("manual", settings.Hotkey)}",
            $"自动解答　{ProfileHotkey("answer", "未设置")}",
            $"自动翻译　{ProfileHotkey("translate", "未设置")}",
            $"持续监看　{(settings.WatchHotkeyEnabled ? settings.WatchHotkey : "已关闭")}",
            "组合触发"
        };

        var triples = settings.TripleTapProfiles
            .Where(profile => profile.Enabled)
            .ToList();
        if (triples.Count == 0)
        {
            lines.Add("　全部关闭");
        }
        else
        {
            lines.AddRange(triples.Select(profile =>
                $"　{profile.Name}：按住 {profile.HoldKey}，2 秒内连点 {profile.TapKey} 三下"));
        }

        lines.Add("退出框选　Esc");
        lines.Add($"填入确认　{settings.FillHotkey}（仅在填入流程中临时注册）");
        lines.Add("页面切换　Ctrl+1 … Ctrl+6");
        lines.Add("本帮助　F1");
        return string.Join("\n", lines);
    }

    private void PositionOnPrimary()
    {
        var area = SystemParameters.WorkArea;
        // Do not let the hard minimum win over a small work area. The pages
        // are scrollable, so a slightly smaller window is preferable to a
        // borderless window whose footer is permanently off-screen.
        var maxWidth = Math.Max(520, area.Width - 24);
        var maxHeight = Math.Max(420, area.Height - 24);
        // WPF coerces Width/Height to MinWidth/MinHeight. Lower the minimum
        // first on a small or high-DPI work area, otherwise the window is
        // forced wider than the screen and its left rail is permanently cut off.
        if (MinWidth > maxWidth)
        {
            MinWidth = maxWidth;
        }
        if (MinHeight > maxHeight)
        {
            MinHeight = maxHeight;
        }
        Width = Math.Min(Math.Max(Width, MinWidth), maxWidth);
        Height = Math.Min(Math.Max(Height, MinHeight), maxHeight);
        Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
        Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_host.IsExiting && !_released)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private void StartIdleRelease()
    {
        if (_host.IsExiting || _released)
        {
            return;
        }

        _idleRelease.Stop();
        _idleRelease.Start();
    }

    private void ReleaseIdleWorkspace()
    {
        _idleRelease.Stop();
        if (IsVisible || _host.IsExiting)
        {
            return;
        }

        _released = true;
        _host.Main = null;
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // The window may already be in its closing path.
        }
    }

    private void TrimIdleMemory()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (IsVisible || _host.IsExiting || _released || _host.Selection.IsActive || _host.Selection.ExperienceOpen)
            {
                return;
            }

            AppHost.TrimWorkingSet();
        }));
    }
}
