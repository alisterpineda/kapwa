using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

public static class TestTokens
{
    public static async Task<(string Token, User User)> MintAsync(
        KapwaApiFactory factory,
        string clientId = TestJwtIssuer.DefaultAudience,
        TimeSpan? lifetime = null,
        string? userName = null,
        UserRole role = UserRole.Editor,
        IReadOnlyCollection<string>? groups = null)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using IServiceScope serviceScope = factory.Services.CreateScope();
        UserService users = serviceScope.ServiceProvider.GetRequiredService<UserService>();
        UserManager<User> userManager = serviceScope.ServiceProvider.GetRequiredService<UserManager<User>>();

        User user = userName is null
            ? await users.CreateAsync($"user-{Guid.NewGuid()}", ct, role)
            : await serviceScope.ServiceProvider.GetRequiredService<KapwaDbContext>().Users.SingleAsync(u => u.UserName == userName, ct);

        string subject = $"sub-{user.Id:N}";
        if (await userManager.FindByLoginAsync(ExternalLoginService.LoginProvider, subject) is null)
        {
            IdentityResult added = await userManager.AddLoginAsync(
                user, new UserLoginInfo(ExternalLoginService.LoginProvider, subject, "OpenID Connect"));
            if (!added.Succeeded)
            {
                throw new InvalidOperationException(string.Join("; ", added.Errors.Select(e => e.Description)));
            }
        }

        string token = factory.JwtIssuer.IssueToken(
            subject: subject,
            clientId: clientId,
            preferredUserName: user.UserName,
            lifetime: lifetime,
            groups: groups);
        return (token, user);
    }
}
