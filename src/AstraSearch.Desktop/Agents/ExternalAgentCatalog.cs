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

namespace AstraSearch.Desktop.Agents;

/// <summary>
/// A small, explicit list of locally installed agents that Astra may summon.
/// Commands are fixed strings from this catalog; nothing from the selection or
/// the user prompt is ever used as a shell executable.
/// </summary>
public sealed record ExternalAgentDefinition(
    string Key,
    string Name,
    string Command,
    string[] Paths,
    bool SupportsAutoInput = true);

public static class ExternalAgentCatalog
{
    private static readonly ExternalAgentDefinition[] Definitions =
    [
        new("hermes", "Hermes", "hermes", [], true),
        new("claude", "Claude Code", "claude", [], true),
        new("codex", "Codex", "codex", [], true),
        new("gemini", "Gemini CLI", "gemini", [], true),
        new("opencode", "OpenCode", "opencode", [], true),
        new("aider", "Aider", "aider", [], true),
        new("qwen", "Qwen Code", "qwen", [], true),
        // GUI editors do not expose a reliable, app-agnostic composer/send
        // surface. Keep this catalog CLI-only until a per-app UI adapter has
        // been implemented and verified; otherwise "summon" would only open
        // an editor and leave the task sitting in the clipboard.
    ];

    public static IReadOnlyList<ExternalAgentDefinition> All => Definitions;

    public static IReadOnlyList<ExternalAgentDefinition> Installed()
    {
        var installed = new List<ExternalAgentDefinition>();
        foreach (var agent in Definitions)
        {
            if (IsInstalled(agent))
            {
                installed.Add(agent);
            }
        }

        return installed;
    }

    public static ExternalAgentDefinition? Find(string? key) =>
        Definitions.FirstOrDefault(agent =>
            string.Equals(agent.Key, key, StringComparison.OrdinalIgnoreCase));

    public static bool IsInstalled(ExternalAgentDefinition agent)
    {
        if (!string.IsNullOrWhiteSpace(agent.Command) && CommandExists(agent.Command))
        {
            return true;
        }

        foreach (var path in agent.Paths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(path);
            if (File.Exists(expanded))
            {
                return true;
            }
        }

        return false;
    }

    public static string? ExecutablePath(ExternalAgentDefinition agent)
    {
        foreach (var path in agent.Paths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(path);
            if (File.Exists(expanded))
            {
                return expanded;
            }
        }

        if (string.IsNullOrWhiteSpace(agent.Command))
        {
            return null;
        }

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
        {
            return null;
        }

        var extensions = new[] { ".exe", ".cmd", ".bat", ".ps1" };
        foreach (var directory in pathValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                try
                {
                    var candidate = Path.Combine(directory, agent.Command + extension);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return null;
    }

    private static bool CommandExists(string command)
    {
        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
        {
            return false;
        }

        var extensions = new[] { ".exe", ".cmd", ".bat", ".ps1" };
        foreach (var directory in pathValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                try
                {
                    if (File.Exists(Path.Combine(directory, command + extension)))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return false;
    }
}
