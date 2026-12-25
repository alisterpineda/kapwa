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
        return app;
    }

    public sealed record RoleChange(string? Role);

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
}
