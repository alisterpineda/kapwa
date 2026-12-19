using System.Reflection;

namespace Kapwa.Core;

public sealed record Language(string Tag, string Name);

// The languages a translation may be in: the current language subtags of the IANA Language Subtag Registry, bundled
// with the server. A language's name is the registry's first description of it.
public static class Languages
{
    private const string ResourceName = "Kapwa.Core.LanguageRegistry.language-subtag-registry.txt";

    private static readonly Lazy<(IReadOnlyList<Language> All, Dictionary<string, string> Names)> Parsed = new(Parse);

    public static IReadOnlyList<Language> All => Parsed.Value.All;

    // Succeeds only for an accepted tag, in any letter case, and gives it in lower case.
    public static bool TryCanonical(string? tag, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrEmpty(tag))
        {
            return false;
        }

        string lower = tag.ToLowerInvariant();
        if (!Parsed.Value.Names.ContainsKey(lower))
        {
            return false;
        }

        canonical = lower;
        return true;
    }

    // The tag itself for a tag that is not accepted.
    public static string NameOf(string canonicalTag) =>
        Parsed.Value.Names.GetValueOrDefault(canonicalTag, canonicalTag);

    private static (IReadOnlyList<Language>, Dictionary<string, string>) Parse()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The language registry is not bundled.");
        using StreamReader reader = new(stream);

        List<Language> languages = [];
        List<(string Name, string Value)> fields = [];
        string? line;
        while (true)
        {
            line = reader.ReadLine();
            if (line is null || line == "%%")
            {
                Keep(fields, languages);
                fields.Clear();
                if (line is null)
                {
                    break;
                }

                continue;
            }

            if (line.StartsWith("  ") && fields.Count > 0)
            {
                (string name, string value) = fields[^1];
                fields[^1] = (name, value + " " + line.Trim());
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                fields.Add((line[..colon], line[(colon + 1)..].Trim()));
            }
        }

        List<Language> ordered = [.. languages.OrderBy(l => l.Name, StringComparer.Ordinal).ThenBy(l => l.Tag, StringComparer.Ordinal)];
        return (ordered, ordered.ToDictionary(l => l.Tag, l => l.Name, StringComparer.Ordinal));
    }

    private static void Keep(List<(string Name, string Value)> fields, List<Language> languages)
    {
        string? Field(string name) => fields.Where(f => f.Name == name).Select(f => f.Value).FirstOrDefault();

        if (Field("Type") != "language" || Field("Deprecated") is not null || Field("Scope") is "collection" or "special" or "private-use")
        {
            return;
        }

        string? tag = Field("Subtag");
        string? description = Field("Description");
        if (tag is null || description is null || tag.Contains(".."))
        {
            return;
        }

        languages.Add(new Language(tag.ToLowerInvariant(), description));
    }
}
