using Kapwa.Core.Batches;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kapwa.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddKapwaCore(this IServiceCollection services, string connectionString, string mediaPath, long maxHoldingFileBytes = MediaLimits.DefaultMaxHoldingFileBytes)
    {
        services.AddDbContext<KapwaDbContext>(options => options.UseNpgsql(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<UserService>();
        services.AddScoped<BatchExecutor>();
        services.TryAddScoped<IReadProjection, PassThroughReadProjection>();
        services.AddScoped<IdentityService>();
        services.AddScoped<EvidenceService>();
        services.AddScoped<ConclusionService>();
        services.AddScoped<LinkService>();
        services.AddScoped<PersonEditService>();
        services.AddScoped<ConclusionEditService>();
        services.AddScoped<CitationEditService>();
        services.AddScoped<CitationSaveService>();
        services.AddScoped<SourceService>();
        services.AddScoped<PersonService>();
        services.AddScoped<PlaceService>();
        services.AddScoped<RepositoryService>();
        services.AddScoped<CitationService>();
        services.AddScoped<TreePeopleReader>();
        services.AddScoped<PedigreeService>();
        services.AddScoped<DescendantsService>();
        services.AddScoped<ExternalIdService>();
        services.AddScoped<SearchService>();
        services.AddScoped<BrowseService>();
        services.AddSingleton<IMediaStorage>(new LocalDiskMediaStorage(mediaPath));
        services.AddSingleton(new MediaLimits(maxHoldingFileBytes));
        services.AddScoped<MediaService>();
        return services;
    }
}