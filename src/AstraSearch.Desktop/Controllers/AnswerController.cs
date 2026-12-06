// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;
using System.Text;
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Providers;
using AstraSearch.Core.Research;
using AstraSearch.Core.Session;
using AstraSearch.Core.Settings;
using AstraSearch.Core.Usage;

namespace AstraSearch.Desktop.Controllers;

public sealed class AnswerController
{
    private readonly AppHost _host;
    private readonly WebSearchService _webSearch = new();

    public AnswerController(AppHost host) => _host = host;

    public Task AskAsync(
        string? question,
        ImageAttachment? image = null,
        bool auto = false,
        CancellationToken cancellationToken = default) =>
        RunAsync(SelectionAction.Answer, question, image, auto, null, cancellationToken);

    public Task SearchAsync(
        ImageAttachment? image = null,
        bool auto = false,
        CancellationToken cancellationToken = default) =>
        RunAsync(SelectionAction.Answer, null, image, auto, null, cancellationToken, forceSearch: true);

    public Task TranslateAsync(
        string targetLanguage,
        ImageAttachment? image = null,
        bool auto = false,
        CancellationToken cancellationToken = default) =>
        RunAsync(SelectionAction.Translate, null, image, auto, targetLanguage, cancellationToken);

    public Task SmartAsync(
        ImageAttachment? image = null,
        bool auto = false,
        CancellationToken cancellationToken = default) =>
        RunAsync(SelectionAction.Smart, null, image, auto, null, cancellationToken);

