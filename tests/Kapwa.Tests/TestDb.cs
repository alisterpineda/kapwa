using Npgsql;

namespace Kapwa.Tests;

public sealed class TestDb(string connectionString)
{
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