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
using AstraSearch.Core.Session;

namespace AstraSearch.Core.Tests;

public class SelectionResultParserTests
{
    private static IReadOnlyList<OcrLine> Lines() =>
    [
        new("What is the largest planet?", new PixelRect(10, 10, 300, 24), 0.9),
        new("A. Earth  B. Jupiter  C. Mars", new PixelRect(10, 40, 340, 24), 0.9),
        new("Explain photosynthesis.", new PixelRect(10, 90, 260, 24), 0.9)
    ];

    [Fact]
    public void ParsesItemsAndResolvesLineBounds()
    {
        const string json = """
        {"kind":"answer","summary":"Jupiter","items":[
          {"id":"a1","sourceLineIds":[1,2],"question":"Which planet?","answer":"Jupiter","confidence":0.95},
          {"id":"a2","sourceLineIds":[3],"question":"Photosynthesis","answer":"Plants convert light to chemical energy."}
        ]}
        """;
        var result = SelectionResultParser.Parse(json, Lines());

        Assert.Equal("answer", result.Kind);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(new PixelRect(10, 10, 340, 54), result.Items[0].SourceBounds);
        Assert.Equal("Jupiter", result.Items[0].Answer);
        Assert.Equal(new PixelRect(10, 90, 260, 24), result.Items[1].SourceBounds);
    }

    [Fact]
    public void AcceptsMarkdownFenceAndSnakeCase()
    {
        const string raw = """
        ```json
        {"kind":"translation","targetLanguage":"English","items":[
          {"id":"t1","source_line_ids":[3],"source":"光合作用","translation":"Photosynthesis"}
        ]}
        ```
        """;
        var result = SelectionResultParser.Parse(raw, Lines(), "translation", "English");
        Assert.Single(result.Items);
        Assert.Equal("Photosynthesis", result.Items[0].Translation);
        Assert.Equal(new PixelRect(10, 90, 260, 24), result.Items[0].SourceBounds);
    }

    [Fact]
    public void FallsBackToPlainTextWhenJsonIsInvalid()
    {
        var result = SelectionResultParser.Parse("Jupiter is the largest planet.", Lines());
        Assert.Single(result.Items);
        Assert.Contains("Jupiter", result.Items[0].Answer);
        Assert.Contains("Jupiter", result.Summary);
    }

    [Fact]
    public void MatchesTextWhenModelOmitsLineIds()
    {
        const string json = """
        {"kind":"answer","items":[{"source":"Explain photosynthesis.","answer":"Plants use light."}]}
        """;
        var result = SelectionResultParser.Parse(json, Lines());
        Assert.Single(result.Items);
        Assert.Equal(new PixelRect(10, 90, 260, 24), result.Items[0].SourceBounds);
    }

    [Fact]
    public void MalformedJsonWithQuotesInTitle_RecoversUserFacingText()
    {
        const string raw = "{\"type\":\"answer\",\"title\":\"关于\"steps\"的说明\",\"summary\":\"选区是一份功能说明。\",\"sections\":[{\"items\":[{\"text\":\"先框选区域。\"}]}]}";
        var result = SelectionResultParser.Parse(raw, Array.Empty<OcrLine>());
        var answer = result.Items[0].Answer;
        Assert.Contains("选区是一份功能说明", answer, StringComparison.Ordinal);
        Assert.Contains("先框选区域", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("\"summary\"", answer, StringComparison.Ordinal);
    }
}

public class HotkeyProfileTests
{
    [Fact]
    public void ParseActionAndOutputMode()
    {
        Assert.Equal(SelectionAction.Translate, HotkeyProfile.ParseAction("translate"));
        Assert.Equal(SelectionAction.Answer, HotkeyProfile.ParseAction("answer"));
        Assert.Equal(SelectionAction.Smart, HotkeyProfile.ParseAction("smart"));
        Assert.Equal(SelectionOutputMode.Compare, HotkeyProfile.ParseOutputMode("compare"));
        Assert.Equal(SelectionOutputMode.Panel, HotkeyProfile.ParseOutputMode("panel"));
        Assert.Equal(SelectionOutputMode.Overlay, HotkeyProfile.ParseOutputMode("unknown"));
    }

    [Fact]
    public void DefaultsContainManualAnswerAndTranslate()
    {
        var profiles = SelectionWorkflowDefaults.CreateProfiles();
        Assert.Contains(profiles, p => p.ParsedAction == SelectionAction.Manual);
        Assert.Contains(profiles, p => p.ParsedAction == SelectionAction.Answer);
        Assert.Contains(profiles, p => p.ParsedAction == SelectionAction.Translate);
        Assert.All(profiles, p => Assert.Equal("default", p.OutputMode));
    }
}

public class StructuredContextTests
{
    private static SelectionSession NewSession()
    {
        var lines = new[]
        {
            new OcrLine("question one", new PixelRect(0, 0, 10, 10), 0.9),
            new OcrLine("question two", new PixelRect(0, 20, 10, 10), 0.9)
        };
        return new SelectionSession(
            Guid.NewGuid(),
            1,
            new PixelRect(0, 0, 100, 100),
            0,
            0,
            null,
            "question one\nquestion two",
            DateTimeOffset.UtcNow,
            lines);
    }

    [Fact]
    public void NumberedSourceUsesStableOneBasedIds()
    {
        var session = NewSession();
        Assert.Equal("1|question one\n2|question two", ContextBuilder.BuildNumberedSource(session));
    }

    [Fact]
    public void StructuredContextKeepsLineNumbers()
    {
        var session = NewSession();
        var built = ContextBuilder.BuildStructured("sys", session, "answer", 8000, 6);
        Assert.False(built.TooLarge);
        Assert.Contains(built.Messages, m => m.Text.Contains("1|question one", StringComparison.Ordinal));
    }

    [Fact]
    public void SettingResultExposesItemsForThePanel()
    {
        var session = NewSession();
        var result = SelectionResult.FromPlainText("answer", session.OcrLines);
        session.SetResult(result, DateTimeOffset.UtcNow);
        Assert.NotNull(session.Result);
        Assert.Equal("answer", session.Result!.Items[0].Answer);
    }

    [Fact]
    public void SettingParsedResultReplacesRawProtocolText()
    {
        var session = NewSession();
        session.BeginAnswer("question", DateTimeOffset.UtcNow);
        session.AppendDelta("{\"kind\":\"answer\",\"items\":[{\"answer\":\"干净答案\"}]}", DateTimeOffset.UtcNow);
        var result = SelectionResultParser.Parse(
            "{\"kind\":\"answer\",\"summary\":\"干净答案\",\"items\":[{\"id\":\"a1\",\"sourceLineIds\":[1],\"answer\":\"干净答案\"}]}",
            session.OcrLines);
        session.SetResult(result, DateTimeOffset.UtcNow);
        Assert.Equal("干净答案", session.CurrentAnswer);
        Assert.DoesNotContain("kind", session.CurrentAnswer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CorrectionIsUsedForTheNextContext()
    {
        var session = NewSession();
        Assert.True(session.ApplyCorrection("修正后的第一行\n修正后的第二行", DateTimeOffset.UtcNow));
        Assert.Equal(
            "1|修正后的第一行\n2|修正后的第二行",
            ContextBuilder.BuildNumberedSource(session));
    }
}
