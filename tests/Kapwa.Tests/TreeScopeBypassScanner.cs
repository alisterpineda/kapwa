using System.Text.RegularExpressions;

namespace Kapwa.Tests;

public enum BypassKind
{
    FilterBypass,
    RawSql,
    BulkWrite,
}

public sealed record BypassFinding(BypassKind Kind, int Line, string Text);

public static partial class TreeScopeBypassScanner
{
    public static IReadOnlyList<BypassFinding> Scan(string source)
    {
        List<BypassFinding> findings = [];

        foreach (Match match in IgnoreFiltersCall().Matches(source))
        {
            string arguments = Regex.Replace(match.Groups["args"].Value, @"\s+", "");
            if (arguments != "[QueryFilterNames.SoftDelete]")
            {
                findings.Add(new BypassFinding(BypassKind.FilterBypass, LineOf(source, match.Index), match.Value));
            }
        }

        foreach (Match match in RawSqlCall().Matches(source))
        {
            findings.Add(new BypassFinding(BypassKind.RawSql, LineOf(source, match.Index), match.Value));
        }

        foreach (Match match in BulkWriteCall().Matches(source))
        {
            findings.Add(new BypassFinding(BypassKind.BulkWrite, LineOf(source, match.Index), match.Value));
        }

        return findings;
    }

    private static int LineOf(string source, int index) => source.AsSpan(0, index).Count('\n') + 1;

    [GeneratedRegex(@"IgnoreQueryFilters\s*\((?<args>[^)]*)\)")]
    private static partial Regex IgnoreFiltersCall();

    [GeneratedRegex(@"\b(FromSql\w*|SqlQuery\w*|ExecuteSql\w*)\s*[(<]")]
    private static partial Regex RawSqlCall();

    [GeneratedRegex(@"\b(ExecuteUpdate\w*|ExecuteDelete\w*)\s*[(<]")]
    private static partial Regex BulkWriteCall();
}