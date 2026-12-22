// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reads C# test source text and reports breaches of the test style rule.
/// Known limits: text-based, so a test attribute inside a comment or string counts as a test, and nested classes,
/// expression-bodied tests and several attributes on one line are not handled.
/// </summary>
internal static class TestStyleScanner
{
    private static readonly string[] s_phases = ["Arrange", "Act", "Assert"];

    private static readonly Regex s_testAttribute = new(@"^[ \t]*\[(?:Fact|Theory)\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex s_signature = new(@"\b(?<return>void|Task|ValueTask)(?:<(?>[^<>\r\n]+|<(?<depth>)|>(?<-depth>))*(?(depth)(?!))>)?\s+(?<name>\w+)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_classDeclaration = new(@"^[ \t]*(?<mods>(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*)class\s+(?<name>\w+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex s_marker = new(@"^[ \t]*//[ \t]*(?<phase>Arrange & Act|Act & Assert|Arrange|Act|Assert)\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex s_segment = new("^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);
    private static readonly Regex s_public = new(@"\bpublic\b", RegexOptions.CultureInvariant);
    private static readonly Regex s_sealed = new(@"\bsealed\b", RegexOptions.CultureInvariant);

    /// <summary>Returns one <c>&lt;method&gt;: &lt;reason&gt;</c> line per breach found in the source.</summary>
    public static IReadOnlyList<string> Scan(string source)
    {
        List<string> violations = [];
        HashSet<string> reportedClasses = [];
        MatchCollection attributes = s_testAttribute.Matches(source);
        List<Match> classes = [.. s_classDeclaration.Matches(source).Cast<Match>()];

        for (int i = 0; i < attributes.Count; i++)
        {
            int start = attributes[i].Index;
            int end = i + 1 < attributes.Count ? attributes[i + 1].Index : source.Length;
            Match signature = s_signature.Match(source, start);
            if (!signature.Success || signature.Index >= end)
            {
                continue;
            }

            string name = signature.Groups["name"].Value;
            CheckClass(classes.LastOrDefault(c => c.Index < start), reportedClasses, violations);

            string? nameProblem = NameProblem(name, signature.Groups["return"].Value);
            if (nameProblem is not null)
            {
                violations.Add($"{name}: {nameProblem}");
            }

            string region = source[signature.Index..end];
            foreach (string problem in MarkerProblems(region))
            {
                violations.Add($"{name}: {problem}");
            }
        }

        return violations;
    }

    private static void CheckClass(Match? owner, HashSet<string> reported, List<string> violations)
    {
        if (owner is null)
        {
            return;
        }

        string name = owner.Groups["name"].Value;
        string mods = owner.Groups["mods"].Value;
        bool compliant = s_public.IsMatch(mods) && s_sealed.IsMatch(mods);
        if (!compliant && reported.Add(name))
        {
            violations.Add($"{name}: test class must be declared public sealed");
        }
    }

    private static string? NameProblem(string name, string returnType)
    {
        string[] segments = name.Split('_');
        if (segments.Length < 3)
        {
            return $"name has {(segments.Length == 1 ? "one segment" : "two segments")}; expected Subject_Condition_Expected";
        }

        foreach (string segment in segments)
        {
            if (!s_segment.IsMatch(segment))
            {
                return $"segment '{segment}' is not PascalCase (upper-case first, letters and digits only)";
            }
        }

        bool isAsync = returnType != "void";
        if (isAsync != name.EndsWith("Async", StringComparison.Ordinal))
        {
            return isAsync ? "Task or ValueTask method must end with Async" : "void method must not end with Async";
        }

        return null;
    }

    private static List<string> MarkerProblems(string region)
    {
        List<string> phases = [];
        foreach (Match marker in s_marker.Matches(region))
        {
            switch (marker.Groups["phase"].Value)
            {
                case "Arrange & Act":
                    phases.AddRange(["Arrange", "Act"]);
                    break;
                case "Act & Assert":
                    phases.AddRange(["Act", "Assert"]);
                    break;
                default:
                    phases.Add(marker.Groups["phase"].Value);
                    break;
            }
        }

        List<string> problems = [];
        foreach (string phase in s_phases)
        {
            if (!phases.Contains(phase))
            {
                problems.Add($"missing // {phase}");
            }
        }

        if (problems.Count == 0
            && !(phases.IndexOf("Arrange") < phases.IndexOf("Act") && phases.IndexOf("Act") < phases.IndexOf("Assert")))
        {
            problems.Add("comments out of order; expected Arrange, Act, Assert");
        }

        return problems;
    }
}

/// <summary>Enforces the test style rule on every test source file.</summary>
public sealed class TestStyleTests
{
    private static readonly string[] s_full = ["Arrange", "Act", "Assert"];

    /// <summary>A compliant method has no violation.</summary>
    [Fact]
    public void Scan_CompliantMethod_ReportsNothing()
    {
        // Arrange
        string source = Source("Speak_RepeatedText_ReturnsSameIdAsync", s_full, returnType: "async Task");

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>A missing Arrange comment is reported.</summary>
    [Fact]
    public void Scan_MissingArrangeComment_ReportsViolation()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Act", "Assert"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Equal("Subject_Condition_Expected: missing // Arrange", Assert.Single(violations));
    }

    /// <summary>A missing Act comment is reported.</summary>
    [Fact]
    public void Scan_MissingActComment_ReportsViolation()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Arrange", "Assert"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Equal("Subject_Condition_Expected: missing // Act", Assert.Single(violations));
    }

    /// <summary>A missing Assert comment is reported.</summary>
    [Fact]
    public void Scan_MissingAssertComment_ReportsViolation()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Arrange", "Act"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Equal("Subject_Condition_Expected: missing // Assert", Assert.Single(violations));
    }

