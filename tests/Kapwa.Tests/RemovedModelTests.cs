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
        IEnumerable<string> files =
        [
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Core"), "*.cs", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Api", "Mcp"), "*.cs", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Api", "Rest"), "*.cs", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Web", "src", "app"), "*.ts", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(root, "src", "Kapwa.Web", "src", "app"), "*.html", SearchOption.AllDirectories),
        ];

        List<string> found = [];
        foreach (string file in files.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
            && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Contains("System.Security.Claims", StringComparison.Ordinal))
                {
                    continue;
                }

                if (Words().IsMatch(line) || Substrings.Any(s => line.Contains(s, StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {line.Trim()}");
                }
            }
        }

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    [GeneratedRegex(
        @"(?<![\p{L}\p{N}_])(claim|claims|promote|principal|godparent|officiant|witness|informant|stance)(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase)]
    private static partial Regex Words();
}