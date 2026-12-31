namespace Kapwa.Core.Services;

// Which facts the map of places counts: those of any of the types, all when there are none, and those that may have
// happened in the years, both ends included and either left open. IncludeRolledUp also counts the facts at places without
// coordinates, at the nearest place above that has them.
public sealed record PlaceMapQuery(
    IReadOnlyList<string> Types,
    int? YearFrom = null,
    int? YearTo = null,
    bool IncludeRolledUp = true)
{
    private const int MaxYear = 9999;

    public static PlaceMapQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        IReadOnlyList<string> types = ListQuery.Terms(parameters, "type");
        ListQuery.CheckTerms(types, "type", Vocabulary.FactTypes);
        int? yearFrom = ListQuery.Number(ListQuery.One(parameters, "yearFrom"), "yearFrom", 1, MaxYear);
        int? yearTo = ListQuery.Number(ListQuery.One(parameters, "yearTo"), "yearTo", 1, MaxYear);
        if (yearFrom > yearTo)
        {
            throw ListQuery.Refused("The yearFrom must not be after the yearTo.");
        }

        bool includeRolledUp = ListQuery.One(parameters, "includeRolledUp") switch
        {
            null or "true" => true,
            "false" => false,
            _ => throw ListQuery.Refused("The includeRolledUp must be true or false."),
        };
        return new PlaceMapQuery(types, yearFrom, yearTo, includeRolledUp);
    }
}
