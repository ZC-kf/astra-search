// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace AstraSearch.Desktop.Update;

public sealed record UpdatePackage(
    Version Version,
    string DisplayVersion,
    string Notes,
    Uri DownloadUri,
    string AssetName,
    string? Sha256);

public sealed record UpdateCheckResult(UpdatePackage? Package, string? Error)
{
    public bool HasUpdate => Package is not null;
}

public sealed record PreparedInstaller(string Path, bool UsedCachedDownload);

/// <summary>
/// Checks a release feed and prepares the official installer. This is a
/// version/difference check with SHA-256 verification; it deliberately does not
/// patch the running executable in place. The installer is staged outside the
/// application folder and user settings remain in %LOCALAPPDATA%.
/// </summary>
public static class AppUpdateService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = false
    })
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    private static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        // The package can be hundreds of MB; the per-operation token below
        // supplies the real deadline. An 18 s global timeout cancels healthy
        // downloads on ordinary broadband.
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static string UpdatesDirectory => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AstraSearch",
        "updates");

    public static async Task<UpdateCheckResult> CheckAsync(
        string feedUrl,
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(feedUrl) ||
            !Uri.TryCreate(feedUrl.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http"))
        {
            return new UpdateCheckResult(null, "更新源地址无效。");
        }

        if (uri.Scheme != "https" && !uri.IsLoopback)
        {
            return new UpdateCheckResult(null, "更新源必须使用 HTTPS。");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("AstraSearch/" + currentVersion);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(null, $"更新源返回 HTTP {(int)response.StatusCode}。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var package = ParsePackage(document.RootElement, uri);
            if (package is null)
            {
                return new UpdateCheckResult(null, "更新源中没有可用的安装包。");
            }

            return package.Version > currentVersion
                ? new UpdateCheckResult(package, null)
                : new UpdateCheckResult(null, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(null, "检查更新失败：" + ex.Message);
        }
    }

    public static async Task<PreparedInstaller> PrepareAsync(
        UpdatePackage package,
        CancellationToken cancellationToken = default)
    {
        // Fail closed: an unsigned feed that omits a digest must not be able
        // to downgrade the update path into "download and execute anything".
        if (string.IsNullOrWhiteSpace(package.Sha256))
        {
            throw new InvalidDataException("更新源未提供 SHA-256 校验值，已拒绝更新。");
        }

        Directory.CreateDirectory(UpdatesDirectory);
        var cached = FindCached(package);
        if (cached is not null)
        {
            return new PreparedInstaller(cached, true);
        }

        var safeName = string.IsNullOrWhiteSpace(package.AssetName)
            ? $"AstraSearch-Setup-v{package.DisplayVersion}.zip"
            : System.IO.Path.GetFileName(package.AssetName);
        var target = System.IO.Path.Combine(UpdatesDirectory, safeName);
        var temporary = target + ".part";
        using var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        downloadCts.CancelAfter(TimeSpan.FromMinutes(30));
        var downloadToken = downloadCts.Token;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, package.DownloadUri);
            request.Headers.UserAgent.ParseAdd("AstraSearch");
            using var response = await DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, downloadToken);
            if (response.RequestMessage?.RequestUri is not { Scheme: "https" })
            {
                throw new InvalidDataException("安装包下载重定向到了非 HTTPS 地址，已拒绝更新。");
            }
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync(downloadToken))
            await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await input.CopyToAsync(output, downloadToken);
            }

            var actual = await ComputeSha256Async(temporary, downloadToken);
            if (!string.Equals(actual, package.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("安装包 SHA-256 校验失败，已放弃更新。");
            }

            if (File.Exists(target))
            {
                File.Delete(target);
            }

            File.Move(temporary, target);
            var installer = ExtractInstallerIfNeeded(target, package.DisplayVersion);
            return new PreparedInstaller(installer, false);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch
                {
                    // A later startup can remove a stale partial download.
                }
            }
        }
    }

    public static string? FindCached(UpdatePackage package)
    {
        if (!Directory.Exists(UpdatesDirectory))
        {
            return null;
        }

        var version = package.DisplayVersion.TrimStart('v', 'V');
        foreach (var path in Directory.EnumerateFiles(UpdatesDirectory, "*", SearchOption.TopDirectoryOnly))
        {
            var name = System.IO.Path.GetFileName(path);
            if (!name.Contains(version, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(package.Sha256))
            {
                try
                {
                    using var stream = File.OpenRead(path);
                    var hash = Convert.ToHexString(SHA256.HashData(stream));
                    if (!string.Equals(hash, package.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }
            }

            try
            {
                return ExtractInstallerIfNeeded(path, package.DisplayVersion);
            }
            catch
            {
                // A corrupt cached archive is ignored and downloaded again.
            }
        }

        return null;
    }

    private static UpdatePackage? ParsePackage(JsonElement root, Uri feedUri)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (root.TryGetProperty("tag_name", out var tagElement))
        {
            var version = ParseVersion(tagElement.GetString());
            if (version is null)
            {
                return null;
            }

            var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty;
            var assets = root.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array
                ? assetsElement.EnumerateArray().ToArray()
                : [];
            var asset = assets
                .Where(item => item.TryGetProperty("name", out var name) &&
                               name.GetString()?.Contains("Setup", StringComparison.OrdinalIgnoreCase) == true)
                .OrderByDescending(item =>
                    item.TryGetProperty("name", out var name) &&
                    name.GetString()?.Contains("win-x64", StringComparison.OrdinalIgnoreCase) == true)
                .FirstOrDefault();
            if (asset.ValueKind != JsonValueKind.Object ||
                !asset.TryGetProperty("browser_download_url", out var download) ||
                !Uri.TryCreate(download.GetString(), UriKind.Absolute, out var downloadUri) ||
                (downloadUri.Scheme != "https" && !downloadUri.IsLoopback))
            {
                return null;
            }

            var assetName = asset.TryGetProperty("name", out var assetNameElement)
                ? assetNameElement.GetString() ?? string.Empty
                : System.IO.Path.GetFileName(downloadUri.LocalPath);
            var digest = asset.TryGetProperty("digest", out var digestElement)
                ? digestElement.GetString()
                : null;
            var sha = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
                ? digest["sha256:".Length..]
                : null;
            return new UpdatePackage(version, version.ToString(3), notes, downloadUri, assetName, sha);
        }

        if (!root.TryGetProperty("version", out var versionElement))
        {
            return null;
        }

        var customVersion = ParseVersion(versionElement.GetString());
        if (customVersion is null || !root.TryGetProperty("installer", out var installer))
        {
            return null;
        }

        var downloadUrl = installer.TryGetProperty("url", out var urlElement) ? urlElement.GetString() : null;
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var customUri) ||
            (customUri.Scheme != "https" && !customUri.IsLoopback))
        {
            return null;
        }

        var customNotes = root.TryGetProperty("notes", out var notesElement) ? notesElement.GetString() ?? string.Empty : string.Empty;
        var customName = installer.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
        var customHash = installer.TryGetProperty("sha256", out var hashElement) ? hashElement.GetString() : null;
        return new UpdatePackage(customVersion, customVersion.ToString(3), customNotes, customUri,
            customName ?? System.IO.Path.GetFileName(customUri.LocalPath), customHash);
    }

    private static string ExtractInstallerIfNeeded(string path, string displayVersion)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var targetDirectory = System.IO.Path.Combine(UpdatesDirectory, "v" + displayVersion.TrimStart('v', 'V'));
        // Always re-extract from the hash-verified archive. Reusing an
        // already-extracted Setup.exe would bypass the archive check on the
        // second run and allow a local file replacement to be executed.
        if (Directory.Exists(targetDirectory))
        {
            Directory.Delete(targetDirectory, recursive: true);
        }

        Directory.CreateDirectory(targetDirectory);
        ZipFile.ExtractToDirectory(path, targetDirectory, overwriteFiles: true);
        var installer = Directory.EnumerateFiles(targetDirectory, "*.exe", SearchOption.AllDirectories)
            .FirstOrDefault(item => System.IO.Path.GetFileName(item).Contains("Setup", StringComparison.OrdinalIgnoreCase));
        if (installer is null)
        {
            throw new InvalidDataException("更新包中没有找到安装程序。");
        }

        return installer;
    }

    private static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = text.Trim().TrimStart('v', 'V');
        var dash = normalized.IndexOfAny(['-', '+']);
        if (dash >= 0)
        {
            normalized = normalized[..dash];
        }

        return Version.TryParse(normalized, out var version)
            ? new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision))
            : null;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
