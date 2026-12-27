using System.Security.Claims;

using Kapwa.Core.Model;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using Claim = System.Security.Claims.Claim;

namespace Kapwa.Tests.Integration.Support;

// Test-only endpoints that sign a caller in without an identity provider. They branch with UseWhen,
// since Map moves the path into the path base and the session cookie would be scoped to it.
public sealed class TestSignInStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseWhen(context => context.Request.Path == "/test/sign-in", branch => branch.Run(async context =>
        {
            Guid userId = Guid.Parse(context.Request.Query["userId"].ToString());
            UserManager<User> users = context.RequestServices.GetRequiredService<UserManager<User>>();
            SignInManager<User> signIn = context.RequestServices.GetRequiredService<SignInManager<User>>();
            User user = await users.FindByIdAsync(userId.ToString())
                ?? throw new InvalidOperationException($"No user {userId}.");
            await signIn.SignInAsync(user, isPersistent: false);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }));

        app.UseWhen(context => context.Request.Path == "/test/external-sign-in", branch => branch.Run(async context =>
        {
            // One groups claim per comma-separated value, as the identity provider sends a JSON array.
            IEnumerable<Claim> groups = context.Request.Query["groups"].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(g => new Claim("groups", g));
            string fullName = context.Request.Query["fullName"].ToString();
            IEnumerable<Claim> names = string.IsNullOrWhiteSpace(fullName) ? [] : [new Claim("name", fullName)];
            ClaimsIdentity identity = new(
                [
                    new Claim("sub", context.Request.Query["sub"].ToString()),
                    new Claim("preferred_username", context.Request.Query["name"].ToString()),
                    .. names,
                    .. groups,
                ],
                "test");
            await context.SignInAsync(IdentityConstants.ExternalScheme, new ClaimsPrincipal(identity));
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }));

        next(app);
    };
}