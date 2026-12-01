namespace Kapwa.Core.Dates;

public sealed record ParsedDate(DateOnly SortDate, string Qualifier, DateOnly? SortDateEnd);

public static class DateParser
{
    public const string Grammar = "YYYY, YYYY-MM, YYYY-MM-DD, D Mon YYYY or Mon YYYY (English month names, three letters or in full), each optionally after abt or about, bef or before, aft or after, or as bet or between date and date, in any letter case";

    private static readonly string[] Months =
    [
        "january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december",
    ];

    public static bool TryParse(string text, out ParsedDate parsed)
    {
        parsed = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string first = words[0].ToLowerInvariant();

        switch (first)
        {
            case "abt":
            case "about":
                return TryParseQualified(words, Vocabulary.About, out parsed);
            case "bef":
            case "before":
                return TryParseQualified(words, Vocabulary.Before, out parsed);
            case "aft":
            case "after":
                return TryParseQualified(words, Vocabulary.After, out parsed);
            case "bet":
            case "between":
                return TryParseBetween(words, out parsed);
            default:
                if (!TryParseDate(words, out DateOnly date))
                {
                    return false;
                }

                parsed = new ParsedDate(date, Vocabulary.Exact, null);
                return true;
        }
    }

    private static bool TryParseQualified(string[] words, string qualifier, out ParsedDate parsed)
    {
        parsed = null!;
        if (!TryParseDate(words[1..], out DateOnly date))
        {
            return false;
        }

        parsed = new ParsedDate(date, qualifier, null);
        return true;
    }

    private static bool TryParseBetween(string[] words, out ParsedDate parsed)
    {
        parsed = null!;
        int and = Array.FindIndex(words, 1, w => w.Equals("and", StringComparison.OrdinalIgnoreCase));
        if (and < 0
            || !TryParseDate(words[1..and], out DateOnly start)
            || !TryParseDate(words[(and + 1)..], out DateOnly end)
            || end < start)
        {
            return false;
        }

        parsed = new ParsedDate(start, Vocabulary.Between, end);
        return true;
    }

    private static bool TryParseDate(string[] words, out DateOnly date)
    {
        date = default;
        switch (words.Length)
        {
            case 1:
                return TryParseNumeric(words[0], out date);
            case 2:
                return TryMonth(words[0], out int month) && TryYear(words[1], out int year) && TryBuild(year, month, 1, out date);
            case 3:
                return TryDay(words[0], out int day) && TryMonth(words[1], out month) && TryYear(words[2], out year) && TryBuild(year, month, day, out date);
            default:
                return false;
        }
    }

    private static bool TryParseNumeric(string word, out DateOnly date)
    {
        date = default;
        string[] parts = word.Split('-');
        if (parts.Length > 3 || !TryYear(parts[0], out int year))
        {
            return false;
        }

        int month = 1;
        int day = 1;
        if (parts.Length > 1 && !(parts[1].Length == 2 && TryDigits(parts[1], out month)))
        {
            return false;
        }

        if (parts.Length > 2 && !(parts[2].Length == 2 && TryDigits(parts[2], out day)))
        {
            return false;
        }

        return TryBuild(year, month, day, out date);
    }

    private static bool TryYear(string word, out int year)
    {
        year = 0;
        return word.Length == 4 && TryDigits(word, out year);
    }

    private static bool TryDay(string word, out int day)
    {
        day = 0;
        return word.Length is 1 or 2 && TryDigits(word, out day);
    }

    private static bool TryDigits(string word, out int value)
    {
        value = 0;
        foreach (char c in word)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }

            value = (value * 10) + (c - '0');
        }

        return word.Length > 0;
    }

    private static bool TryMonth(string word, out int month)
    {
        string lower = word.ToLowerInvariant();
        for (int i = 0; i < Months.Length; i++)
        {
            if (lower == Months[i] || (lower.Length == 3 && Months[i].StartsWith(lower, StringComparison.Ordinal)))
            {
                month = i + 1;
                return true;
            }
        }

        month = 0;
        return false;
    }

    private static bool TryBuild(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }
}