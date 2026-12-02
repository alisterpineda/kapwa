using Npgsql;

namespace Kapwa.Tests;

public sealed class TestDb(string connectionString)
{
    private static readonly string[] RecordTables =
    [
        "Sources", "Citations", "EntryNames", "CitationLinks", "RecordPersons", "Claims", "ClaimParticipants", "Persons",
        "PersonNames", "Facts", "FactParticipants", "Relationships", "IdentityLinks", "SupportLinks",
        "Repositories", "Places", "NameParts", "ExternalIds", "Media",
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

    public async Task<long> CountTreesNamedAsync(string name, CancellationToken ct) =>
        await CountAsync("""SELECT count(*) FROM "Trees" WHERE "Name" = @name""", ct, ("name", name));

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