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
using AstraSearch.Core.Model;

namespace AstraSearch.Core.Session;

public sealed record ContextBuildResult(
    IReadOnlyList<ChatMessage> Messages,
    int CodePoints,
    bool TooLarge,
    int TurnsUsed);

public static class ContextBuilder
{
    public const string SourceStart = "【选区资料开始】";
    public const string SourceEnd = "【选区资料结束】";

    public static int CountCodePoints(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    public static string BuildNumberedSource(SelectionSession session)
    {
        if (session.IsCorrected)
        {
            // A user correction is the authoritative source. Re-number the
            // corrected text instead of silently sending the stale OCR lines.
            var corrected = (session.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Trim();
            if (string.IsNullOrEmpty(corrected))
            {
                return "1|";
            }

            var correctedLines = corrected.Split('\n');
            var correctedBuilder = new StringBuilder();
            for (var i = 0; i < correctedLines.Length; i++)
            {
                correctedBuilder.Append(i + 1).Append('|').Append(correctedLines[i]).Append('\n');
            }

            return correctedBuilder.ToString().TrimEnd();
        }

        if (session.OcrLines.Count == 0)
        {
            return "1|" + session.Text.Trim();
        }

        var builder = new StringBuilder();
        for (var i = 0; i < session.OcrLines.Count; i++)
        {
            builder.Append(i + 1).Append('|').Append(session.OcrLines[i].Text).Append('\n');
        }

        return builder.ToString().TrimEnd();
    }

    public static ContextBuildResult BuildStructured(
        string systemPrompt,
        SelectionSession session,
        string question,
        int maxCodePoints,
        int maxTurns)
    {
        var source = BuildNumberedSource(session);
        var ask = question.Trim();
        var turns = session.Turns
            .Where(t => !string.IsNullOrWhiteSpace(t.Answer))
            .TakeLast(Math.Max(0, maxTurns))
            .ToList();

        int Count() => CountCodePoints(source) + CountCodePoints(ask) +
                       turns.Sum(t => CountCodePoints(t.Question) + CountCodePoints(t.Answer));

        while (Count() > maxCodePoints && turns.Count > 0)
        {
            turns.RemoveAt(0);
        }

        var used = Count();
        var messages = new List<ChatMessage>(turns.Count * 2 + 2)
        {
            new(ChatRole.System, systemPrompt)
        };

        foreach (var turn in turns)
        {
            messages.Add(new ChatMessage(ChatRole.User, turn.Question));
            messages.Add(new ChatMessage(ChatRole.Assistant, turn.Answer));
        }

        var builder = new StringBuilder(source.Length + ask.Length + 96);
        builder.AppendLine(SourceStart);
        builder.AppendLine(source);
        builder.AppendLine(SourceEnd);
        builder.AppendLine();
        builder.Append(ask);
        messages.Add(new ChatMessage(ChatRole.User, builder.ToString()));

        return new ContextBuildResult(messages, used, used > maxCodePoints, turns.Count);
    }

    public static ContextBuildResult Build(
        string systemPrompt,
        SelectionSession session,
        string question,
        int maxCodePoints,
        int maxTurns)
    {
        var source = session.Text.Trim();
        var ask = question.Trim();
        var turns = session.Turns
            .Where(t => !string.IsNullOrWhiteSpace(t.Answer))
            .TakeLast(Math.Max(0, maxTurns))
            .ToList();

        int Count() => CountCodePoints(source) + CountCodePoints(ask) +
                       turns.Sum(t => CountCodePoints(t.Question) + CountCodePoints(t.Answer));

        while (Count() > maxCodePoints && turns.Count > 0)
        {
            turns.RemoveAt(0);
        }

        var used = Count();
        var messages = new List<ChatMessage>(turns.Count * 2 + 2)
        {
            new(ChatRole.System, systemPrompt)
        };

        foreach (var turn in turns)
        {
            messages.Add(new ChatMessage(ChatRole.User, turn.Question));
            messages.Add(new ChatMessage(ChatRole.Assistant, turn.Answer));
        }

        var builder = new StringBuilder(source.Length + ask.Length + 64);
        builder.AppendLine(SourceStart);
        builder.AppendLine(source);
        builder.AppendLine(SourceEnd);
        builder.AppendLine();
        builder.Append(ask);
        messages.Add(new ChatMessage(ChatRole.User, builder.ToString()));

        return new ContextBuildResult(messages, used, used > maxCodePoints, turns.Count);
    }
}
