using Kapwa.Core.Settings;

using Microsoft.AspNetCore.Authorization;

namespace Kapwa.Api.Auth;

public sealed class TreeReadRequirement : IAuthorizationRequirement;

// A Guest, Viewer, Editor or Admin may read the tree; while public access is on, anyone may, with or without a session.
public sealed class TreeReadHandler(InstanceSettings settings) : AuthorizationHandler<TreeReadRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, TreeReadRequirement requirement)
    {
        if (KapwaPolicies.ReaderRoles.Split(',').Any(context.User.IsInRole))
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
