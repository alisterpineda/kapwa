using Kapwa.Api.Auth;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUsers(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/users", ListAsync).RequireAdmin();
        app.MapPut("/api/admin/users/{id:guid}/role", SetRoleAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        app.MapPut("/api/admin/users/{id:guid}/person", SetPersonAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record RoleChange(string? Role);

    // The person the user is in the tree, or null for nobody.
    public sealed record PersonDetails(Guid? PersonId);

    // The users list: searched by name, filtered by role, sorted and paged as UserListQuery.Parse reads the address.
    private static async Task<IResult> ListAsync(UserRoleService service, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await service.ListAsync(UserListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> SetRoleAsync(Guid id, RoleChange change, UserRoleService service, CancellationToken ct)
    {
        UserRole role = UserRoles.Parse(change.Role)
            ?? throw new WriteRejectedException("invalid_role", "The role must be admin, editor, viewer, guest or none.");
        await service.SetRoleAsync(id, role, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SetPersonAsync(Guid id, PersonDetails details, PreferencesService preferences, CancellationToken ct)
    {
        await preferences.SetUserPersonAsync(id, details.PersonId, ct);
        return Results.NoContent();
    }
}
