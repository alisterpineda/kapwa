using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kapwa.Core;

// The one place text is made comparable: decomposed, stripped of accents, lowercased, with whitespace collapsed.
public static partial class TextNormalizer
{
    public static string Normalize(string text)
    {
        StringBuilder builder = new(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return Whitespace().Replace(builder.ToString().ToLowerInvariant(), " ").Trim();
    }

    // The words of a normalised text: its runs of letters and digits, with the marks that belong to a letter.
    public static string[] Words(string normalized) => [.. Word().Matches(normalized).Select(m => m.Value)];

    // The search text of a file or image: its name, a newline, then its original file name, each normalised, so a search
    // finds it by either and never matches across the two.
    public static string FileSearchText(string? name, string? originalFileName) =>
        Normalize(name ?? "") + "\n" + Normalize(originalFileName ?? "");

    // The search text of a memo: its title and its text, joined by a line break and normalised as one, so a
    // search matches words that run from the one into the other.
    public static string MemoSearchText(string title, string? text) => Normalize(title + "\n" + text);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}]+")]
    private static partial Regex Word();
}