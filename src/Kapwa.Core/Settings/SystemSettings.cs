using System.Text.Json.Serialization;

using Kapwa.Core.Writes;

namespace Kapwa.Core.Settings;

public sealed class SystemSettings : ISettingsArea
{
    public const int SiteNameMax = 60;

    // What the instance is called while no site name is set.
    public const string DefaultSiteName = "Kapwa";

    public static string Key => "system";

    // What the instance calls itself, in the web app's sidebar, start page and browser tab, and as the installed app's name. Unset by default.
    public string? SiteName { get; set; }

    // The name shown: the one set, or the default while none is.
    [JsonIgnore]
    public string ShownSiteName => SiteName ?? DefaultSiteName;

    // The name without the spaces around it, or null for an empty one, which unsets it. Refuses a name that is too long.
    public static string? CheckSiteName(string? siteName)
    {
        string? trimmed = siteName?.Trim();
        TreeWrites.CheckText(trimmed, SiteNameMax);
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
