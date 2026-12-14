using Kapwa.Api.Auth;
using Kapwa.Core.Model;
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

    public sealed record UserList(bool RolesFromGroups, IReadOnlyList<UserRoleService.UserRow> Users);

    public sealed record RoleChange(string? Role);

    private static async Task<IResult> ListAsync(UserRoleService service, CancellationToken ct) =>
        Results.Ok(new UserList(service.RolesFromGroups, await service.ListAsync(ct)));

    private static async Task<IResult> SetRoleAsync(Guid id, RoleChange change, UserRoleService service, CancellationToken ct)
    {
        UserRole role = Enum.GetValues<UserRole>().Cast<UserRole?>().FirstOrDefault(r => UserRoles.Wire(r!.Value) == change.Role)
            ?? throw new WriteRejectedException("invalid_role", "The role must be admin, editor, viewer or none.");
        await service.SetRoleAsync(id, role, ct);
        return Results.NoContent();
    }
}
