// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Providers;

/// <summary>
/// Built-in provider presets. Model ids are convenience defaults; every entry
/// accepts a free-text model id because vendors rename models frequently.
/// </summary>
public static class ProviderCatalog
{
    private static readonly ProviderDefinition[] Definitions =
    [
        new("deepseek", "DeepSeek 深度求索", ProviderProtocol.OpenAiCompatible,
            "https://api.deepseek.com", "chat/completions", ProviderAuthStyle.Bearer, null,
            "deepseek-flash", ["deepseek-flash", "deepseek-v4-pro"], true, true,
            "https://api-docs.deepseek.com/",
            Notes: "deepseek-flash 实测支持图片输入；思考内容在 reasoning_content，界面只渲染最终 content。"),
        new("moonshot", "Moonshot Kimi", ProviderProtocol.OpenAiCompatible,
            "https://api.moonshot.cn/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "kimi-k3.1-pro", ["kimi-k3.1-pro", "kimi-k3.1-pro-highspeed", "kimi-k3"],
            true, true, "https://platform.moonshot.cn/docs/"),
        new("zhipu", "智谱 GLM", ProviderProtocol.OpenAiCompatible,
            "https://open.bigmodel.cn/api/paas/v4", "chat/completions", ProviderAuthStyle.Bearer, null,
            "glm-5.3", ["glm-5.4", "glm-5.3", "glm-5.3-flash", "glm-5.3-flashx", "glm-4.6v"], true, true,
            "https://open.bigmodel.cn/dev/api"),
        new("qwen", "阿里云百炼 Qwen", ProviderProtocol.OpenAiCompatible,
            "https://dashscope.aliyuncs.com/compatible-mode/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "qwen3.8-max", ["qwen4-max", "qwen3.8-max", "qwen3.8-flash", "qwen3.7-plus", "qwen3-vl-plus"], true, true,
            "https://help.aliyun.com/zh/model-studio/"),
        new("siliconflow", "硅基流动 SiliconFlow", ProviderProtocol.OpenAiCompatible,
            "https://api.siliconflow.cn/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "deepseek-ai/DeepSeek-V4-Pro", ["deepseek-ai/DeepSeek-V4-Pro", "deepseek-ai/DeepSeek-V4-Flash", "Qwen/Qwen3.5-397B-A17B", "zai-org/GLM-5.1"],
            true, true, "https://docs.siliconflow.cn/"),
        new("volcengine", "火山方舟 豆包", ProviderProtocol.OpenAiCompatible,
            "https://ark.cn-beijing.volces.com/api/v3", "chat/completions", ProviderAuthStyle.Bearer, null,
            "doubao-seed-2-1-pro-260915", ["doubao-seed-2-1-pro-260915", "doubao-seed-2-1-lite-260915", "doubao-seed-2-1-turbo-260628", "deepseek-v4-pro-260425"], true, true,
            "https://www.volcengine.com/docs/82379"),
        new("hunyuan", "腾讯混元 TokenHub", ProviderProtocol.OpenAiCompatible,
            "https://tokenhub.tencentmaas.com/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "hy4", ["hy4", "hy4-flash", "hy3", "deepseek/deepseek-flash", "kimi-k3.1-pro", "glm-5.3"], true, true,
            "https://cloud.tencent.com/document/product/1729",
            Notes: "混元已迁移 TokenHub；旧 api.hunyuan.cloud.tencent.com 仅服务旧模型。"),
        new("qianfan", "百度千帆 ERNIE", ProviderProtocol.OpenAiCompatible,
            "https://qianfan.baidubce.com/v2", "chat/completions", ProviderAuthStyle.Bearer, null,
            "ernie-5.5-flash-preview", ["ernie-5.5-flash-preview", "ernie-5.1", "ernie-light-dt-1.0", "ernie-4.5-turbo-vl-32k"],
            true, true, "https://cloud.baidu.com/doc/WENXINWORKSHOP/index.html"),
        new("minimax", "MiniMax", ProviderProtocol.OpenAiCompatible,
            "https://api.minimaxi.com/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "MiniMax-M3.1-Flash", ["MiniMax-M3.1-Flash", "MiniMax-M3"], true, true,
            "https://platform.minimaxi.com/document/"),
        new("openai", "OpenAI", ProviderProtocol.OpenAiCompatible,
            "https://api.openai.com/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "gpt-6.2-sol", ["gpt-6.2-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna"], true, true,
            "https://platform.openai.com/docs/api-reference"),
        new("openrouter", "OpenRouter", ProviderProtocol.OpenAiCompatible,
            "https://openrouter.ai/api/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "openai/gpt-6.2-sol", ["openai/gpt-6.2-sol", "openai/gpt-6.2-astra", "anthropic/claude-sonnet-5-5", "google/gemini-4-hydrogen", "deepseek/deepseek-v4.1-flash"],
            true, true, "https://openrouter.ai/docs"),
        new("groq", "Groq", ProviderProtocol.OpenAiCompatible,
            "https://api.groq.com/openai/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "openai/gpt-oss-120b", ["openai/gpt-oss-120b", "openai/gpt-oss-20b", "llama-3.3-70b-versatile", "qwen/qwen3.8-27b"],
            false, true, "https://console.groq.com/docs"),
        new("xai", "xAI Grok", ProviderProtocol.OpenAiCompatible,
            "https://api.x.ai/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "grok-4.7", ["grok-4.7", "grok-4.6", "grok-4.5"], true, true,
            "https://docs.x.ai/"),
        new("mistral", "Mistral AI", ProviderProtocol.OpenAiCompatible,
            "https://api.mistral.ai/v1", "chat/completions", ProviderAuthStyle.Bearer, null,
            "mistral-large-latest", ["mistral-large-latest", "mistral-small-latest", "pixtral-large-latest"], true, true,
            "https://docs.mistral.ai/"),
        new("anthropic", "Anthropic Claude", ProviderProtocol.Anthropic,
            "https://api.anthropic.com", "v1/messages", ProviderAuthStyle.Header, "x-api-key",
            "claude-sonnet-5-5", ["claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"], true, true,
            "https://docs.anthropic.com/en/api/",
            new Dictionary<string, string> { ["anthropic-version"] = "2023-06-01" }),
        new("gemini", "Google Gemini", ProviderProtocol.Gemini,
            "https://generativelanguage.googleapis.com", "v1beta/models/{model}:streamGenerateContent?alt=sse",
            ProviderAuthStyle.Header, "x-goog-api-key",
            "gemini-4-hydrogen", ["gemini-4-hydrogen", "gemini-4-pro", "gemini-3-pro-preview"], true, true,
            "https://ai.google.dev/api/generate-content"),
        new("ollama", "Ollama（本地）", ProviderProtocol.Ollama,
            "http://localhost:11434", "api/chat", ProviderAuthStyle.None, null,
            "qwen3:8b", ["qwen3:8b", "llama3.3", "deepseek-r1:8b", "qwen2.5vl:7b"], true, false,
            "https://ollama.com/"),
        new("lmstudio", "LM Studio（本地）", ProviderProtocol.OpenAiCompatible,
            "http://localhost:1234/v1", "chat/completions", ProviderAuthStyle.None, null,
            "local-model", ["local-model"], true, false,
            "https://lmstudio.ai/docs/api"),
        new("azure-openai", "Azure OpenAI", ProviderProtocol.OpenAiCompatible,
            "", "openai/deployments/{deployment}/chat/completions?api-version=2024-10-21",
            ProviderAuthStyle.Header, "api-key",
            "gpt-4o", ["gpt-4o", "gpt-4.1", "custom-deployment"], true, true,
            "https://learn.microsoft.com/azure/ai-services/openai/",
            Notes: "BaseUrl 填 https://<resource>.openai.azure.com；ChatPath 里的 {deployment} 需按部署名改。"),
        new("custom", "自定义 OpenAI 兼容", ProviderProtocol.OpenAiCompatible,
            "", "chat/completions", ProviderAuthStyle.Bearer, null,
            "", [], false, false, null,
            Notes: "BaseUrl 填到 /v1；兼容 /chat/completions 的服务都可接。")
    ];

    public static IReadOnlyList<ProviderDefinition> All => Definitions;

    /// <summary>
    /// AI work in Astra is cloud-only. Local model runtimes remain in the
    /// catalog so older settings still resolve, but the settings UI and model
    /// switcher never offer them again.
    /// </summary>
    public static IReadOnlyList<ProviderDefinition> CloudOnly =>
        Definitions.Where(definition => !IsLocal(definition)).ToArray();

    public static bool IsLocal(ProviderDefinition definition) =>
        definition.Protocol == ProviderProtocol.Ollama ||
        string.Equals(definition.Id, "lmstudio", StringComparison.OrdinalIgnoreCase) ||
        IsLocalEndpoint(definition.BaseUrl);

    public static ProviderDefinition? Find(string id) =>
        Definitions.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    public static bool IsLocalEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host;
        return uri.IsLoopback ||
               string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               host.StartsWith("127.", StringComparison.Ordinal) ||
               string.Equals(host, "::1", StringComparison.Ordinal) ||
               host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }
}
