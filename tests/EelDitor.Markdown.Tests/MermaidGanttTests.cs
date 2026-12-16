using EelDitor.Markdown;
using EelDitor.Markdown.Mermaid;
using Xunit;

namespace EelDitor.Markdown.Tests;

[Collection(MermaidTiming.Name)]
public class MermaidGanttTests
{
    private static GanttChart Parse(string text) => GanttChart.Parse(text.Replace("\r\n", "\n").Split('\n'));

    private static DateTime D(int y, int m, int d, int h = 0) => new(y, m, d, h, 0, 0);

    private const string Example = """
        gantt
            title A Gantt Diagram
            dateFormat YYYY-MM-DD
            section Section
                A task          :a1, 2014-01-01, 30d
                Another task    :after a1, 20d
            section Another
                Task in Another :2014-01-12, 12d
                another task    :24d
        """;

    [Fact]
    public void MermaidsOwnExample_IsScheduledAsMermaidDoes()
    {
        var chart = Parse(Example);
        Assert.Empty(chart.Problems);
        Assert.Equal("A Gantt Diagram", chart.Title);
        Assert.Equal(["Section", "Another"], chart.Sections);
        Assert.Collection(chart.Tasks,
            t => { Assert.Equal(("A task", "a1", 0), (t.Name, t.Id, t.Section)); Assert.Equal((D(2014, 1, 1), D(2014, 1, 31)), (t.Start, t.End)); },
            t => Assert.Equal((D(2014, 1, 31), D(2014, 2, 20)), (t.Start, t.End)),
            t => { Assert.Equal(1, t.Section); Assert.Equal((D(2014, 1, 12), D(2014, 1, 24)), (t.Start, t.End)); },
            // Only a duration: it starts where the task written before it ends.
            t => Assert.Equal((D(2014, 1, 24), D(2014, 2, 17)), (t.Start, t.End)));
        Assert.Equal([0, 1, 2, 3], chart.Tasks.Select(t => t.Row));
    }

    [Fact]
    public void Tags_IdsAndEndDates()
    {
        var chart = Parse("""
            gantt
            dateFormat YYYY-MM-DD
            Completed :done, des1, 2014-01-06, 2014-01-08
            Active :active, des2, 2014-01-09, 3d
            Future :des3, after des2, 5d
            Critical :crit, done, 2014-01-06, 24h
            Release :milestone, m1, 2014-01-20, 0d
            """);
        Assert.Empty(chart.Problems);
        Assert.Equal(GanttTags.Done, chart.Tasks[0].Tags);
        Assert.Equal((D(2014, 1, 6), D(2014, 1, 8)), (chart.Tasks[0].Start, chart.Tasks[0].End));
        Assert.Equal(GanttTags.Active, chart.Tasks[1].Tags);
        Assert.Equal((D(2014, 1, 12), D(2014, 1, 17)), (chart.Tasks[2].Start, chart.Tasks[2].End));
        Assert.Equal(GanttTags.Crit | GanttTags.Done, chart.Tasks[3].Tags);
        Assert.Equal(D(2014, 1, 7), chart.Tasks[3].End);
        Assert.Equal(GanttTags.Milestone, chart.Tasks[4].Tags);
        Assert.Equal(chart.Tasks[4].Start, chart.Tasks[4].End);
    }

    [Fact]
    public void After_SeveralTasks_StartsAtTheLatestEnd_AndUntil_EndsAtTheEarliestStart()
    {
        var chart = Parse("""
            gantt
            A :a, 2024-03-01, 2d
            B :b, 2024-03-01, 5d
            C :c, after a b, until d
            D :d, 2024-03-10, 1d
            """);
        Assert.Empty(chart.Problems);
        Assert.Equal((D(2024, 3, 6), D(2024, 3, 10)), (chart.Tasks[2].Start, chart.Tasks[2].End));
    }

    [Fact]
    public void ATaskCanFollowOneWrittenAfterIt()
    {
        var chart = Parse("""
            gantt
            Second :s, after f, 2d
            First :f, 2024-01-01, 3d
            """);
        Assert.Empty(chart.Problems);
        Assert.Equal(["Second", "First"], chart.Tasks.Select(t => t.Name));
        Assert.Equal(D(2024, 1, 4), chart.Tasks[0].Start);
    }

