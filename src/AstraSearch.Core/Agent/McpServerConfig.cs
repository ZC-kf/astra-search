// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text.Json.Serialization;

namespace AstraSearch.Core.Agent;

/// <summary>
/// A user-configured local stdio MCP server. Commands are launched by the
/// desktop process only when the user explicitly tests or invokes a tool.
/// Secrets are not stored here; use the server's own local credential store.
/// </summary>
public sealed class McpServerConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "外部 MCP";
    public string Command { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string DefaultTool { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string Display => string.IsNullOrWhiteSpace(Name) ? Command : $"{Name} · {Command}";

    public McpServerConfig Clone() => new()
    {
        Id = Id,
        Name = Name,
        Command = Command,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        DefaultTool = DefaultTool,
        Enabled = Enabled,
        UpdatedAt = UpdatedAt
    };
}
