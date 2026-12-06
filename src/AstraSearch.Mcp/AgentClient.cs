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
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AstraSearch.Core.Agent;

namespace AstraSearch.Mcp;

internal sealed class AgentClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<AgentMessage> SendAsync(
        AgentMessage message,
        TimeSpan responseTimeout,
        CancellationToken cancellationToken)
    {
        var token = TokenReader.Read("agent:token")
                    ?? throw new InvalidOperationException("Agent 联动未启用或未配对。");

        using var pipe = new NamedPipeClientStream(".", AgentProtocol.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectTimeout.CancelAfter(TimeSpan.FromSeconds(5));
        await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);

        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

        await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentMessage("hello", Token: token), JsonOptions)).ConfigureAwait(false);
        var helloLine = await reader.ReadLineAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        var hello = helloLine is null ? null : JsonSerializer.Deserialize<AgentMessage>(helloLine, JsonOptions);
        if (hello is null || hello.Error is not null)
        {
            throw new InvalidOperationException(hello?.Error ?? "Astra Search 拒绝连接。");
        }

        await writer.WriteLineAsync(JsonSerializer.Serialize(message, JsonOptions)).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(cancellationToken).AsTask().WaitAsync(responseTimeout, cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            throw new InvalidOperationException("Astra Search 已断开。");
        }

        return JsonSerializer.Deserialize<AgentMessage>(line, JsonOptions)
               ?? throw new InvalidOperationException("Astra Search 返回了无法解析的响应。");
    }
}
