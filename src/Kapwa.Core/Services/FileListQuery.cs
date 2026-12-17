namespace Kapwa.Core.Services;

public sealed record FileListQuery(
    string? Text = null,
    IReadOnlyList<string>? Types = null,
    IReadOnlyList<Guid>? Repositories = null,
    IReadOnlyList<Guid>? NotRepositories = null,
    IReadOnlyList<Guid>? Sources = null,
    IReadOnlyList<Guid>? NotSources = null,
    string Sort = FileListQuery.ByUploaded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string TypeJpeg = "jpeg";
    public const string TypePng = "png";
    public const string TypeWebp = "webp";
    public const string TypeTiff = "tiff";
    public const string TypePdf = "pdf";
    public const string TypeZip = "zip";
    public const string TypeOther = "other";

    public static readonly IReadOnlyList<string> FileTypes = [TypeJpeg, TypePng, TypeWebp, TypeTiff, TypePdf, TypeZip, TypeOther];

    public const string ByName = "name";
    public const string ByType = "type";
    public const string BySize = "size";
    public const string BySource = "source";
    public const string ByUploaded = "uploaded";

    public static readonly IReadOnlyList<string> Sorts = [ByName, ByType, BySize, BySource, ByUploaded];

    public static FileListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        IReadOnlyList<string> types = ListQuery.Terms(parameters, "type");
        if (types.FirstOrDefault(t => !FileTypes.Contains(t)) is { } badType)
        {
            throw ListQuery.Refused($"The type '{badType}' is not one of: {string.Join(", ", FileTypes)}.");
        }

        string sort = ListQuery.Sort(parameters, Sorts, ByUploaded, defaultDescending: true, out bool descending);
        return new FileListQuery(
            Text: ListQuery.Text(parameters),
            Types: types,
            Repositories: ListQuery.GuidList(parameters, "repository"),
            NotRepositories: ListQuery.GuidList(parameters, "repository.not"),
            Sources: ListQuery.GuidList(parameters, "source"),
            NotSources: ListQuery.GuidList(parameters, "source.not"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
