using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Tests;

/// <summary>
/// The ways crafted Markdown got script into the page of other Markdown editors (MarkText, Typora, Zettlr, Joplin:
/// raw HTML, a code block's language, formulas, footnote labels, link titles, entities) do not get it into the exported
/// or printed page: every piece of the text is written encoded.
/// </summary>
public class HtmlInjectionTests
{
    public static TheoryData<string> Payloads => new()
    {
        "<script>alert(1)</script>",
        "<img src=x onerror=alert(1)>",
        "<svg onload=alert(1)>",
        "<iframe src=\"javascript:alert(1)\"></iframe>",
        "# Heading <script>alert(1)</script>",
        "```\"><script>alert(1)</script>\nx\n```",
        "```js onmouseover=alert(1)\nx\n```",
        "`<script>alert(1)</script>`",
        "$<img src=x onerror=alert(1)>$",
        "$$\\text{<script>alert(1)</script>}$$",
        "$$\\mathrm{\"><svg onload=alert(1)>}$$",
        "a[^\"><script>alert(1)</script>]\n\n[^\"><script>alert(1)</script>]: note",
        "[a](https://ok.example \"x\\\"><script>alert(1)</script>\")",
        "[a](https://ok.example\" onmouseover=\"alert(1))",
        "![a\" onerror=\"alert(1)](ok.png)",
        "<javascript:alert(1)>",
        "&lt;script&gt;alert(1)&lt;/script&gt; &#60;script&#62;alert(1)&#60;/script&#62;",
        "| <script>alert(1)</script> | b |\n|---|---|\n| <img src=x onerror=alert(1)> | d |",
        "- [ ] <script>alert(1)</script>",
        "> <style>body{background:url(//attacker/x)}</style>",
        "<a href=\"javascript:alert(1)\">x</a> <a href=\"ms-msdt:/id x\">y</a>",
        "H~<script>~O x^<img src=x onerror=alert(1)>^",
    };

    /// <summary>A tag's attributes outside their quoted values (an encoded quote, &amp;quot;, does not end a value).</summary>
    private static readonly Regex Tag = new("<[a-zA-Z][^>]*>");
    private static readonly Regex QuotedValue = new("\"[^\"]*\"");
    private static readonly Regex EventAttribute = new(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase);
    private static readonly Regex ScriptAddress = new(@"(href|src)=""\s*(javascript|vbscript|ms-msdt):", RegexOptions.IgnoreCase);

    [Theory]
    [MemberData(nameof(Payloads))]
    public void NoPieceOfTheText_BecomesMarkupOfThePage(string markdown)
    {
        foreach (string page in new[] { MarkdownHtml.Page("t", MarkdownHtml.Body(markdown)), MarkdownHtml.Page("<script>", MarkdownHtml.Body(markdown), print: true) })
        {
            string html = page.Replace(MarkdownHtml.PrintScript, "");
            foreach (var tag in new[] { "<script", "<img src=x", "<svg", "<iframe", "<style>body", "<a href=\"javascript" })
                Assert.DoesNotContain(tag, html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(ScriptAddress, html);
            foreach (Match tag in Tag.Matches(html))
                Assert.DoesNotMatch(EventAttribute, QuotedValue.Replace(tag.Value, "\"\""));
        }
    }
}