    /// <summary>Comments in the wrong order are reported.</summary>
    [Fact]
    public void Scan_CommentsOutOfOrder_ReportsViolation()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Act", "Arrange", "Assert"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Contains("out of order", Assert.Single(violations), StringComparison.Ordinal);
    }

    /// <summary>A lower-case segment is reported.</summary>
    [Fact]
    public void Scan_LowerCaseSegment_ReportsViolation()
    {
        // Arrange
        string source = Source("Matching_files_pass", s_full);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Contains("segment 'files' is not PascalCase", Assert.Single(violations), StringComparison.Ordinal);
    }

    /// <summary>A name with one segment is reported.</summary>
    [Fact]
    public void Scan_SingleSegmentName_ReportsViolation()
    {
        // Arrange
        string source = Source("Speak", s_full);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Contains("one segment", Assert.Single(violations), StringComparison.Ordinal);
    }

    /// <summary>A name with fewer than three segments, or a wrong Async suffix, is reported; good names are clean.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="returnType">The return type text.</param>
    /// <param name="expected">The expected violation text, or empty when none.</param>
    [Theory]
    [InlineData("Speak_Returns", "void", "name has two segments")]
    [InlineData("Subject_Condition_Expected", "Task", "Task or ValueTask method must end with Async")]
    [InlineData("Subject_Condition_Expected", "ValueTask", "Task or ValueTask method must end with Async")]
    [InlineData("Subject_Condition_ExpectedAsync", "void", "void method must not end with Async")]
    [InlineData("Subject_Condition_ExpectedAsync", "Task", "")]
    [InlineData("Subject_Condition_ExpectedAsync", "async Task<int>", "")]
    [InlineData("Subject_Condition_Expected", "async Task<IReadOnlyList<string>>", "Task or ValueTask method must end with Async")]
    [InlineData("Subject_Condition_ExpectedAsync", "async Task<IReadOnlyList<string>>", "")]
    [InlineData("Fetch_Returns", "void", "name has two segments")]
    [InlineData("Subject_Condition_Expected", "void", "")]
    public void Scan_NameAndAsyncSuffix_ReportsOnlyBreaches(string method, string returnType, string expected)
    {
        // Arrange
        string source = Source(method, s_full, returnType: returnType);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        if (expected.Length == 0)
        {
            Assert.Empty(violations);
        }
        else
        {
            Assert.Contains(expected, Assert.Single(violations), StringComparison.Ordinal);
        }
    }

    /// <summary>A class that is not sealed is reported.</summary>
    [Fact]
    public void Scan_NonSealedClass_ReportsViolation()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", s_full, "public");

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Equal("SampleTests: test class must be declared public sealed", Assert.Single(violations));
    }

    /// <summary>The combined Arrange and Act comment covers both phases.</summary>
    [Fact]
    public void Scan_ArrangeAndActComment_IsAccepted()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Arrange & Act", "Assert"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The combined Act and Assert comment covers both phases.</summary>
    [Fact]
    public void Scan_ActAndAssertComment_IsAccepted()
    {
        // Arrange
        string source = Source("Subject_Condition_Expected", ["Arrange", "Act & Assert"]);

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>A theory with data attributes between the test attribute and the signature is checked.</summary>
    [Fact]
    public void Scan_TheoryWithInlineData_ChecksTheMethod()
    {
        // Arrange
        string source = Source("bad", s_full, "public sealed", "[Theory]\n    [InlineData(1)]");

        // Act
        IReadOnlyList<string> violations = TestStyleScanner.Scan(source);

        // Assert
        Assert.Contains("one segment", Assert.Single(violations), StringComparison.Ordinal);
    }

    /// <summary>Every test method under the tests folder follows the test style.</summary>
    [Fact]
    public void Repository_TestMethods_FollowTestStyle()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj"))
            {
                continue;
            }

            foreach (string violation in TestStyleScanner.Scan(File.ReadAllText(file)))
            {
                violations.Add($"{relative}: {violation}");
            }
        }

        // Assert
        Assert.True(
            violations.Count == 0,
            $"{violations.Count} test style violation(s):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static string Source(string method, string[] markers, string classModifiers = "public sealed", string attributes = "[Fact]", string returnType = "void")
    {
        StringBuilder builder = new();
        builder.AppendLine($"{classModifiers} class SampleTests");
        builder.AppendLine("{");
        builder.AppendLine($"    {attributes}");
        builder.AppendLine($"    public {returnType} {method}()");
        builder.AppendLine("    {");
        foreach (string marker in markers)
        {
            builder.AppendLine($"        // {marker}");
        }

        builder.AppendLine("    }");
        builder.AppendLine("}");
        return builder.ToString();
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
