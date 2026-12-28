// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports files of the director that hold a part of the writer that belongs to the writer host: a prompt, a client of a model or a key
/// of the model server. The four keys that the director had while it called the model server itself are allowed in the settings that
/// refuse them, and the table of Japanese names may hold the name of a company that also makes a model client.
/// Known limits: text-based, so a name inside a comment counts too, and a model call through a plain HTTP client is found
/// only by its route.
/// </summary>
internal static class DirectorModelScanner
{
    /// <summary>The file that refuses the four keys.</summary>
    public const string RefusingFile = "src/LabRadio.Director.Host/Configuration/WriterClientSettings.cs";

    /// <summary>The table of names of organisations, which is data for the gate and no part of the writer.</summary>
    public const string NameTableFile = "src/LabRadio.Director.Host/Gate/Data/japanese-names.txt";

    private static readonly Regex s_modelPart = new(
        @"\bIChatClient\b|\bChatClientAgent\b|OpenAI|chat/completions|LabRadio:Model:|WriterPrompt|writer-v\d|\[system\]|You write short items",
        RegexOptions.CultureInvariant);

    private static readonly Regex s_formerKey = new("LabRadio:Writer:(?:Mode|ApiKey|ModelFile|MaxOutputTokens)\\b", RegexOptions.CultureInvariant);

    /// <summary>True when the file at the repository-relative path is or holds a part of the writer that the director may not have.</summary>
    public static bool IsViolation(string relativePath, string source) =>
        s_modelPart.IsMatch(relativePath)
        || (relativePath != NameTableFile && s_modelPart.IsMatch(source))
        || (relativePath != RefusingFile && s_formerKey.IsMatch(source));

    /// <summary>The former keys that a file names, in order.</summary>
    public static IEnumerable<string> FormerKeys(string source) => s_formerKey.Matches(source).Select(m => m.Value).Order(StringComparer.Ordinal);
}

/// <summary>Enforces that the director has no prompt, no model client and no key of the model server but the four that it refuses.</summary>
public sealed class DirectorModelScanTests
{
    /// <summary>A planted part of the writer is a violation; the writer client, the prompt hash of a reply and the refusing file are clean.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "IChatClient chat", true)]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "new ChatClientAgent(chat)", true)]
    [InlineData("src/LabRadio.Director.Host/LabRadio.Director.Host.csproj", "<PackageReference Include=\"Microsoft.Extensions.AI.OpenAI\" />", true)]
    [InlineData("src/LabRadio.Director.Host/Writer/Direct.cs", "\"v1/chat/completions\"", true)]
    [InlineData("src/LabRadio.Director.Host/DirectorApp.cs", "WriterPrompt.LoadEmbedded()", true)]
    [InlineData("src/LabRadio.Director.Host/Writer/writer-v2-title.txt", "", true)]
    [InlineData("src/LabRadio.Director.Host/Gate/Data/other.txt", "[system]", true)]
    [InlineData("src/LabRadio.Director.Host/Gate/Data/other.txt", "オープンAI = OpenAI", true)]
    [InlineData("src/LabRadio.Director.Host/Gate/Data/japanese-names.txt", "オープンAI = OpenAI", false)]
    [InlineData("src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs", "\"LabRadio:Model:ApiKey\"", true)]
    [InlineData("src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs", "\"LabRadio:Writer:ApiKey\"", true)]
    [InlineData("src/LabRadio.Director.Host/Configuration/WriterClientSettings.cs", "\"LabRadio:Writer:ApiKey\"", false)]
    [InlineData("src/LabRadio.Director.Host/Configuration/WriterClientSettings.cs", "\"LabRadio:Model:ApiKey\"", true)]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "result.PromptSha256, result.ModelFile", false)]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "new ChatMessage(ChatRole.User, text)", false)]
    public void IsViolation_PlantedText_ReportsExpected(string relativePath, string source, bool expected)
    {
        // Arrange
        string text = source;

        // Act
        bool violation = DirectorModelScanner.IsViolation(relativePath, text);

        // Assert
        Assert.Equal(expected, violation);
    }

    /// <summary>No source, project or data file of the director holds a part of the writer, and its settings refuse exactly the four former keys.</summary>
    [Fact]
    public void Repository_Director_HoldsNoPromptModelClientOrModelServerKey()
    {
        // Arrange
        string root = FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "LabRadio.Director.Host"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!relative.Split('/').Any(part => part is "bin" or "obj") && DirectorModelScanner.IsViolation(relative, File.ReadAllText(file)))
            {
                violations.Add(relative);
            }
        }

        // Assert
        Assert.True(violations.Count == 0, $"{violations.Count} file(s) of the director hold a part of the writer:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
        Assert.Equal(
            ["LabRadio:Writer:ApiKey", "LabRadio:Writer:MaxOutputTokens", "LabRadio:Writer:Mode", "LabRadio:Writer:ModelFile"],
            DirectorModelScanner.FormerKeys(File.ReadAllText(Path.Combine(root, DirectorModelScanner.RefusingFile))));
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
