using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreateFactAsync(string type, string? value, FactTypeFields? fields, string? date, Guid? place, int order, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckMember(type, Vocabulary.FactTypes, "unknown_type", "The fact type");
        CheckText(value, TextLimits.Long);
        CheckFactValue(type, value);
        CheckFieldTexts(fields);
        CheckFactFields(type, fields);
        CheckDate(date);
        CheckNotNegative(order, "The order");
        CheckText(notes, TextLimits.Notes);

        Guid? placeId = place is { } placeReference ? await ResolveAsync<Place>(placeReference, ct) : null;
        Fact fact = new()
        {
            CreatedAt = clock.GetUtcNow(),
            Type = type,
            Value = value,
            Fields = fields,
            PlaceId = placeId,
            Order = order,
            Notes = notes,
        };
        SetDate(fact, date);
        db.Facts.Add(fact);
        await db.SaveChangesAsync(ct);
        return fact.Id;
    }

    public async Task UpdateFactAsync(Guid factId, string? value, FactTypeFields? fields, string? date, Guid? place, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(value, TextLimits.Long);
        CheckFieldTexts(fields);
        CheckDate(date);
        CheckText(notes, TextLimits.Notes);

        Fact fact = await LoadAsync<Fact>(factId, ct);
        CheckFactValue(fact.Type, value);
        CheckFactFields(fact.Type, fields);

        Guid? placeId = place is { } placeReference ? await ResolveAsync<Place>(placeReference, ct) : null;
        fact.Value = value;
        fact.Fields = fields;
        fact.PlaceId = placeId;
        fact.Notes = notes;
        SetDate(fact, date);
        MarkUpdated(fact);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateFactOrderAsync(Guid factId, int order, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(order, "The order");

        Fact fact = await LoadAsync<Fact>(factId, ct);
        fact.Order = order;
        MarkUpdated(fact);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateFactParticipantAsync(Guid fact, Guid person, string role, string? roleAsWritten, CancellationToken ct)
    {
        RequireRun();
        CheckMember(role, Vocabulary.Roles, "unknown_role", "The role");
        CheckText(roleAsWritten, TextLimits.Short);

        Guid factId = await ResolveAsync<Fact>(fact, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        FactParticipant participant = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FactId = factId,
            PersonId = personId,
            Role = role,
            RoleAsWritten = roleAsWritten,
        };
        db.FactParticipants.Add(participant);
        await db.SaveChangesAsync(ct);
        return participant.Id;
    }

    public async Task MoveFactParticipantAsync(Guid participantId, Guid person, CancellationToken ct)
    {
        RequireRun();

        FactParticipant participant = await LoadAsync<FactParticipant>(participantId, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        participant.PersonId = personId;
        MarkUpdated(participant);
        await db.SaveChangesAsync(ct);
    }

    // A type that takes no value refuses one; a type with fixed terms accepts only those, or none.
    private static void CheckFactValue(string type, string? value)
    {
        FactTypeDefinition? definition = Vocabulary.FactTypeDefinitionOf(type);
        string name = type.Replace('_', ' ');
        if (definition is { TakesValue: false })
        {
            if (!string.IsNullOrEmpty(value))
            {
                throw TakesNo(type, "value");
            }

            return;
        }

        if (definition?.ValueTerms is { } terms && !string.IsNullOrEmpty(value))
        {
            CheckMember(value!, terms, "invalid_value", $"The {name}");
        }
    }

    private static void CheckFieldTexts(FactTypeFields? fields)
    {
        foreach ((_, _, string text) in fields?.Given() ?? [])
        {
            CheckText(text, TextLimits.Long);
        }
    }

    // A field is taken only by a type that has its box.
    private static void CheckFactFields(string type, FactTypeFields? fields)
    {
        IReadOnlyList<string> boxes = Vocabulary.FactTypeDefinitionOf(type)?.Boxes ?? [];
        foreach ((string box, string name, _) in fields?.Given() ?? [])
        {
            if (!boxes.Contains(box))
            {
                throw TakesNo(type, name);
            }
        }
    }

    private static WriteRejectedException TakesNo(string type, string what)
    {
        string withArticle = Vocabulary.FactTypeWithArticle(type);
        return new WriteRejectedException("invalid_value", $"{char.ToUpperInvariant(withArticle[0])}{withArticle[1..]} fact takes no {what}.");
    }
}
