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
using AstraSearch.Core.Research;

namespace AstraSearch.Core.Tests;

public sealed class ResearchTests
{
    [Theory]
    [InlineData("什么是量子纠缠？", true)]
    [InlineData("已知函数 f(x)=x^2，求 f(3) 的值。", true)]
    [InlineData("选择题：下列哪项正确（ ）", true)]
    [InlineData("How does HTTPS work?", true)]
    [InlineData("DeepSeek 是一家做什么的公司？", true)]
    [InlineData("HTTP 404 是客户端错误。", false)]
    [InlineData("量子纠缠是一种物理现象。", false)]
    [InlineData("请介绍这段内容。", false)]
    public void QuestionDetectorDistinguishesStatementsFromQuestions(string text, bool expected)
    {
        Assert.Equal(expected, QuestionDetector.ContainsQuestion(text));
    }

    [Theory]
    [InlineData("量子纠缠是一种物理现象。", false, true)]
    [InlineData("为什么量子纠缠会让人感到神秘？", false, false)]
    [InlineData("HTTP 404 是客户端错误。", false, true)]
    [InlineData("已知 f(x)=x^2，求 f(3)。", false, false)]
    [InlineData("", true, true)]
    [InlineData("", false, false)]
    public void QuestionDetectorChoosesSearchOnlyForNonQuestionsOrImages(string text, bool hasImage, bool expected)
    {
        Assert.Equal(expected, QuestionDetector.ShouldSearch(text, hasImage));
    }

    [Fact]
    public void BingParserExtractsOrganicResults()
    {
        const string html = """
            <ol id="b_results">
              <li class="b_algo"><h2><a href="https://example.com/one">First &amp; result</a></h2>
                <div class="b_caption"><p>First snippet <strong>with</strong> markup.</p></div></li>
              <li class="b_algo"><h2><a href="https://example.com/two">Second result</a></h2>
                <p>Second snippet.</p></li>
            </ol>
            """;

        var results = BingSearchParser.Parse(html);

        Assert.Equal(2, results.Count);
        Assert.Equal("First & result", results[0].Title);
        Assert.Equal("https://example.com/one", results[0].Url);
        Assert.Contains("First snippet with markup", results[0].Snippet);
        Assert.Equal("Second snippet.", results[1].Snippet);
    }

    [Fact]
    public void SearchQueryBuilderStripsMarkersAndCapsLength()
    {
        var query = SearchQueryBuilder.FromSelection("  3. 量子纠缠是一种物理现象，描述两个粒子之间的关联。 ");
        Assert.Equal("量子纠缠是一种物理现象，描述两个粒子之间的关联。", query);
        Assert.True(query.Length <= 180);
        Assert.Equal("量子纠缠 是什么", SearchQueryBuilder.WithLookupIntent("量子纠缠"));
        Assert.Equal("量子纠缠是什么", SearchQueryBuilder.WithLookupIntent("量子纠缠是什么"));
    }

    [Fact]
    public void SearchQuerySanitizerRemovesCredentialsAndContactData()
    {
        var query = SearchQueryBuilder.Sanitize(
            "联系 a@b.com 或 13812345678；api_key=sk-abcdefghijklmnop 和 Bearer abcdefghijklmnop");

        Assert.DoesNotContain("a@b.com", query);
        Assert.DoesNotContain("13812345678", query);
        Assert.DoesNotContain("sk-abcdefghijklmnop", query);
        Assert.Contains("[邮箱已隐去]", query);
        Assert.Contains("[号码已隐去]", query);
        Assert.Contains("[凭据已隐去]", query);
        Assert.Equal("量子纠缠 是什么", SearchQueryBuilder.Sanitize("量子纠缠 是什么"));
    }

    [Fact]
    public void SearchQueryPlannerResponseKeepsQueriesAndDropsFormatting()
    {
        const string raw = """
            1. 量子纠缠
            2. 3D 打印
            3. 量子纠缠
            检索词：量子力学是什么？
            """;

        var queries = SearchQueryBuilder.ParseModelResponse(raw);

        Assert.Equal(["量子纠缠", "3D 打印"], queries);
        Assert.Empty(SearchQueryBuilder.ParseModelResponse("   "));
        Assert.Single(SearchQueryBuilder.ParseModelResponse("```\n量子纠缠\n```"));
    }

    [Fact]
    public void FormatterKeepsSourceLinksAndNumbers()
    {
        var search = new WebSearchResult("Example", "https://example.com", "A short snippet.");
        var research = new WebResearch(
            "example",
            [search],
            [new WebResearchSource(search, "Readable page text.")]);
        var prompt = SearchResearchFormatter.BuildPrompt(research);
        Assert.Contains("[S1] Example", prompt);
        Assert.Contains("https://example.com", prompt);
        Assert.Contains("Readable page text.", prompt);

        var result = new SelectionResult("answer", "answer", [
            new SelectionResultItem("a1", [], null, "", "", "Short answer", "", null)
        ], "raw");
        var withSources = SearchResearchFormatter.AttachSources(result, research);
        Assert.Equal("search", withSources.Kind);
        Assert.Contains("参考来源", withSources.Items[0].Answer);
        Assert.Contains("https://example.com", withSources.Items[0].Answer);

        var multi = new SelectionResult("answer", "answer", [
            new SelectionResultItem("a1", [], null, "", "", "First section", "", null),
            new SelectionResultItem("a2", [], null, "", "", "Second section", "", null)
        ], "raw");
        var multiWithSources = SearchResearchFormatter.AttachSources(multi, research);
        Assert.DoesNotContain("参考来源", multiWithSources.Items[0].Answer);
        Assert.Contains("参考来源", multiWithSources.Items[1].Answer);
        Assert.Contains("https://example.com", multiWithSources.Items[1].Answer);
    }
}