    private async Task RunAsync(
        SelectionAction action,
        string? question,
        ImageAttachment? image,
        bool auto,
        string? targetLanguage,
        CancellationToken cancellationToken,
        bool forceSearch = false)
    {
        var session = _host.Session;
        if (session is null)
        {
            _host.SetStatus("还没有选区。", true);
            return;
        }

        if (auto)
        {
            if (!await _host.HasValidAutoGrantAsync(cancellationToken))
            {
                var approved = _host.Confirm(
                    "自动解答授权",
                    $"接收方：{_host.ActiveDefinition.DisplayName}\n模型：{_host.ActiveModel}\n范围：当前选区文字\n\n接收方、端点、模型或 Key 变化后需要重新确认。",
                    session.Text,
                    "授权并发送");
                if (!approved)
                {
                    _host.SetStatus("未授权自动发送。");
                    return;
                }

                await _host.GrantAutoAnswerAsync(cancellationToken);
            }
        }

        if (image is not null)
        {
            var askEveryTime = string.Equals(_host.Settings.ImageSendMode, "ask", StringComparison.OrdinalIgnoreCase);
            var hasConsent = await _host.HasValidImageConsentAsync(cancellationToken);
            if (askEveryTime || !hasConsent)
            {
                var approved = _host.Confirm(
                    "发送选区图片",
                    $"接收方：{_host.ActiveDefinition.DisplayName}\n模型：{_host.ActiveModel}\n范围：当前选区裁剪图 + 本轮文字上下文。图片只含选区，元数据不保留。",
                    "将发送当前选区的静态裁剪图。",
                    "确认发送图片");
                if (!approved)
                {
                    // A rejected image must not discard the text answer.
                    image = null;
                    _host.SetStatus("已取消图片发送，本轮只发送识别文字。");
                }
                else if (!hasConsent)
                {
                    await _host.GrantImageConsentAsync(cancellationToken);
                }
            }
        }

        var target = NormalizeTargetLanguage(targetLanguage ?? session.TargetLanguage ?? _host.Settings.AutoTranslateTarget);
        var hasReadableText = !string.IsNullOrWhiteSpace(session.Text);
        var webSearchEnabled = _host.Settings.WebSearchEnabled;
        if (forceSearch && !webSearchEnabled)
        {
            _host.SetStatus("联网搜索已在设置中关闭，改为直接解释当前选区。");
            forceSearch = false;
        }

        var searchIntent = webSearchEnabled &&
                           action == SelectionAction.Answer &&
                           (forceSearch ||
                            (!auto &&
                             string.IsNullOrWhiteSpace(question) &&
                             ((hasReadableText && QuestionDetector.IsStatement(session.Text)) ||
                              (!hasReadableText && image is not null))));
        WebResearch? research = null;
        // Own the request generation before public-web research starts, so a
        // new answer/selection cancels planning and search instead of letting
        // a stale research result publish over the newer request.
        var lease = _host.Gate.Begin();
        if (searchIntent)
        {
            _host.SetStatus("正在联网检索相关资料…");
            _host.RequestRefresh();
            try
            {
                research = await ResearchAsync(session, image, lease.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                research = null;
            }

            if (research is { HasSources: true })
            {
                _host.SetStatus($"正在综合 {research.Results.Count} 条检索资料…");
                _host.RequestRefresh();
            }
            else
            {
                // Do not pretend that a failed/empty search produced web
                // evidence. Fall back to the normal explanation path.
                searchIntent = false;
                _host.SetStatus("未检索到可用网页资料，改为直接解释选区。");
            }
        }

        var ask = action switch
        {
            SelectionAction.Translate => ProductPrompts.BuildTranslationQuestion(target, manual: !auto),
            SelectionAction.Smart => ProductPrompts.SmartQuestion,
            _ => string.IsNullOrWhiteSpace(question)
                ? (searchIntent && research is not null
                    ? SearchResearchFormatter.BuildPrompt(
                        research,
                        Math.Clamp(_host.Settings.MaxCodePoints - session.Text.Length - 1000, 600, 7200))
                    : ProductPrompts.StructuredAnswerQuestion)
                : string.Format(ProductPrompts.StructuredFollowUpQuestion, question.Trim())
        };

        if (action == SelectionAction.Translate)
        {
            _host.SetStatus("正在匹配翻译词库…");
        }

        var terminology = action == SelectionAction.Translate
            ? await _host.Glossaries.BuildContextAsync(
                session.Text,
                _host.Settings.TranslationGlossaries,
                target,
                cancellationToken: cancellationToken)
            : string.Empty;
        var systemPrompt = action == SelectionAction.Translate
            ? ProductPrompts.BuildTranslationSystem(target, terminology)
            : searchIntent
                ? ProductPrompts.SearchExplainSystemPrompt
                : ProductPrompts.StructuredSystemPrompt;
        var context = ContextBuilder.BuildStructured(
            systemPrompt,
            session,
            ask,
            _host.Settings.MaxCodePoints,
            _host.Settings.MaxHistoryTurns);

        // A web result set can make the request larger than a normal answer.
        // If the model cannot take the whole selection plus research, keep the
        // search mode but drop old turn history first; the source text itself
        // is never silently truncated.
        if (context.TooLarge && searchIntent)
        {
            context = ContextBuilder.BuildStructured(
                systemPrompt,
                session,
                ask,
                _host.Settings.MaxCodePoints,
                0);
        }

        // Translation is special: it can be split by OCR lines after the
        // context has been measured. Decide this before rejecting the request,
        // otherwise the chunked path below is unreachable for long articles.
        var useChunkedTranslation = action == SelectionAction.Translate &&
                                    session.OcrLines.Count > 0 &&
                                    (context.TooLarge || session.OcrLines.Count > 36);
        if (context.TooLarge && !useChunkedTranslation)
        {
            _host.ShowMessage("内容过长", $"当前选区、问题和历史合计超过 {_host.Settings.MaxCodePoints} 个字符。请缩小选区，或编辑原文后再试。");
            return;
        }

        var messages = context.Messages.ToList();
        if (image is not null)
        {
            messages[^1] = messages[^1] with { Image = image };
        }

        // Translation output grows roughly with the source. Once the source is
        // a real article, send numbered OCR lines in bounded chunks so a single
        // completion budget cannot truncate the JSON/line mapping.

        var now = DateTimeOffset.UtcNow;
        var displayQuestion = action == SelectionAction.Translate
            ? "翻译为 " + target
            : searchIntent
                ? "联网解释选区"
                : auto ? "自动解答" : (string.IsNullOrWhiteSpace(question) ? "请解答选区" : question.Trim());
        var isFollowUp = action == SelectionAction.Answer &&
                         !string.IsNullOrWhiteSpace(question) &&
                         session.Turns.Count > 0;
        session.Action = action;
        session.TargetLanguage = target;
        _host.Selection.NormalizeOutputForAction(session, action);
        session.BeginAnswer(displayQuestion, now, preservePrevious: isFollowUp);
        var modelLabel = _host.ActiveDefinition.DisplayName + " · " + _host.ActiveModel;
        _host.SetStatus(action == SelectionAction.Translate
            ? $"正在翻译 · {modelLabel}…"
            : searchIntent
                ? $"正在结合检索资料解释 · {modelLabel}…"
                : $"正在请求 {modelLabel}…");
        _host.RequestRefresh();

        try
        {
            var (_, config, client, _) = await _host.CreateActiveClientAsync(lease.Token);
            // A long translation needs enough completion budget for every OCR
            // line. The previous fixed 1800-token cap silently truncated long
            // articles; the panel often showed the partial stream while the
            // overlay had no complete item to paint.
            SelectionResult result;
            string output;
            if (useChunkedTranslation)
            {
                result = await TranslateInChunksAsync(
                    session,
                    config,
                    client,
                    systemPrompt,
                    ask,
                    target,
                    lease.Token);
                output = result.RawText;
            }
            else
            {
                // A long translation needs enough completion budget for every OCR
                // line. The previous fixed 1800-token cap silently truncated long
                // articles; the panel often showed the partial stream while the
                // overlay had no complete item to paint.
                var maxOutputTokens = action == SelectionAction.Translate
                    ? Math.Clamp(1800 + context.CodePoints * 2, 1800, 8192)
                    : searchIntent ? 2400 : 1800;

                var request = new ModelRequest(config.Model, messages, maxOutputTokens, 0.2)
                {
                    ReasoningDepth = _host.EffectiveReasoningDepth
                };
                var raw = new StringBuilder();
                await foreach (var chunk in client.StreamAsync(request, lease.Token))
                {
                    if (!lease.IsCurrent)
                    {
                        return;
                    }

                    raw.Append(chunk);
                    session.AppendDelta(chunk, DateTimeOffset.UtcNow);
                    _host.RequestRefresh();
                }

                if (!lease.IsCurrent)
                {
                    return;
                }

                output = raw.ToString();
                var kind = action == SelectionAction.Translate
                    ? "translation"
                    : searchIntent ? "search" : null;
                result = SelectionResultParser.Parse(output, session.OcrLines, kind, target);
                if (action == SelectionAction.Translate)
                {
                    result = NormalizeTranslationResult(result, target);
                }
                else if (searchIntent && research is not null)
                {
                    result = SearchResearchFormatter.AttachSources(result, research);
                }
            }

            session.SetResult(result, DateTimeOffset.UtcNow);
            session.CompleteAnswer(DateTimeOffset.UtcNow);
            var inputTokens = TokenEstimator.Estimate(context.Messages.Select(message => message.Text));
            var outputTokens = TokenEstimator.Estimate(output);
            session.LastUsage = _host.Usage.Record(
                _host.Settings.ActiveProviderId,
                config.Model,
                inputTokens,
                outputTokens,
                "selection",
                _host.EstimateCostUsd(_host.Settings.ActiveProviderId, config.Model, inputTokens, outputTokens));
            _host.SetStatus(searchIntent
                ? $"已完成 · 联网解释 · {modelLabel}"
                : $"已完成 · {modelLabel}");
        }
        catch (OperationCanceledException)
        {
            if (lease.IsCurrent)
            {
                session.CancelAnswer(DateTimeOffset.UtcNow);
                _host.SetStatus("已取消生成。");
            }
        }
        catch (ModelException ex)
        {
            if (lease.IsCurrent)
            {
                session.FailAnswer(ex.ToUserMessage(), DateTimeOffset.UtcNow);
                _host.SetStatus(ex.ToUserMessage(), true);
            }
        }
        catch (Exception ex)
        {
            if (lease.IsCurrent)
            {
                session.FailAnswer("请求失败，请稍后重试。", DateTimeOffset.UtcNow);
                _host.SetStatus("请求失败：" + ex.Message, true);
            }
        }
        finally
        {
            _host.Watch.NotifyAnswerCompleted();
            _host.RequestRefresh();
        }
    }

    public void Cancel()
    {
        _host.Gate.Invalidate();
        _host.Session?.CancelAnswer(DateTimeOffset.UtcNow);
        _host.SetStatus("已取消生成。");
        _host.RequestRefresh();
    }

    /// <summary>
    /// Search mode never asks the model to answer a non-existent question. It
    /// builds a compact public-web query first, then supplies the snippets and
    /// readable excerpts to the active cloud model for a cited explanation.
    /// </summary>
    private async Task<WebResearch?> ResearchAsync(
        SelectionSession session,
        ImageAttachment? image,
        CancellationToken cancellationToken)
    {
        var queries = await PlanSearchQueriesAsync(session, image, cancellationToken);
        if (queries.Count == 0)
        {
            return null;
        }

        var queryHint = queries[0].Length > 26 ? queries[0][..26] + "…" : queries[0];
        _host.SetStatus($"模型检索词：{queryHint} · 正在联网检索…");
        _host.RequestRefresh();

        var results = new List<WebSearchResult>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batches = await Task.WhenAll(
            queries.Select(query => SearchSafeAsync(query, cancellationToken)));
        foreach (var found in batches)
        {
            foreach (var item in found)
            {
                if (seenUrls.Add(item.Url))
                {
                    results.Add(item);
                }

                if (results.Count >= 8)
                {
                    break;
                }
            }

            if (results.Count >= 8)
            {
                break;
            }
        }

        if (results.Count == 0)
        {
            return null;
        }

        _host.SetStatus($"正在读取 {Math.Min(3, results.Count)} 个检索页面…");
        _host.RequestRefresh();
        var sources = await _webSearch.FetchSourcesAsync(
            results,
            maximumSources: 3,
            maximumChars: 2200,
            cancellationToken);
        return new WebResearch(string.Join(" | ", queries), results, sources);
    }

    private async Task<IReadOnlyList<WebSearchResult>> SearchSafeAsync(
        string query,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _webSearch.SearchAsync(query, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // One failed query must not discard results from the other query.
            return Array.Empty<WebSearchResult>();
        }
    }

    /// <summary>
    /// Let the active model choose search queries from the selection text and
    /// optional image. The local query is only a fallback for a model error or
    /// an empty model response, so search is model-driven when the provider is
    /// available.
    /// </summary>
    private async Task<IReadOnlyList<string>> PlanSearchQueriesAsync(
        SelectionSession session,
        ImageAttachment? image,
        CancellationToken cancellationToken)
    {
        var local = SearchQueryBuilder.FromSelection(session.Text);
        if (local.Length >= 2)
        {
            local = SearchQueryBuilder.WithLookupIntent(local);
        }

        var selected = SearchQueryBuilder.Sanitize(session.Text).Trim();
        if (selected.Length > 1600)
        {
            selected = selected[..1600];
        }

        if (selected.Length == 0 && image is null)
        {
            return string.IsNullOrWhiteSpace(local)
                ? Array.Empty<string>()
                : [local];
        }

        using var plannerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        plannerTimeout.CancelAfter(TimeSpan.FromSeconds(6));
        var planToken = plannerTimeout.Token;
        try
        {
            _host.SetStatus("正在让模型生成检索词…");
            _host.RequestRefresh();
            var (_, config, client, _) = await _host.CreateActiveClientAsync(planToken);
            var content = new StringBuilder();
            content.AppendLine();
            content.AppendLine("【选区文字】");
            content.AppendLine(selected.Length == 0 ? "（没有可读文字，请根据图片判断主体）" : selected);
            content.AppendLine();
            content.AppendLine("请生成 1 到 2 条检索查询，每行一条，不要解释。");
            var messages = new[]
            {
                new ChatMessage(ChatRole.System, ProductPrompts.SearchQueryPlannerPrompt),
                new ChatMessage(ChatRole.User, content.ToString(), image)
            };
            var raw = new StringBuilder();
            await foreach (var chunk in client.StreamAsync(
                               new ModelRequest(config.Model, messages, 160, 0.1)
                               {
                                   ReasoningDepth = _host.EffectiveReasoningDepth
                               },
                               planToken))
            {
                raw.Append(chunk);
            }

            var plannerInput = TokenEstimator.Estimate(messages.Select(message => message.Text));
            var plannerOutput = TokenEstimator.Estimate(raw.ToString());
            _host.Usage.Record(
                _host.Settings.ActiveProviderId,
                config.Model,
                plannerInput,
                plannerOutput,
                "search-plan",
                _host.EstimateCostUsd(
                    _host.Settings.ActiveProviderId,
                    config.Model,
                    plannerInput,
                    plannerOutput));

            var planned = SearchQueryBuilder.ParseModelResponse(raw.ToString());
            if (planned.Count > 0)
            {
                return planned;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _host.SetStatus("模型检索规划超时，改用本地检索词。");
        }
        catch
        {
            // The final answer can still proceed with a local query if the
            // provider cannot plan one (for example, an image-incapable model).
        }

        if (local.Length >= 2)
        {
            return [local];
        }

        return image is null ? Array.Empty<string>() : [SearchQueryBuilder.ForImageFallback()];
    }

    /// <summary>
    /// Some providers answer a translation prompt with an answer-shaped or
    /// mixed source/translation object. Keep only the translated text so the
    /// in-place stage never paints source text and translation on top of one
    /// another.
    /// </summary>
    private async Task<SelectionResult> TranslateInChunksAsync(
        SelectionSession session,
        ProviderConfig config,
        IModelClient client,
        string systemPrompt,
        string ask,
        string target,
        CancellationToken cancellationToken)
    {
        var lines = session.OcrLines;
        var chunks = BuildTranslationChunks(lines);
        var items = new List<SelectionResultItem>();
        var rawAll = new StringBuilder();
        var completed = 0;
        foreach (var indexes in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = new StringBuilder();
            var charCount = 0;
            foreach (var index in indexes)
            {
                var line = lines[index].Text ?? string.Empty;
                charCount += line.Length;
                source.Append(index + 1).Append('|').Append(line).Append('\n');
            }

            var user = new StringBuilder();
            user.AppendLine(ContextBuilder.SourceStart);
            user.Append(source);
            user.AppendLine(ContextBuilder.SourceEnd);
            user.AppendLine();
            user.Append(ask);
            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, systemPrompt),
                new(ChatRole.User, user.ToString())
            };
            var request = new ModelRequest(
                config.Model,
                messages,
                Math.Clamp(1800 + charCount * 2, 1800, 4096),
                0.2)
            {
                ReasoningDepth = _host.EffectiveReasoningDepth
            };
            var raw = new StringBuilder();
            await foreach (var chunk in client.StreamAsync(request, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                raw.Append(chunk);
            }

            var parsed = SelectionResultParser.Parse(raw.ToString(), lines, "translation", target);
            items.AddRange(parsed.Items);
            rawAll.AppendLine(raw.ToString());
            completed++;
            _host.SetStatus($"正在翻译 {completed}/{chunks.Count} 段 · {_host.ActiveModel}…");
            _host.RequestRefresh();
        }

        if (items.Count == 0 && rawAll.Length > 0)
        {
            items.Add(new SelectionResultItem(
                "translation-fallback",
                Array.Empty<int>(),
                null,
                string.Empty,
                string.Empty,
                string.Empty,
                rawAll.ToString().Trim(),
                null));
        }

        var summary = string.Join("\n",
            items.Where(item => !string.IsNullOrWhiteSpace(item.Translation))
                .Select(item => item.Translation)
                .Take(3));
        return new SelectionResult("translation", summary, items, rawAll.ToString().Trim(), target);
    }

    private static List<int[]> BuildTranslationChunks(IReadOnlyList<OcrLine> lines)
    {
        var chunks = new List<int[]>();
        var current = new List<int>();
        var chars = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            var length = (lines[index].Text ?? string.Empty).Length;
            if (current.Count > 0 && (current.Count >= 36 || chars + length > 3600))
            {
                chunks.Add(current.ToArray());
                current.Clear();
                chars = 0;
            }

            current.Add(index);
            chars += length;
        }

        if (current.Count > 0)
        {
            chunks.Add(current.ToArray());
        }

        return chunks;
    }

