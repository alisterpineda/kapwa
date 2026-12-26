using Kapwa.Api.Auth;

namespace Kapwa.Api.Rest;

public static class SharedPasswordEndpoints
{
    public static IEndpointRouteBuilder MapSharedPasswords(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/shared-passwords", ListAsync).RequireAdmin();
        app.MapPost("/api/admin/shared-passwords", CreateAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        app.MapPut("/api/admin/shared-passwords/{id:guid}", UpdateAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        app.MapDelete("/api/admin/shared-passwords/{id:guid}", DeleteAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record SharedPasswordDetails(string? Name, string? Password, string? Role);

    // The list carries the passwords themselves, so no cache may keep it.
    private static async Task<IResult> ListAsync(SharedPasswordService service, HttpResponse response, CancellationToken ct)
    {
        response.Headers.CacheControl = "no-store";
        return Results.Ok(await service.ListAsync(ct));
    }

    private static async Task<IResult> CreateAsync(SharedPasswordDetails details, SharedPasswordService service, CancellationToken ct) =>
        Results.Ok(new { id = await service.CreateAsync(details.Name, details.Password, details.Role, ct) });

    private static async Task<IResult> UpdateAsync(Guid id, SharedPasswordDetails details, SharedPasswordService service, CancellationToken ct)
    {
        await service.UpdateAsync(id, details.Name, details.Password, details.Role, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(Guid id, SharedPasswordService service, CancellationToken ct)
    {
        await service.DeleteAsync(id, ct);
        return Results.NoContent();
    }
}
