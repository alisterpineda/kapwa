using System.Text.RegularExpressions;

using Kapwa.Core.Writes;

namespace Kapwa.Core.Settings;

// How the user has arranged the home page: a template by name, or widgets of their own choosing. Both are null until they customize it.
public sealed partial class HomePreferences : IPreferencesArea
{
    private const int WidgetsMax = 40;
    private const int WidthMax = 3;

    private static readonly IReadOnlyList<string> Templates = ["research", "family"];

    public static string Key => "home";

    public string? Template { get; set; }

    // In the order drawn.
    public List<HomeWidget>? Widgets { get; set; }

    // Refuses a layout that names no template and lists no widgets, or does both, and a widget no web app could have. A widget
    // this server does not know passes, since the web app may be newer or older.
    public void Check()
    {
        if (Template is null == Widgets is null)
        {
            throw Refused("A home layout is either a template or a list of widgets.");
        }

        TreeWrites.CheckOptionalMember(Template, Templates, "invalid_value", "The template");
        if (Widgets is null)
        {
            return;
        }

        if (Widgets.Count > WidgetsMax)
        {
            throw Refused($"A home layout holds at most {WidgetsMax} widgets.");
        }

        HashSet<string> keys = [];
        foreach (HomeWidget? widget in Widgets)
        {
            if (widget?.Key is not { } key || !WidgetKey().IsMatch(key))
            {
                throw Refused("A widget's key is 1 to 40 lowercase letters or hyphens.");
            }

            if (!keys.Add(key))
            {
                throw Refused("A home layout holds each widget once.");
            }

            if (widget.Width is < 1 or > WidthMax)
            {
                throw Refused($"A widget's width is from 1 to {WidthMax}.");
            }
        }
    }

    private static WriteRejectedException Refused(string message) => new("invalid_value", message);

    [GeneratedRegex(@"\A[a-z-]{1,40}\z")]
    private static partial Regex WidgetKey();
}

// One widget of the home page, and how many columns it takes.
public sealed record HomeWidget(string Key, int Width);
