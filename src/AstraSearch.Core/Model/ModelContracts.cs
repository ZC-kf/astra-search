// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Model;

public enum ChatRole
{
    System,
    User,
    Assistant
}

public sealed record ImageAttachment(byte[] Data, string MimeType);

public sealed record ChatMessage(ChatRole Role, string Text, ImageAttachment? Image = null);

public sealed record ModelRequest(
    string Model,
    IReadOnlyList<ChatMessage> Messages,
    int MaxOutputTokens = 1024,
    double Temperature = 0.3)
{
    /// <summary>0 = standard, 100 = deepest supported reasoning.</summary>
    public int ReasoningDepth { get; init; }
}

public enum ModelErrorKind
{
    Authentication,
    RateLimited,
    Network,
    Timeout,
    Protocol,
    Cancelled,
    Unsupported,
    Unknown
}

public sealed class ModelException : Exception
{
    public ModelException(
        ModelErrorKind kind,
        string message,
        int? statusCode = null,
        TimeSpan? retryAfter = null,
        Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }

    public ModelErrorKind Kind { get; }
    public int? StatusCode { get; }
    public TimeSpan? RetryAfter { get; }

    public string ToUserMessage() => Kind switch
    {
        ModelErrorKind.Authentication => "身份校验失败，请检查 API Key 与服务商设置。",
        ModelErrorKind.RateLimited => RetryAfter is { } wait
            ? $"请求过于频繁，请约 {Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} 秒后重试。"
            : "请求过于频繁，请稍后重试。",
        ModelErrorKind.Network => "网络不可用，本地复制与提取仍可使用。",
        ModelErrorKind.Timeout => "模型响应超时，已保留可复制的内容。",
        ModelErrorKind.Cancelled => "已取消本次生成。",
        ModelErrorKind.Unsupported => "当前模型或服务商不支持该请求（例如图片输入）。",
        ModelErrorKind.Protocol => "服务商返回了无法解析的响应。",
        _ => "模型请求失败，请稍后重试。"
    };
}

public interface IModelClient
{
    IAsyncEnumerable<string> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default);
}
