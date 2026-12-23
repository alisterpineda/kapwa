using Kapwa.Core.Services;

namespace Kapwa.Core.Reads;

// A living person's name as a masked audience sees it, and the key it sorts by.
public sealed record MaskedPersonName(string Display, string SortKey);

// How a living person's name reads to an audience that sees it masked, built from the parts of their preferred name.
public static class MaskedNames
{
    public const string Living = "Living";

    // "Living" and the full surname, or "Living" for a name with no surname part. Parts are in position order.
    public static MaskedPersonName Build(IReadOnlyList<(string Type, string Value)> parts)
    {
        string surname = string.Join(' ', parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type) && p.Value.Length > 0).Select(p => p.Value));
        return surname.Length == 0
            ? new MaskedPersonName(Living, TextNormalizer.Normalize(Living))
            : new MaskedPersonName($"{Living} {surname}", TextNormalizer.Normalize(surname));
    }
}
