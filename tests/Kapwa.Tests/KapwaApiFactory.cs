using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kapwa.Tests;

public sealed class KapwaApiFactory(string connectionString, bool enableMcpAuth = true) : WebApplicationFactory<Program>
{
    public string MediaPath { get; } = TestServices.NewMediaPath();

    public long? MaxHoldingFileBytes { get; init; }

    public TestJwtIssuer JwtIssuer { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestSignInStartupFilter>();
            if (enableMcpAuth)
            {
                services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
                {
                    o.Configuration = JwtIssuer.OpenIdConfiguration;
                    o.TokenValidationParameters.ClockSkew = TimeSpan.Zero;
                });
            }
        });

    protected override IHost CreateHost(IHostBuilder builder)
    {
        Dictionary<string, string?> settings = new()
        {
            ["ConnectionStrings:Kapwa"] = connectionString,
            ["Media:Path"] = MediaPath,
        };
        if (MaxHoldingFileBytes is { } cap)
        {
            settings["Media:MaxHoldingFileBytes"] = cap.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (enableMcpAuth)
        {
            settings["McpAuth:Authority"] = JwtIssuer.Issuer;
            settings["McpAuth:Audience"] = JwtIssuer.Audience;
        }

        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(settings));
        return base.CreateHost(builder);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            JwtIssuer.Dispose();
        }
    }
}