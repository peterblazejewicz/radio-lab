// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports production files that reference the audio sink seams <c>IAudioPlayer</c> or <c>IProcessRunner</c> outside the
/// places allowed: the <c>Playout/</c> folder, the composition root, the
/// time-sync probe (it runs <c>timedatectl</c>, not the sink), the shared runner that declares the seam, and the import's FFmpeg
/// steps and composition root (FFmpeg writes files and never opens the sink). Known limits: text-based, so a reference inside a
/// comment or a string counts too.
/// </summary>
internal static class SinkAccessScanner
{
    private const string PlayoutFolder = "src/LabRadio.Director.Host/Playout/";

    private static readonly string[] s_allowedFiles =
    [
        "src/LabRadio.Director.Host/DirectorApp.cs",
        "src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs",
        "src/LabRadio.Shared/Processes/IProcessRunner.cs",
        "src/LabRadio.Shared/Processes/ProcessRunner.cs",
        "src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs",
        "src/LabRadio.Pairs.Import/ImportApp.cs",
    ];

    private static readonly Regex s_sinkSeam = new(@"\b(?:IAudioPlayer|IProcessRunner)\b", RegexOptions.CultureInvariant);

    /// <summary>True when the file at the repository-relative path references a sink seam where it may not.</summary>
    public static bool IsViolation(string relativePath, string source) =>
        s_sinkSeam.IsMatch(source)
        && !relativePath.StartsWith(PlayoutFolder, StringComparison.Ordinal)
        && !s_allowedFiles.Contains(relativePath, StringComparer.Ordinal);
}

/// <summary>Enforces that only playout opens the audio sink.</summary>
public sealed class SinkAccessScanTests
{
    /// <summary>A sink seam outside the allowed places is a violation; the allowed places and other names are clean.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Ident/IdentService.cs", "IAudioPlayer player", true)]
    [InlineData("src/LabRadio.Director.Host/Startup/StartupChecks.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Playback/PwPlayPlayer.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs", "IAudioPlayer player", true)]
    [InlineData("src/LabRadio.Director.Host/Playout/PlayoutService.cs", "IAudioPlayer player", false)]
    [InlineData("src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Director.Host/DirectorApp.cs", "IAudioPlayer, IProcessRunner", false)]
    [InlineData("src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Director.Host/Workflow/NewsExecutor.cs", "AudioDownloader downloader", false)]
    [InlineData("src/LabRadio.Director.Host/Workflow/NewsExecutor.cs", "IAudioPlayerFactory factory", false)]
    [InlineData("src/LabRadio.Shared/Processes/IProcessRunner.cs", "IProcessRunner", false)]
    [InlineData("src/LabRadio.Shared/Processes/ProcessRunner.cs", "IProcessRunner", false)]
    [InlineData("src/LabRadio.Shared/Storage/AtomicFile.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Pairs.Import/ImportApp.cs", "IProcessRunner, ProcessRunner", false)]
    [InlineData("src/LabRadio.Pairs.Import/Exports/PairJoin.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Mcp/StationTools.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Station/StationStatus.cs", "IAudioPlayer player", true)]
    [InlineData("src/LabRadio.Director.Host/LanPage/LanPageRoutes.cs", "IAudioPlayer player", true)]
    public void IsViolation_PlantedText_ReportsExpected(string relativePath, string source, bool expected)
    {
        // Arrange
        string text = source;

        // Act
        bool violation = SinkAccessScanner.IsViolation(relativePath, text);

        // Assert
        Assert.Equal(expected, violation);
    }

    /// <summary>Only playout, the composition root and the time-sync probe reference the sink seams under <c>src/</c>.</summary>
    [Fact]
    public void Repository_ProductionCode_OnlyPlayoutOpensSink()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!relative.Split('/').Any(part => part is "bin" or "obj") && SinkAccessScanner.IsViolation(relative, File.ReadAllText(file)))
            {
                violations.Add(relative);
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} file(s) reference the sink outside playout:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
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
