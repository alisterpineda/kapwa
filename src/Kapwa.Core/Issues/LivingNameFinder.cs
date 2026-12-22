using System.Globalization;
using System.Text;

namespace Kapwa.Core.Issues;

// One name of a living person: as written, and its parts in position order.
public sealed record LivingName(Guid PersonId, string NameAsWritten, IReadOnlyList<(string Type, string Value)> Parts);

// Finds the living people a text names in full: as whole words in a row, whatever their case, accents and the punctuation
// between them. A person is named by each of their names of two words or more, and by their first given name, or all of
// their given names with the middle ones or without, followed by a surname of that name. A text is looked through once,
// against however many names there are.
public sealed class LivingNameFinder
{
    private readonly Dictionary<string, HashSet<Guid>> peopleByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> lengthsByFirstWord = new(StringComparer.Ordinal);

    public LivingNameFinder(IEnumerable<LivingName> names)
    {
        foreach (LivingName name in names)
        {
            Add(name.PersonId, Words(name.NameAsWritten));

            string[] given = WordsOf(name.Parts, [Vocabulary.Given]);
            if (given.Length == 0)
            {
                continue;
            }

            string[] givenAndMiddle = WordsOf(name.Parts, Vocabulary.GivenPartTypes);
            foreach (string surname in Surnames(name.Parts))
            {
                string[] words = Words(surname);
                Add(name.PersonId, [given[0], .. words]);
                Add(name.PersonId, [.. given, .. words]);
                Add(name.PersonId, [.. givenAndMiddle, .. words]);
            }
        }
    }

    // The people any of the texts names, each once.
    public IReadOnlyCollection<Guid> PeopleIn(params string?[] texts)
    {
        HashSet<Guid> found = [];
        foreach (string? text in texts)
        {
            string[] words = Words(text);
            for (int start = 0; start < words.Length; start++)
            {
                if (!lengthsByFirstWord.TryGetValue(words[start], out HashSet<int>? lengths))
                {
                    continue;
                }

                foreach (int length in lengths.Where(l => start + l <= words.Length))
                {
                    if (peopleByName.TryGetValue(string.Join(' ', words, start, length), out HashSet<Guid>? people))
                    {
                        found.UnionWith(people);
                    }
                }
            }
        }

        return found;
    }

    // A name of one word is left out: it names too many to say who is meant.
    private void Add(Guid personId, string[] words)
    {
        if (words.Length < 2)
        {
            return;
        }

        string name = string.Join(' ', words);
        if (!peopleByName.TryGetValue(name, out HashSet<Guid>? people))
        {
            peopleByName[name] = people = [];
        }

        people.Add(personId);
        if (!lengthsByFirstWord.TryGetValue(words[0], out HashSet<int>? lengths))
        {
            lengthsByFirstWord[words[0]] = lengths = [];
        }

        lengths.Add(words.Length);
    }

    // Each surname the parts hold, alone and after the prefixes that stand before it, and all of them together, with their
    // prefixes and without.
    private static List<string> Surnames(IReadOnlyList<(string Type, string Value)> parts)
    {
        List<string> whole = [];
        List<string> prefixed = [];
        List<string> prefixes = [];
        foreach ((string type, string value) in parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type)))
        {
            if (type == Vocabulary.SurnamePrefix)
            {
                prefixes.Add(value);
                continue;
            }

            whole.Add(value);
            prefixed.Add(string.Join(' ', [.. prefixes, value]));
            prefixes.Clear();
        }

        return whole.Count == 0 ? [] : [.. whole, .. prefixed, string.Join(' ', whole), string.Join(' ', prefixed)];
    }

    private static string[] WordsOf(IReadOnlyList<(string Type, string Value)> parts, IReadOnlyList<string> types) =>
        Words(string.Join(' ', parts.Where(p => types.Contains(p.Type)).Select(p => p.Value)));

    // The words of a text made comparable, split at anything that is not a letter, a digit or a mark on one.
    private static string[] Words(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        List<string> words = [];
        StringBuilder word = new();
        foreach (Rune rune in TextNormalizer.Normalize(text).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                word.Append(rune.ToString());
            }
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }
}
