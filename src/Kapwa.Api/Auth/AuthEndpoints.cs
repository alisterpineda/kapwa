using System.Globalization;
using System.Security.Claims;

using Kapwa.Api.Rest;
using Kapwa.Api.Security;
using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Settings;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Kapwa.Api.Auth;

// Who is signed in, whether they are given source files and memos, the version of Kapwa they are signed in to, which only
// someone signed in is told, and the person in the tree they say they are, if any. A session opened with a shared password
// has no user, so its user ID and name are null, and its person is the one its browser sends.
public sealed record MeResponse(
    Guid? UserId, string? UserName, string Role, string Version, bool SourceFiles, bool Memos, Guid? PersonId, bool SharedPassword);

public sealed record PasswordSignIn(string? Password);

public sealed class WebWriteMetadata;

public static class AuthEndpoints
{
    public const string WebSessionPolicy = "WebSession";
    public const string AccountSessionPolicy = "AccountSession";
    public const string OidcScheme = "oidc";

    private const string XsrfCookieName = "XSRF-TOKEN";

    public static IEndpointRouteBuilder MapAuth(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/auth");

        group.MapGet("/login", LoginAsync).AllowAnonymous();
        group.MapGet("/callback", CallbackAsync).AllowAnonymous();
        group.MapGet("/me", MeAsync).RequireWebSession();
        group.MapPost("/logout", LogoutAsync).RequireWebSession();
        // No antiforgery token: it takes JSON alone, which another site cannot send without a CORS policy that would let it.
        group.MapPost("/shared-password", SharedPasswordSignInAsync).AllowAnonymous();

        return app;
    }

    // Only the session cookie opens the endpoint, and a caller without one gets 401, not a redirect to sign in.
    public static RouteHandlerBuilder RequireWebSession(this RouteHandlerBuilder builder) =>
        builder.RequirePolicy(WebSessionPolicy);

    // The tree's reads need the role Guest or above, or public access; refusals answer 401 or 403, never a redirect.
    public static RouteHandlerBuilder RequireTreeRead(this RouteHandlerBuilder builder) =>
        builder.RequirePolicy(KapwaPolicies.TreeRead);

    // A read of what guests and the public are given none of: it needs the role Viewer, Editor or Admin.
    public static RouteHandlerBuilder RequireTreeReadAll(this RouteHandlerBuilder builder) =>
        builder.RequirePolicy(KapwaPolicies.TreeReadAll);

    // A read that is a step of an edit, so only editors and admins may make it: it needs their role but, being a GET, no
    // antiforgery token.
    public static RouteHandlerBuilder RequireTreeWriterRead(this RouteHandlerBuilder builder) =>
        builder.RequirePolicy(KapwaPolicies.TreeWrite);

    // A write needs the role Editor or Admin and the antiforgery token, which the middleware in Program.cs checks for endpoints carrying the marker.
    public static RouteHandlerBuilder RequireTreeWrite(this RouteHandlerBuilder builder) =>
        builder.RequireTreeWriterRead().WithMetadata(new WebWriteMetadata());

    public static RouteHandlerBuilder RequireAdmin(this RouteHandlerBuilder builder) =>
        builder.RequirePolicy(KapwaPolicies.AdminOnly);

    // A caller the policy refuses gets 401 or 403, never a redirect to sign in. The endpoint's own refusals are answered
    // here too, by RestRefusalFilter, so no handler catches its own.
    private static RouteHandlerBuilder RequirePolicy(this RouteHandlerBuilder builder, string policy) =>
        builder.RequireAuthorization(policy).DisableCookieRedirect().AddEndpointFilter<RestRefusalFilter>();

