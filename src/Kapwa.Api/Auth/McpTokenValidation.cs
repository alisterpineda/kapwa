using System.Security.Claims;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Kapwa.Api.Auth;

public static class McpTokenValidation
{
    public static async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        string? subject = context.Principal?.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject))
        {
            context.Fail("The token does not carry a subject.");
            return;
        }

        string? clientId = context.Principal?.FindFirstValue("azp")
            ?? context.Principal?.FindFirstValue("client_id");
        if (!IsValidClientId(clientId))
        {
            context.Fail("The token does not carry a valid client ID.");
            return;
        }

        string? preferredUserName = context.Principal?.FindFirstValue("preferred_username");
        IServiceProvider services = context.HttpContext.RequestServices;
        IReadOnlyCollection<string> groups = services.GetRequiredService<IOptions<GroupOptions>>().Value.GroupsOf(context.Principal);
        ExternalLoginService externalLogins = services.GetRequiredService<ExternalLoginService>();
        User user = await externalLogins.ResolveAsync(subject, preferredUserName, groups, context.HttpContext.RequestAborted);

        context.Principal = ActorClaims.ToPrincipal(
            new Actor(user.Id, user.UserName!, clientId!),
            JwtBearerDefaults.AuthenticationScheme);
    }

    private static bool IsValidClientId(string? clientId) =>
        !string.IsNullOrWhiteSpace(clientId)
        && clientId.Length <= Actor.ClientIdMaxLength
        && !clientId.Any(char.IsControl)
        && !Actor.IsReservedClientId(clientId);
}
