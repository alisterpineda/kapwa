using Kapwa.Core.Issues;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kapwa.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddKapwaCore(this IServiceCollection services, string connectionString, StorageFolders folders, long maxHoldingFileBytes = MediaLimits.DefaultMaxHoldingFileBytes)
    {
        // The interceptor is scoped, so each scope's context audits under that scope's write run.
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<KapwaDbContext>((sp, options) => options.UseNpgsql(connectionString).AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<UserService>();
        services.AddScoped<WriteRun>();
        services.AddScoped<TreeWriter>();
        services.AddScoped<TreeWrites>();
        services.TryAddScoped<IReadProjection, MaskingReadProjection>();
        services.AddScoped<ReadAudience>();
        services.AddScoped<IdentityService>();
        services.AddScoped<EvidenceService>();
        services.AddScoped<FactService>();
        services.AddScoped<PersonEditService>();
        services.AddScoped<PersonMergeService>();
        services.AddScoped<RelationshipService>();
        services.AddScoped<AssociationService>();
        services.AddScoped<PossibleMatchService>();
        services.AddScoped<CitationEditService>();
        services.AddScoped<CitationSaveService>();
        services.AddScoped<CitationPatchService>();
        services.AddScoped<SourceService>();
        services.AddScoped<PersonService>();
        services.AddScoped<PersonPhotoService>();
        services.AddScoped<PersonMapService>();
        services.AddScoped<PlaceService>();
        services.AddScoped<PlaceFactsService>();
        services.AddScoped<PlaceMapService>();
        services.AddScoped<RepositoryService>();
        services.AddScoped<CitationService>();
        services.AddScoped<MemoService>();
        services.AddScoped<TreePeopleReader>();
        services.AddScoped<DrawnParentsReader>();
        services.AddScoped<PedigreeService>();
        services.AddScoped<DescendantsService>();
        services.AddScoped<SiblingsService>();
        services.AddScoped<KinshipService>();
        services.AddScoped<SearchService>();
        services.AddScoped<BrowseService>();
        services.AddScoped<PersonListService>();
        services.AddScoped<CitationListService>();
        services.AddScoped<PlaceListService>();
        services.AddScoped<SourceListService>();
        services.AddScoped<RepositoryListService>();
        services.AddScoped<FileListService>();
        services.AddScoped<MemoListService>();
        services.AddScoped<IssueCheck>();
        services.AddSingleton<IssueCheckLoop>();
        services.AddScoped<IssueService>();
        services.AddSingleton(folders);
        services.AddSingleton<IMediaStorage>(new LocalDiskMediaStorage(folders.MediaPath));
        services.AddSingleton<ThumbnailService>(sp => new ThumbnailService(sp.GetRequiredService<IMediaStorage>(), folders));
        services.AddSingleton(new MediaLimits(maxHoldingFileBytes));
        services.AddScoped<MediaService>();
        services.AddScoped<InstanceSettings>();
        services.AddScoped<UserPreferences>();
        services.AddScoped<SelfSuggestions>();
        services.AddScoped<PreferencesService>();
        services.AddScoped<HomeService>();
        services.AddScoped<KeptRecordsService>();
        services.AddScoped<ChangesService>();
        return services;
    }
}