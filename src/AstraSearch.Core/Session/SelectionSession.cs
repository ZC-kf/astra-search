// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Experience;
using AstraSearch.Core.Model;
using AstraSearch.Core.Usage;

namespace AstraSearch.Core.Session;

public enum AnswerState
{
    None,
    Generating,
    Complete,
    Failed,
    Cancelled
}

public sealed record ConversationTurn(
    string Question,
    string Answer,
    DateTimeOffset CompletedAt,
    int AnswerVersion);

/// <summary>
/// In-memory state for one selection. A correction creates a new revision and
/// clears the Q&A context, matching the product rule that a revision owns its
/// own conversation.
/// </summary>
public sealed class SelectionSession
{
    private readonly List<ConversationTurn> _turns = [];
    private readonly List<SelectionResult> _previousResults = [];
    private readonly System.Text.StringBuilder _answerBuilder = new();

    public SelectionSession(
        Guid id,
        int revision,
        PixelRect rect,
        nint sourceWindow,
        int sourceProcessId,
        string? windowTitle,
        string ocrText,
        DateTimeOffset now,
        IReadOnlyList<OcrLine>? ocrLines = null)
    {
        Id = id;
        Revision = revision;
        Rect = rect;
        SourceWindow = sourceWindow;
        SourceProcessId = sourceProcessId;
        WindowTitle = windowTitle;
        OcrText = ocrText;
        Text = ocrText;
        OcrLines = ocrLines ?? Array.Empty<OcrLine>();
        CreatedAt = now;
        LastActivityAt = now;
    }

    public Guid Id { get; }
    public int Revision { get; private set; }
    public PixelRect Rect { get; }
    public nint SourceWindow { get; }
    public int SourceProcessId { get; }
    public string? WindowTitle { get; }
    public CapturedImage? Image { get; set; }
    public string OcrText { get; }
    public IReadOnlyList<OcrLine> OcrLines { get; }
    public string Text { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset LastActivityAt { get; private set; }
    public IReadOnlyList<ConversationTurn> Turns => _turns;
    public IReadOnlyList<SelectionResult> PreviousResults => _previousResults;
    public string? CurrentQuestion { get; private set; }
    public string CurrentAnswer => _answerBuilder.ToString();
    public AnswerState AnswerState { get; private set; }
    public int AnswerVersion { get; private set; }
    public SelectionResult? Result { get; private set; }
    public UsageEntry? LastUsage { get; set; }
    public SelectionOutputMode OutputMode { get; set; } = SelectionOutputMode.Overlay;
    public SelectionAction Action { get; set; } = SelectionAction.Manual;
    public string? TargetLanguage { get; set; }
    public bool IsCorrected => !string.Equals(Text, OcrText, StringComparison.Ordinal);

    public bool IsExpired(DateTimeOffset now, TimeSpan idle) => now - LastActivityAt >= idle;

    public void Touch(DateTimeOffset now) => LastActivityAt = now;

    public bool ApplyCorrection(string text, DateTimeOffset now)
    {
        text ??= string.Empty;
        if (string.Equals(text, Text, StringComparison.Ordinal))
        {
            return false;
        }

        Text = text;
        Revision++;
        _turns.Clear();
        _previousResults.Clear();
        CurrentQuestion = null;
        _answerBuilder.Clear();
        Result = null;
        AnswerState = AnswerState.None;
        AnswerVersion++;
        Touch(now);
        return true;
    }

    public void BeginAnswer(string? question, DateTimeOffset now, bool preservePrevious = false)
    {
        if (preservePrevious && Result is { IsEmpty: false } previous)
        {
            _previousResults.Add(previous);
        }
        else if (!preservePrevious)
        {
            _previousResults.Clear();
        }

        CurrentQuestion = question;
        _answerBuilder.Clear();
        Result = null;
        AnswerState = AnswerState.Generating;
        Touch(now);
    }

    public void AppendDelta(string delta, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(delta))
        {
            return;
        }

        _answerBuilder.Append(delta);
        Touch(now);
    }

    public void SetResult(SelectionResult result, DateTimeOffset now)
    {
        Result = result;
        // Streaming deltas contain the raw provider protocol (often JSON).
        // Once parsing succeeds, replace the transient text with the same
        // user-facing text that CompleteAnswer records, so the result view and
        // Fill never display or type protocol wrappers.
        var display = string.Join(
            "\n",
            result.Items.Select(item => item.DisplayText)
                .Where(text => !string.IsNullOrWhiteSpace(text)));
        if (string.IsNullOrWhiteSpace(display))
        {
            display = result.Summary;
        }

        if (!string.IsNullOrWhiteSpace(display))
        {
            _answerBuilder.Clear();
            _answerBuilder.Append(display);
        }

        AnswerVersion++;
        Touch(now);
    }

    public void CompleteAnswer(DateTimeOffset now)
    {
        AnswerState = AnswerState.Complete;
        AnswerVersion++;
        var question = string.IsNullOrWhiteSpace(CurrentQuestion)
            ? "请解答选区中的问题。"
            : CurrentQuestion!.Trim();
        var answerForTurn = Result is { IsEmpty: false }
            ? string.Join("\n", Result.Items.Select(item => item.DisplayText).Where(text => !string.IsNullOrWhiteSpace(text)))
            : CurrentAnswer;
        if (!string.IsNullOrWhiteSpace(answerForTurn))
        {
            _turns.Add(new ConversationTurn(question, answerForTurn, now, AnswerVersion));
        }

        Touch(now);
    }

    public void CancelAnswer(DateTimeOffset now)
    {
        AnswerState = AnswerState.Cancelled;
        Touch(now);
    }

    public void FailAnswer(string message, DateTimeOffset now)
    {
        AnswerState = AnswerState.Failed;
        if (_answerBuilder.Length == 0)
        {
            _answerBuilder.Append(message);
        }
        Touch(now);
    }
}
