using System.Text.Json.Serialization;

namespace Kapwa.Core.Settings;

public sealed class AccessSettings : ISettingsArea
{
    public static string Key => "access";

    public bool PublicAccess { get; set; }

    // A stored row is read onto these defaults, so an audience, or a setting of one, that the row was stored without keeps the
    // default of that audience.
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public AudienceSettings Public { get; set; } = new() { Level = AudienceSettings.Masked, SourceFiles = false };

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public AudienceSettings Guests { get; set; } = new() { Level = AudienceSettings.Masked };

    // People who died within this many years count as living. Unset by default, and by a row stored before it existed.
    public int? RecentDeathYears { get; set; }

    // Whether the public and guests are also shown in full those with no date of death whose own facts and close family
    // put their birth more than 110 years ago. Off by default, and by a row stored before it existed: only a recorded death,
    // birth or baptism then counts.
    public bool InfersDeaths { get; set; }

    // The settings of one audience; null for the one that reads everything.
    public AudienceSettings? For(Audience audience) => audience switch
    {
        Audience.Full => null,
        Audience.Guest => Guests,
        _ => Public,
    };

    // Whether the audience is given source files and memos. The public is given neither while public access is off.
    public AudienceReads ReadsOf(Audience audience) =>
        audience == Audience.Public && !PublicAccess ? new(SourceFiles: false, Memos: false) : AudienceReads.Of(For(audience));
}
