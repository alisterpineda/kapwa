using System.Security.Cryptography;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Kapwa.Tests.Integration.Support;

public sealed class TestJwtIssuer : IDisposable
{
    public const string DefaultIssuer = "https://idp.kapwa.test/realms/kapwa";
    public const string DefaultAudience = "kapwa-mcp";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _signingKey;

    public TestJwtIssuer()
    {
        _signingKey = new RsaSecurityKey(_rsa) { KeyId = "kapwa-test-key" };
        OpenIdConfiguration = new OpenIdConnectConfiguration { Issuer = Issuer };
        OpenIdConfiguration.SigningKeys.Add(
            new RsaSecurityKey(_rsa.ExportParameters(includePrivateParameters: false)) { KeyId = _signingKey.KeyId });
    }

    public string Issuer => DefaultIssuer;

    public string Audience => DefaultAudience;

    public OpenIdConnectConfiguration OpenIdConfiguration { get; }

    public string IssueToken(
        string? subject = null,
        string? clientId = DefaultAudience,
        string? preferredUserName = null,
        TimeSpan? lifetime = null,
        string? issuer = null,
        string? audience = null,
        bool useClientIdClaim = false,
        SecurityKey? signingKey = null,
        IReadOnlyCollection<string>? groups = null)
    {
        DateTime now = DateTime.UtcNow;
        TimeSpan effectiveLifetime = lifetime ?? TimeSpan.FromHours(1);
        DateTime expires = now + effectiveLifetime;
        DateTime notBefore = effectiveLifetime > TimeSpan.Zero ? now : expires - TimeSpan.FromMinutes(5);

        Dictionary<string, object> claims = [];
        if (subject is not null)
        {
            claims["sub"] = subject;
        }

        if (clientId is not null)
        {
            claims[useClientIdClaim ? "client_id" : "azp"] = clientId;
        }

        if (preferredUserName is not null)
        {
            claims["preferred_username"] = preferredUserName;
        }

        if (groups is not null)
        {
            claims["groups"] = groups.ToArray();
        }

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = issuer ?? Issuer,
            Audience = audience ?? Audience,
            NotBefore = notBefore,
            IssuedAt = notBefore,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(signingKey ?? _signingKey, SecurityAlgorithms.RsaSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public void Dispose() => _rsa.Dispose();
}
