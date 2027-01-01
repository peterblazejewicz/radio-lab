// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports elapsed-time arithmetic on wall-clock instants in C# source text. A wall-clock instant is a <c>GetUtcNow()</c> call, a
/// property declared <c>=&gt; ….GetUtcNow();</c>, or a name that the same file assigns from either. Reported: such an instant
/// followed by <c>+</c>, <c>+=</c> or an <c>Add…(</c> call (a deadline), and such an instant followed by <c>-</c> and a plain name (an
/// elapsed time since a stored instant). Comments, string literals and character literals are blanked before the match. Known
/// limits: text-based, so an instant passed in from another file or held in a pattern variable is not seen as one, a wall-clock
/// instant minus a plain name that holds a duration is reported, and a deadline compared without arithmetic is not seen.
/// </summary>
internal static class WallClockDeadlineScanner
{
    private const string Call = @"\bGetUtcNow\s*\(\s*\)";
    private static readonly Regex s_readProperty = new(@"\b(\w+)\s*=>\s*(?:[\w.]+\.)?GetUtcNow\s*\(\s*\)\s*;", RegexOptions.CultureInvariant);
    private static readonly Regex s_whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Returns each finding in the source, as <c>line: text</c>.</summary>
    public static IReadOnlyList<string> Findings(string source)
    {
        string code = TestTimingScanner.BlankCommentsAndLiterals(source);
        HashSet<string> reads = [.. s_readProperty.Matches(code).Select(m => m.Groups[1].Value)];
        string read = Instant(reads);
        Regex assignment = new(@"(?:\bthis\.|(?<![\w.]))(@?\w+)\s*=\s*(?:[\w.]+\.)?" + read + @"\s*[;,)}]", RegexOptions.CultureInvariant);
        HashSet<string> stored = [.. assignment.Matches(code).Select(m => m.Groups[1].Value)];
        string instant = Instant([.. reads, .. stored]);
        Regex finding = new(instant + @"\s*(?:\+(?!\+)|\.Add\w*\s*\(|-\s*(?:\bthis\.|(?<![\w.]))@?\w+\b(?!\s*[.(\[]))", RegexOptions.CultureInvariant);
        return [.. finding.Matches(code).Select(m => $"{LineOf(code, m.Index)}: {s_whitespace.Replace(m.Value, " ")}")];
    }

    /// <summary>Returns a pattern for a <c>GetUtcNow()</c> call or one of the names, alone or after <c>this.</c>.</summary>
    private static string Instant(IEnumerable<string> names) =>
        "(?:" + Call + string.Concat(names.Select(name => @"|(?:\bthis\.|(?<![\w.]))" + Regex.Escape(name) + @"\b")) + ")";

    private static int LineOf(string code, int index) => code.AsSpan(0, index).Count('\n') + 1;
}

/// <summary>Enforces that a wait or an elapsed time in production code is measured on the monotonic clock, not on the wall clock.</summary>
public sealed class WallClockDeadlineScanTests
{
    /// <summary>
    /// Production files whose wall-clock instants plus or minus a duration are schedule times or instants kept in a state file across
    /// restarts, with the number of findings each holds. A changed count fails the scan, so a new finding in one of these files is
    /// reviewed too.
    /// </summary>
    private static readonly Dictionary<string, int> s_allowed = new(StringComparer.Ordinal)
    {
        // The ages at which files go are compared with the ends of blocks and the write times of files, wall-clock instants kept across restarts.
        ["src/LabRadio.Director.Host/Programme/StateCleanup.cs"] = 2,

        // The window of the gate drop rates starts on the scale of the row times kept in the gate result log.
        ["src/LabRadio.Director.Host/Gate/GateResultIndex.cs"] = 1,

        // The age at which the whole records of a programme leave the memory is on the scale of the record times kept in the as-run log.
        ["src/LabRadio.Director.Host/Playout/AsRunIndex.cs"] = 1,

        // The end of a silence is on the scale of its start, which can come from the as-run log or the write time of a file; what this process adds to it is monotonic.
        ["src/LabRadio.Director.Host/Playout/SilenceRecorder.cs"] = 1,

        // After a failed attempt the next fetch is an instant on the same scale as the next fetch time in the fetch state.
        ["src/LabRadio.Director.Host/Source/FeedSourceService.cs"] = 1,

        // The next fetch, the backoff end and the next request (Crawl-delay spacing) are instants kept in the fetch state across restarts.
        ["src/LabRadio.Director.Host/Source/FetchEtiquette.cs"] = 14,

        // The next request, the backoff end and the robots.txt read time are instants kept in the clip fetch state across runs.
        ["src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs"] = 6,

        // The clean-up cut-off is compared with the write times of stored files, which are wall-clock instants kept across restarts.
        ["src/LabRadio.Speech.Host/Storage/AudioStore.cs"] = 1,
    };

