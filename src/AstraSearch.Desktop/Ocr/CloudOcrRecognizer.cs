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
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Model;
using AstraSearch.Desktop.Imaging;

namespace AstraSearch.Desktop.Ocr;

/// <summary>
/// Sends the frozen selection crop to the current vision-capable model and
/// asks for plain text. This is opt-in: the user must explicitly allow image
/// OCR in settings, and the active model must declare vision support.
/// </summary>
public sealed class CloudOcrRecognizer : ITextRecognizer
{
    private readonly AppHost _host;

    public CloudOcrRecognizer(AppHost host) => _host = host;

    public string EngineName => "Cloud Vision OCR";

    public async Task<OcrTextResult> RecognizeAsync(
        CapturedImage image,
        string languageTag,
        CancellationToken cancellationToken = default)
    {
        if (!_host.Settings.OcrCloudConsent)
        {
            throw new InvalidOperationException("云端 OCR 未授权。");
        }

        if (!await _host.HasValidImageConsentAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("云端 OCR 的图片授权已失效，请在“识别与隐私”中针对当前模型重新确认。");
        }

        if (!_host.ActiveSupportsVision)
        {
            throw new InvalidOperationException("当前模型未声明支持图片输入。");
        }

        var (definition, config, client, _) = await _host.CreateActiveClientAsync(cancellationToken).ConfigureAwait(false);
        var attachment = ImageAttachmentFactory.FromCaptured(image)
            ?? throw new InvalidOperationException("没有可识别的图片。");
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, "你是 OCR 引擎。只返回图片中可见的文字，保留换行；不要解释、不要总结、不要添加 Markdown 代码块。"),
            new(ChatRole.User, "识别这张图片里的全部文字。", attachment)
        };
        var request = new ModelRequest(config.Model, messages, 1600, 0.0);
        var builder = new StringBuilder();
        await foreach (var chunk in client.StreamAsync(request, cancellationToken).ConfigureAwait(false))
        {
            builder.Append(chunk);
        }

        var text = Clean(builder.ToString());
        if (text.Length == 0)
        {
            return OcrTextResult.Empty(EngineName);
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => new OcrLine(line, new PixelRect(0, 0, image.Width, image.Height), 0.5))
            .ToArray();
        return new OcrTextResult(text, lines, $"{EngineName} · {definition.DisplayName}", TimeSpan.Zero);
    }

    private static string Clean(string value)
    {
        var text = value.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBreak = text.IndexOf('\n');
            if (firstBreak >= 0)
            {
                text = text[(firstBreak + 1)..];
            }

            if (text.EndsWith("```", StringComparison.Ordinal))
            {
                text = text[..^3];
            }
        }

        return text.Trim();
    }
}
