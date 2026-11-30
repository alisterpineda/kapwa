using Npgsql;

namespace Kapwa.Tests;

public sealed class TestDb(string connectionString)
{
    public async Task<long> CountUsersAsync(CancellationToken ct) =>
        await CountAsync("""SELECT count(*) FROM "Users" """, ct);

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
}