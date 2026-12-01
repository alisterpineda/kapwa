namespace Kapwa.Core.Templates;

public sealed record SourceTemplate(string Key, int Version, string Level, IReadOnlyList<string> Fields);

public static class SourceTemplates
{
    public const string SourceLevel = "source";
    public const string CitationLevel = "citation";

    public static IReadOnlyList<SourceTemplate> All { get; } =
    [
        new("parish_register", 1, SourceLevel, ["parish", "province", "diocese", "heldBy", "item"]),
        new("baptism_entry", 1, CitationLevel, ["printedNumber", "marginName", "birthOrder", "parentsResidence", "feeCura", "feeIglesia", "indexedAs", "signedBy"]),
        new("marriage_entry", 1, CitationLevel, ["marginNames", "feeCura", "feeOther", "feeIglesia", "groomAge", "brideAge", "groomStatus", "brideStatus", "banns", "indexedAs", "signedBy"]),
    ];

    public static SourceTemplate? Find(string key) => All.FirstOrDefault(t => t.Key == key);
}