using Kapwa.Core.Model;
using Kapwa.Core.Settings;

using Microsoft.AspNetCore.Authorization;

namespace Kapwa.Api.Auth;

public sealed class TreeReadRequirement : IAuthorizationRequirement;

// A Viewer, Editor or Admin may read the tree; while public access is on, anyone may, with or without a session.
public sealed class TreeReadHandler(InstanceSettings settings) : AuthorizationHandler<TreeReadRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, TreeReadRequirement requirement)
    {
        if (context.User.IsInRole(nameof(UserRole.Viewer))
            || context.User.IsInRole(nameof(UserRole.Editor))
            || context.User.IsInRole(nameof(UserRole.Admin)))
        {
            context.Succeed(requirement);
            return;
        }

        CancellationToken ct = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if ((await settings.GetAsync<AccessSettings>(ct)).PublicAccess)
        {
            context.Succeed(requirement);
        }
    }
}
