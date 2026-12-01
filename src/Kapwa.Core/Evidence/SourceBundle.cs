using System.Text.Json;

using Kapwa.Core.ExternalIds;

namespace Kapwa.Core.Evidence;

public sealed record SourceBundle(Guid? SourceId, NewSource? Source, NewCitation Citation, IReadOnlyList<NewRecordPerson> RecordPersons, IReadOnlyList<NewClaim> Claims);

public sealed record NewSource(string Title, string? TemplateKey = null, JsonElement? Fields = null, string? RepositoryName = null, Guid? DerivedFromSourceId = null);

public sealed record NewCitation(string? Book = null, string? Folio = null, string? FolioSide = null, string? EntryNumber = null, string? Film = null, string? ImageNumber = null, string? Url = null, DateOnly? AccessDate = null, string? TemplateKey = null, JsonElement? Fields = null, NewExternalId? ExternalId = null);

public sealed record NewRecordPerson(string Ref, string? NameAsWritten = null);

public sealed record NewClaim(string Type, IReadOnlyList<NewClaimParticipant> Participants, string? Value = null, string? DateAsWritten = null, string? PlaceAsWritten = null, string? Informant = null, string? Quality = null, string? Date = null);

public sealed record NewClaimParticipant(string RecordPerson, string Role, string? RoleAsWritten = null, bool Principal = false);