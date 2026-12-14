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
            .Where(line => line.StartsWith("#:package ", StringComparison.Ordinal) || line.StartsWith("#:project ", StringComparison.Ordinal))
            .Where(line => line.Contains(GplPackage, StringComparison.OrdinalIgnoreCase) || line.Contains(SpeechHost, StringComparison.OrdinalIgnoreCase))
            .Select(line => $"{Path.GetFileName(tool)}: {line}"))];

        // Assert
        Assert.NotEmpty(tools);
        Assert.Empty(violations);
    }

    private static bool IsGplPackage(string library) =>
        library.StartsWith(GplPackage + "/", StringComparison.OrdinalIgnoreCase);

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output folder.");
    }

    private static List<string> ReadProjectPaths(string root) =>
        XDocument.Load(Path.Combine(root, "LabRadio.slnx"))
            .Descendants("Project")
            .Select(p => (string)p.Attribute("Path")!)
            .ToList();

    private static List<string> LibrariesOf(string root, string project)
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