    private static async Task<IResult> LoginAsync(
        string? returnUrl, IAuthenticationSchemeProvider schemes, IWebHostEnvironment environment)
    {
        if (await schemes.GetSchemeAsync(OidcScheme) is null)
        {
            return Results.NotFound();
        }

        string target = SafeReturnUrl(returnUrl, environment);
        return Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/api/auth/callback?returnUrl=" + Uri.EscapeDataString(target) },
            [OidcScheme]);
    }

    private static async Task<IResult> CallbackAsync(
        string? returnUrl,
        HttpContext context,
        ExternalLoginService externalLogins,
        IOptions<GroupOptions> groupOptions,
        SignInManager<User> signIn,
        IWebHostEnvironment environment)
    {
        AuthenticateResult external = await context.AuthenticateAsync(IdentityConstants.ExternalScheme);
        string? subject = external.Principal?.FindFirstValue("sub")
            ?? external.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!external.Succeeded || string.IsNullOrEmpty(subject))
        {
            return Results.Unauthorized();
        }

        User user = await externalLogins.SignInAsync(
            subject,
            external.Principal!.FindFirstValue("preferred_username"),
            external.Principal.FindFirstValue("name"),
            groupOptions.Value.GroupsOf(external.Principal),
            context.RequestAborted);
        await context.SignOutAsync(IdentityConstants.ExternalScheme);

        await signIn.SignInAsync(user, isPersistent: true);
        return Results.Redirect(SafeReturnUrl(returnUrl, environment));
    }

    // A local path, or in Development an absolute localhost URL, since the dev server proxies from another port.
    private static string SafeReturnUrl(string? returnUrl, IWebHostEnvironment environment)
    {
        // A browser drops tabs and line breaks from a URL, which would turn "/<tab>/host" into "//host".
        if (string.IsNullOrEmpty(returnUrl) || returnUrl.Any(char.IsControl))
        {
            return "/";
        }

        if (returnUrl[0] == '/')
        {
            return returnUrl.Length > 1 && returnUrl[1] is '/' or '\\' ? "/" : returnUrl;
        }

        return environment.IsDevelopment()
            && Uri.TryCreate(returnUrl, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "http" or "https"
            && uri.Host == "localhost"
            ? uri.AbsoluteUri
            : "/";
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal user, string? personId, HttpContext context, IAntiforgery antiforgery, InstanceSettings settings,
        PreferencesService preferences, CancellationToken ct)
    {
        AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(
            XsrfCookieName,
            tokens.RequestToken!,
            new CookieOptions { HttpOnly = false, SameSite = SameSiteMode.Lax, IsEssential = true });

        Actor? actor = ActorClaims.SharedPasswordIdOf(user) is null ? ActorClaims.ToWebActor(user) : null;
        AudienceReads reads = (await settings.GetAsync<AccessSettings>(ct)).ReadsOf(ActorClaims.AudienceOf(user));
        return Results.Ok(new MeResponse(
            actor?.UserId,
            actor?.UserName,
            UserRoles.Wire(ActorClaims.RoleOf(user)),
            BuildVersion.Current,
            SourceFiles: reads.SourceFiles,
            Memos: reads.Memos,
            PersonId: await PreferenceEndpoints.SelfPersonIdAsync(user, personId, preferences, ct),
            SharedPassword: actor is null));
    }

    private static async Task<IResult> SharedPasswordSignInAsync(
        PasswordSignIn signIn, HttpContext context, SharedPasswordService sharedPasswords, WrongPasswordLimit limit,
        TimeProvider clock, CancellationToken ct)
    {
        string address = RateLimits.ClientNetwork(context);
        if (!limit.TryBegin(address, out DateTimeOffset attempt, out TimeSpan wait))
        {
            return TooManyAttempts(context.Response, wait);
        }

        SharedPassword? entry = signIn.Password is null ? null : await sharedPasswords.FindAsync(signIn.Password, ct);
        if (entry is null)
        {
            return Results.Json(
                new { code = "wrong_password", message = "That password is not right." }, statusCode: StatusCodes.Status400BadRequest);
        }

        limit.Forgive(address, attempt);
        await context.SignInAsync(
            IdentityConstants.ApplicationScheme,
            SharedPasswordSession.ToPrincipal(entry),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = clock.GetUtcNow() + SharedPasswordSession.Lifetime });
        return Results.NoContent();
    }

    private static IResult TooManyAttempts(HttpResponse response, TimeSpan wait)
    {
        RateLimits.SetRetryAfter(response, wait);
        int minutes = (int)Math.Ceiling(wait.TotalMinutes);
        string howLong = minutes == 1 ? "1 minute" : string.Create(CultureInfo.InvariantCulture, $"{minutes} minutes");
        return Results.Json(
            new { code = "too_many_attempts", message = $"Too many wrong passwords. Try again in {howLong}." },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, IAntiforgery antiforgery, SignInManager<User> signIn)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        await signIn.SignOutAsync();
        return Results.NoContent();
    }
}