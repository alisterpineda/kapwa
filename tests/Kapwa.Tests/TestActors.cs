using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestActors
{
    public static async Task<Actor> ReadWriteAsync(IServiceProvider services, string userName, CancellationToken ct, string clientName = "test")
    {
        TokenService tokens = services.GetRequiredService<TokenService>();
        (string token, _) = await tokens.MintAsync(userName, clientName, TokenScope.ReadWrite, TimeSpan.FromDays(1), ct);
        return (await tokens.ValidateAsync(token, ct))!;
    }

    /// <summary>Creates the user, then mints a read-write token for it and returns the actor that token stands for.</summary>
    public static async Task<Actor> CreateReadWriteAsync(IServiceProvider services, string userName, CancellationToken ct, string clientName = "test")
    {
        await services.GetRequiredService<UserService>().CreateAsync(userName, ct);
        return await ReadWriteAsync(services, userName, ct, clientName);
    }
}