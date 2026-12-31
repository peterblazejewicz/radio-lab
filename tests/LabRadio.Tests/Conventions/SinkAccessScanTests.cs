// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports production files that reference the audio sink seams <c>IAudioPlayer</c> or <c>IProcessRunner</c> outside the places allowed: the
/// <c>Playout/</c> folder, the composition root, the sink commands and the composition root of the audio output agent, the time-sync probe
/// (it runs <c>timedatectl</c>, not the sink), the shared runner that declares the seam, and the import's FFmpeg steps and composition root
/// (FFmpeg writes files and never opens the sink). Reports also each file outside the audio output agent that changes a mute or a level: one
/// that names a program or a command for it, or calls a member that mutes. Known limits: text-based, so a reference inside a comment or a
/// string counts too.
/// </summary>
internal static class SinkAccessScanner
{
    private const string AgentFolder = "src/LabRadio.AudioOutput.Host/";
    private const string PlayoutFolder = "src/LabRadio.Director.Host/Playout/";

    private static readonly string[] s_allowedFiles =
    [
        "src/LabRadio.AudioOutput.Host/AudioOutputApp.cs",
        "src/LabRadio.AudioOutput.Host/SinkCommands.cs",
        "src/LabRadio.Director.Host/DirectorApp.cs",
        "src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs",
        "src/LabRadio.Shared/Processes/IProcessRunner.cs",
        "src/LabRadio.Shared/Processes/ProcessRunner.cs",
        "src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs",
        "src/LabRadio.Pairs.Import/ImportApp.cs",
    ];

    private static readonly Regex s_sinkSeam = new(@"\b(?:IAudioPlayer|IProcessRunner)\b", RegexOptions.CultureInvariant);

    private static readonly Regex s_sinkChange = new(@"\b(?:wpctl|pactl|pw-cli|amixer|set-mute|set-volume)\b|mute\w*Async\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>True when the file at the repository-relative path references a sink seam where it may not.</summary>
    public static bool IsViolation(string relativePath, string source) =>
        s_sinkSeam.IsMatch(source)
        && !relativePath.StartsWith(PlayoutFolder, StringComparison.Ordinal)
        && !s_allowedFiles.Contains(relativePath, StringComparer.Ordinal);

    /// <summary>True when the file at the repository-relative path is outside the audio output agent and changes a mute or a level.</summary>
    public static bool ChangesSink(string relativePath, string source) =>
        !relativePath.StartsWith(AgentFolder, StringComparison.Ordinal) && s_sinkChange.IsMatch(source);
}

/// <summary>Enforces that in the director only playout opens the audio sink, and that only the audio output agent changes its mute or its level.</summary>
public sealed class SinkAccessScanTests
{
    /// <summary>A sink seam outside the allowed places is a violation; the allowed places and other names are clean.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Ident/IdentService.cs", "IAudioPlayer player", true)]
    [InlineData("src/LabRadio.Director.Host/Startup/StartupChecks.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Playback/PwPlayPlayer.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs", "IAudioPlayer player", true)]
    [InlineData("src/LabRadio.Director.Host/Playout/BlockPlayer.cs", "IAudioPlayer player", false)]
    [InlineData("src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Director.Host/DirectorApp.cs", "IAudioPlayer, IProcessRunner", false)]
    [InlineData("src/LabRadio.AudioOutput.Host/AudioOutputApp.cs", "IProcessRunner, ProcessRunner", false)]
    [InlineData("src/LabRadio.AudioOutput.Host/SinkCommands.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.AudioOutput.Host/Speaker.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.AudioOutput.Host/SpeakerTools.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Director.Host/Workflow/NewsExecutor.cs", "AudioDownloader downloader", false)]
    [InlineData("src/LabRadio.Director.Host/Workflow/NewsExecutor.cs", "IAudioPlayerFactory factory", false)]
    [InlineData("src/LabRadio.Shared/Processes/IProcessRunner.cs", "IProcessRunner", false)]
    [InlineData("src/LabRadio.Shared/Processes/ProcessRunner.cs", "IProcessRunner", false)]
    [InlineData("src/LabRadio.Shared/Storage/AtomicFile.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs", "IProcessRunner runner", false)]
    [InlineData("src/LabRadio.Pairs.Import/ImportApp.cs", "IProcessRunner, ProcessRunner", false)]
    [InlineData("src/LabRadio.Pairs.Import/Exports/PairJoin.cs", "IProcessRunner runner", true)]
    [InlineData("src/LabRadio.Director.Host/Display/DisplayRoutes.cs", "IProcessRunner runner", true)]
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

    /// <summary>Only the allowed places reference the sink seams under <c>src/</c>.</summary>
    [Fact]
    public void Repository_ProductionCode_OnlyPlayoutOpensSink()
    {
        // Arrange & Act
        List<string> violations = Violations(SinkAccessScanner.IsViolation);

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} file(s) reference the sink outside playout:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    /// <summary>A program, a command or a call that mutes is a change of the sink everywhere but in the audio output agent; the gain of a play is none.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs", "const string Program = \"wpctl\";", true)]
    [InlineData("src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs", "[\"set-volume\", id, level]", true)]
    [InlineData("src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs", "[\"--volume\", gain, \"--target\", sink]", false)]
    [InlineData("src/LabRadio.Director.Host/Display/DisplayRoutes.cs", "control.UnmuteAsync(token)", true)]
    [InlineData("src/LabRadio.Director.Host/Playout/BlockPlayer.cs", "player.SetSinkMuteAsync(true, token)", true)]
    [InlineData("src/LabRadio.Director.Host/Programme/StateCleanup.cs", "File.Delete(paths.Mute)", false)]
    [InlineData("src/LabRadio.Display/SpeakerClient.cs", "const string Program = \"wpctl\";", true)]
    [InlineData("src/LabRadio.Display/SpeakerClient.cs", "this.CallAsync(SpeakerState.MuteTool, token)", false)]
    [InlineData("src/LabRadio.Shared/Processes/ProcessRunner.cs", "[\"set-mute\", id, \"1\"]", true)]
    [InlineData("src/LabRadio.Speech.Host/SpeechAgent.cs", "sink.MuteAsync(token)", true)]
    [InlineData("src/LabRadio.AudioOutput.Host/SinkCommands.cs", "const string Program = \"wpctl\";", false)]
    [InlineData("src/LabRadio.AudioOutput.Host/Speaker.cs", "sink.SetMuteAsync(id, true, token)", false)]
    public void ChangesSink_PlantedText_ReportsExpected(string relativePath, string source, bool expected)
    {
        // Arrange
        string text = source;

        // Act
        bool changes = SinkAccessScanner.ChangesSink(relativePath, text);

        // Assert
        Assert.Equal(expected, changes);
    }

    /// <summary>No file under <c>src/</c> changes a mute or a level but those of the audio output agent.</summary>
    [Fact]
    public void Repository_ProductionCode_OnlyTheAgentChangesMuteAndLevel()
    {
        // Arrange & Act
        List<string> violations = Violations(SinkAccessScanner.ChangesSink);

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} file(s) outside the audio output agent change the sink:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static List<string> Violations(Func<string, string, bool> isViolation)
    {
        string root = FindRepositoryRoot();
        List<string> violations = [];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!relative.Split('/').Any(part => part is "bin" or "obj") && isViolation(relative, File.ReadAllText(file)))
            {
                violations.Add(relative);
            }
        }

        return violations;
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