    /// <summary>A deadline built from a wall-clock read, and an elapsed time measured from a wall-clock start, are reported.</summary>
    [Theory]
    [InlineData("DateTimeOffset deadline = time.GetUtcNow() + clock.SyncWait;", 1)]
    [InlineData("DateTimeOffset deadline = this._time.GetUtcNow()\n    + writer.HealthWait;", 1)]
    [InlineData("DateTimeOffset deadline = time.GetUtcNow().AddSeconds(30);", 1)]
    [InlineData("DateTimeOffset deadline = time.GetUtcNow().Add(wait);", 1)]
    [InlineData("DateTimeOffset now = time.GetUtcNow();\nDateTimeOffset deadline = now + wait;", 1)]
    [InlineData("DateTimeOffset started = time.GetUtcNow();\nTimeSpan elapsed = time.GetUtcNow() - started;", 1)]
    [InlineData("this._startedAt = this._time.GetUtcNow();\nif (this._time.GetUtcNow() - this._startedAt >= limit) { }", 1)]
    [InlineData("private DateTimeOffset Now => this._time.GetUtcNow();\nbool due = this.Now - ended >= limit;", 1)]
    [InlineData("private DateTimeOffset Now => this._time.GetUtcNow();\nthis._lastEnded = this.Now;\nbool late = this._lastEnded + limit < other;", 1)]
    [InlineData("DateTimeOffset retryAt = time.GetUtcNow() + feed.EnclosureWait;", 1)]
    [InlineData("DateTimeOffset deadline = time.GetUtcNow();\ndeadline += wait;", 1)]
    public void Findings_PlantedText_ReportsExpectedCount(string source, int expected)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = WallClockDeadlineScanner.Findings(text);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>
    /// A timestamp, a wait until a scheduled instant, a cut-off against an external instant, the monotonic clock, comments and literals
    /// are not reported.
    /// </summary>
    [Theory]
    [InlineData("AsRunEntry entry = new(id, time.GetUtcNow(), outcome);")]
    [InlineData("TimeSpan wait = order.StartAt - this._time.GetUtcNow();")]
    [InlineData("if (this._time.GetUtcNow() > order.HardOutAt) { }")]
    [InlineData("DateTimeOffset oldest = this._time.GetUtcNow() - feed.MaxItemAge;")]
    [InlineData("DateTimeOffset now = time.GetUtcNow();\nif (now - inUse.FetchedAt >= RobotsCache.ReadAge) { }")]
    [InlineData("DateOnly day = clock.LocalDay(time.GetUtcNow());")]
    [InlineData("long started = time.GetTimestamp();\nTimeSpan left = wait - time.GetElapsedTime(started);")]
    [InlineData("// the deadline was time.GetUtcNow() + wait")]
    [InlineData("/* DateTimeOffset now = time.GetUtcNow(); now + wait */")]
    [InlineData("string s = \"time.GetUtcNow() + wait\";")]
    [InlineData("DateTimeOffset now = time.GetUtcNow();\nnow++;")]
    [InlineData("DateTimeOffset now = time.GetUtcNow();\nnow--;\nnow -= step;")]
    [InlineData("DateTimeOffset now = time.GetUtcNow();\nint next = count + 1;\nstring nowText = now.ToString(format);")]
    public void Findings_AllowedText_ReportsNothing(string source)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = WallClockDeadlineScanner.Findings(text);

        // Assert
        Assert.Empty(found);
    }

    /// <summary>The line and the text of each finding are reported, counted after a multi-line comment.</summary>
    [Fact]
    public void Findings_DeadlineAfterBlockComment_ReportsLineAndText()
    {
        // Arrange
        const string Source = "/* one\ntwo */\nDateTimeOffset deadline = time.GetUtcNow() + wait;\n";

        // Act
        IReadOnlyList<string> found = WallClockDeadlineScanner.Findings(Source);

        // Assert
        Assert.Equal(["3: GetUtcNow() +"], found);
    }

    /// <summary>No production file under <c>src/</c> holds a finding outside the allow-list, and each allowed file holds its listed count.</summary>
    [Fact]
    public void Repository_ProductionCode_MeasuresNoElapsedTimeOnWallClock()
    {
        // Arrange
        string root = FindRepositoryRoot();
        Dictionary<string, List<string>> byFile = new(StringComparer.Ordinal);
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj"))
            {
                continue;
            }

            IReadOnlyList<string> found = WallClockDeadlineScanner.Findings(File.ReadAllText(file));
            if (found.Count > 0)
            {
                byFile[relative] = [.. found];
            }
        }

        foreach ((string file, List<string> found) in byFile)
        {
            if (s_allowed.GetValueOrDefault(file) != found.Count)
            {
                violations.AddRange(found.Select(f => $"{file}: {f}"));
            }
        }

        foreach ((string file, int count) in s_allowed)
        {
            if (!byFile.ContainsKey(file))
            {
                violations.Add($"{file}: allowed {count}, found 0");
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} wall-clock elapsed-time finding(s) or stale allow-list entries:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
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
