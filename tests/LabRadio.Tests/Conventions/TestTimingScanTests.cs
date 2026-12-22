// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports real-time limits in C# test source text:
/// a <c>Wait</c>, <c>WaitAsync</c>, <c>WaitOne</c>, <c>Join</c>, <c>ForceFlush</c> or <c>Shutdown</c> call or declaration whose
/// argument list holds a time span; any <c>CancelAfter</c> call; a <c>CancellationTokenSource</c> constructor with exactly one
/// argument (a delay with no time provider); a <c>Task.WhenAny</c> call with a <c>Delay</c> call among its arguments; an assignment to
/// a member named <c>Timeout</c> (as on <c>HttpClient</c>); and any use of <c>Stopwatch</c>. An argument holds a time span when it
/// names <c>TimeSpan</c>, starts with an integer literal (a millisecond count), names an identifier that the same file declares with
/// the type <c>TimeSpan</c>, or names an identifier that ends in <c>Limit</c> or <c>Timeout</c>. <c>Timeout.Infinite</c> and
/// <c>Timeout.InfiniteTimeSpan</c> are no limit: they are blanked from an argument list before the check, and are the one value an
/// assignment to <c>Timeout</c> may take. Comments, string literals and character literals are blanked before the match. Known
/// limits: text-based, so a time span that comes from another file under a name with neither ending is not seen, a delay task held
/// in a variable before <c>Task.WhenAny</c> is not seen, and a string inside an interpolation hole ends the blanked string early.
/// </summary>
internal static class TestTimingScanner
{
    private static readonly Regex s_timedCall = new(@"\b(?:Wait|WaitAsync|WaitOne|Join|ForceFlush|Shutdown)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_cancelAfter = new(@"\bCancelAfter\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_tokenSource = new(@"\bnew\s+(?:System\.Threading\.)?CancellationTokenSource\s*\(|\bCancellationTokenSource\s+@?\w+\s*=\s*new\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_whenAny = new(@"\bWhenAny\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_delayCall = new(@"\bDelay\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_timeoutAssignment = new(@"\bTimeout\s*=(?!=)\s*(?<value>[^,;}\r\n]*)", RegexOptions.CultureInvariant);
    private static readonly Regex s_infinite = new(@"\b(?:System\.Threading\.)?Timeout\.Infinite(?:TimeSpan)?\b", RegexOptions.CultureInvariant);
    private static readonly Regex s_stopwatch = new(@"\bStopwatch\b", RegexOptions.CultureInvariant);
    private static readonly Regex s_timeSpanName = new(@"\bTimeSpan\??\s+(@?\w+)", RegexOptions.CultureInvariant);
    private static readonly Regex s_timeSpanText = new(@"\bTimeSpan\b|^\s*\d|\b\w*(?:Limit|Timeout)\b", RegexOptions.CultureInvariant);

    /// <summary>Returns each real-time limit in the source, as <c>line: text</c>.</summary>
    public static IReadOnlyList<string> Limits(string source)
    {
        string code = BlankCommentsAndLiterals(source);
        HashSet<string> timeSpanNames = [.. s_timeSpanName.Matches(code).Select(m => m.Groups[1].Value)];
        List<(int Index, string Text)> found = [];
        void AddCalls(Regex call, Func<string, bool> isLimit)
        {
            foreach (Match match in call.Matches(code))
            {
                string arguments = ArgumentList(code, match.Index + match.Length);
                if (isLimit(s_infinite.Replace(arguments, string.Empty)))
                {
                    found.Add((match.Index, match.Value + arguments + ")"));
                }
            }
        }

        AddCalls(s_timedCall, arguments => s_timeSpanText.IsMatch(arguments) || timeSpanNames.Any(name => Regex.IsMatch(arguments, @"\b" + Regex.Escape(name) + @"\b", RegexOptions.CultureInvariant)));
        AddCalls(s_cancelAfter, arguments => !string.IsNullOrWhiteSpace(arguments));
        AddCalls(s_tokenSource, arguments => !string.IsNullOrWhiteSpace(arguments) && TopLevelArgumentCount(arguments) == 1);
        AddCalls(s_whenAny, s_delayCall.IsMatch);
        found.AddRange(s_timeoutAssignment.Matches(code)
            .Where(m => !string.IsNullOrWhiteSpace(s_infinite.Replace(m.Groups["value"].Value, string.Empty)))
            .Select(m => (m.Index, m.Value.TrimEnd())));
        found.AddRange(s_stopwatch.Matches(code).Select(m => (m.Index, m.Value)));
        return [.. found.OrderBy(f => f.Index).Select(f => new StringBuilder().Append(LineOf(code, f.Index)).Append(": ").Append(f.Text).ToString())];
    }

    /// <summary>Returns the source with every comment, string literal and character literal replaced by spaces; line breaks stay.</summary>
    public static string BlankCommentsAndLiterals(string source)
    {
        StringBuilder code = new(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            int end = LiteralOrCommentEnd(source, i);
            if (end == i)
            {
                code.Append(source[i]);
                i++;
                continue;
            }

            foreach (char c in source.AsSpan(i, end - i))
            {
                code.Append(c is '\n' or '\r' ? c : ' ');
            }

            i = end;
        }

        return code.ToString();
    }

    /// <summary>Returns the end of a comment or literal that starts at <paramref name="start"/>, or <paramref name="start"/> when none starts there.</summary>
    private static int LiteralOrCommentEnd(string s, int start)
    {
        if (At(s, start, "//"))
        {
            int newline = s.IndexOf('\n', start);
            return newline < 0 ? s.Length : newline;
        }

        if (At(s, start, "/*"))
        {
            int close = s.IndexOf("*/", start + 2, StringComparison.Ordinal);
            return close < 0 ? s.Length : close + 2;
        }

        int quote = start;
        while (quote < s.Length && s[quote] is '$' or '@')
        {
            quote++;
        }

        if (quote < s.Length && s[quote] == '\'' && quote == start)
        {
            return QuotedEnd(s, quote, '\'', verbatim: false);
        }

        if (quote >= s.Length || s[quote] != '"')
        {
            return start;
        }

        int quotes = 0;
        while (quote + quotes < s.Length && s[quote + quotes] == '"')
        {
            quotes++;
        }

        if (quotes >= 3)
        {
            string fence = new('"', quotes);
            int close = s.IndexOf(fence, quote + quotes, StringComparison.Ordinal);
            return close < 0 ? s.Length : close + quotes;
        }

        return QuotedEnd(s, quote, '"', verbatim: s.AsSpan(start, quote - start).Contains('@'));
    }

    /// <summary>Returns the index after the closing quote of a regular, verbatim or character literal that opens at <paramref name="open"/>.</summary>
    private static int QuotedEnd(string s, int open, char quote, bool verbatim)
    {
        int i = open + 1;
        while (i < s.Length)
        {
            char c = s[i];
            if (verbatim && c == quote && i + 1 < s.Length && s[i + 1] == quote)
            {
                i += 2;
            }
            else if (!verbatim && c == '\\')
            {
                i += 2;
            }
            else if (c == quote || (!verbatim && c == '\n'))
            {
                return i + 1;
            }
            else
            {
                i++;
            }
        }

        return s.Length;
    }

    /// <summary>Returns the text between an opening parenthesis (just before <paramref name="start"/>) and its closing parenthesis.</summary>
    private static string ArgumentList(string code, int start)
    {
        int depth = 1;
        int i = start;
        while (i < code.Length)
        {
            if (code[i] == '(')
            {
                depth++;
            }
            else if (code[i] == ')' && --depth == 0)
            {
                break;
            }

            i++;
        }

        return code[start..i];
    }

    /// <summary>Returns the number of arguments in an argument list: its commas outside nested brackets, plus one.</summary>
    private static int TopLevelArgumentCount(string arguments)
    {
        int depth = 0;
        int count = 1;
        foreach (char c in arguments)
        {
            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                count++;
            }
        }

        return count;
    }

    private static bool At(string s, int index, string text) => string.CompareOrdinal(s, index, text, 0, text.Length) == 0;

    private static int LineOf(string code, int index) => code.AsSpan(0, index).Count('\n') + 1;
}

/// <summary>Enforces the "Test timing" rule: no real-time limit in the code of either test project.</summary>
public sealed class TestTimingScanTests
{
    /// <summary>A wait with a time-span argument and every stopwatch use are reported, as many as the source holds.</summary>
    [Theory]
    [InlineData("await episode.WaitAsync(TimeSpan.FromMinutes(2), ct);", 1)]
    [InlineData("await task.WaitAsync(TimeSpan.FromSeconds(30), ct);", 1)]
    [InlineData("await task.WaitAsync(System.TimeSpan.FromMilliseconds(500));", 1)]
    [InlineData("await task.WaitAsync(new TimeSpan(0, 0, 30), ct);", 1)]
    [InlineData("private static readonly TimeSpan s_grace = TimeSpan.FromSeconds(30);\nawait task.WaitAsync(s_grace, ct);", 1)]
    [InlineData("TimeSpan? grace = null;\nawait task.WaitAsync(grace!.Value, ct);", 1)]
    [InlineData("await task.WaitAsync(Settings.CallTimeout, ct);", 1)]
    [InlineData("await task.WaitAsync(s_waitLimit, ct);", 1)]
    [InlineData("await gate.WaitAsync(5000, ct);", 1)]
    [InlineData("await task\n    .WaitAsync(\n        TimeSpan.FromSeconds(30),\n        ct);", 1)]
    [InlineData("Assert.True(entered.Wait(TimeSpan.FromSeconds(10), ct));", 1)]
    [InlineData("gate?.Wait(TimeSpan.FromSeconds(30));", 1)]
    [InlineData("public bool Wait(TimeSpan limit) => true;", 1)]
    [InlineData("long started = Stopwatch.GetTimestamp();", 1)]
    [InlineData("Stopwatch watch = Stopwatch.StartNew();", 2)]
    [InlineData("while (System.Diagnostics.Stopwatch.GetElapsedTime(started) < s_limit) { }", 1)]
    [InlineData("await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(30), ct));", 1)]
    [InlineData("Task first = await Task.WhenAny(work, Task.Delay(5000));", 1)]
    [InlineData("bool flushed = provider.ForceFlush(5000);", 1)]
    [InlineData("provider.ForceFlush(s_flushTimeout);", 1)]
    [InlineData("provider.Shutdown(1000);", 1)]
    [InlineData("cts.CancelAfter(TimeSpan.FromSeconds(10));", 1)]
    [InlineData("cts.CancelAfter(delay);", 1)]
    [InlineData("using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));", 1)]
    [InlineData("using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));", 1)]
    [InlineData("using var cts = new System.Threading.CancellationTokenSource(5000);", 1)]
    [InlineData("Assert.True(signal.WaitOne(TimeSpan.FromSeconds(5)));", 1)]
    [InlineData("worker.Join(1000);", 1)]
    [InlineData("HttpClient http = new() { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(5) };", 1)]
    [InlineData("http.Timeout = settings.Value.CallTimeout;", 1)]
    [InlineData("HttpClient http = new()\n{\n    Timeout =\n        TimeSpan.FromSeconds(5),\n};", 1)]
    public void Limits_PlantedText_ReportsExpectedCount(string source, int expected)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = TestTimingScanner.Limits(text);

