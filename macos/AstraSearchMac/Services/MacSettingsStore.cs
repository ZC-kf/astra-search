// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Diagnostics;
using System.Text.Json;

namespace AstraSearch.Mac.Services;

public sealed class MacSettings
{
    public string ProviderName { get; set; } = "DeepSeek";
    public string BaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string Model { get; set; } = "deepseek-flash";
}

/// <summary>
/// Settings live outside the Windows app's LocalAppData directory. The API key
/// is intentionally not part of this JSON file; it is stored in Keychain.
/// </summary>
public sealed class MacSettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string Root { get; } = OperatingSystem.IsMacOS()
        ? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library",
            "Application Support",
            "AstraSearchMac")
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearchMac");

    public string FilePath => Path.Combine(Root, "settings.json");

    public MacSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<MacSettings>(File.ReadAllText(FilePath), Options)
                       ?? new MacSettings();
            }
        }
        catch
        {
            // A damaged settings file falls back to safe defaults; it never
            // blocks the Mac companion from opening.
        }

        return new MacSettings();
    }

    public void Save(MacSettings settings)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
    }
}

/// <summary>
/// Keychain-backed secret storage on macOS. On the Windows development host
/// only an environment variable is read, so no secret is persisted in source.
/// </summary>
public static class MacSecretStore
{
    private const string Account = "AstraSearchMac";
    private const string Service = "AstraSearchMac.ApiKey";

    public static async Task<string?> ReadAsync()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return Environment.GetEnvironmentVariable("ASTRA_MAC_API_KEY");
        }

        var result = await ProcessRunner.RunAsync(
            "/usr/bin/security",
            ["find-generic-password", "-a", Account, "-s", Service, "-w"]);
        return result.ExitCode == 0 ? result.Stdout.Trim() : null;
    }

    public static async Task<bool> SaveAsync(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var result = await ProcessRunner.RunAsync(
            "/usr/bin/security",
            ["add-generic-password", "-U", "-a", Account, "-s", Service, "-w", value]);
        return result.ExitCode == 0;
    }
}

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new ProcessResult(-1, string.Empty, "无法启动系统命令。");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return new ProcessResult(
                process.ExitCode,
                await stdoutTask.ConfigureAwait(false),
                await stderrTask.ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, string.Empty, ex.GetType().Name);
        }
    }
}
