using EelDitor.Markdown;

namespace EelDitor.Markdown.Tests;

/// <summary>Scenarios from other Markdown editors' bug reports that applied here too (docs/CODE_REVIEW.md, 26–29).</summary>
public class OtherEditorsScenarioTests
{
    [Fact]
    public void FrontMatter_IsExportedAsWritten_NotAsRulesAndAParagraph()
    {
        // The editor shows it as data; the export made "<hr><p>title: x</p><hr>" of it.
        string html = MarkdownHtml.Body("---\ntitle: Hello & bye\ntags: [a]\n---\n\n# Heading");
        Assert.Equal("<pre class=\"front-matter\"><code>---\ntitle: Hello &amp; bye\ntags: [a]\n---\n</code></pre>\n<h1 id=\"heading\">Heading</h1>\n", html);
        Assert.DoesNotContain("<hr>", html);
    }

    [Fact]
    public void ARuleAtTheStart_WithoutAClosingLine_IsStillARule()
    {
        Assert.StartsWith("<hr>", MarkdownHtml.Body("---\n\ntext"));
    }

    [Fact]
    public void TheSecondParagraphOfAListItem_IsAParagraphOfItsOwn()
    {
        // It was joined to the item's first line ("item second paragraph" in a browser).
        string html = MarkdownHtml.Body("- item\n\n  second paragraph\n- next");
        Assert.Contains("<li><p>item</p>\n<p>second paragraph</p>\n</li>", html);
        Assert.Contains("<li>next</li>", html);
    }

    [Fact]
    public void ALineRightUnderAnItem_StaysInItsParagraph()
    {
        Assert.Contains("<li>item\nmore</li>", MarkdownHtml.Body("- item\n  more"));
    }

    [Theory]
    [InlineData("![alt](my image.png) t", "my image.png")]          // Typora, Obsidian: it was cut to "my"
    [InlineData("![alt](<my image.png>) t", "my image.png")]
    [InlineData("![alt](a.png \"Title\") t", "a.png")]
    [InlineData("![alt](my image.png 'Title') t", "my image.png")]
    [InlineData("![](my image.png) t", "my image.png")]
    public void AnImagePath_WithASpace_IsReadWhole(string line, string path)
    {
        var r = MarkdownDocument.Parse(line).GetLine(0);
        Assert.Equal(path, Assert.Single(r.Images).Path);
    }

    [Theory]
    [InlineData("[l](a b.md) t", "a b.md")]
    [InlineData("[l](notes.md \"The notes\") t", "notes.md")]       // the title was part of the address
    [InlineData("[l](http://x.org/a_(b)) t", "http://x.org/a_(b)")]
    [InlineData("[l](say \"hi\".md) t", "say \"hi\".md")]           // quotes not after a space: part of the path
    public void ALinksAddress_LeavesOutItsTitle(string line, string url)
    {
        var r = MarkdownDocument.Parse(line).GetLine(0);
        Assert.Equal(url, r.Styles.Single(s => s.Style.HasFlag(MdStyle.Link)).Url);
    }

    [Fact]
    public void AnImageWithASpace_IsExportedWithItsWholePath()
    {
        Assert.Contains("<img src=\"my image.png\" alt=\"alt\">", MarkdownHtml.Body("![alt](my image.png)"));
    }

    [Fact]
    public void AnEscapedPipe_InCodeInATableCell_IsShownWithoutItsBackslash()
    {
        // GFM (spec example 200): cells are split first, then \| is a pipe, also inside code.
        const string text = "| a | b |\n|---|---|\n| `x \\| y` | z \\| w |";
        var doc = MarkdownDocument.Parse(text);
        string row = text.Split('\n')[2];
        Assert.Equal("| x | y | z | w |", InlineStyleEdit.Visible(row, doc.GetLine(2)).Text);
        Assert.Contains("<td><code>x | y</code></td><td>z | w</td>", MarkdownHtml.Body(text));
    }

