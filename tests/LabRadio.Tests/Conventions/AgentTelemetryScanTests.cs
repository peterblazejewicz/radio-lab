// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports production files that add the library's agent telemetry themselves, by <c>UseOpenTelemetry</c> or <c>OpenTelemetryAgent</c>,
/// instead of through the shared extension, which turns the capture of text off. Known limits: text-based, so a name inside a comment
/// or a string counts too, and the same method on a chat client is reported as well.
/// </summary>
internal static class AgentTelemetryScanner
{
    private const string SharedExtension = "src/LabRadio.ServiceDefaults/Telemetry/AgentTelemetryExtensions.cs";

    private static readonly Regex s_agentTelemetry = new(@"\b(?:UseOpenTelemetry|OpenTelemetryAgent)\b", RegexOptions.CultureInvariant);

    /// <summary>True when the file at the repository-relative path adds agent telemetry where it may not.</summary>
    public static bool IsViolation(string relativePath, string source) =>
        s_agentTelemetry.IsMatch(source) && relativePath != SharedExtension;
}

/// <summary>Enforces that every agent gets its telemetry from the shared extension.</summary>
public sealed class AgentTelemetryScanTests
{
    /// <summary>The library's registration outside the shared extension is a violation; the shared extension and its callers are clean.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Speech/SpeechClient.cs", "a2a.AsBuilder().UseOpenTelemetry().Build();", true)]
    [InlineData("src/LabRadio.Speech.Host/Program.cs", "agent.AsBuilder().UseOpenTelemetry(sourceName: null).Build();", true)]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterAgent.cs", "new OpenTelemetryAgent(agent);", true)]
    [InlineData("src/LabRadio.Director.Host/Speech/SpeechClient.cs", "a2a.AsBuilder().UseLabRadioTelemetry().Build();", false)]
    [InlineData("src/LabRadio.ServiceDefaults/Telemetry/TelemetryExtensions.cs", "builder.Services.AddOpenTelemetry();", false)]
    [InlineData("src/LabRadio.ServiceDefaults/Telemetry/AgentTelemetryExtensions.cs", "builder.UseOpenTelemetry();", false)]
    public void IsViolation_PlantedText_ReportsExpected(string relativePath, string source, bool expected)
    {
        // Arrange
        string text = source;

        // Act
        bool violation = AgentTelemetryScanner.IsViolation(relativePath, text);

        // Assert
        Assert.Equal(expected, violation);
    }

    /// <summary>Only the shared extension uses the library's agent telemetry under <c>src/</c>.</summary>
    [Fact]
    public void Repository_ProductionCode_AddsAgentTelemetryThroughSharedExtension()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!relative.Split('/').Any(part => part is "bin" or "obj") && AgentTelemetryScanner.IsViolation(relative, File.ReadAllText(file)))
            {
                violations.Add(relative);
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} file(s) add agent telemetry without the shared extension:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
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