    [Fact]
    public void Excludes_ExtendTasksOverWeekends_AndTheNextTaskStartsOnMonday()
    {
        // 2024-01-05 is a Friday.
        var chart = Parse("""
            gantt
            excludes weekends
            Friday :f, 2024-01-05, 1d
            Next :after f, 1d
            Three days :2024-01-04, 3d
            """);
        Assert.Empty(chart.Problems);
        Assert.Equal((D(2024, 1, 5), D(2024, 1, 6), D(2024, 1, 8)), (chart.Tasks[0].Start, chart.Tasks[0].End, chart.Tasks[0].Next));
        Assert.Equal((D(2024, 1, 8), D(2024, 1, 9)), (chart.Tasks[1].Start, chart.Tasks[1].End));
        // Thursday, Friday and Monday.
        Assert.Equal(D(2024, 1, 9), chart.Tasks[2].End);
        Assert.True(chart.IsExcluded(D(2024, 1, 6)));
        Assert.False(chart.IsExcluded(D(2024, 1, 8)));
    }

    [Fact]
    public void Excludes_DatesAndDays_IncludesWin_AndWeekendFriday()
    {
        var chart = Parse("""
            gantt
            excludes 2024-01-03, monday
            includes 2024-01-08
            weekend friday
            A :2024-01-01, 1d
            """);
        Assert.Empty(chart.Problems);
        Assert.True(chart.IsExcluded(D(2024, 1, 3)));
        Assert.True(chart.IsExcluded(D(2024, 1, 15)));
        Assert.False(chart.IsExcluded(D(2024, 1, 8)));
        Assert.False(chart.IsExcluded(D(2024, 1, 5))); // a Friday: "weekend" alone does not exclude it
    }

    [Fact]
    public void Weekday_TakesOneDayName_NotANumberOrAList()
    {
        Assert.Equal(DayOfWeek.Monday, Parse("gantt\nweekday monday\nA :2024-01-01, 1d").WeekStart);
        foreach (var value in new[] { "1", "monday,tuesday", "someday" })
        {
            var chart = Parse($"gantt\nweekday {value}\nA :2024-01-01, 1d");
            Assert.Equal(DayOfWeek.Sunday, chart.WeekStart);
            Assert.Equal(DiagramProblemKind.BadValue, Assert.Single(chart.Problems).Kind);
        }
    }

    [Fact]
    public void AnEndDateIsNotExtended_ByExcludedDays()
    {
        var chart = Parse("gantt\nexcludes weekends\nA :2024-01-05, 2024-01-09");
        Assert.Equal(D(2024, 1, 9), chart.Tasks[0].End);
    }

    [Fact]
    public void InclusiveEndDates_CountTheEndDay()
    {
        var chart = Parse("gantt\ninclusiveEndDates\nA :2024-01-01, 2024-01-03");
        Assert.Equal(D(2024, 1, 4), chart.Tasks[0].End);
    }

    [Fact]
    public void DateFormats_OfDayJs()
    {
        Assert.Equal(D(2024, 3, 7, 14), DayJs.Parse("07.03.2024 14:00", "DD.MM.YYYY HH:mm"));
        Assert.Equal(D(2024, 3, 7), DayJs.Parse("7/3/24", "D/M/YY"));
        Assert.Equal(D(2024, 3, 7, 14), DayJs.Parse("Mar 7 2024 2 PM", "MMM D YYYY h A"));
        Assert.Equal(D(2024, 3, 7), DayJs.Parse("2024 week 03-07", "YYYY [week] MM-DD"));
        Assert.Null(DayJs.Parse("2024-13-01", "YYYY-MM-DD"));
        Assert.Null(DayJs.Parse("2024-02-30", "YYYY-MM-DD"));
        Assert.Null(DayJs.Parse("2024-1-01", "YYYY-MM-DD")); // strict: MM takes two digits
        Assert.Equal(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(86400).ToLocalTime(), DayJs.Parse("86400", "X"));
    }

    [Fact]
    public void ADateFormatWithTimes_AndDurationsInHoursAndMinutes()
    {
        var chart = Parse("""
            gantt
            dateFormat HH:mm
            axisFormat %H:%M
            Prepare :p, 09:00, 90m
            Talk :after p, 1h
            """);
        Assert.Empty(chart.Problems);
        Assert.Equal(new TimeSpan(10, 30, 0), chart.Tasks[1].Start.TimeOfDay);
        Assert.Equal(new TimeSpan(11, 30, 0), chart.Tasks[1].End.TimeOfDay);
    }

    [Fact]
    public void AxisFormat_IsStrfTime()
    {
        var date = new DateTime(2024, 3, 7, 14, 5, 9);
        Assert.Equal("2024-03-07", StrfTime.Format(date, "%Y-%m-%d"));
        Assert.Equal("Mar 7, Thu", StrfTime.Format(date, "%b %-d, %a"));
        Assert.Equal("02:05 PM", StrfTime.Format(date, "%I:%M %p"));
        Assert.Equal("w10 100%", StrfTime.Format(date, "w%V 100%%"));
        Assert.Equal("10", StrfTime.Format(date, "%W")); // 2024 starts on a Monday
    }

