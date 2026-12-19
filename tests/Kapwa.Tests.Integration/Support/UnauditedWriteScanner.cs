using System.Text.RegularExpressions;

namespace Kapwa.Tests.Integration.Support;

public enum BypassKind
{
    RawSql,
    BulkWrite,
}

public sealed record BypassFinding(BypassKind Kind, int Line, string Text);

public static partial class UnauditedWriteScanner
{
    public static IReadOnlyList<BypassFinding> Scan(string source)
    {
        List<BypassFinding> findings = [];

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

    [GeneratedRegex(@"\b(FromSql\w*|SqlQuery\w*|ExecuteSql\w*)\s*[(<]")]
    private static partial Regex RawSqlCall();

    [GeneratedRegex(@"\b(ExecuteUpdate\w*|ExecuteDelete\w*)\s*[(<]")]
    private static partial Regex BulkWriteCall();
}