    [Fact]
    public void ABackslashBeforeAPipe_InCodeOutsideATable_IsKept()
    {
        Assert.Contains("<code>x \\| y</code>", MarkdownHtml.Body("`x \\| y`"));
    }

    [Theory]
    [InlineData("Zażółć gęślą jaźń", "zażółć-gęślą-jaźń")]
    [InlineData("Hello, World!", "hello-world")]
    [InlineData("C# & .NET 10", "c--net-10")]
    [InlineData("snake_case and kebab-case", "snake_case-and-kebab-case")]
    [InlineData("🚀 Start", "-start")]
    [InlineData("Привет мир", "привет-мир")]
    public void AHeadingsSlug_IsGitHubs(string text, string slug) => Assert.Equal(slug, HeadingAnchors.Slug(text));

    [Fact]
    public void Headings_GetGitHubsAnchors_InTheExport()
    {
        // A table of contents led nowhere: exported headings had no id (docs/CODE_REVIEW.md, 30).
        // ó is written &#243; in an attribute (WebUtility), in the link's address as well: compared decoded.
        string html = System.Net.WebUtility.HtmlDecode(MarkdownHtml.Body("[Do](#zażółć)\n\n# Zażółć\n\n## Use `npm` and [links](x.md)\n\n# Zażółć\n\nSetext *one*\n---\n\n# !!!"));
        Assert.Contains("<h1 id=\"zażółć\">", html);
        Assert.Contains("<h2 id=\"use-npm-and-links\">", html);
        Assert.Contains("<h1 id=\"zażółć-1\">", html);   // repeated: numbered as on GitHub
        Assert.Contains("<h2 id=\"setext-one\">", html);
        Assert.Contains("<h1>!!!</h1>", html);           // nothing to name it by
    }

    [Theory]
    [InlineData("#second-part", 4)]
    [InlineData("second-part", 4)]
    [InlineData("#Second-Part", 4)]                      // written as the heading is
    [InlineData("#za%C5%BC%C3%B3%C5%82%C4%87", 2)]       // percent-encoded
    [InlineData("#missing", null)]
    public void AnAnchor_NamesItsHeadingsLine(string anchor, int? line)
    {
        const string text = "[a](#second-part)\n\n# Zażółć\n\n# Second part\n";
        var source = new StringLineSource(text);
        Assert.Equal(line, HeadingAnchors.LineOf(source, MarkdownDocument.Parse(source), anchor));
    }

    [Fact]
    public void RenumberingPastNine_MovesTheItemsNestedLines_ToStayNested()
    {
        // "9. i" became "10. i" but "   - nested" stayed at column 3: GitHub no longer nests it (docs/CODE_REVIEW.md, 32).
        var lines = new[] { "1. a", "2. b", "3. c", "4. d", "5. e", "6. f", "7. g", "8. h", "9. i", "   - nested", "   more", "lazy", "", "after" };
        var change = ListEdit.SplitItem(lines, 0, 4)!;
        Assert.Contains((9, "10. i"), change.Renumbered);
        Assert.Contains((10, "    - nested"), change.Renumbered);
        Assert.Contains((11, "    more"), change.Renumbered);
        Assert.DoesNotContain(change.Renumbered, c => c.Line == 12); // a lazy line has no indentation to keep
    }

    [Fact]
    public void InsertingAnItem_MovesTheNestedLinesOfItemsThatGrow()
    {
        var lines = new[] { "8. a", "9. b", "   - nested" };
        var change = ListEdit.InsertItem(lines, 0, after: true)!;
        Assert.Contains((2, "10. b"), change.Renumbered);
        Assert.Contains((3, "    - nested"), change.Renumbered);
    }

    [Fact]
    public void RenumberingDownFromTen_MovesTheNestedLinesBack()
    {
        var lines = new[] { "10. a", "    - nested", "11. b", "\t- with a tab" };
        var changes = ListEdit.RenumberList(lines, 0)!;
        Assert.Equal([(0, "1. a"), (1, "   - nested"), (2, "2. b")], changes); // a tab stays as it is
    }
}