    private static SelectionResult NormalizeTranslationResult(SelectionResult result, string target)
    {
        var items = new List<SelectionResultItem>();
        foreach (var item in result.Items)
        {
            var translation = !string.IsNullOrWhiteSpace(item.Translation)
                ? item.Translation
                : item.Answer;
            if (string.IsNullOrWhiteSpace(translation))
            {
                continue;
            }

            var source = string.IsNullOrWhiteSpace(item.SourceText) ? item.Question : item.SourceText;
            translation = CleanTranslationText(translation, source);
            if (string.IsNullOrWhiteSpace(translation))
            {
                continue;
            }

            items.Add(item with
            {
                SourceText = item.SourceText,
                Question = string.Empty,
                Answer = string.Empty,
                Translation = translation
            });
        }

        if (items.Count == 0 && !string.IsNullOrWhiteSpace(result.Summary))
        {
            items.Add(new SelectionResultItem(
                "t1",
                Array.Empty<int>(),
                null,
                string.Empty,
                string.Empty,
                string.Empty,
                result.Summary,
                null));
        }

        return new SelectionResult(
            "translation",
            string.IsNullOrWhiteSpace(result.Summary) ? items.FirstOrDefault()?.Translation ?? string.Empty : result.Summary,
            items,
            result.RawText,
            target);
    }

