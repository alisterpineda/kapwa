using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kapwa.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddKapwaCore(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<KapwaDbContext>(options => options.UseNpgsql(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<UserService>();
        services.AddScoped<TokenService>();
        services.AddScoped<SetupService>();
        return services;
    }
}