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
using System.Security.Cryptography;
using System.Text;
using AstraSearch.Core.Contracts;

namespace AstraSearch.Windows.Secrets;

/// <summary>
/// Current-user DPAPI. The settings file stores only the reference name; this
/// store holds the protected bytes under %LOCALAPPDATA%\AstraSearch\secrets.
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _directory;

    public DpapiSecretStore(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AstraSearch",
            "secrets");
        Directory.CreateDirectory(_directory);
    }

    public Task<string?> GetAsync(string name, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = PathFor(name);
            if (!File.Exists(path))
            {
                return null;
            }

            var protectedBytes = Convert.FromBase64String(File.ReadAllText(path, Encoding.UTF8));
            var bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }, cancellationToken);

    public Task SetAsync(string name, string value, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(value),
                null,
                DataProtectionScope.CurrentUser);
            var path = PathFor(name);
            var temp = path + ".tmp";
            File.WriteAllText(temp, Convert.ToBase64String(protectedBytes), Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }, cancellationToken);

    public Task RemoveAsync(string name, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = PathFor(name);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }, cancellationToken);

    private string PathFor(string name)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..32].ToLowerInvariant();
        return Path.Combine(_directory, hash + ".bin");
    }
}
