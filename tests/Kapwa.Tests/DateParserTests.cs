using System.Text.Json;

using Kapwa.Core.Dates;

using Xunit;

namespace Kapwa.Tests;

public class DateParserTests
{
    [Fact]
    public async Task Parser_reads_the_thirty_date_strings_from_the_family_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string json = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "date-strings.json"), ct);
        JsonElement entries = JsonDocument.Parse(json).RootElement;

        Assert.Equal(30, entries.GetArrayLength());
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            string text = entry.GetProperty("text").GetString()!;
            string? sortDate = entry.GetProperty("sortDate").GetString();
            string? qualifier = entry.GetProperty("qualifier").GetString();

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
}