using Kapwa.Core.Dates;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Xunit;

namespace Kapwa.Tests.Unit;

public class RegisterOrderTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Source DatedSource(string? date = null)
    {
        Source source = new() { Title = "Register" };
        ApplyDate(source, date);
        return source;
    }

    private static Citation At(int minutes, string? date = null, string? locator = null, Guid? id = null)
    {
        Citation citation = new()
        {
            Id = id ?? Guid.NewGuid(),
            SourceId = Guid.NewGuid(),
            Locator = locator,
            CreatedAt = Start.AddMinutes(minutes),
        };
        ApplyDate(citation, date);
        return citation;
    }

    private static void ApplyDate(IDated row, string? date)
    {
        if (date is null)
        {
            return;
        }

        Assert.True(DateParser.TryParse(date, out ParsedDate parsed));
        row.Date = date;
        row.SortDate = parsed.SortDate;
        row.SortDateEnd = parsed.SortDateEnd;
        row.DateQualifier = parsed.Qualifier;
    }

    private static void AssertFirst(Source source, Citation first, Citation second)
    {
        Assert.True(RegisterOrder.Compare(source, _ => false, first, second) < 0);
        Assert.True(RegisterOrder.Compare(source, _ => false, second, first) > 0);
    }

    [Fact]
    public void Record_date_comes_before_place_in_the_source_with_undated_last()
    {
        Source undated = DatedSource();
        AssertFirst(undated, At(2, "1914-11-17", "no. 85"), At(1, "1915-03-02", "no. 9"));
        AssertFirst(undated, At(2, "1915-03-02", "no. 9"), At(0, locator: "no. 1"));

        Source dated = DatedSource("1916");
        AssertFirst(dated, At(2, "1915-03-02", "no. 9"), At(0, locator: "no. 1"));
        AssertFirst(dated, At(2, locator: "no. 9"), At(1, "1917-01-01", "no. 1"));
    }

    [Fact]
    public void A_citation_whose_date_is_withheld_sorts_as_undated()
    {
        Source source = DatedSource();
        Citation withheld = At(0, "1914-11-17", "no. 1");
        Citation shown = At(1, "1915-03-02", "no. 9");
        Assert.True(RegisterOrder.Compare(source, c => c == withheld, shown, withheld) < 0);
        Assert.True(RegisterOrder.Compare(source, c => c == withheld, withheld, shown) > 0);

        // Its source's date is withheld with it, so it still sorts after a citation dated by the source.
        Source dated = DatedSource("1916");
        Assert.True(RegisterOrder.Compare(dated, c => c == withheld, At(2, locator: "no. 5"), withheld) < 0);
    }

    [Fact]
    public void A_blank_locator_value_counts_as_no_value()
    {
        Source source = DatedSource();
        AssertFirst(source, At(0), At(1, locator: "   "));
        AssertFirst(source, At(0), At(1, locator: ""));
        AssertFirst(source, At(1, locator: "f. 3"), At(0, locator: "   "));
    }

    [Fact]
    public void A_locator_value_is_trimmed_before_it_is_compared()
    {
        Source source = DatedSource();
        AssertFirst(source, At(1, "1915", " f. 9 "), At(0, "1915", "f. 10"));
    }

    [Fact]
    public void Values_that_differ_only_in_case_or_leading_zeros_leave_the_next_key_to_decide()
    {
        Source source = DatedSource();
        AssertFirst(source, At(0, "1915", "no. 07"), At(1, "1915", "no. 7"));
        AssertFirst(source, At(0, "1915", "f. 1A"), At(1, "1915", "f. 1a"));

        Guid lower = new("00000000-0000-0000-0000-000000000001");
        Guid higher = new("00000000-0000-0000-0000-000000000002");
        AssertFirst(source, At(0, "1915", "no. 7", lower), At(0, "1915", "no. 7", higher));
    }
}