// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Xml.Linq;

namespace LabRadio.Tests.Licensing;

/// <summary>Tests for gpl isolation.</summary>
public sealed class GplIsolationTests
{
    private const string GplPackage = "com.github.csukuangfj.piper.phonemize";
    private const string SpeechHost = "LabRadio.Speech.Host";
    private const string SpeechHostTests = "LabRadio.Speech.Host.Tests";

    /// <summary>Only the speech host and its tests hold the gpl package.</summary>
    [Fact]
    public void Projects_OtherThanSpeechHostAndItsTests_DoNotHoldGplPackage()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> projects = ReadProjectPaths(root);
        List<string> scanned = [];

        // Act & Assert
        foreach (string project in projects)
        {
            string name = Path.GetFileNameWithoutExtension(project);
            if (name is SpeechHost or SpeechHostTests)
            {
                continue;
            }

            Assert.False(LibrariesOf(root, project).Any(IsGplPackage), $"{name} must not reference {GplPackage}");
            scanned.Add(name);
        }

        Assert.True(scanned.Count >= 4, $"scanned only {scanned.Count} projects; expected at least the four Apache-2.0 projects");
    }

    /// <summary>The speech host holds the gpl package.</summary>
    [Fact]
    public void SpeechHost_Libraries_HoldGplPackage()
    {
        // Arrange
        string root = FindRepositoryRoot();
        string project = ReadProjectPaths(root).Single(p => Path.GetFileNameWithoutExtension(p) == SpeechHost);

        // Act
        List<string> libraries = LibrariesOf(root, project);

        // Assert
        Assert.Contains(libraries, IsGplPackage);
    }

    /// <summary>No file-based tool references the gpl package or the speech host project.</summary>
    [Fact]
    public void Tools_Directives_DoNotReferenceGplPackageOrSpeechHost()
    {
        // Arrange
        string[] tools = Directory.GetFiles(Path.Combine(FindRepositoryRoot(), "tools"), "*.cs");

        // Act
        List<string> violations = [.. tools.SelectMany(tool => File.ReadLines(tool)
            .Where(IsViolation)
            .Select(line => $"{Path.GetFileName(tool)}: {line}"))];

        // Assert
        Assert.NotEmpty(tools);
        Assert.Empty(violations);
    }

    /// <summary>A directive line of a file-based tool is a violation when it names the gpl package or the speech host.</summary>
    [Theory]
    [InlineData("#:package com.github.csukuangfj.piper.phonemize@1.0.0", true)]
    [InlineData("#:project ../src/LabRadio.Speech.Host", true)]
    [InlineData("#:package SharpZipLib@1.4.2", false)]
    [InlineData("  #:package com.github.csukuangfj.piper.phonemize@1.0.0", true)]
    [InlineData("\t#:project ../src/LabRadio.Speech.Host", true)]
    [InlineData("  #:package SharpZipLib@1.4.2", false)]
    public void IsViolation_DirectiveLine_MatchesGplPackageAndSpeechHost(string line, bool expected)
    {
        // Arrange & Act
        bool violation = IsViolation(line);

        // Assert
        Assert.Equal(expected, violation);
    }

    private static bool IsViolation(string line) =>
        (line.TrimStart().StartsWith("#:package ", StringComparison.Ordinal) || line.TrimStart().StartsWith("#:project ", StringComparison.Ordinal))
        && (line.Contains(GplPackage, StringComparison.OrdinalIgnoreCase) || line.Contains(SpeechHost, StringComparison.OrdinalIgnoreCase));

    private static bool IsGplPackage(string library) =>
        library.StartsWith(GplPackage + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder of the solution, above the test output.</summary>
    /// <returns>The path.</returns>
    internal static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output folder.");
    }

    /// <summary>The projects of the solution.</summary>
    /// <param name="root">The folder of the solution.</param>
    /// <returns>The project files, relative to the root.</returns>
    internal static List<string> ReadProjectPaths(string root) =>
        XDocument.Load(Path.Combine(root, "LabRadio.slnx"))
            .Descendants("Project")
            .Select(p => (string)p.Attribute("Path")!)
            .ToList();

    /// <summary>The resolved packages and projects of a project, those that others bring in too.</summary>
    /// <param name="root">The folder of the solution.</param>
    /// <param name="project">The project file, relative to the root.</param>
    /// <returns>The libraries, each as name and version.</returns>
    internal static List<string> LibrariesOf(string root, string project)
    {
        string assets = Path.Combine(root, Path.GetDirectoryName(project)!, "obj", "project.assets.json");
        if (!File.Exists(assets))
        {
            Assert.Fail($"project not restored: run `dotnet restore` on the solution ({project})");
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(assets));
        return doc.RootElement.GetProperty("libraries").EnumerateObject().Select(p => p.Name).ToList();
    }
}
