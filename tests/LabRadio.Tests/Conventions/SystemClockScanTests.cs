// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports reads of the system clock in C# source text: <c>DateTime.Now</c>, <c>DateTime.UtcNow</c>,
/// <c>DateTimeOffset.Now</c> and <c>DateTimeOffset.UtcNow</c>. Known limits: text-based, so a match inside a comment or
/// a string is reported too.
/// </summary>
internal static class SystemClockScanner
{
    private static readonly Regex s_systemClock = new(@"\bDateTime(?:Offset)?\.(?:Now|UtcNow)\b", RegexOptions.CultureInvariant);

    /// <summary>Returns each system-clock read in the source, in order.</summary>
    public static IReadOnlyList<string> Reads(string source) =>
        [.. s_systemClock.Matches(source).Select(m => m.Value)];
}

/// <summary>Enforces that production code takes all time from <see cref="TimeProvider"/>.</summary>
public sealed class SystemClockScanTests
{
    /// <summary>Each system-clock read is a violation; a read of the injected time provider is clean.</summary>
    [Theory]
    [InlineData("var now = DateTime.Now;", 1)]
    [InlineData("var now = DateTime.UtcNow;", 1)]
    [InlineData("var now = DateTimeOffset.Now;", 1)]
    [InlineData("var now = DateTimeOffset.UtcNow;", 1)]
    [InlineData("var now = System.DateTimeOffset.UtcNow.AddDays(1);", 1)]
    [InlineData("var airDay = DateTimeOffset.UtcNow.Date;", 1)]
    [InlineData("var now = this._time.GetUtcNow();", 0)]
    [InlineData("var now = time.GetLocalNow();", 0)]
    [InlineData("var nowish = DateTimeOffset.NowValue;", 0)]
    public void Reads_PlantedText_ReportsExpectedCount(string line, int expected)
    {
        // Arrange
        string source = line;

        // Act
        IReadOnlyList<string> found = SystemClockScanner.Reads(source);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>No production file under <c>src/</c> reads the system clock.</summary>
    [Fact]
    public void Repository_ProductionCode_ReadsNoSystemClock()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj"))
            {
                continue;
            }

            foreach (string read in SystemClockScanner.Reads(File.ReadAllText(file)))
            {
                violations.Add($"{relative}: {read}");
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} system-clock read(s):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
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
