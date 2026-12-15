using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

// The order a register holds its citations in: by record date, then by the natural order of where in the source, then oldest first.
public static class RegisterOrder
{
    // A citation whose date is withheld from the reader sorts as undated, since its place among the dated ones would give it away.
    public static int Compare(Source source, Func<Citation, bool> dateWithheld, Citation a, Citation b)
    {
        int result = CompareDates(ShownDate(a), ShownDate(b));
        if (result == 0)
        {
            result = CompareValues(a.Locator, b.Locator);
        }

        if (result == 0)
        {
            result = a.CreatedAt.CompareTo(b.CreatedAt);
        }

        return result != 0 ? result : a.Id.CompareTo(b.Id);

        DateView? ShownDate(Citation citation) => dateWithheld(citation) ? null : ReadQueries.RecordDate(citation, source);
    }

    // A citation with a record date comes before one with none; two dates compare by sort date.
    private static int CompareDates(DateView? a, DateView? b)
    {
        if (a is null || b is null)
        {
            return a is null ? (b is null ? 0 : 1) : -1;
        }

        return a.SortDate.CompareTo(b.SortDate);
    }

    // A value comes before no value; a blank value is no value.
    private static int CompareValues(string? a, string? b)
    {
        string? left = string.IsNullOrWhiteSpace(a) ? null : a.Trim();
        string? right = string.IsNullOrWhiteSpace(b) ? null : b.Trim();
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : 1) : -1;
        }

        return CompareNatural(left, right);
    }

    // Runs of digits compare as numbers, other runs without regard to case.
    internal static int CompareNatural(string a, string b)
    {
        int i = 0;
        int j = 0;
        while (i < a.Length && j < b.Length)
        {
            bool aDigits = char.IsAsciiDigit(a[i]);
            bool bDigits = char.IsAsciiDigit(b[j]);
            if (aDigits != bDigits)
            {
                return aDigits ? -1 : 1;
            }

            int aEnd = RunEnd(a, i, aDigits);
            int bEnd = RunEnd(b, j, bDigits);
            ReadOnlySpan<char> aRun = a.AsSpan(i, aEnd - i);
            ReadOnlySpan<char> bRun = b.AsSpan(j, bEnd - j);
            int result;
            if (aDigits)
            {
                aRun = aRun.TrimStart('0');
                bRun = bRun.TrimStart('0');
                result = aRun.Length != bRun.Length ? aRun.Length.CompareTo(bRun.Length) : aRun.CompareTo(bRun, StringComparison.Ordinal);
            }
            else
            {
                result = aRun.CompareTo(bRun, StringComparison.OrdinalIgnoreCase);
            }

            if (result != 0)
            {
                return result;
            }

            i = aEnd;
            j = bEnd;
        }

        return (a.Length - i > 0 ? 1 : 0) - (b.Length - j > 0 ? 1 : 0);
    }

    private static int RunEnd(string value, int start, bool digits)
    {
        int end = start;
        while (end < value.Length && char.IsAsciiDigit(value[end]) == digits)
        {
            end++;
        }

        return end;
    }
}