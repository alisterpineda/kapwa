using System.Security.Cryptography;
using System.Text;

using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

namespace Kapwa.Core.Issues;

// The kinds an issue takes, each in one of two categories, in the order the list sorts them: what may expose a living person
// comes before what is wrong in the data.
public static class IssueKinds
{
    public const string FactBeforeBirth = "fact_before_birth";
    public const string FactAfterDeath = "fact_after_death";
    public const string ParentNotOlder = "parent_not_older";
    public const string BornAfterParentDeath = "born_after_parent_death";
    public const string DuplicateRelationship = "duplicate_relationship";
    public const string ParentChildLoop = "parent_child_loop";
    public const string DuplicateCitation = "duplicate_citation";
    public const string DuplicateCoupleFact = "duplicate_couple_fact";
    public const string SharedExternalId = "shared_external_id";
    public const string PossibleDuplicatePeople = "possible_duplicate_people";
    public const string CitationAboutLiving = "citation_about_living";
    public const string NoteAboutLiving = "note_about_living";
    public const string PhotoOriginal = "photo_original";
    public const string LivingNameInText = "living_name_in_text";

    public const string Data = "data";
    public const string Privacy = "privacy";

    private static readonly string[] DataKinds =
    [
        FactBeforeBirth, FactAfterDeath, ParentNotOlder, BornAfterParentDeath, DuplicateRelationship, ParentChildLoop, DuplicateCitation,
        DuplicateCoupleFact, SharedExternalId, PossibleDuplicatePeople,
    ];

    private static readonly string[] PrivacyKinds = [CitationAboutLiving, NoteAboutLiving, PhotoOriginal, LivingNameInText];

    private static readonly string[] Ordered = [.. PrivacyKinds, .. DataKinds];

    public static IReadOnlyList<string> All => Ordered;

    public static IReadOnlyList<string> OfPrivacy => PrivacyKinds;

    public static IReadOnlyList<string> Categories { get; } = [Privacy, Data];

    public static int OrderOf(string kind) => Array.IndexOf(Ordered, kind);

    public static string CategoryOf(string kind) => DataKinds.Contains(kind) ? Data : Privacy;
}

// One thing the rules found, before its record and people are named. Records are those the issue involves, the one it is
// about first; Detail, FactType, Date and OtherDate are null where the kind has none.
internal sealed record Issue(
    string Key,
    string Kind,
    string Fingerprint,
    IssueRecordView Record,
    IReadOnlyList<IssueRecordView> Records,
    string? Detail = null,
    string? FactType = null,
    string? Date = null,
    string? OtherDate = null)
{
    // The people the issue names beside its record.
    public IReadOnlyList<Guid> PersonIds => [.. Records.Where(r => r.Type == RecordTypes.Person && r != Record).Select(r => r.Id)];

    // The kind with whatever tells this issue from the others of its kind, mostly the IDs of the records it is about, so
    // it is the same on every check.
    public static string KeyOf(string kind, params object[] parts) => string.Join(':', [kind, .. parts]);

    // A hash of the values behind an issue, which changes when any of them does.
    public static string FingerprintOf(params string?[] values) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', values))));
}
