using System.Security.Claims;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using Claim = System.Security.Claims.Claim;

namespace Kapwa.Api.Auth;

// A session opened with a shared password. It has the role of the entry and no user: it carries no name and no
// NameIdentifier, so nothing takes it for an account. It is held in the same cookie as an account's session.
public static class SharedPasswordSession
{
    public const string IdClaim = "kapwa:shared_password";
    public const string StampClaim = "kapwa:shared_password_stamp";

    // How long a session lasts without a visit.
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    public static ClaimsPrincipal ToPrincipal(SharedPassword entry)
    {
        ClaimsIdentity identity = new(
            [
                new Claim(IdClaim, entry.Id.ToString()),
                new Claim(StampClaim, entry.Stamp.ToString()),
                // The antiforgery token is bound to this claim. Without it the token would be bound to every claim, the
                // role among them, and a sign-out after the role changed would be refused.
                new Claim("sub", entry.Id.ToString()),
            ],
            IdentityConstants.ApplicationScheme);
        return new ClaimsPrincipal(identity);
    }

    // An account's session is checked by Identity, which looks for its user and ends a session without one after half an
    // hour. A shared password's session has no user: it lasts while the entry is there with the password it was opened
    // with, which is checked on every request.
    public static async Task ValidateAsync(
        CookieValidatePrincipalContext context, Func<CookieValidatePrincipalContext, Task> validateAccount)
    {
        if (ActorClaims.SharedPasswordIdOf(context.Principal) is not Guid id)
        {
            await validateAccount(context);
            return;
        }

        KapwaDbContext db = context.HttpContext.RequestServices.GetRequiredService<KapwaDbContext>();
        if (!Guid.TryParse(context.Principal!.FindFirst(StampClaim)?.Value, out Guid stamp)
            || !await db.SharedPasswords.AnyAsync(s => s.Id == id && s.Stamp == stamp, context.HttpContext.RequestAborted))
        {
            context.RejectPrincipal();
        }
    }

    // An account's session is renewed on a visit past half its time, so it can end well before that much time without a
    // visit. A shared password's session is for people who visit now and then, so it is renewed on a visit once it is a
    // day old.
    public static Task CheckSlidingExpiration(CookieSlidingExpirationContext context)
    {
        if (ActorClaims.SharedPasswordIdOf(context.Principal) is not null)
        {
            context.ShouldRenew = context.ElapsedTime >= TimeSpan.FromDays(1);
        }

        return Task.CompletedTask;
    }
}
