namespace Kapwa.Core.Reads;

// A line in words, as a phrase that follows a possessive: "great-uncle's wife".
public static class KinWords
{
    private static readonly string[] Cousins =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];

    private static readonly string[] Times =
        ["once", "twice", "three times", "four times", "five times", "six times", "seven times", "eight times", "nine times", "ten times"];

    // What the second person is to the first. partnerSex is the sex of the couple's partner.
    public static string Of(KinLine line, string? otherSex, string? partnerSex)
    {
        int up = line.ToPerson.Count;
        int down = line.ToOther.Count;
        if (line.Couple is not KinCoupleLink link)
        {
            return Descent(line, otherSex);
        }

        if (link.OnPersonSide && up == 0 && down == 0)
        {
            return CoupleWord(link.Couple, otherSex);
        }

        return InLaw(line, link, otherSex) ?? (link.OnPersonSide
            ? $"{CoupleWord(link.Couple, partnerSex)}'s {Descent(line, otherSex)}"
            : $"{Descent(line, partnerSex)}'s {CoupleWord(link.Couple, otherSex)}");
    }

    // What everyone else on a line is to the first person, each by the line itself.
    public static IReadOnlyDictionary<Guid, string> Along(KinLine line, Guid personId, Guid otherId, Func<Guid, string?> sexOf)
    {
        Dictionary<Guid, string> kin = [];
        KinCoupleLink? ownCouple = line.Couple is { OnPersonSide: true } own ? own : null;
        string? partnerSex = ownCouple is null ? null : sexOf(ownCouple.Couple.PartnerId);

        void Add(Guid id, IReadOnlyList<KinStep> up, IReadOnlyList<KinStep> down)
        {
            if (id != personId && id != otherId)
            {
                kin[id] = Of(new KinLine([up.Count > 0 ? id : personId], up, down, line.Half, ownCouple), sexOf(id), partnerSex);
            }
        }

        foreach (Guid ancestor in line.AncestorIds)
        {
            Add(ancestor, line.ToPerson.Count == 0 ? [] : [TiedTo(line.ToPerson[0], ancestor), .. line.ToPerson.Skip(1)], []);
        }

        for (int i = 0; i < line.ToPerson.Count; i++)
        {
            Add(line.ToPerson[i].PersonId, [.. line.ToPerson.Skip(i + 1)], []);
        }

        for (int i = 0; i < line.ToOther.Count; i++)
        {
            Add(line.ToOther[i].PersonId, line.ToPerson, [.. line.ToOther.Take(i + 1)]);
        }

        foreach (KinStep child in line.Couple?.Children ?? [])
        {
            // The child is the person's own, or the partner's, who stands at the end of the other side.
            KinCoupleLink link = line.Couple!;
            kin[child.PersonId] = link.OnPersonSide
                ? Of(new KinLine([personId], [], [TiedTo(child, personId)], false, null), sexOf(child.PersonId), null)
                : Of(
                    line with { ToOther = [.. line.ToOther, TiedTo(child, link.Couple.PartnerId)], Half = line.Half || link.HalfChildren, Couple = null },
                    sexOf(child.PersonId), null);
        }

        return kin;
    }

    // What ancestors so many generations up are, whatever their sex: "grandparents", or "grandparent" for one.
    public static string Shared(int generations, int count) => Ancestor(generations, null) + (count == 1 ? "" : "s");

    private static KinStep TiedTo(KinStep step, Guid parentId) => step with { Ties = [.. step.Ties.Where(t => t.ParentId == parentId)] };

    private static string CoupleWord(KinCouple couple, string? sex)
    {
        string word = couple.Relation switch
        {
            Vocabulary.Spouse => BySex(sex, "husband", "wife", "spouse"),
            Vocabulary.CoParent => "co-parent",
            _ => "partner",
        };
        return couple.Ended ? "former " + word : word;
    }

    // The relatives by a marriage that has not ended who have a word of their own.
    private static string? InLaw(KinLine line, KinCoupleLink link, string? sex)
    {
        if (link.Couple.Relation != Vocabulary.Spouse || link.Couple.Ended)
        {
            return null;
        }

        string? relative = (link.OnPersonSide, line.ToPerson.Count, line.ToOther.Count) switch
        {
            (true, 1, 0) => ParentWord(sex),
            (false, 0, 1) => ChildWord(sex),
            (_, 1, 1) when !line.Half => SiblingWord(sex),
            _ => null,
        };
        return relative is null ? null : relative + "-in-law";
    }

    // The word for the second person of a line without a couple.
    private static string Descent(KinLine line, string? sex)
    {
        int up = line.ToPerson.Count;
        int down = line.ToOther.Count;
        if (up + down == 1)
        {
            string type = line.ToPerson.Concat(line.ToOther).Single().Ties[0].Type;
            if (DirectTie(type, up == 1, sex) is string direct)
            {
                return direct;
            }
        }

        if (down == 0)
        {
            return Ancestor(up, sex);
        }

        if (up == 0)
        {
            return Descendant(down, sex);
        }

        string half = line.Half ? "half-" : "";
        if (up == 1 && down == 1)
        {
            return half + SiblingWord(sex);
        }

        if (down == 1)
        {
            return BySex(sex, "uncle", "aunt", null) is string elder
                ? Halved(line.Half, Greats(up - 2) + elder)
                : $"{Ancestor(up - 1, null)}'s {half}sibling";
        }

        if (up == 1)
        {
            return BySex(sex, "nephew", "niece", null) is string younger
                ? Halved(line.Half, Greats(down - 2) + younger)
                : $"{half}sibling's {Descendant(down - 1, null)}";
        }

        string cousin = $"{Ordinal(Math.Min(up, down) - 1)} cousin";
        int removed = Math.Abs(up - down);
        if (removed > 0)
        {
            cousin += removed <= Times.Length ? $" {Times[removed - 1]} removed" : $" {removed} times removed";
        }

        return line.Half ? "half " + cousin : cousin;
    }

    private static string? DirectTie(string type, bool parent, string? sex) => type switch
    {
        Vocabulary.Adopted => parent
            ? "adoptive " + ParentWord(sex)
            : "adopted " + ChildWord(sex),
        Vocabulary.Step => "step" + (parent ? ParentWord(sex) : ChildWord(sex)),
        Vocabulary.Foster => "foster " + (parent ? ParentWord(sex) : ChildWord(sex)),
        Vocabulary.Guardian => parent ? "guardian" : "ward",
        _ => null,
    };

    private static string Ancestor(int generations, string? sex) => generations == 1
        ? ParentWord(sex)
        : Greats(generations - 2) + BySex(sex, "grandfather", "grandmother", "grandparent");

    private static string Descendant(int generations, string? sex) => generations == 1
        ? ChildWord(sex)
        : Greats(generations - 2) + BySex(sex, "grandson", "granddaughter", "grandchild");

    private static string Greats(int count) => count switch
    {
        0 => "",
        1 => "great-",
        2 => "great-great-",
        _ => $"{count}× great-",
    };

    // "half-uncle", but "half great-uncle".
    private static string Halved(bool half, string word) =>
        !half ? word : word.Contains("great", StringComparison.Ordinal) ? "half " + word : "half-" + word;

    private static string Ordinal(int number)
    {
        if (number <= Cousins.Length)
        {
            return Cousins[number - 1];
        }

        string suffix = (number % 100) is 11 or 12 or 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{number}{suffix}";
    }

    private static string ParentWord(string? sex) => BySex(sex, "father", "mother", "parent");

    private static string ChildWord(string? sex) => BySex(sex, "son", "daughter", "child");

    private static string SiblingWord(string? sex) => BySex(sex, "brother", "sister", "sibling");

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(neither))]
    private static string? BySex(string? sex, string male, string female, string? neither) => sex switch
    {
        Vocabulary.Male => male,
        Vocabulary.Female => female,
        _ => neither,
    };
}
