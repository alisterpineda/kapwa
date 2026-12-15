namespace Kapwa.Core.Settings;

public sealed class AccessSettings : ISettingsArea
{
    public static string Key => "access";

    public bool PublicAccess { get; set; }

    // A row stored before these existed has neither, so they read as these defaults.
    public AudienceSettings Visitors { get; set; } = new() { Level = AudienceSettings.Masked, SourceFiles = false };

    public AudienceSettings Viewers { get; set; } = new();
}
