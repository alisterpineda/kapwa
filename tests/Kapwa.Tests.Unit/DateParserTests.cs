using System.Text.Json;

using Kapwa.Core.Dates;

using Xunit;

namespace Kapwa.Tests.Unit;

public class DateParserTests
{
    [Fact]
    public async Task Parser_reads_the_thirty_date_strings_from_the_family_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string json = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-strings.json"), ct);
        JsonElement rows = JsonDocument.Parse(json).RootElement;

        Assert.Equal(30, rows.GetArrayLength());
        foreach (JsonElement row in rows.EnumerateArray())
        {
            string text = row.GetProperty("text").GetString()!;
            string? sortDate = row.GetProperty("sortDate").GetString();
            string? qualifier = row.GetProperty("qualifier").GetString();

            bool parsed = DateParser.TryParse(text, out ParsedDate date);

            if (sortDate is null)
            {
                Assert.False(parsed, text);
                continue;
            }

            Assert.True(parsed, text);
            Assert.Equal(DateOnly.Parse(sortDate), date.SortDate);
            Assert.Equal(qualifier, date.Qualifier);
            Assert.Null(date.SortDateEnd);
        }
    }

    [Theory]
    [InlineData("1917-10-14", "1917-10-14", "exact", null)]
    [InlineData("1917-10", "1917-10-01", "exact", null)]
    [InlineData("Oct 1917", "1917-10-01", "exact", null)]
    [InlineData("ABT 1890", "1890-01-01", "about", null)]
    [InlineData("bef 1900", "1900-01-01", "before", null)]
    [InlineData("aft 14 Oct 1917", "1917-10-14", "after", null)]
    [InlineData("bet 1880 and 1885", "1880-01-01", "between", "1885-01-01")]
    [InlineData("between 3 Mar 1880 and 1885-06", "1880-03-03", "between", "1885-06-01")]
    public void Parser_reads_every_form_of_the_grammar(string text, string sortDate, string qualifier, string? end)
    {
        Assert.True(DateParser.TryParse(text, out ParsedDate date));

        Assert.Equal(DateOnly.Parse(sortDate), date.SortDate);
        Assert.Equal(qualifier, date.Qualifier);
        Assert.Equal(end is null ? null : DateOnly.Parse(end), date.SortDateEnd);
    }

    [Theory]
    [InlineData("31 Feb 1900")]
    [InlineData("bet 1885 and 1880")]
    [InlineData("0000")]
    [InlineData("")]
    [InlineData("1917-13")]
    public void Parser_refuses_impossible_dates(string text)
    {
        Assert.False(DateParser.TryParse(text, out _));
    }

    [Theory]
    [InlineData("1890", "1890-01-01", "1890-12-31")]
    [InlineData("1892-02", "1892-02-01", "1892-02-29")]
    [InlineData("3 Mar 1890", "1890-03-03", "1890-03-03")]
    [InlineData("abt 1890", "1880-01-01", "1900-12-31")]
    [InlineData("bef 1890", null, "1890-12-31")]
    [InlineData("aft 1890-05", "1890-05-01", null)]
    [InlineData("bet 1890 and 1892-06", "1890-01-01", "1892-06-30")]
    [InlineData("abt 0005", "0001-01-01", "0015-12-31")]
    [InlineData("abt 9995", "9985-01-01", "9999-12-31")]
    public void A_date_spans_every_day_it_can_mean(string text, string? earliest, string? latest)
    {
        Assert.True(DateParser.TryParseSpan(text, out DateSpan span));

        Assert.Equal(earliest is null ? null : DateOnly.Parse(earliest), span.Earliest);
        Assert.Equal(latest is null ? null : DateOnly.Parse(latest), span.Latest);
    }

    [Theory]
    [InlineData("12 Mar 1890", "1890-03-12", "1890-03-12")]
    [InlineData("abt 29 Feb 1904", "1904-02-29", "1904-02-29")]
    [InlineData("bef 1890", "1890-01-01", "1890-12-31")]
    [InlineData("bef Dec 1890", "1890-12-01", "1890-12-31")]
    [InlineData("aft Jan 1890", "1890-01-01", "1890-01-31")]
    [InlineData("bet 1890 and 1892-06", "1890-01-01", "1892-06-30")]
    public void The_days_a_date_writes_leave_its_qualifier_aside(string text, string first, string last)
    {
        Assert.True(DateParser.TryParseWrittenDays(text, out DateSpan days));

        Assert.Equal(new DateSpan(DateOnly.Parse(first), DateOnly.Parse(last)), days);
    }

    [Fact]
    public void Text_that_is_no_date_has_no_span()
    {
        Assert.False(DateParser.TryParseSpan("in the spring", out _));
        Assert.False(DateParser.TryParseWrittenDays("in the spring", out _));
    }
}
