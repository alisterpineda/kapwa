namespace Kapwa.Core.Settings;

// Whether an audience is given source files and memos, the kinds of record its settings can keep from it.
public sealed record AudienceReads(bool SourceFiles, bool Memos)
{
    // Null settings are those of an audience that reads everything.
    public static AudienceReads Of(AudienceSettings? settings) => settings is null ? new(true, true) : new(settings.SourceFiles, settings.Memos);
}
