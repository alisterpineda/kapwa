using Kapwa.Core.Model;
using Kapwa.Core.Services;

namespace Kapwa.Api.Setup;

public sealed record SetupRequest(string? UserName, string? ClientName, int? ExpiresDays);

public sealed record SetupResponse(Guid UserId, string UserName, Guid ClientId, string Token, DateTimeOffset ExpiresAt);

public static class SetupEndpoint
{
    private const int DefaultExpiresDays = 365;
    private const int MaxExpiresDays = 3650;

    public static IEndpointRouteBuilder MapSetup(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/setup", HandleAsync).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> HandleAsync(SetupRequest request, SetupService setup, CancellationToken ct)
    {
        int expiresDays = request.ExpiresDays ?? DefaultExpiresDays;
        if (!IsValidName(request.UserName, User.UserNameMaxLength)
            || !IsValidName(request.ClientName, AccessToken.ClientNameMaxLength)
            || expiresDays is < 1 or > MaxExpiresDays)
        {
            return Results.BadRequest();
        }

        SetupResult? result = await setup.CreateFirstUserAsync(
            request.UserName!, request.ClientName!, TimeSpan.FromDays(expiresDays), ct);
        return result is null
            ? Results.Conflict()
            : Results.Ok(new SetupResponse(
                result.User.Id, result.User.UserName, result.Token.Id, result.PlainToken, result.Token.ExpiresAt));
    }

    private static bool IsValidName(string? name, int maxLength) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= maxLength && !name.Any(char.IsControl);
}