    [Fact]
    public void Problems_NameTheirLines_AndTheRestIsStillDrawn()
    {
        var chart = GanttChart.Parse("""
            gantt
            dateFormat YYYY-MM-DD
            Good :g, 2024-01-01, 2d
            Bad date :2024-31-01, 2d
            Bad duration :after g, soon
            Unknown :after nothing, 1d
            this line means nothing
            First of nothing :1d
            """.Split('\n'), firstLine: 10);
        Assert.Equal(["Good"], chart.Tasks.Select(t => t.Name));
        Assert.Equal(
            [(13, DiagramProblemKind.BadDate), (14, DiagramProblemKind.BadDuration), (15, DiagramProblemKind.UnknownTask), (16, DiagramProblemKind.UnknownStatement)],
            chart.Problems.Select(p => (p.Line, p.Kind)));
    }

    [Fact]
    public void TheFirstTaskWithoutAStart_IsAProblem()
    {
        var chart = Parse("gantt\nA :3d");
        Assert.Empty(chart.Tasks);
        Assert.Equal(DiagramProblemKind.NoStart, Assert.Single(chart.Problems).Kind);
    }

    [Fact]
    public void TasksWaitingForEachOther_AreReported()
    {
        var chart = Parse("gantt\nA :a, after b, 1d\nB :b, after a, 1d");
        Assert.Empty(chart.Tasks);
        Assert.All(chart.Problems, p => Assert.Equal(DiagramProblemKind.Circular, p.Kind));
        Assert.Equal(2, chart.Problems.Count);
    }

    [Fact]
    public void CompactMode_PutsTasksThatDoNotOverlapInOneRow()
    {
        var chart = Parse("""
            gantt
            displayMode compact
            section S
            A :2024-01-01, 2d
            B :2024-01-03, 2d
            C :2024-01-02, 2d
            """);
        Assert.Equal([0, 0, 1], chart.Tasks.Select(t => t.Row));
        Assert.Equal(2, chart.RowCount);
    }

    [Fact]
    public void ATaskNamedLikeASetting_IsATask()
    {
        var chart = Parse("gantt\ntitle : 2024-01-01, 1d\nsection : 1d");
        Assert.Null(chart.Title);
        Assert.Equal(["title", "section"], chart.Tasks.Select(t => t.Name));
    }

    [Fact]
    public void CommentsAndClickLines_AreIgnored()
    {
        var chart = Parse("gantt\n%% a comment\nA :a, 2024-01-01, 1d\nclick a href \"https://example.com\"\nclick a call alert()");
        Assert.Empty(chart.Problems);
        Assert.Single(chart.Tasks);
    }

    [Fact]
    public void HostileNumbers_DoNotBreakTheChart()
    {
        var chart = Parse("""
            gantt
            tickInterval 1millisecond
            excludes weekends
            A :2024-01-01, 99999999999d
            B :2024-01-01, 9999y
            C :2024-01-01, 1000000d
            """);
        Assert.Equal(DiagramProblemKind.BadDuration, chart.Problems[0].Kind);
        string? svg = GanttSvg.Render(chart, null);
        Assert.NotNull(svg);
        Assert.True(svg!.Length < 200_000, svg.Length.ToString());
    }

    [Fact]
    public void ALongChainWrittenBackwards_IsScheduledQuickly()
    {
        // Each task follows the one written after it: every pass of the scheduler can place only one more.
        int n = GanttChart.MaxTasks;
        var text = "gantt\n" + string.Concat(Enumerable.Range(0, n - 1).Select(i => $"T{i} :t{i}, after t{i + 1}, 1d\n")) + $"Last :t{n - 1}, 2024-01-01, 1d\n";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var chart = Parse(text);
        string? svg = GanttSvg.Render(chart, null);
        Assert.True(clock.Elapsed.TotalSeconds < 3, clock.Elapsed.ToString());
        Assert.Empty(chart.Problems);
        Assert.Equal(new DateTime(2024, 1, 1).AddDays(n - 1), chart.Tasks[0].Start);
        Assert.NotNull(svg);
    }

    [Fact]
    public void TooManyTasks_AreCut()
    {
        var text = "gantt\n" + string.Concat(Enumerable.Range(0, GanttChart.MaxTasks + 50).Select(i => $"T{i} :2024-01-01, 1d\n"));
        var chart = Parse(text);
        Assert.Equal(GanttChart.MaxTasks, chart.Tasks.Count);
        Assert.Contains(chart.Problems, p => p.Kind == DiagramProblemKind.TooManyTasks);
    }

    // ------------------------------------------------------------------ SVG and HTML

