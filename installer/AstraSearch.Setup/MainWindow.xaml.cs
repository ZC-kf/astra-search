// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AstraSearch.Setup;

public partial class MainWindow : Window
{
    private readonly bool _uninstallMode;
    private string _packageDirectory;
    private readonly bool _updateMode;
    private bool _existingInstall;
    private bool _installCompleted;
    private string? _installedTarget;
    private string? _installedApp;
    private string? _temporaryPackageRoot;
    private bool _busy;
    private bool _checkingGitHub;
    private GitHubRelease? _githubRelease;

    public MainWindow(bool uninstallMode, string? updateTarget = null)
    {
        _uninstallMode = uninstallMode;
        _updateMode = !string.IsNullOrWhiteSpace(updateTarget);
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyDarkTitleBar();
        var setupVersion = typeof(MainWindow).Assembly.GetName().Version;
        SetupVersionText.Text = setupVersion is null ? "v1.0.0" : $"v{setupVersion.Major}.{setupVersion.Minor}.{setupVersion.Build}";
        _packageDirectory = ResolvePackageDirectory(uninstallMode);
        var defaultTarget = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "Astra Search");
        InstallPathBox.Text = uninstallMode
            ? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)
            : _updateMode
                ? Path.GetFullPath(updateTarget!)
                : defaultTarget;
        if (_updateMode)
        {
            InstallPathBox.IsReadOnly = true;
            BrowseButton.IsEnabled = false;
            StepText.Text = "步骤 1 / 3 · 更新检查";
            TitleText.Text = "更新 Astra Search";
            SubtitleText.Text = "将用新版程序文件替换当前安装目录中的程序文件，保留本机设置、Key 引用、用量和任务。";
            InstallButton.Content = "安装更新";
            PathHint.Text = "更新会先关闭 Astra Search，再替换程序文件；用户数据不在安装目录内。";
            UpdatePanel.Visibility = Visibility.Visible;
            UpdateTitle.Text = "GitHub 更新检查";
            UpdateStatus.Text = "正在检查最新版本…";
        }
        else if (!uninstallMode)
        {
            DetectExistingInstall(defaultTarget);
        }

        InstallPathBox.TextChanged += (_, _) =>
        {
            if (!_busy)
            {
                RefreshChecks();
            }
        };
        Loaded += async (_, _) =>
        {
            RefreshChecks();
            if (!_uninstallMode && (_existingInstall || _updateMode))
            {
                await CheckGitHubUpdateAsync(showFailure: true);
            }
        };
        if (uninstallMode)
        {
            ConfigureUninstaller();
        }
    }

    private string ResolvePackageDirectory(bool uninstallMode)
    {
        var beside = AppContext.BaseDirectory;
        if (Directory.Exists(Path.Combine(beside, "app")))
        {
            return beside;
        }

        if (uninstallMode)
        {
            return beside;
        }

        var archive = Path.Combine(beside, "AstraSearch.package.zip");
        if (!File.Exists(archive))
        {
            throw new InvalidOperationException("安装包不完整，请重新下载安装程序。");
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "AstraSearchSetup-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            ZipFile.ExtractToDirectory(archive, root);
            if (!Directory.Exists(Path.Combine(root, "app")))
            {
                throw new InvalidOperationException("安装包不完整，请重新下载安装程序。");
            }

            _temporaryPackageRoot = root;
            return root;
        }
        catch
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
            }

            throw;
        }
    }

    private void DetectExistingInstall(string defaultTarget)
    {
        var candidates = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AstraSearch");
            var installLocation = key?.GetValue("InstallLocation") as string;
            if (!string.IsNullOrWhiteSpace(installLocation))
            {
                candidates.Add(installLocation);
            }
        }
        catch
        {
        }

        candidates.Add(defaultTarget);
        var existing = candidates
            .Select(path =>
            {
                try
                {
                    return Path.GetFullPath(path);
                }
                catch
                {
                    return null;
                }
            })
            .Where(path => path is not null && IsAstraInstall(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (existing is null)
        {
            return;
        }

        _existingInstall = true;
        InstallPathBox.Text = existing;
        InstallPathBox.IsReadOnly = true;
        BrowseButton.IsEnabled = false;
        StepText.Text = "步骤 1 / 3 · 更新检查";
        TitleText.Text = "更新 Astra Search";
        SubtitleText.Text = "检测到本机已安装 Astra Search，将进行差异安装：保留设置、Key 引用、用量和任务，只替换程序文件。";
        InstallButton.Content = "差异安装";
        PathHint.Text = "已自动选择现有安装目录；不需要重新配置，也不会产生重复安装。";
        UpdatePanel.Visibility = Visibility.Visible;
        UpdateTitle.Text = "GitHub 更新检查";
        UpdateStatus.Text = "正在检查最新版本…";
    }

    private void ConfigureUninstaller()
    {
        Title = "卸载 Astra Search";
        StepText.Text = "卸载程序";
        EyebrowText.Text = "ASTRA SEARCH / 卸载";
        TitleText.Text = "卸载 Astra Search";
        SubtitleText.Text = "将移除程序文件与快捷方式。本机设置、API Key 引用和截图默认保留，便于以后重新使用。";
        InstallButton.Content = "卸载";
        InstallButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(178, 58, 43));
        InstallButton.BorderBrush = InstallButton.Background;
        BrowseButton.IsEnabled = false;
        InstallPathBox.IsReadOnly = true;
        LaunchBox.Visibility = Visibility.Collapsed;
        StartupBox.Visibility = Visibility.Collapsed;
        DesktopBox.Visibility = Visibility.Collapsed;
        UpdatePanel.Visibility = Visibility.Collapsed;
        PathHint.Text = "卸载程序位于安装目录内。";
        CheckStatus.Text = "准备就绪。";
        ProgressLabel.Text = "确认后开始卸载";
    }

    private void RefreshChecks()
    {
        if (_uninstallMode)
        {
            var uninstallTarget = InstallPathBox.Text.Trim();
            if (!IsAstraInstall(uninstallTarget))
            {
                CheckDetails.Text = "目标目录缺少 Astra Search 安装清单，已拒绝卸载。";
                CheckStatus.Text = "这不是有效的 Astra Search 安装目录；不会删除任何文件。";
                CheckStatus.Foreground = System.Windows.Media.Brushes.OrangeRed;
                InstallButton.IsEnabled = false;
                return;
            }

            CheckDetails.Text = "将删除安装目录中的程序、运行时、模型与文档。\n本机设置和截图不会被删除。";
            CheckStatus.Text = "已确认是 Astra Search 安装目录，可以卸载。";
            InstallButton.IsEnabled = true;
            return;
        }

        StepText.Text = _existingInstall || _updateMode
            ? "步骤 1 / 3 · 更新检查"
            : "步骤 1 / 3 · 检查安装位置";
        var lines = new List<string>();
        var ok = true;
        void Check(string label, bool passed, string detail)
        {
            lines.Add((passed ? "✓  " : "✕  ") + label + " · " + detail);
            ok &= passed;
        }

        void Note(string label, string detail) => lines.Add("·  " + label + " · " + detail);

        var appRoot = Path.Combine(_packageDirectory, "app");
        var app = Path.Combine(appRoot, "AstraSearch.exe");
        var mcp = Path.Combine(appRoot, "mcp", "AstraSearch.Mcp.exe");
        var models = Path.Combine(appRoot, "models", "v5");
        var ffmpeg = Path.Combine(appRoot, "ffmpeg.exe");
        var agents = Path.Combine(appRoot, "agents", "README.md");
        var fileCount = Directory.Exists(appRoot)
            ? Directory.EnumerateFiles(appRoot, "*", SearchOption.AllDirectories).Count()
            : 0;

        Check("安装包", Directory.Exists(appRoot) && fileCount > 0,
            fileCount > 0 ? "程序文件完整，共 " + fileCount.ToString("N0") + " 个文件" : "缺少程序文件");
        Check("主程序", File.Exists(app), File.Exists(app) ? "AstraSearch.exe 已就绪" : "缺少 AstraSearch.exe");
        Check("MCP 助手", File.Exists(mcp), File.Exists(mcp) ? "随包提供，Agent 集成可用" : "缺少 AstraSearch.Mcp.exe");
        Check("本地 OCR 模型", Directory.Exists(models) && Directory.EnumerateFiles(models).Any(),
            Directory.Exists(models) ? "RapidOCR PP-OCRv5" : "缺少 models/v5");
        Check("随包运行时", File.Exists(Path.Combine(appRoot, "hostfxr.dll")) &&
                           File.Exists(Path.Combine(appRoot, "coreclr.dll")),
            "自包含 .NET 10，无需联网安装");
        Check("VC++ 运行库", File.Exists(Path.Combine(appRoot, "msvcp140.dll")) &&
                            File.Exists(Path.Combine(appRoot, "vcruntime140.dll")) &&
                            File.Exists(Path.Combine(appRoot, "vcruntime140_1.dll")),
            "已随包提供 x64 运行库");
        Check("录屏组件", File.Exists(ffmpeg), File.Exists(ffmpeg) ? "FFmpeg 已随包提供" : "缺少 ffmpeg.exe，录屏不可用");
        if (File.Exists(agents))
        {
            Note("Agent 模板", "配置文件已随包提供");
        }
        else
        {
            Note("Agent 模板", "未随包提供，不影响主程序");
        }

        Check("Windows 版本", Environment.OSVersion.Version.Build >= 22000,
            "Windows 11（build " + Environment.OSVersion.Version.Build + "）");
        Check("系统架构", Environment.Is64BitOperatingSystem,
            Environment.Is64BitOperatingSystem ? "x64" : "需要 64 位 Windows");

        var target = InstallPathBox.Text.Trim();
        var targetValid = false;
        try
        {
            target = Path.GetFullPath(target);
            targetValid = Path.IsPathFullyQualified(target);
        }
        catch
        {
            target = string.Empty;
        }

        if (targetValid)
        {
            var targetIsAstra = IsAstraInstall(target);
            var targetHasOtherFiles = Directory.Exists(target) &&
                                      Directory.EnumerateFileSystemEntries(target).Any() &&
                                      !targetIsAstra;
            Check("目标位置", !targetHasOtherFiles && CanWriteTarget(target),
                targetHasOtherFiles
                    ? "目录中已有其他文件，请换空目录"
                    : targetIsAstra
                        ? "已有 Astra Search，将保留用户数据并差异更新"
                        : CanWriteTarget(target) ? "目录可写" : "目录不可写，请换一个有权限的位置");
            try
            {
                var root = Path.GetPathRoot(target);
                var drive = string.IsNullOrWhiteSpace(root) ? null : new DriveInfo(root);
                var free = drive?.AvailableFreeSpace ?? 0;
                Check("磁盘空间", free > 1200L * 1024 * 1024,
                    (free / (1024.0 * 1024.0 * 1024.0)).ToString("0.0") + " GB 可用，需要约 1.2 GB");
            }
            catch
            {
                Check("磁盘空间", false, "无法读取安装位置");
            }

            if (targetIsAstra)
            {
                var installed = TryGetInstalledVersion(target);
                Note("已安装版本", installed is null ? "安装清单中没有版本号" : "v" + installed.ToString(3));
                if (_githubRelease is not null && installed is not null && _githubRelease.Version > installed)
                {
                    Note("可用更新", "GitHub 上有 v" + _githubRelease.DisplayVersion + "，可从更新面板下载");
                }
            }
        }
        else
        {
            Check("目标位置", false, "请输入完整的安装路径");
        }

        if (AnyAstraProcess())
        {
            Note("运行中的 Astra", "安装或更新时会自动关闭，不会删除用户设置");
        }

        CheckDetails.Text = string.Join(Environment.NewLine, lines);
        CheckStatus.Text = ok
            ? "环境检查通过。点击下方按钮开始安装；安装过程会显示进度并再次自检。"
            : "有检查项未通过。请按提示处理后再继续。";
        CheckStatus.Foreground = ok
            ? System.Windows.Media.Brushes.MediumSeaGreen
            : System.Windows.Media.Brushes.OrangeRed;
        InstallButton.IsEnabled = ok && !_busy;
        if (!_installCompleted && !_busy)
        {
            InstallButton.Content = _existingInstall || _updateMode ? "差异安装" : "开始安装";
        }
        if (string.IsNullOrWhiteSpace(ProgressLabel.Text) || ProgressLabel.Text == "准备安装")
        {
            ProgressLabel.Text = "准备安装 · 会保留用户数据";
        }
    }

    private static bool CanWriteTarget(string target)
    {
        try
        {
            var directory = Directory.Exists(target)
                ? target
                : Directory.GetParent(target)?.FullName;
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return false;
            }

            var probe = Path.Combine(directory, ".astra-write-test-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
            }

            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool AnyAstraProcess() =>
        Process.GetProcessesByName("AstraSearch").Length > 0 ||
        Process.GetProcessesByName("AstraSearch.Mcp").Length > 0;

    private static Version? TryGetInstalledVersion(string target)
    {
        try
        {
            using var document = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(target, "install-manifest.json")));
            return document.RootElement.TryGetProperty("version", out var version) &&
                   Version.TryParse(version.GetString(), out var parsed)
                ? parsed
                : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task CheckGitHubUpdateAsync(bool showFailure)
    {
        if (_uninstallMode || _checkingGitHub)
        {
            return;
        }

        _checkingGitHub = true;
        UpdatePanel.Visibility = Visibility.Visible;
        UpdateTitle.Text = "GitHub 更新检查";
        UpdateStatus.Text = "正在从 GitHub 获取最新版本（失败会自动重试 3 次）…";
        CheckUpdateButton.IsEnabled = false;
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        OpenRepoButton.Visibility = Visibility.Collapsed;
        try
        {
            var target = InstallPathBox.Text.Trim();
            var installed = TryGetInstalledVersion(target) ??
                            (typeof(MainWindow).Assembly.GetName().Version ?? new Version(1, 0, 0));
            var result = await GitHubUpdateService.CheckAsync(installed);
            if (result.Error is not null || result.Release is null)
            {
                _githubRelease = null;
                UpdateTitle.Text = "暂时无法检查 GitHub";
                UpdateStatus.Text = (result.Error ?? "没有获取到 Release。") +
                                     " 可以打开下载页手动获取安装包，或继续使用随包差异安装。";
                OpenRepoButton.Visibility = Visibility.Visible;
                if (showFailure)
                {
                    ShowGitHubFallback(result.Error);
                }

                return;
            }

            _githubRelease = result.Release;
            if (_githubRelease.Version > installed)
            {
                UpdateTitle.Text = "发现新版本 v" + _githubRelease.DisplayVersion;
                UpdateStatus.Text = "将优先从 GitHub 下载最新安装包并覆盖安装；下载失败会重试 3 次，失败后显示仓库地址。" +
                                     "当前版本 v" + installed.ToString(3) + "。";
                InstallUpdateButton.Visibility = Visibility.Visible;
                OpenRepoButton.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateTitle.Text = "已是最新版本 v" + installed.ToString(3);
                UpdateStatus.Text = "GitHub 上没有比当前安装更新的版本；可以继续用随包文件做差异修复。";
                OpenRepoButton.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _githubRelease = null;
            UpdateTitle.Text = "更新检查失败";
            UpdateStatus.Text = "无法访问 GitHub：" + ex.Message + " 可打开下载页手动下载。";
            OpenRepoButton.Visibility = Visibility.Visible;
            if (showFailure)
            {
                ShowGitHubFallback(ex.Message);
            }
        }
        finally
        {
            _checkingGitHub = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) =>
        await CheckGitHubUpdateAsync(showFailure: true);

    private void OpenRepo_Click(object sender, RoutedEventArgs e) => GitHubUpdateService.OpenReleasesPage();

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_githubRelease is null)
        {
            await CheckGitHubUpdateAsync(showFailure: true);
            return;
        }

        var target = InstallPathBox.Text.Trim();
        if (!IsAstraInstall(target))
        {
            SetupDialog.Show(
                this,
                "Astra Search 更新",
                "当前目录不是有效的 Astra Search 安装目录，无法执行覆盖更新。",
                yesNo: false,
                warning: true);
            return;
        }

        InstallUpdateButton.IsEnabled = false;
        CheckUpdateButton.IsEnabled = false;
        InstallButton.IsEnabled = false;
        CheckStatus.Text = "正在从 GitHub 下载更新…";
        CheckStatus.Foreground = System.Windows.Media.Brushes.Goldenrod;
        var progress = new Progress<double>(value =>
        {
            InstallProgress.Value = value;
            ProgressLabel.Text = "正在从 GitHub 下载安装包 · " + value.ToString("0") + "%";
        });
        try
        {
            var downloaded = await GitHubUpdateService.DownloadAsync(_githubRelease, progress);
            var installer = ResolveDownloadedInstaller(downloaded);
            Process.Start(new ProcessStartInfo
            {
                FileName = installer,
                Arguments = "--update \"" + target + "\"",
                WorkingDirectory = Path.GetDirectoryName(installer),
                UseShellExecute = true
            });
            CheckStatus.Text = "更新安装程序已启动，本窗口即将关闭。";
            await Task.Delay(300);
            Close();
        }
        catch (Exception ex)
        {
            CheckStatus.Text = "GitHub 更新失败，未修改本机程序。";
            CheckStatus.Foreground = System.Windows.Media.Brushes.OrangeRed;
            FooterStatus.Text = "更新失败：" + ex.Message;
            InstallButton.IsEnabled = true;
            CheckUpdateButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
            ShowGitHubFallback(ex.Message);
        }
    }

    private static string ResolveDownloadedInstaller(string path)
    {
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("GitHub 更新文件不是安装程序。");
        }

        var root = Path.Combine(Path.GetTempPath(), "AstraSearchGitHubUpdate", "extract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ZipFile.ExtractToDirectory(path, root);
        var exe = Directory.EnumerateFiles(root, "AstraSearch-Setup*.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(exe))
        {
            exe = Directory.EnumerateFiles(root, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
        }

        return exe ?? throw new InvalidDataException("GitHub 更新包中没有找到安装程序。");
    }

    private void ShowGitHubFallback(string? detail)
    {
        var message = string.IsNullOrWhiteSpace(detail)
            ? "无法从 GitHub 获取最新版本（已重试 3 次）。"
            : "无法从 GitHub 获取最新版本（已重试 3 次）：" + detail;
        message += "\n\n仓库地址：\n" + GitHubUpdateService.ReleasesUrl +
                   "\n\n是否现在打开下载页，由你手动下载安装包？";
        if (SetupDialog.Show(this, "Astra Search 更新", message, yesNo: true, warning: true))
        {
            GitHubUpdateService.OpenReleasesPage();
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择 Astra Search 的安装位置",
            UseDescriptionForTitle = true,
            SelectedPath = InstallPathBox.Text
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            InstallPathBox.Text = dialog.SelectedPath;
            RefreshChecks();
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_installCompleted)
        {
            FinishInstall();
            return;
        }

        if (_uninstallMode)
        {
            await UninstallAsync();
            return;
        }

        var target = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target) || !Path.IsPathFullyQualified(target))
        {
            FooterStatus.Text = "请输入完整的安装路径。";
            return;
        }

        target = Path.GetFullPath(target);
        if (string.Equals(Path.GetPathRoot(target), target, StringComparison.OrdinalIgnoreCase))
        {
            FooterStatus.Text = "不能直接安装到磁盘根目录。";
            return;
        }

        var dataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch");
        if (string.Equals(target, dataRoot, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(dataRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            FooterStatus.Text = "安装目录不能与用户数据目录重叠，请换一个空目录。";
            return;
        }

        if (!_updateMode && !_existingInstall && Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() &&
            !IsAstraInstall(target))
        {
            SetupDialog.Show(
                this,
                "Astra Search 安装",
                "目标目录已有非 Astra Search 文件。为避免覆盖或删除你的文件，请选择一个空目录或新的安装目录。",
                yesNo: false,
                warning: true);
            return;
        }

        _busy = true;
        InstallButton.IsEnabled = false;
        BrowseButton.IsEnabled = false;
        UpdatePanel.Visibility = Visibility.Collapsed;
        StepText.Text = "步骤 2 / 3 · 正在安装";
        TitleText.Text = _existingInstall || _updateMode ? "正在更新 Astra Search" : "正在安装 Astra Search";
        SubtitleText.Text = "正在复制程序、运行时、OCR 模型和随包组件；请保持窗口打开。";
        InstallProgress.Value = 0;
        ProgressLabel.Text = "准备文件…";
        FooterStatus.Text = "正在安装…";
        string? staging = null;
        string? backup = null;
        var targetMoved = false;
        try
        {
            if ((_updateMode || _existingInstall) && !IsAstraInstall(target))
            {
                throw new InvalidOperationException("更新目标不是有效的 Astra Search 安装目录，已拒绝写入。");
            }

            var sourceRoot = Path.Combine(_packageDirectory, "app");
            var files = Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories).ToArray();
            var parent = Directory.GetParent(target)?.FullName
                         ?? throw new InvalidOperationException("无法确定安装目录的父目录。");
            var leaf = Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            staging = Path.Combine(parent, $".{leaf}.staging-{Guid.NewGuid():N}");
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            Directory.CreateDirectory(staging);
            var done = 0;
            foreach (var source in files)
            {
                var relative = Path.GetRelativePath(sourceRoot, source);
                var destination = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, overwrite: true);
                done++;
                InstallProgress.Value = files.Length == 0 ? 100 : done * 100.0 / files.Length;
                if (done % 72 == 0)
                {
                    FooterStatus.Text = $"已准备 {done}/{files.Length} 个文件…";
                    ProgressLabel.Text = $"正在复制文件 · {done}/{files.Length}";
                    await Task.Yield();
                }
            }

            StopInstalledProcesses(target);
            if (Directory.Exists(target))
            {
                backup = Path.Combine(parent, $".{leaf}.backup-{Guid.NewGuid():N}");
                Directory.Move(target, backup);
                targetMoved = true;
            }

            Directory.Move(staging, target);
            staging = null;

            CopyCurrentSetupAsUninstaller(target);
            WriteManifest(target, files.Length, files.Select(path => Path.GetRelativePath(sourceRoot, path)).ToArray());
            VerifyInstalledFiles(target);
            CreateShortcut(Path.Combine(target, "AstraSearch.exe"), target, "Astra Search", desktop: DesktopBox.IsChecked == true);
            RegisterUninstallEntry(target);
            FooterStatus.Text = "文件已安装，正在自检…";

            if (backup is not null)
            {
                try
                {
                    Directory.Delete(backup, recursive: true);
                    backup = null;
                }
                catch
                {
                    // A locked old file is harmless; it stays beside the install
                    // directory instead of risking the new installation.
                }
            }

            var app = Path.Combine(target, "AstraSearch.exe");
            if (!File.Exists(app))
            {
                throw new InvalidOperationException("安装完成后未找到 AstraSearch.exe。");
            }

            InstallProgress.Value = 100;
            SetStartupShortcut(target, StartupBox.IsChecked == true);
            _installCompleted = true;
            _installedTarget = target;
            _installedApp = app;
            StepText.Text = "步骤 3 / 3 · 完成";
            TitleText.Text = _existingInstall || _updateMode ? "更新完成" : "安装完成";
            SubtitleText.Text = "程序、运行时、OCR 模型和随包组件已经写入安装目录。";
            InstallButton.Content = "完成";
            InstallButton.IsEnabled = true;
            BrowseButton.IsEnabled = false;
            InstallPathBox.IsReadOnly = true;
            UpdatePanel.Visibility = Visibility.Collapsed;
            ProgressLabel.Text = "安装完成 · 已通过文件自检";
            FooterStatus.Text = "安装完成。点击“完成”结束安装。";
            CheckStatus.Text = "安装完成，自检通过。可在下方选择是否现在打开软件，以及是否开机自动启动。";
            CheckStatus.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
            CheckDetails.Text = "✓  程序文件已安装并校验\n✓  运行时、VC++、OCR 模型、MCP 与录屏组件已就位\n✓  用户设置、API Key 引用、用量和任务保留在原位置\n\n点击“完成”结束安装。";
        }
        catch (Exception ex)
        {
            if (targetMoved && backup is not null && Directory.Exists(backup))
            {
                try
                {
                    if (Directory.Exists(target))
                    {
                        Directory.Delete(target, recursive: true);
                    }

                    Directory.Move(backup, target);
                    backup = null;
                }
                catch
                {
                    // Restoration failure is reported below; never silently
                    // claim a successful rollback.
                }
            }

            StepText.Text = "安装未完成";
            TitleText.Text = "安装失败";
            SubtitleText.Text = "安装没有完成，原有安装已尽量恢复；请根据提示处理后重试。";
            ProgressLabel.Text = "安装失败";
            FooterStatus.Text = "安装失败：" + ex.Message;
            CheckStatus.Text = "安装失败，请查看提示后重试。";
            CheckStatus.Foreground = System.Windows.Media.Brushes.OrangeRed;
            InstallButton.IsEnabled = true;
        }
        finally
        {
            if (staging is not null)
            {
                try
                {
                    if (Directory.Exists(staging))
                    {
                        Directory.Delete(staging, recursive: true);
                    }
                }
                catch
                {
                }
            }

            _busy = false;
            if (!_installCompleted)
            {
                BrowseButton.IsEnabled = true;
            }
        }
    }

    private void FinishInstall()
    {
        if (_installedTarget is not null)
        {
            SetStartupShortcut(_installedTarget, StartupBox.IsChecked == true);
        }

        if (LaunchBox.IsChecked == true && _installedApp is not null && File.Exists(_installedApp))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _installedApp,
                Arguments = "--show",
                WorkingDirectory = _installedTarget ?? Path.GetDirectoryName(_installedApp),
                UseShellExecute = true
            });
        }

        Close();
    }

    private static void SetStartupShortcut(string target, bool enabled)
    {
        try
        {
            var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            var shortcut = Path.Combine(startup, "AstraSearch.lnk");
            if (!enabled)
            {
                File.Delete(shortcut);
                return;
            }

            CreateShortcutFile(shortcut, Path.Combine(target, "AstraSearch.exe"), target);
        }
        catch
        {
            // Installation remains usable when the optional startup shortcut fails.
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_temporaryPackageRoot is not null)
        {
            try
            {
                Directory.Delete(_temporaryPackageRoot, recursive: true);
            }
            catch
            {
            }
        }

        base.OnClosed(e);
    }

    private static void VerifyInstalledFiles(string target)
    {
        var required = new[]
        {
            Path.Combine(target, "AstraSearch.exe"),
            Path.Combine(target, "mcp", "AstraSearch.Mcp.exe"),
            Path.Combine(target, "models", "v5", "ch_PP-OCRv5_mobile_det.onnx"),
            Path.Combine(target, "msvcp140.dll"),
            Path.Combine(target, "vcruntime140.dll"),
            Path.Combine(target, "vcruntime140_1.dll")
        };
        var missing = required.Where(path => !File.Exists(path)).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException(
                "安装自检失败，缺少：" + string.Join("；", missing.Select(Path.GetFileName)));
        }
    }

    private static void CopyCurrentSetupAsUninstaller(string target)
    {
        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(current) || !File.Exists(current))
        {
            return;
        }

        var uninstaller = Path.Combine(target, "Uninstall.exe");
        if (!string.Equals(Path.GetFullPath(current), Path.GetFullPath(uninstaller), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(current, uninstaller, overwrite: true);
        }
    }

    private static void WriteManifest(string target, int fileCount, string[] relativeFiles)
    {
        var version = typeof(MainWindow).Assembly.GetName().Version;
        var versionText = version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        var manifest = new
        {
            product = "Astra Search",
            version = versionText,
            installedAt = DateTimeOffset.Now,
            installPath = Path.GetFullPath(target),
            fileCount,
            files = relativeFiles
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => path.Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            dependencies = new[]
            {
                ".NET 10 self-contained runtime (bundled)",
                "RapidOCR PP-OCRv5 models (bundled)",
                "FFmpeg (bundled when present)"
            }
        };
        File.WriteAllText(
            Path.Combine(target, "install-manifest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    private static string[] ReadManifestFiles(string target)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "install-manifest.json")));
            if (!document.RootElement.TryGetProperty("files", out var files) ||
                files.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return files
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static bool IsAstraInstall(string target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target) || !Path.IsPathFullyQualified(target))
            {
                return false;
            }

            target = Path.GetFullPath(target);
            if (!File.Exists(Path.Combine(target, "AstraSearch.exe")) ||
                !File.Exists(Path.Combine(target, "install-manifest.json")))
            {
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "install-manifest.json")));
            return document.RootElement.TryGetProperty("product", out var product) &&
                   string.Equals(product.GetString(), "Astra Search", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void RegisterUninstallEntry(string target)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AstraSearch");
            if (key is null)
            {
                return;
            }

            var version = typeof(MainWindow).Assembly.GetName().Version;
            var versionText = version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
            key.SetValue("DisplayName", "Astra Search");
            key.SetValue("DisplayVersion", versionText);
            key.SetValue("Publisher", "凛枫 (Linfeng)");
            key.SetValue("DisplayIcon", Path.Combine(target, "AstraSearch.exe"));
            key.SetValue("InstallLocation", target);
            key.SetValue("UninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\" --uninstall");
            key.SetValue("QuietUninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch
        {
            // The app remains usable even when the optional ARP entry cannot be written.
        }
    }

    private static void RemoveUninstallEntry()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AstraSearch",
                throwOnMissingSubKey: false);
        }
        catch
        {
        }
    }

    private static void StopInstalledProcesses(string target)
    {
        var targetRoot = Path.GetFullPath(target)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var name in new[] { "AstraSearch", "AstraSearch.Mcp" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    // Fail closed: an unreadable MainModule must never authorize
                    // killing an unrelated portable copy.
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    var fullPath = Path.GetFullPath(path);
                    if (!fullPath.StartsWith(targetRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
                catch
                {
                }
            }
        }
    }

    private static void DeleteInstalledFiles(string target, string[] relativeFiles)
    {
        var root = Path.GetFullPath(target)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var relative in relativeFiles)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            {
                continue;
            }

            try
            {
                var fullPath = Path.GetFullPath(Path.Combine(root, relative));
                if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch
            {
                // A locked or already-removed file is harmless; the cleanup
                // script will retry the directory after this process exits.
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            try
            {
                Directory.Delete(directory, recursive: false);
            }
            catch
            {
                // Keep a directory that still contains user files.
            }
        }
    }

    private static void StartUninstallCleanup(string target)
    {
        // Do not write a cmd.exe script: cmd expands %VAR% inside quotes, so a
        // directory name containing a percent sign could delete another path.
        // The encoded PowerShell script receives the path as a literal and
        // retries after the uninstaller process has exited.
        var escaped = target.Replace("'", "''", StringComparison.Ordinal);
        var script = "$t='" + escaped + "';" +
                     "for($i=0;$i -lt 20;$i++){" +
                     "Start-Sleep -Seconds 1;" +
                     "try{" +
                     "if(Test-Path -LiteralPath $t){" +
                     "$left=Get-ChildItem -LiteralPath $t -Force;" +
                     "if($left.Count -le 1 -and ($left.Count -eq 0 -or $left[0].Name -eq 'Uninstall.exe')){" +
                     "if($left.Count -eq 1){Remove-Item -LiteralPath (Join-Path $t 'Uninstall.exe') -Force;}" +
                     "Remove-Item -LiteralPath $t -Force;" +
                     "}" +
                     "}" +
                     "}catch{}" +
                     "if(-not (Test-Path -LiteralPath $t)){break}" +
                     "}";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private void CreateShortcut(string exe, string workingDirectory, string name, bool desktop)
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        var startMenuShortcut = Path.Combine(programs, name + ".lnk");
        CreateShortcutFile(startMenuShortcut, exe, workingDirectory);
        if (desktop)
        {
            var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            CreateShortcutFile(Path.Combine(desktopPath, name + ".lnk"), exe, workingDirectory);
        }
    }

    private static void CreateShortcutFile(string shortcut, string exe, string workingDirectory)
    {
        var escapedShortcut = shortcut.Replace("'", "''", StringComparison.Ordinal);
        var escapedExe = exe.Replace("'", "''", StringComparison.Ordinal);
        var escapedWorking = workingDirectory.Replace("'", "''", StringComparison.Ordinal);
        var script = "$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + escapedShortcut +
                     "');$s.TargetPath='" + escapedExe +
                     "';$s.WorkingDirectory='" + escapedWorking +
                     "';$s.Description='Astra Search';$s.Save()";
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -EncodedCommand " +
                            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                UseShellExecute = false,
                CreateNoWindow = true
            });
            process?.WaitForExit(5000);
        }
        catch
        {
            // Shortcuts are optional; installation still succeeds.
        }
    }

    private async Task UninstallAsync()
    {
        var target = InstallPathBox.Text.Trim();
        if (!IsAstraInstall(target))
        {
            SetupDialog.Show(
                this,
                "Astra Search 卸载",
                "目标目录缺少 Astra Search 安装清单，已拒绝卸载。不会删除任何文件。",
                yesNo: false,
                warning: true);
            InstallButton.IsEnabled = false;
            FooterStatus.Text = "目标不是有效的 Astra Search 安装目录。";
            return;
        }

        var answer = SetupDialog.Show(
            this,
            "卸载 Astra Search",
            "将删除 Astra Search 的程序文件、运行时和快捷方式。本机设置与截图会保留。是否继续？",
            yesNo: true,
            warning: true);
        if (!answer)
        {
            return;
        }

        _busy = true;
        InstallButton.IsEnabled = false;
        FooterStatus.Text = "正在卸载…";
        try
        {
            var manifestFiles = ReadManifestFiles(target);
            if (manifestFiles.Length == 0)
            {
                FooterStatus.Text = "安装清单缺少文件列表，已拒绝自动删除；请保留目录并手动处理。";
                InstallButton.IsEnabled = true;
                _busy = false;
                return;
            }

            StopInstalledProcesses(target);

            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            foreach (var shortcut in new[]
                     {
                         Path.Combine(programs, "Astra Search.lnk"),
                         Path.Combine(desktop, "Astra Search.lnk"),
                         Path.Combine(programs, "卸载 Astra Search.lnk"),
                         Path.Combine(startup, "AstraSearch.lnk")
                     })
            {
                try
                {
                    File.Delete(shortcut);
                }
                catch
                {
                }
            }

            RemoveUninstallEntry();
            DeleteInstalledFiles(target, manifestFiles);

            try
            {
                File.Delete(Path.Combine(target, "install-manifest.json"));
            }
            catch
            {
            }

            var remaining = Directory.Exists(target)
                ? Directory.EnumerateFileSystemEntries(target, "*", SearchOption.AllDirectories)
                    .Where(path => !string.Equals(
                        Path.GetFullPath(path),
                        Path.GetFullPath(Path.Combine(target, "Uninstall.exe")),
                        StringComparison.OrdinalIgnoreCase))
                    .ToArray()
                : [];
            if (remaining.Length > 0)
            {
                FooterStatus.Text = "已删除 Astra Search 文件；目录中仍有其他文件，已保留原目录，请手动清理。";
                await Task.Delay(700);
                Close();
                return;
            }

            StartUninstallCleanup(target);
            FooterStatus.Text = "卸载程序已启动，窗口关闭后将清理空目录。";
            await Task.Delay(350);
            Close();
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "卸载失败：" + ex.Message;
            InstallButton.IsEnabled = true;
        }
        finally
        {
            _busy = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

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

            // Keep the native caption in the same night palette as the wizard.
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
