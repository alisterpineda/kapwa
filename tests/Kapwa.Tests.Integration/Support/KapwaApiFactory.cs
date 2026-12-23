using Kapwa.Api.Live;
using Kapwa.Core.Issues;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kapwa.Tests.Integration.Support;

public sealed class KapwaApiFactory(string connectionString, bool enableMcpAuth = true) : WebApplicationFactory<Program>
{
    public string StoragePath { get; } = TestPaths.NewStoragePath();

    public string MediaPath => Path.Combine(StoragePath, "media");

    public string CachePath => Path.Combine(StoragePath, "cache");

    // Where the media folder keeps the file with this SHA-256.
    public string StoredFilePath(string sha256) => Path.Combine(MediaPath, sha256[..2], sha256);

    public long? MaxHoldingFileBytes { get; init; }

    // Extra configuration, such as the Oidc group settings.
    public IReadOnlyDictionary<string, string?> Settings { get; init; } = new Dictionary<string, string?>();

    // A logger provider the host adds beside its own, for a test that reads what was logged.
    public ILoggerProvider? LoggerProvider { get; init; }

    // The clock the host reads in place of the system's, for a test that moves time.
    public TimeProvider? Clock { get; init; }

    // Whether the host checks the tree for issues by itself, as it does when it runs. Off unless a test asks for it, so a
    // test knows which check it reads and most hosts run none.
    public bool ChecksIssues { get; init; }

    public TestJwtIssuer JwtIssuer { get; } = new();

    // Checks the tree once, in a scope of its own, and answers whether the list of issues changed.
    public async Task<bool> CheckIssuesAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IssueCheck>().RunAsync(ct);
    }

    // Waits until the host has checked the tree with every write so far. For a host that checks by itself.
    public Task IssuesCoveredAsync(CancellationToken ct)
    {
        IssueCheckLoop loop = Services.GetRequiredService<IssueCheckLoop>();
        return Eventually.TrueAsync(() => Task.FromResult(!loop.IsBehind), "No check came to cover every write.", ct);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestSignInStartupFilter>();
            if (!ChecksIssues)
            {
                services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(IssueWorker)));
            }
            if (LoggerProvider is not null)
            {
                services.AddSingleton(LoggerProvider);
            }
            if (Clock is not null)
            {
                services.AddSingleton(Clock);
            }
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
            ["Storage:Path"] = StoragePath,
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

        foreach ((string key, string? value) in Settings)
        {
            settings[key] = value;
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