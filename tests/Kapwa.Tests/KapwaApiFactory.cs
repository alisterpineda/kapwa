using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kapwa.Tests;

public sealed class KapwaApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    public string MediaPath { get; } = TestServices.NewMediaPath();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, TestSignInStartupFilter>());

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:Kapwa"] = connectionString, ["Media:Path"] = MediaPath }));
        return base.CreateHost(builder);
    }
}