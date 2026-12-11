using System.Text.RegularExpressions;

using Xunit;

namespace Kapwa.Tests;

public static partial class RemovedModelTests
{
    private static readonly string[] Substrings =
    [
        "ClaimParticipant", "RecordPerson", "record_person", "record-person", "IdentityLink", "SupportLink",
        "TemplateKey", "SourceTemplate", "IsPrincipal", "InformationQualit", "needsReview",
    ];

    [Fact]
    public static void Nothing_of_the_claim_layer_templates_or_principal_flag_is_left_in_the_source()
    {
        string root = RepositoryRoot.Find();
        List<string> found = OffendingLines(
            root,
            [.. ServerFiles(root), .. WebFiles(root)],
            line => Words().IsMatch(line) || Substrings.Any(s => line.Contains(s, StringComparison.OrdinalIgnoreCase)),
            line => line.Contains("System.Security.Claims", StringComparison.Ordinal));

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    private static readonly string[] OldNames =
    [
        "EntryName", "entryName", "entry_name", "entry-name", "EntrySave", "SavedEntry", "EntryEdit", "EntryList",
        "NewEntry", "InEntry", "EntryFact", "EntryRelationship", "EntryRow", "PerEntry", "StoredEntry", "EntryEdits",
        "ByEntry", "EntryPerson", "EntryEndpoints", "MapEntries", "EntriesAsync", "CitingEntries", "/api/entries",
        "link_entry_names",
    ];

    [Fact]
    public static void No_server_source_file_names_a_citation_an_entry()
    {
        string root = RepositoryRoot.Find();
        string migrations = Path.Combine(root, "src", "Kapwa.Core", "Migrations") + Path.DirectorySeparatorChar;
        string[] files = [.. ServerFiles(root).Where(f => !f.StartsWith(migrations, StringComparison.Ordinal))];

        List<string> found =
        [
            .. files.Where(f => HasAny(Path.GetFileName(f), OldNames)).Select(f => $"{Path.GetRelativePath(root, f)}: the file name"),
            .. OffendingLines(root, files, line => HasAny(line, OldNames) || (EntryWord().IsMatch(line) && !IsAllowedServerEntry(line))),
        ];

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    // What may still say entry in the server source: the entry number, the audit entries and Entity Framework's own names.
    private static readonly string[] AllowedServerEntry =
    [
        "entrynumber", "entry number", "auditentr", "audit entr", "changetracker.entries", "removeemptyentries", "entityentry",
        "propertyentry",
    ];

    private static bool IsAllowedServerEntry(string line) =>
        AllowedServerEntry.Any(s => line.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] OldWebNames =
    [
        "EntryPage", "EntriesPage", "entryPage", "EntryForm", "EntryDraft", "EntryPersons", "DeleteEntry", "deleteEntry",
        "delete-entry", "saveEntry", "entryLocator", "entryId", "appEntry", "/entry/", "entry-list", "entry-form",
        "entry-persons", "entries.page", "\"entry-", "#entry-", "api.entries",
    ];

    [Fact]
    public static void No_web_source_file_names_a_citation_an_entry()
    {
        string root = RepositoryRoot.Find();
        string[] files = [.. WebFiles(root)];
        string[] names = [.. OldNames, .. OldWebNames];

        List<string> found =
        [
            .. files.Select(f => Path.GetRelativePath(root, f)).Where(f => HasAny(f, names)).Select(f => $"{f}: the file path"),
            .. OffendingLines(root, files, line => HasAny(line, names) || (EntryWord().IsMatch(line) && !IsAllowedWebEntry(line)), line => line.Contains("kapwa.entryDraft.", StringComparison.Ordinal)),
        ];

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    // What may still say entry in the web source: the entry number (its label, its JSON name and the locator text), the
    // JavaScript object helpers, and the key an old browser draft was kept under.
    private static readonly string[] AllowedWebEntry =
    [
        "entrynumber", "entry number", "entry-number", "'entry'", "object.entries", "fromentries", "kapwa.entrydraft.",
    ];

    private static bool IsAllowedWebEntry(string line) =>
        AllowedWebEntry.Any(s => line.Contains(s, StringComparison.OrdinalIgnoreCase)) || EntryBeforeDigit().IsMatch(line);

    [GeneratedRegex(@"entr(y|ies)", RegexOptions.IgnoreCase)]
    private static partial Regex EntryWord();

    [GeneratedRegex(@"entr(y|ies) \d", RegexOptions.IgnoreCase)]
    private static partial Regex EntryBeforeDigit();

    private static bool HasAny(string text, string[] names) => names.Any(s => text.Contains(s, StringComparison.Ordinal));

    // The server's own source: the core, the MCP tools and the REST routes, without what a build leaves behind.
    private static IEnumerable<string> ServerFiles(string root)
    {
        string sep = Path.DirectorySeparatorChar.ToString();
        IEnumerable<string> files =
        [
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Core"), "*.cs", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Api", "Mcp"), "*.cs", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Api", "Rest"), "*.cs", SearchOption.AllDirectories),
        ];
        return files.Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"));
    }

    private static IEnumerable<string> WebFiles(string root)
    {
        string app = Path.Combine(root, "src", "Kapwa.Web", "src", "app");
        return [.. Directory.EnumerateFiles(app, "*.ts", SearchOption.AllDirectories), .. Directory.EnumerateFiles(app, "*.html", SearchOption.AllDirectories)];
    }

    // Each line of the files that offends and is not skipped, as "path:line: text".
    private static List<string> OffendingLines(string root, IEnumerable<string> files, Func<string, bool> offends, Func<string, bool>? skip = null)
    {
        List<string> found = [];
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (skip?.Invoke(lines[i]) != true && offends(lines[i]))
                {
                    found.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        return found;
    }

    [GeneratedRegex(
        @"(?<![\p{L}\p{N}_])(claim|claims|promote|principal|godparent|officiant|witness|informant|stance)(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase)]
    private static partial Regex Words();
}