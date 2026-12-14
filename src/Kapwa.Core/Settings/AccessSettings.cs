namespace Kapwa.Core.Settings;

public sealed class AccessSettings : ISettingsArea
{
    public static string Key => "access";

    public bool PublicAccess { get; set; }
}
