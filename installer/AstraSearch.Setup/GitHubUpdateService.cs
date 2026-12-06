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
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AstraSearch.Setup;

internal sealed record GitHubRelease(
    Version Version,
    string DisplayVersion,
    Uri DownloadUri,
    string AssetName,
    string? Sha256);

internal sealed record GitHubCheckResult(GitHubRelease? Release, string? Error)
{
    public bool HasUpdate(Version installed) =>
        Release is not null && Release.Version > installed;
}

/// <summary>
/// Fetches the official release installer from the Astra Search GitHub
/// repository. A failed network/API attempt is retried three times; callers
/// must show the repository URL when all attempts fail instead of silently
/// falling back to an opaque update path.
/// </summary>
internal static class GitHubUpdateService
{
    public const string RepoUrl = "https://github.com/ZC-kf/astra-search";
    public const string ReleasesUrl = RepoUrl + "/releases";
    private const string LatestApi = "https://api.github.com/repos/ZC-kf/astra-search/releases/latest";

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    private static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        // A release installer can be hundreds of MB; cancellation is handled
        // by the caller rather than a fixed global timeout.
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static async Task<GitHubCheckResult> CheckAsync(
        Version installed,
        CancellationToken cancellationToken = default)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
                request.Headers.UserAgent.ParseAdd("AstraSearch-Setup/" + installed.ToString(3));
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        response.StatusCode == System.Net.HttpStatusCode.NotFound
                            ? "GitHub 上还没有公开的 Release（仓库可能尚未发布或仍为私有）。"
                            : $"GitHub 返回 HTTP {(int)response.StatusCode}。");
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var release = ParseRelease(document.RootElement);
                if (release is null)
                {
                    throw new InvalidDataException("GitHub Release 中没有可用的 Windows 安装包。");
                }

                return new GitHubCheckResult(release, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(700 * attempt), cancellationToken);
                }
            }
        }

        return new GitHubCheckResult(null, "无法从 GitHub 获取最新版本：" + (last?.Message ?? "未知错误"));
    }

    public static async Task<string> DownloadAsync(
        GitHubRelease release,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AstraSearchGitHubUpdate");
        Directory.CreateDirectory(directory);
        var safeName = string.IsNullOrWhiteSpace(release.AssetName)
            ? "AstraSearch-Setup-" + release.DisplayVersion + ".exe"
            : Path.GetFileName(release.AssetName);
        var target = Path.Combine(directory, safeName);
        var partial = target + ".part";
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                if (File.Exists(partial))
                {
                    File.Delete(partial);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, release.DownloadUri);
                request.Headers.UserAgent.ParseAdd("AstraSearch-Setup");
                using var response = await DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1L;
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    long received = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        received += read;
                        if (total > 0)
                        {
                            progress?.Report(received * 100.0 / total);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(release.Sha256))
                {
                    await using var hashStream = File.OpenRead(partial);
                    var actual = Convert.ToHexString(await SHA256.HashDataAsync(hashStream, cancellationToken));
                    if (!string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("GitHub 安装包 SHA-256 校验失败。");
                    }
                }

                if (File.Exists(target))
                {
                    File.Delete(target);
                }

                File.Move(partial, target);
                progress?.Report(100);
                return target;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(900 * attempt), cancellationToken);
                }
            }
        }

        throw new InvalidOperationException(
            "从 GitHub 下载安装包失败（已重试 3 次）：" + (last?.Message ?? "未知错误"));
    }

    public static void OpenReleasesPage()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = ReleasesUrl,
            UseShellExecute = true
        });
    }

    private static GitHubRelease? ParseRelease(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("tag_name", out var tagElement))
        {
            return null;
        }

        var tag = tagElement.GetString()?.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(tag, out var version))
        {
            return null;
        }

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        JsonElement? chosen = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var nameElement))
            {
                continue;
            }

            var name = nameElement.GetString() ?? string.Empty;
            if (!name.Contains("Setup", StringComparison.OrdinalIgnoreCase) ||
                !(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                  name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                chosen = asset;
                break;
            }

            chosen ??= asset;
        }

        if (chosen is not { } selected ||
            !selected.TryGetProperty("browser_download_url", out var urlElement) ||
            !Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var uri) ||
            uri.Scheme != "https")
        {
            return null;
        }

        var assetName = selected.TryGetProperty("name", out var chosenName)
            ? chosenName.GetString() ?? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(uri.LocalPath);
        var digest = selected.TryGetProperty("digest", out var digestElement)
            ? digestElement.GetString()
            : null;
        var sha = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
            ? digest["sha256:".Length..]
            : null;
        return new GitHubRelease(version, version.ToString(3), uri, assetName, sha);
    }
}
