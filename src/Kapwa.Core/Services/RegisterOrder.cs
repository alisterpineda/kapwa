using Kapwa.Core.Model;

namespace Kapwa.Core.Services;

// The order a register holds its citations in: by book, folio, folio side and entry number, then oldest first.
public static class RegisterOrder
{
    public static int Compare(Citation a, Citation b)
    {
        int result = CompareValues(a.Book, b.Book);
        if (result == 0)
        {
            result = CompareValues(a.Folio, b.Folio);
        }

        if (result == 0)
        {
            result = SideRank(a.FolioSide).CompareTo(SideRank(b.FolioSide));
        }

        if (result == 0)
        {
            result = CompareValues(a.EntryNumber, b.EntryNumber);
        }

        if (result == 0)
        {
            result = a.CreatedAt.CompareTo(b.CreatedAt);
        }

        return result != 0 ? result : a.Id.CompareTo(b.Id);
    }

    // A side ranks by its place in the vocabulary's list; no side, or one the list does not hold, ranks last.
    private static int SideRank(string? side)
    {
        string? trimmed = side?.Trim();
        for (int i = 0; i < Vocabulary.FolioSides.Count; i++)
        {
            if (string.Equals(Vocabulary.FolioSides[i], trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return Vocabulary.FolioSides.Count;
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
    private static int CompareNatural(string a, string b)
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
