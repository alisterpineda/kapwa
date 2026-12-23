using Npgsql;

namespace Kapwa.Tests.Integration.Support;

public sealed class TestDb(string connectionString)
{
    private static readonly string[] RecordTables =
    [
        "Sources", "Citations", "CitationNames", "CitationLinks", "Persons",
        "PersonNames", "Facts", "FactParticipants", "Relationships",
        "Repositories", "Places", "NameParts", "ExternalIds", "Media", "CitationImages", "Holdings", "CitationHoldings", "SourceFileHoldings",
        "ResearchNotes", "ResearchNoteLinks", "DismissedIssues",
    ];

    // One count per record table, in a fixed order, with the audit rows last when asked for.
    public async Task<long[]> CountRecordRowsAsync(CancellationToken ct, bool withAudit = false)
    {
        string[] tables = withAudit ? [.. RecordTables, "AuditEntries"] : RecordTables;
        long[] counts = new long[tables.Length];
        for (int i = 0; i < tables.Length; i++)
        {
            counts[i] = await CountAsync($"""SELECT count(*) FROM "{tables[i]}" """, ct);
        }

        return counts;
    }

    public async Task<long> CountUsersAsync(CancellationToken ct) =>
        await CountAsync("""SELECT count(*) FROM "Users" """, ct);

    public async Task<long> CountSourcesTitledAsync(string title, CancellationToken ct) =>
        await CountAsync("""SELECT count(*) FROM "Sources" WHERE "Title" = @title""", ct, ("title", title));

    public async Task<long> CountAsync(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(ct);
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    public async Task ExecuteAsync(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(ct);
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<string>> QueryStringsAsync(string sql, CancellationToken ct)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(ct);
        await using NpgsqlCommand command = new(sql, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct);
        List<string> values = [];
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}