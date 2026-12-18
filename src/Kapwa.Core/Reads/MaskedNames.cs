using System.Globalization;

using Kapwa.Core.Services;
using Kapwa.Core.Settings;

namespace Kapwa.Core.Reads;

// A living person's name as a masked audience sees it, and the key it sorts by.
public sealed record MaskedPersonName(string Display, string SortKey);

// How a living person's name reads to an audience that sees it masked, built from the parts of their preferred name.
public static class MaskedNames
{
    public const string Living = "Living";

    // Display is the name as shown; SortKey is the shape PersonEditService.SortKey gives a name, over the parts shown.
    // Parts are in position order; the forms are AudienceSettings.Full, Initial or Hidden.
    public static MaskedPersonName Build(
        IReadOnlyList<(string Type, string Value)> parts,
        string? nameAsWritten,
        string givenName,
        string surname)
    {
        if (givenName == AudienceSettings.Full && surname == AudienceSettings.Full)
        {
            return new MaskedPersonName(nameAsWritten ?? Living, PersonEditService.SortKey(parts) ?? TextNormalizer.Normalize(nameAsWritten ?? Living));
        }

        Shown? given = Given(parts, givenName);
        Shown? family = Surname(parts, surname);
        string display = family is null ? given?.Display ?? Living : $"{given?.Display ?? Living} {family.Display}";
        string givenKey = given?.Key ?? "";
        string familyKey = family?.Key ?? "";
        string key = familyKey.Length == 0 || givenKey.Length == 0 ? familyKey + givenKey : $"{familyKey}, {givenKey}";
        return new MaskedPersonName(display, key.Length == 0 ? TextNormalizer.Normalize(Living) : key);
    }

    // The given name as shown and as sorted, null when it is hidden or the name has no given part.
    private static Shown? Given(IReadOnlyList<(string Type, string Value)> parts, string form)
    {
        if (form == AudienceSettings.Hidden)
        {
            return null;
        }

        List<string> given = parts.Where(p => p.Type == Vocabulary.Given && p.Value.Length > 0).Select(p => p.Value).ToList();
        if (given.Count == 0)
        {
            return null;
        }

        return form == AudienceSettings.Full
            ? new Shown(string.Join(' ', given), TextNormalizer.Normalize(string.Join(' ', given)))
            : Initial(given[0]);
    }

    // The surname as shown and as sorted, null when it is hidden or the name has no surname part; an initial skips a prefix.
    private static Shown? Surname(IReadOnlyList<(string Type, string Value)> parts, string form)
    {
        if (form == AudienceSettings.Hidden)
        {
            return null;
        }

        List<(string Type, string Value)> surnames = parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type) && p.Value.Length > 0).ToList();
        if (surnames.Count == 0)
        {
            return null;
        }

        if (form == AudienceSettings.Full)
        {
            string all = string.Join(' ', surnames.Select(p => p.Value));
            return new Shown(all, TextNormalizer.Normalize(all));
        }

        List<string> named = surnames.Where(p => p.Type != Vocabulary.SurnamePrefix).Select(p => p.Value).ToList();
        return named.Count == 0 ? null : Initial(named[0]);
    }

    // The first character of the part, then a dot.
    private static Shown Initial(string value)
    {
        string first = StringInfo.GetNextTextElement(value);
        return new Shown(first + ".", TextNormalizer.Normalize(first));
    }

    private sealed record Shown(string Display, string Key);
}
