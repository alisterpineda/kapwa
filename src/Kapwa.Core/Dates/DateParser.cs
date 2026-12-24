namespace Kapwa.Core.Dates;

public sealed record ParsedDate(DateOnly SortDate, string Qualifier, DateOnly? SortDateEnd);

public static class DateParser
{
    public const string Grammar = "YYYY, YYYY-MM, YYYY-MM-DD, D Mon YYYY or Mon YYYY (English month names, three letters or in full), each optionally after abt or about, bef or before, aft or after, or as bet or between date and date, in any letter case";

    private const int AboutYears = 10;

    private static readonly string[] Months =
    [
        "january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december",
    ];

    public static bool TryParse(string text, out ParsedDate parsed) => TryParse(text, out parsed, out _);

    // lastDay is the last day of the date written, or of the second date of a range.
    private static bool TryParse(string text, out ParsedDate parsed, out DateOnly lastDay)
    {
        parsed = null!;
        lastDay = default;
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
                return TryParseQualified(words, Vocabulary.About, out parsed, out lastDay);
            case "bef":
            case "before":
                return TryParseQualified(words, Vocabulary.Before, out parsed, out lastDay);
            case "aft":
            case "after":
                return TryParseQualified(words, Vocabulary.After, out parsed, out lastDay);
            case "bet":
            case "between":
                return TryParseBetween(words, out parsed, out lastDay);
            default:
                if (!TryParseDate(words, out DateOnly date, out lastDay))
                {
                    return false;
                }

                parsed = new ParsedDate(date, Vocabulary.Exact, null);
                return true;
        }
    }

    // The first and last day a date writes, whatever its qualifier makes of them: "bef Dec 1890" writes the days of December 1890.
    public static bool TryParseWrittenDays(string text, out DateSpan days)
    {
        bool isDate = TryParse(text, out ParsedDate parsed, out DateOnly lastDay);
        days = isDate ? new DateSpan(parsed.SortDate, lastDay) : default;
        return isDate;
    }

    // The days a written date covers: "about" reaches ten years either side, and "before" and "after" have one open end.
    public static bool TryParseSpan(string text, out DateSpan span)
    {
        span = default;
        if (!TryParse(text, out ParsedDate parsed, out DateOnly lastDay))
        {
            return false;
        }

        span = parsed.Qualifier switch
        {
            Vocabulary.About => new DateSpan(AddYears(parsed.SortDate, -AboutYears), AddYears(lastDay, AboutYears)),
            Vocabulary.Before => new DateSpan(null, lastDay),
            Vocabulary.After => new DateSpan(parsed.SortDate, null),
            _ => new DateSpan(parsed.SortDate, lastDay),
        };
        return true;
    }

    // The same day so many years on or back, kept within the days a DateOnly can hold.
    internal static DateOnly AddYears(DateOnly date, int years) => (date.Year + years) switch
    {
        < 1 => DateOnly.MinValue,
        > 9999 => DateOnly.MaxValue,
        _ => date.AddYears(years),
    };

    private static bool TryParseQualified(string[] words, string qualifier, out ParsedDate parsed, out DateOnly lastDay)
    {
        parsed = null!;
        if (!TryParseDate(words[1..], out DateOnly date, out lastDay))
        {
            return false;
        }

        parsed = new ParsedDate(date, qualifier, null);
        return true;
    }

    private static bool TryParseBetween(string[] words, out ParsedDate parsed, out DateOnly lastDay)
    {
        parsed = null!;
        lastDay = default;
        int and = Array.FindIndex(words, 1, w => w.Equals("and", StringComparison.OrdinalIgnoreCase));
        if (and < 0
            || !TryParseDate(words[1..and], out DateOnly start, out _)
            || !TryParseDate(words[(and + 1)..], out DateOnly end, out lastDay)
            || end < start)
        {
            return false;
        }

        parsed = new ParsedDate(start, Vocabulary.Between, end);
        return true;
    }

    private static bool TryParseDate(string[] words, out DateOnly date, out DateOnly lastDay)
    {
        date = default;
        lastDay = default;
        switch (words.Length)
        {
            case 1:
                return TryParseNumeric(words[0], out date, out lastDay);
            case 2:
                return TryMonth(words[0], out int month) && TryYear(words[1], out int year) && TryBuild(year, month, null, out date, out lastDay);
            case 3:
                return TryDay(words[0], out int day) && TryMonth(words[1], out month) && TryYear(words[2], out year) && TryBuild(year, month, day, out date, out lastDay);
            default:
                return false;
        }
    }

    private static bool TryParseNumeric(string word, out DateOnly date, out DateOnly lastDay)
    {
        date = default;
        lastDay = default;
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

        return TryBuild(year, parts.Length > 1 ? month : null, parts.Length > 2 ? day : null, out date, out lastDay);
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

    // A month or day left out starts at the first and ends at the last.
    private static bool TryBuild(int year, int? month, int? day, out DateOnly date, out DateOnly lastDay)
    {
        date = default;
        lastDay = default;
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month ?? 1))
        {
            return false;
        }

        date = new DateOnly(year, month ?? 1, day ?? 1);
        int lastMonth = month ?? 12;
        lastDay = new DateOnly(year, lastMonth, day ?? DateTime.DaysInMonth(year, lastMonth));
        return true;
    }
}
