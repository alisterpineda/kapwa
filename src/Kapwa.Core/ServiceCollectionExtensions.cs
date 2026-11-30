using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddKapwaCore(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<KapwaDbContext>(options => options.UseNpgsql(connectionString));
        return services;
    }
}