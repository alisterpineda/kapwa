using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Xunit;

namespace Kapwa.Tests;

public class RegisterOrderTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Citation At(int minutes, string? book = null, string? folio = null, string? entryNumber = null) =>
        new() { SourceId = Guid.NewGuid(), Book = book, Folio = folio, EntryNumber = entryNumber, CreatedAt = Start.AddMinutes(minutes) };

    private static void AssertFirst(Citation first, Citation second)
    {
        Assert.True(RegisterOrder.Compare(first, second) < 0);
        Assert.True(RegisterOrder.Compare(second, first) > 0);
    }

    [Fact]
    public void A_blank_locator_value_counts_as_no_value()
    {
        AssertFirst(At(0), At(1, folio: "   "));
        AssertFirst(At(0), At(1, book: ""));
        AssertFirst(At(1, folio: "3"), At(0, folio: "   "));
    }

    [Fact]
    public void A_locator_value_is_trimmed_before_it_is_compared()
    {
        AssertFirst(At(1, book: " 2 ", folio: "9"), At(0, book: "2", folio: "10"));
    }

    [Fact]
    public void Values_that_differ_only_in_case_or_leading_zeros_leave_the_next_key_to_decide()
    {
        AssertFirst(At(1, folio: "7", entryNumber: "1"), At(0, folio: "07", entryNumber: "2"));
        AssertFirst(At(1, book: "a", folio: "1"), At(0, book: "A", folio: "2"));
    }
}
