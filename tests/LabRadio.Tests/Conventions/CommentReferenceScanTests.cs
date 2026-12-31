// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reads C# source text and reports comments that cite a planning or governance document (the engineering rule
/// "Comments"). Only comment text is examined: the part of a line after <c>//</c> or <c>///</c> that is outside a
/// string or character literal. SPDX header lines are skipped. Known limits: block comments and raw string literals
/// that span lines are not recognised.
/// </summary>
internal static class CommentReferenceScanner
{
    private static readonly Regex s_reference = new(
        @"\b(?i:(?:FR|SC|NFR)-\d{1,3})\b|\bUS\d+\b|\bR\d{1,2}\b|\bT\d{3}\b|\bG[1-4]\b|\bK\d+\b|\bM\d{1,2}\b"
        + @"|\b(?i:(?:spec|plan|research|data-model|quickstart|tasks)\.md)\b|\bcontracts/|\b(?i:contracts/[\w-]+\.md)\b|\b(?i:AGENTS\.md)\b|\bAGENTS\b"
        + @"|\b(?i:rules? \d+(?:\.\d+)+)\b|\b(?i:constitution|lab-radio)\b|§"
        + @"|\b(?i:cases? \d+)\b|\bDecided \d{4}-\d{2}-\d{2}\b",
        RegexOptions.CultureInvariant);

    /// <summary>Returns the comment text of one source line, or an empty string when the line has no comment.</summary>
    public static string CommentText(string line)
    {
        bool inString = false;
        bool verbatim = false;
        bool inChar = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inString)
            {
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            i++;
                        }
                        else
                        {
                            inString = false;
                        }
                    }
                }
                else if (c == '\\')
                {
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
            }
            else if (inChar)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '\'')
                {
                    inChar = false;
                }
            }
            else if (c == '"')
            {
                inString = true;
                verbatim = i > 0 && (line[i - 1] == '@' || (i > 1 && line[i - 1] == '$' && line[i - 2] == '@') || (i > 1 && line[i - 1] == '@' && line[i - 2] == '$'));
            }
            else if (c == '\'')
            {
                inChar = true;
            }
            else if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
            {
                return line[(i + 2)..];
            }
        }

        return string.Empty;
    }

    /// <summary>Returns each planning or governance reference in the comments of the source, as <c>line: match</c>.</summary>
    public static IReadOnlyList<string> References(string source)
    {
        List<string> found = [];
        string[] lines = source.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string comment = CommentText(lines[index]).Trim();
            if (comment.StartsWith("SPDX-", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in s_reference.Matches(comment))
            {
                found.Add(new StringBuilder().Append(index + 1).Append(": ").Append(match.Value).ToString());
            }
        }

        return found;
    }
}

/// <summary>Enforces the "Comments" rule on production, test and test support code.</summary>
public sealed class CommentReferenceScanTests
{
    /// <summary>A comment that cites a planning or governance document is reported; behaviour text is clean.</summary>
    [Theory]
    [InlineData("/// Temp-file sweep (FR-015, FR-041, research.md R12).", 4)]
    [InlineData("/// Picks the episode (FR-031, research.md R7).", 3)]
    [InlineData("/// Deletes leftover temp files under the state root at start-up, before any state writer starts.", 0)]
    [InlineData("/// The replay seed of the workstation replay run (quickstart.md §2).", 2)]
    [InlineData("var x = 1; // see SC-004", 1)]
    [InlineData("var x = 1; // NFR-012 and US3", 2)]
    [InlineData("// T041 adds the sweep", 1)]
    [InlineData("// the K3 check and gate G2", 2)]
    [InlineData("// see AGENTS.md and the constitution", 2)]
    [InlineData("// the lab-radio section", 1)]
    [InlineData("// shapes in contracts/ and data-model.md", 2)]
    [InlineData("// per spec.md, plan.md and tasks.md", 3)]
    [InlineData("// rule R9 applies", 1)]
    [InlineData("/// Contracts/control-routes.md: a case", 1)]
    [InlineData("// see Research.md", 1)]
    [InlineData("// see Spec.md", 1)]
    [InlineData("// fr-015 applies", 1)]
    [InlineData("// FR-1 applies", 1)]
    [InlineData("// AGENTS rule 4.1", 2)]
    [InlineData("// rule 9.1", 1)]
    [InlineData("/// Case 3: the next fetch is 162 min after the attempt.", 1)]
    [InlineData("/// Cases 8 and 9: a 403 stops the source.", 1)]
    [InlineData("// (Decided 2026-12-15)", 1)]
    [InlineData("/// The settings of M1; the M0 margin stays.", 2)]
    [InlineData("// from M11 the sink belongs to the agent", 1)]
    [InlineData("// see case 4", 1)]
    public void References_PlantedComment_ReportsExpectedCount(string line, int expected)
    {
        // Arrange
        string source = line;

        // Act
        IReadOnlyList<string> found = CommentReferenceScanner.References(source);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>Public standards, SPDX headers, string literals and code tokens are not reported.</summary>
    [Theory]
    [InlineData("/// Honours robots.txt (RFC 9309).")]
    [InlineData("/// Timestamps are ISO 8601 in UTC.")]
    [InlineData("// SPDX-" + "FileCopyrightText: The radio-lab contributors")]
    [InlineData("// SPDX-" + "License-Identifier: Apache-2.0")]
    [InlineData("string s = \"FR-015 research.md R12 §2\";")]
    [InlineData("string s = \"a // FR-015\";")]
    [InlineData("string s = @\"C:\\x\"\"// FR-015\";")]
    [InlineData("char quote = '\"'; string s = \"FR-015\";")]
    [InlineData("class K3Clips { }")]
    [InlineData("// K3Clips reads the clip folder")]
    [InlineData("// the G12 and R123 and T12 tokens are not identifiers")]
    [InlineData("// the constitutional court")]
    [InlineData("// the rules of the gate")]
    [InlineData("// a switch case")]
    [InlineData("// the M4A file, an M123 token and the level M")]
    [InlineData("// the decided date is stored")]
    [InlineData("// Microsoft.Agents.AI hosts the agents")]
    [InlineData("/// <summary>Finds <c>tests/fixtures/k3/name</c> above the output folder.</summary>")]
    public void References_AllowedText_ReportsNothing(string line)
    {
        // Arrange
        string source = line;

        // Act
        IReadOnlyList<string> found = CommentReferenceScanner.References(source);

        // Assert
        Assert.Empty(found);
    }

    /// <summary>A comment after code on the same line is examined; the line number is reported.</summary>
    [Fact]
    public void References_CommentAfterCode_ReportsLineNumber()
    {
        // Arrange
        const string Source = "var a = 1;\nvar b = \"x\"; // see FR-015\n";

        // Act
        IReadOnlyList<string> found = CommentReferenceScanner.References(Source);

        // Assert
        Assert.Equal(["2: FR-015"], found);
    }

    /// <summary>No C# file under <c>src/</c> or <c>tests/</c> has a comment that cites a planning or governance document.</summary>
    [Fact]
    public void Repository_Comments_CiteNoPlanningOrGovernanceDocument()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string folder in new[] { "src", "tests" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Split('/').Any(part => part is "bin" or "obj"))
                {
                    continue;
                }

                foreach (string reference in CommentReferenceScanner.References(File.ReadAllText(file)))
                {
                    int split = reference.IndexOf(": ", StringComparison.Ordinal);
                    violations.Add($"{relative}:{reference[..split]}: {reference[(split + 2)..]}");
                }
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} comment reference(s):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output folder.");
    }
}
