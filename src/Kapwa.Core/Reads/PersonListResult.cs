namespace Kapwa.Core.Reads;

// One page of the people list, how many people match in all, and the counts the filters show beside their options.
public sealed record PersonListResult(IReadOnlyList<PersonListItem> Results, int Total, int Page, int PageSize, PersonListFacets Facets);

// A person as the list shows them. Each value is what the audience may see: null where it is withheld, as LifeStatus is
// for anyone but viewers, editors and admins, and the dates, counts and photo are for a living person the audience may not
// read in full. PhotoKey names the person's photo, read at /api/persons/{id}/photo/{key}; null when they have none.
public sealed record PersonListItem(
    Guid Id,
    string Sex,
    string? PhotoKey,
    LifeStatusView? LifeStatus,
    LifeYearView? Born,
    LifeYearView? Died,
    int? Citations,
    int? UnsourcedFacts,
    int? Parents,
    DateTimeOffset AddedAt,
    UntrustedPersonListText Untrusted);

// The year of a person's preferred birth or death, and the fact it comes from: birth or baptism, death or burial.
public sealed record LifeYearView(int Year, string Fact);

// WrittenAs and WrittenInSourceTitle are set when a search found the person only by how a citation wrote their name.
public sealed record UntrustedPersonListText(string? NameAsWritten, string? WrittenAs = null, string? WrittenInSourceTitle = null);

// For each filter, how many people would match with that option picked and every other filter as it is. Status is
// null for anyone but viewers, editors and admins.
public sealed record PersonListFacets(IReadOnlyDictionary<string, int> Sex, IReadOnlyDictionary<string, int>? Status);

// The surnames a surname filter can pick from, most common first, each with how many people would match it with every
// other filter as it is.
public sealed record SurnameOptionsResult(IReadOnlyList<SurnameOption> Surnames);

public sealed record SurnameOption(int Count, UntrustedSurname Untrusted);

public sealed record UntrustedSurname(string Surname);
