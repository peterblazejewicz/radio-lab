// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Licensing;

/// <summary>The Japanese analyser and its dictionary belong to the import on the workstation, and the state root is not for the display.</summary>
public sealed class AnalyserIsolationTests
{
    private const string AnalyserPackage = "DotNetG2P";
    private const string Import = "LabRadio.Pairs.Import";
    private const string ImportTests = "LabRadio.Tests";
    private static readonly string s_root = GplIsolationTests.FindRepositoryRoot();

    /// <summary>Only the import and its tests hold the analyser: no host of the radio and not the display.</summary>
    [Fact]
    public void Projects_OtherThanTheImportAndItsTests_DoNotHoldTheAnalyser()
    {
        // Arrange
        List<string> projects = GplIsolationTests.ReadProjectPaths(s_root);

        // Act
        string[] holders = [.. projects
            .Where(project => GplIsolationTests.LibrariesOf(s_root, project).Any(library => library.StartsWith(AnalyserPackage, StringComparison.OrdinalIgnoreCase)))
            .Select(project => Path.GetFileNameWithoutExtension(project))
            .Order(StringComparer.Ordinal)];

        // Assert
        Assert.Equal([Import, ImportTests], holders);
    }

    /// <summary>No source file outside the import names the dictionary or the settings of the readings command.</summary>
    [Fact]
    public void Sources_OutsideTheImport_DoNotNameTheDictionary()
    {
        // Arrange
        string[] files = [.. SourcesOf("src").Where(path => !path.Contains(Import, StringComparison.Ordinal))];

        // Act
        string[] hits = [.. files.Where(path => Names(path, "naist") || Names(path, "mecab") || Names(path, "sys.dic") || Names(path, "LabRadio:Readings"))];

        // Assert
        Assert.NotEmpty(files);
        Assert.Empty(hits);
    }

    /// <summary>The display program has no setting of the state root and no path in it.</summary>
    [Fact]
    public void Display_Sources_DoNotNameTheStateRoot()
    {
        // Arrange
        string[] files = SourcesOf(Path.Combine("src", "LabRadio.Display"));

        // Act
        string[] hits = [.. files.Where(path => Names(path, "StateRoot"))];

        // Assert
        Assert.NotEmpty(files);
        Assert.Empty(hits);
    }

    private static string[] SourcesOf(string folder) =>
        [.. Directory.GetFiles(Path.Combine(s_root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(s_root, path).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))];

    private static bool Names(string path, string text) => File.ReadAllText(path).Contains(text, StringComparison.OrdinalIgnoreCase);
}
