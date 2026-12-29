// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reads C# source text and reports breaches of the engineering rule "Literals and constants".
/// A cast is reported when the decimal literal (digits, point, digits) is on the same line and before the next
/// semicolon, so <c>(int)Math.Round(x, 1.5)</c> is reported, while a cast that computes test input from named
/// values, such as <c>(int)Math.Round(seconds * StoredWav.SampleRate)</c>, is allowed by the rule and clean.
/// Known limits: text-based, so a cast or key literal inside a comment or string is reported too; exponent and
/// <c>.5</c> literals are not recognised; a dotted number such as an IP address on the same line as an integer
/// cast is reported too.
/// A configuration key literal is a string that starts with <c>LabRadio:</c>, <c>OTEL_</c> or <c>Kestrel:</c>.
/// </summary>
internal static class LiteralRulesScanner
{
    private static readonly Regex s_floatCast = new(@"\((?:int|uint|long|ulong|short|ushort|byte|sbyte)\)[^;\r\n]*\b\d+\.\d+", RegexOptions.CultureInvariant);
    private static readonly Regex s_keyLiteral = new("\"(?<key>(?:LabRadio:|OTEL_|Kestrel:)[^\"]*)\"", RegexOptions.CultureInvariant);

    /// <summary>Returns each line that casts an expression holding a floating-point literal to an integer type.</summary>
    public static IReadOnlyList<string> FloatingPointCasts(string source) =>
        [.. s_floatCast.Matches(source).Select(m => m.Value)];

    /// <summary>Returns each configuration key literal in the source, in order.</summary>
    public static IReadOnlyList<string> KeyLiterals(string source) =>
        [.. s_keyLiteral.Matches(source).Select(m => m.Groups["key"].Value)];

    /// <summary>Returns each configuration key literal that occurs more than once across the sources.</summary>
    public static IReadOnlyList<string> RepeatedKeys(IEnumerable<string> sources) =>
        [.. sources.SelectMany(KeyLiterals).GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).Order(StringComparer.Ordinal)];
}

/// <summary>Enforces the "Literals and constants" rule on test and production sources.</summary>
public sealed class LiteralRulesTests
{
    /// <summary>A cast of an expression with a decimal literal is reported; other casts are clean.</summary>
    [Theory]
    [InlineData("int n = 44 + (int)(0.7 * rate);", 1)]
    [InlineData("int gain = (int)(0.5 * episodeLevel);", 1)]
    [InlineData("long n = (long)(1.5 * rate);", 1)]
    [InlineData("int n = (int)Math.Round(rate * 2.0);", 1)]
    [InlineData("int n = 44 + (7 * 4800);", 0)]
    [InlineData("int n = (int)rate;", 0)]
    [InlineData("int n = (int)Math.Round(rate);", 0)]
    [InlineData("double d = 0.7 * rate;", 0)]
    public void FloatingPointCasts_PlantedText_ReportsExpectedCount(string line, int expected)
    {
        // Arrange
        string source = line;

        // Act
        IReadOnlyList<string> found = LiteralRulesScanner.FloatingPointCasts(source);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>A configuration key literal is reported; a constant reference is clean.</summary>
    [Theory]
    [InlineData("values[\"LabRadio:Port\"] = \"1\";", 1)]
    [InlineData("values.Remove(\"LabRadio:Speech:BaseUrl\");", 1)]
    [InlineData("values[HostSettings.PortKey] = \"1\";", 0)]
    [InlineData("values[\"OTEL_EXPORTER_OTLP_ENDPOINT\"] = \"1\";", 1)]
    [InlineData("values.Remove(\"Kestrel:Endpoints\");", 1)]
    [InlineData("string other = \"Labradio\";", 0)]
    [InlineData("string other = \"OTEL\";", 0)]
    [InlineData("string other = \"Kestrel\";", 0)]
    public void KeyLiterals_PlantedText_ReportsExpectedCount(string line, int expected)
    {
        // Arrange
        string source = line;

        // Act
        IReadOnlyList<string> found = LiteralRulesScanner.KeyLiterals(source);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>A key literal used in two sources is reported once; a key used once is clean.</summary>
    [Theory]
    [InlineData("const string A = \"LabRadio:Port\";", "const string B = \"LabRadio:Port\";", 1)]
    [InlineData("const string A = \"LabRadio:Port\"; const string B = \"LabRadio:Port\";", "", 1)]
    [InlineData("const string A = \"LabRadio:Port\";", "const string B = \"LabRadio:StateRoot\";", 0)]
    public void RepeatedKeys_PlantedText_ReportsExpectedCount(string first, string second, int expected)
    {
        // Arrange
        string[] sources = [first, second];

        // Act
        IReadOnlyList<string> repeated = LiteralRulesScanner.RepeatedKeys(sources);

        // Assert
        Assert.Equal(expected, repeated.Count);
    }

    /// <summary>No test file casts an expression with a decimal literal to an integer type.</summary>
    [Fact]
    public void Repository_TestFiles_HaveNoFloatingPointCast()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in SourceFiles(root, "tests").Where(f => !f.EndsWith("LiteralRulesTests.cs", StringComparison.Ordinal)))
        {
            foreach (string cast in LiteralRulesScanner.FloatingPointCasts(File.ReadAllText(file)))
            {
                violations.Add($"{Relative(root, file)}: {cast}");
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} floating-point cast(s):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    /// <summary>No test support code writes a configuration key literal.</summary>
    [Fact]
    public void Repository_TestSupportCode_HasNoKeyLiteral()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in SourceFiles(root, "tests").Where(f => IsSupportCode(Relative(root, f))))
        {
            foreach (string key in LiteralRulesScanner.KeyLiterals(File.ReadAllText(file)))
            {
                violations.Add($"{Relative(root, file)}: \"{key}\"");
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} key literal(s) in test support code:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    /// <summary>Every configuration key literal in production code is declared once.</summary>
    [Fact]
    public void Repository_ProductionCode_DeclaresEachKeyOnce()
    {
        // Arrange
        string root = FindRepositoryRoot();
        IEnumerable<string> sources = SourceFiles(root, "src").Select(File.ReadAllText);

        // Act
        IReadOnlyList<string> repeated = LiteralRulesScanner.RepeatedKeys(sources);

        // Assert
        Assert.True(repeated.Count == 0, $"{repeated.Count} repeated key literal(s):{Environment.NewLine}{string.Join(Environment.NewLine, repeated)}");
    }

    private static bool IsSupportCode(string relative) =>
        relative.StartsWith("tests/LabRadio.Tests/Fakes/", StringComparison.Ordinal)
        || relative.StartsWith("tests/Shared/", StringComparison.Ordinal)
        || (relative.StartsWith("tests/", StringComparison.Ordinal) && relative.Contains("/Support/", StringComparison.Ordinal));

    private static IEnumerable<string> SourceFiles(string root, string folder) =>
        Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Relative(root, f).Split('/').Any(part => part is "bin" or "obj"))
            .Order(StringComparer.Ordinal);

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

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
