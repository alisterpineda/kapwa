using System.Text.Json.Serialization;

using Kapwa.Core.Writes;

namespace Kapwa.Core.Settings;

public sealed class SystemSettings : ISettingsArea
{
    public const int SiteNameMax = 60;

    // What the instance is called while no site name is set.
    public const string DefaultSiteName = "Kapwa";

    public const int MapStyleUrlMax = 500;

    // The styles an admin can fill in with one click: OpenFreeMap's, which need no key.
    public const string OpenFreeMapLightStyleUrl = "https://tiles.openfreemap.org/styles/positron";
    public const string OpenFreeMapDarkStyleUrl = "https://tiles.openfreemap.org/styles/dark";

    public static string Key => "system";

    // What the instance calls itself, in the web app's sidebar, start page and browser tab, and as the installed app's name. Unset by default.
    public string? SiteName { get; set; }

    // The name shown: the one set, or the default while none is.
    [JsonIgnore]
    public string ShownSiteName => SiteName ?? DefaultSiteName;

    // Whether pages show maps. Off by default, since a map makes each visitor's browser ask the style's host for it.
    public bool MapsEnabled { get; set; }

    // The address of the MapLibre style JSON maps are drawn with, kept while maps are off. Set whenever they are on.
    public string? MapLightStyleUrl { get; set; }

    // The style for the dark theme, or null to draw the light one there too.
    public string? MapDarkStyleUrl { get; set; }

    // The name without the spaces around it, or null for an empty one, which unsets it. Refuses a name that is too long.
    public static string? CheckSiteName(string? siteName)
    {
        string? trimmed = siteName?.Trim();
        TreeWrites.CheckText(trimmed, SiteNameMax);
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    // The address without the spaces around it, or null for an empty one. Refuses one that is too long or is neither an
    // http or https address nor a path on this site. Two slashes at the start would name another site.
    public static string? CheckMapStyleUrl(string? url)
    {
        string? trimmed = url?.Trim();
        TreeWrites.CheckText(trimmed, MapStyleUrlMax);
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        bool isPath = trimmed[0] == '/'
            && !trimmed.StartsWith("//", StringComparison.Ordinal)
            && !trimmed.StartsWith("/\\", StringComparison.Ordinal);
        bool isWeb = trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!isPath && !(isWeb && Uri.TryCreate(trimmed, UriKind.Absolute, out _)))
        {
            throw new WriteRejectedException(
                "invalid_value", "A map style URL must start with https:// or http://, or be a path on this site that starts with /.");
        }

        return trimmed;
    }

    // Sets how maps are drawn. Refuses to turn them on with no light style.
    public void SetMaps(bool enabled, string? lightStyleUrl, string? darkStyleUrl)
    {
        string? light = CheckMapStyleUrl(lightStyleUrl);
        string? dark = CheckMapStyleUrl(darkStyleUrl);
        if (enabled && light is null)
        {
            throw new WriteRejectedException("invalid_value", "Maps need a light style URL to be turned on.");
        }

        MapsEnabled = enabled;
        MapLightStyleUrl = light;
        MapDarkStyleUrl = dark;
    }
}
