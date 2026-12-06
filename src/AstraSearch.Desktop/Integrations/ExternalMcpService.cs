// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text;
using System.Text.Json;
using AstraSearch.Core.Agent;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AstraSearch.Desktop.Integrations;

public sealed record ExternalMcpTool(string Name, string? Description);

public sealed record ExternalMcpTestResult(bool Ok, string Message, IReadOnlyList<ExternalMcpTool> Tools);

/// <summary>
/// Minimal stdio MCP client used for explicit, user-configured external agents.
/// A process is started only for the test/call, then disposed; no server is
/// kept alive in the background.
/// </summary>
public sealed class ExternalMcpService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string DefaultProtocolVersion = "2025-11-25";

    public async Task<ExternalMcpTestResult> TestAsync(McpServerConfig config, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var client = await ConnectAsync(config, cancellationToken);
            var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
            var list = tools
                .Select(tool => new ExternalMcpTool(tool.Name, tool.Description))
                .OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new ExternalMcpTestResult(true, $"连接成功，发现 {list.Length} 个工具。", list);
        }
        catch (Exception ex)
        {
            return new ExternalMcpTestResult(false, "连接失败：" + ex.Message, Array.Empty<ExternalMcpTool>());
        }
    }

    public async Task<string> CallAsync(
        McpServerConfig config,
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            throw new InvalidOperationException("没有指定外部 MCP 工具。");
        }

        await using var client = await ConnectAsync(config, cancellationToken);
        using var callTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        callTimeout.CancelAfter(TimeSpan.FromSeconds(30));
        CallToolResult result;
        try
        {
            result = await client.CallToolAsync(
                toolName,
                arguments,
                cancellationToken: callTimeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("外部 MCP 工具调用超时（30 秒）。");
        }

        if (result.IsError == true)
        {
            throw new InvalidOperationException(ReadText(result) is { Length: > 0 } error ? error : "外部工具返回错误。");
        }

        var text = ReadText(result);
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text.Trim();
        }

        if (result.StructuredContent is { } structured)
        {
            return JsonSerializer.Serialize(structured, JsonOptions);
        }

        return "外部工具已完成，但没有返回文本。";
    }

    private static async Task<McpClient> ConnectAsync(McpServerConfig config, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.Command))
        {
            throw new InvalidOperationException("外部 MCP 命令为空。");
        }

        var options = new StdioClientTransportOptions
        {
            Name = string.IsNullOrWhiteSpace(config.Name) ? "external-mcp" : config.Name,
            Command = config.Command.Trim(),
            Arguments = SplitArguments(config.Arguments),
            WorkingDirectory = string.IsNullOrWhiteSpace(config.WorkingDirectory) ? null : config.WorkingDirectory.Trim(),
            // Do not hand every provider key / proxy credential in the
            // user's environment to an arbitrary MCP server. Forward only
            // the SDK's curated runtime variables.
            InheritEnvironmentVariables = false,
            EnvironmentVariables = StdioClientTransportOptions.GetDefaultEnvironmentVariables()
        };
        var transport = new StdioClientTransport(options, NullLoggerFactory.Instance);
        try
        {
            return await McpClient.CreateAsync(
                transport,
                new McpClientOptions
                {
                    ProtocolVersion = DefaultProtocolVersion,
                    InitializationTimeout = TimeSpan.FromSeconds(20)
                },
                loggerFactory: NullLoggerFactory.Instance,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex.Message.Contains("protocol", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("initialize", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("handshake", StringComparison.OrdinalIgnoreCase))
        {
            // Retry with the SDK default for servers that only speak an older
            // revision; quick-connect must not depend on one MCP build.
            var fallbackTransport = new StdioClientTransport(options, NullLoggerFactory.Instance);
            return await McpClient.CreateAsync(
                fallbackTransport,
                new McpClientOptions { InitializationTimeout = TimeSpan.FromSeconds(20) },
                loggerFactory: NullLoggerFactory.Instance,
                cancellationToken: cancellationToken);
        }
    }

    private static string ReadText(CallToolResult result)
    {
        if (result.Content is null)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            if (!string.IsNullOrWhiteSpace(block.Text))
            {
                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }

                builder.Append(block.Text);
            }
        }

        return builder.ToString();
    }

    /// <summary>Small command-line splitter that keeps quoted arguments together.</summary>
    private static IList<string> SplitArguments(string? value)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(value))
        {
            return result;
        }

        var current = new StringBuilder();
        var quote = '\0';
        foreach (var ch in value)
        {
            if (quote != '\0')
            {
                if (ch == quote)
                {
                    quote = '\0';
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quote = ch;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}