    private static string CleanTranslationText(string text, string source)
    {
        var value = text.Trim();
        foreach (var prefix in new[] { "原文：", "原文:", "译文：", "译文:", "翻译：", "翻译:" })
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = value[prefix.Length..].Trim();
            }
        }

        if (!string.IsNullOrWhiteSpace(source))
        {
            var sourceText = source.Trim();
            if (value.StartsWith(sourceText, StringComparison.OrdinalIgnoreCase))
            {
                value = value[sourceText.Length..].TrimStart(':', '：', '-', '—', ' ');
            }

            foreach (var line in sourceText.Replace("\r\n", "\n").Split('\n'))
            {
                var sourceLine = line.Trim();
                if (sourceLine.Length >= 8 &&
                    value.Contains(sourceLine, StringComparison.OrdinalIgnoreCase))
                {
                    value = value.Replace(sourceLine, string.Empty, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Providers sometimes echo the OCR line numbers into the translation.
        value = System.Text.RegularExpressions.Regex.Replace(value, @"^\s*\[\d+\]\s*", string.Empty);
        return value.Trim();
    }

    public static string NormalizeTargetLanguage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
                ? "简体中文"
                : CultureInfo.CurrentUICulture.EnglishName;
        }

        return value.Trim() switch
        {
            "zh" or "zh-Hans" or "chinese" or "中文" => "简体中文",
            "zh-Hant" or "繁體中文" => "繁體中文",
            "en" or "english" or "英文" => "English",
            "ja" or "japanese" or "日文" => "日本語",
            "ko" or "korean" or "韩文" => "한국어",
            "fr" or "french" or "français" or "francais" or "法文" => "Français",
            "de" or "german" or "deutsch" or "德文" => "Deutsch",
            "es" or "spanish" or "español" or "espanol" or "西班牙文" => "Español",
            "ru" or "russian" or "русский" or "俄文" => "Русский",
            "ar" or "arabic" or "العربية" or "阿拉伯文" => "العربية",
            _ => value.Trim()
        };
    }
}