    [Fact]
    public void Svg_HasABarPerTask_SectionNames_DatesAndToday()
    {
        string svg = GanttSvg.Render(Parse(Example), today: D(2014, 2, 1))!;
        Assert.StartsWith("<svg", svg);
        Assert.Equal(4, CountOf(svg, "<rect class=\"task"));
        Assert.Contains(">Section</text>", svg);
        Assert.Contains(">A Gantt Diagram</text>", svg);
        Assert.Contains(">A task</text>", svg);
        Assert.Contains(">2014-01-", svg); // axis labels in the default axisFormat
        Assert.Contains("class=\"today\"", svg);
        // Numbers with a point, whatever the culture.
        Assert.DoesNotMatch(@"x=""\d+,\d", svg);
    }

    [Fact]
    public void Svg_TodayOutsideTheChart_OrTurnedOff_HasNoLine()
    {
        Assert.DoesNotContain("class=\"today\"", GanttSvg.Render(Parse(Example), today: D(2030, 1, 1))!);
        Assert.DoesNotContain("class=\"today\"", GanttSvg.Render(Parse(Example.Replace("dateFormat", "todayMarker off\n    dateFormat")), today: D(2014, 2, 1))!);
    }

    [Fact]
    public void Svg_MilestonesAreDiamonds_AndClassesSayWhatATaskIs()
    {
        string svg = GanttSvg.Render(Parse("gantt\nA :done, crit, a, 2024-01-01, 3d\nRelease :milestone, after a, 0d"), null)!;
        Assert.Contains("<rect class=\"task done crit\"", svg);
        Assert.Contains("<polygon class=\"task milestone\"", svg);
    }

    [Fact]
    public void Svg_EscapesNames()
    {
        string svg = GanttSvg.Render(Parse("gantt\nsection <b>x</b>\n<script>alert(1)</script> & co :2024-01-01, 1d"), null)!;
        Assert.DoesNotContain("<script>", svg);
        Assert.DoesNotContain("<b>", svg);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; co", svg);
    }

    [Fact]
    public void Svg_AxisDatesDoNotRunIntoEachOther()
    {
        var chart = Parse("gantt\ntickInterval 1day\nA :2024-01-01, 365d");
        string svg = GanttSvg.Render(chart, null)!;
        Assert.True(CountOf(svg, "class=\"axis\"") < 20);
        Assert.True(CountOf(svg, "class=\"grid\"") > 300);
    }

    [Fact]
    public void Export_DrawsAGanttFence_AsSvg()
    {
        string html = MarkdownHtml.Body("# Plan\n\n```mermaid\n" + Example + "\n```\n\nAfter.");
        Assert.Contains("<div class=\"mermaid\">", html);
        Assert.Contains("<svg", html);
        Assert.DoesNotContain("language-mermaid", html);
        Assert.Contains("<p>After.</p>", html);
    }

    [Fact]
    public void Export_TypesNotDrawn_StayCode_WithANote()
    {
        string html = MarkdownHtml.Body("```mermaid\nzenuml\n  A.b()\n```");
        Assert.Contains("<code class=\"language-mermaid\">zenuml\n  A.b()\n</code>", html);
        Assert.Contains("class=\"diagram-problem\"", html);
        Assert.Contains("zenuml", html);
    }

    [Fact]
    public void Export_ProblemsNameDocumentLines_InTheUsersLanguage()
    {
        string markdown = "Intro\n\n```mermaid\ngantt\nA :a, 2024-01-01, 1d\nB :after zz, 1d\n```";
        string html = MarkdownHtml.Body(markdown, describeProblem: p => $"wiersz {p.Line}: {p.Kind} {p.Argument}");
        Assert.Contains("<p class=\"diagram-problem\">wiersz 6: UnknownTask zz</p>", html);
        Assert.Contains("<svg", html);
    }

    [Fact]
    public void Preview_TheDiagramCarriesItsSourceLine_ButItsPartsDoNot()
    {
        string html = MarkdownHtml.Body("Intro\n\n```mermaid\nflowchart\n```", trackSourceLines: true);
        Assert.Contains("<div class=\"mermaid\" data-source-line=\"3\">", html);
        // The code shown for it has no line of its own: a change in it must draw the diagram again, not patch the text.
        Assert.Contains("<pre><code class=\"language-mermaid\">", html);
    }

    [Fact]
    public void FrontMatterTitle_IsTheChartsTitle()
    {
        string html = MarkdownHtml.Body("```mermaid\n---\ntitle: Release plan\n---\ngantt\nA :2024-01-01, 1d\n```");
        Assert.Contains(">Release plan</text>", html);
    }

    [Fact]
    public void AFenceInAList_IsDrawnToo()
    {
        string html = MarkdownHtml.Body("- Plan:\n\n  ```mermaid\n  gantt\n  A :2024-01-01, 1d\n  ```\n");
        Assert.Contains("<svg", html);
    }

    private static int CountOf(string text, string part)
    {
        int n = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