        // Assert
        Assert.Equal(expected, found.Count);
    }

    /// <summary>A wait bound only by a token, other wait helpers, comments, literals and look-alike names are not reported.</summary>
    [Theory]
    [InlineData("await task.WaitAsync(TestContext.Current.CancellationToken);")]
    [InlineData("await gate.TakeAsync(ct).WaitAsync(ct);")]
    [InlineData("entered.Wait(TestContext.Current.CancellationToken);")]
    [InlineData("await time.WaitForTimerAsync(TimeSpan.FromMinutes(45));")]
    [InlineData("await time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));")]
    [InlineData("public async Task StartAsync_ProbeNeverCompletes_ThrowsCheckFailureAtSyncWaitAsync() { }")]
    [InlineData("await Task.Delay(s_poll, TestContext.Current.CancellationToken);")]
    [InlineData("TimeSpan step = TimeSpan.FromSeconds(1);\nawait task.WaitAsync(stepToken);")]
    [InlineData("// waits with task.WaitAsync(TimeSpan.FromSeconds(30), ct) and a Stopwatch")]
    [InlineData("/* Stopwatch.StartNew() */ await task.WaitAsync(ct);")]
    [InlineData("string s = \"task.WaitAsync(TimeSpan.FromSeconds(30)) Stopwatch\";")]
    [InlineData("string s = @\"a \"\" Stopwatch\";")]
    [InlineData("string s = $\"{x} Stopwatch\";")]
    [InlineData("string s = \"\"\"\n  Stopwatch \"quoted\"\n  \"\"\";")]
    [InlineData("char c = '\"'; await task.WaitAsync(ct); string s = \"Stopwatch\";")]
    [InlineData("class StopwatchScanner { }")]
    [InlineData("await task.WaitAsync(Timeout.InfiniteTimeSpan, ct);")]
    [InlineData("await Task.WhenAny(first, second);")]
    [InlineData("bool flushed = provider.ForceFlush();")]
    [InlineData("provider.ForceFlush(Timeout.Infinite);")]
    [InlineData("socket.Shutdown(SocketShutdown.Both);")]
    [InlineData("cts.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);")]
    [InlineData("using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5), time);")]
    [InlineData("using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5), time);")]
    [InlineData("using CancellationTokenSource cts = new();")]
    [InlineData("using var linked = CancellationTokenSource.CreateLinkedTokenSource(first, second);")]
    [InlineData("signal.WaitOne();")]
    [InlineData("string names = string.Join(\", \", items);")]
    [InlineData("HttpClient http = new() { BaseAddress = baseUrl, Timeout = Timeout.InfiniteTimeSpan };")]
    [InlineData("Assert.True(http.Timeout == Timeout.InfiniteTimeSpan);")]
    [InlineData("options.TimeoutMilliseconds = 1000;")]
    public void Limits_AllowedText_ReportsNothing(string source)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = TestTimingScanner.Limits(text);

        // Assert
        Assert.Empty(found);
    }

    /// <summary>The line of each finding is reported, counted after a multi-line comment.</summary>
    [Fact]
    public void Limits_FindingAfterBlockComment_ReportsLineNumber()
    {
        // Arrange
        const string Source = "/* one\ntwo */\nawait task.WaitAsync(TimeSpan.Zero, ct);\n";

        // Act
        IReadOnlyList<string> found = TestTimingScanner.Limits(Source);

        // Assert
        Assert.Equal(["3: WaitAsync(TimeSpan.Zero, ct)"], found);
    }

    /// <summary>No C# file of either test project under <c>tests/</c> holds a real-time limit.</summary>
    [Fact]
    public void Repository_TestCode_HoldsNoRealTimeLimit()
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

            foreach (string limit in TestTimingScanner.Limits(File.ReadAllText(file)))
            {
                violations.Add($"{relative}: {limit}");
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} real-time limit(s) in test code:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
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
