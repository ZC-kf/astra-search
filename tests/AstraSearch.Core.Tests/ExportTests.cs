// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Export;
using AstraSearch.Core.Model;
using AstraSearch.Core.Session;

namespace AstraSearch.Core.Tests;

public class ExportTests
{
    [Fact]
    public void BuildsFullOriginalAndAnswer()
    {
        var session = new SelectionSession(
            Guid.NewGuid(),
            1,
            PixelRect.FromEdges(0, 0, 100, 50),
            0,
            0,
            "probe",
            "原文第一行\n原文第二行",
            DateTimeOffset.UtcNow);
        session.SetResult(new AstraSearch.Core.Experience.SelectionResult(
            "answer",
            "说明",
            [new AstraSearch.Core.Experience.SelectionResultItem(
                "a1", [1], null, "原文第一行", "", "答案内容", "", null)],
            "答案内容"), DateTimeOffset.UtcNow);

        Assert.Equal("原文第一行\n原文第二行", SelectionExportContent.Build(session, SelectionExportContentKind.Original));
        Assert.Equal("答案内容", SelectionExportContent.Build(session, SelectionExportContentKind.Answer));
        var full = SelectionExportContent.Build(session, SelectionExportContentKind.Full);
        Assert.Contains("原文", full);
        Assert.Contains("答案内容", full);
        Assert.Contains("原文第二行", full);
    }

    [Fact]
    public void IncludesPreviousTranslationAndCurrentAnswer()
    {
        var session = new SelectionSession(
            Guid.NewGuid(), 1, PixelRect.FromEdges(0, 0, 100, 50), 0, 0, null,
            "hello", DateTimeOffset.UtcNow);
        session.SetResult(new AstraSearch.Core.Experience.SelectionResult(
            "translate", "译文",
            [new AstraSearch.Core.Experience.SelectionResultItem("a1", [], null, "hello", "", "", "你好", null)],
            "你好"), DateTimeOffset.UtcNow);
        session.BeginAnswer(null, DateTimeOffset.UtcNow, preservePrevious: true);
        session.SetResult(new AstraSearch.Core.Experience.SelectionResult(
            "answer", "回答",
            [new AstraSearch.Core.Experience.SelectionResultItem("a2", [], null, "", "", "答案二", "", null)],
            "答案二"), DateTimeOffset.UtcNow);

        var answer = SelectionExportContent.Build(session, SelectionExportContentKind.Answer);
        Assert.Contains("你好", answer);
        Assert.Contains("答案二", answer);
    }
}
