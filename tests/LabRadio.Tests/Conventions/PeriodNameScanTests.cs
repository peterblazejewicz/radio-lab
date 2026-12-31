// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Licensing;

namespace LabRadio.Tests.Conventions;

/// <summary>
/// Reports the period names of the personas in a file under <c>src/</c>: as words, over a line break too, and as an
/// identifier in camel, Pascal, snake or kebab case. The names come from the card files, which alone may hold them. A name
/// is a whole word or a whole part of an identifier, also in the plural; letters that only continue a word are no finding.
/// Known limits: text-based, so a name split by string concatenation is not found.
/// </summary>
internal static class PeriodNameScanner
{
    /// <summary>The folder of the card files.</summary>
    public const string CardFolder = "src/LabRadio.Shared/Personas/Cards/";

    private const string WordList = "src/LabRadio.Director.Host/Gate/Data/common-words.txt";

    // Between two words of a name: nothing, spaces, line breaks, joining characters and the marks that continue a comment.
    private const string Gap = @"(?:[\s_-]|//+|\*)*";

    private const string WordStart = "(?:(?<![A-Za-z])|(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z]))";

    private const string WordEnd = "(?i:s)?(?![a-z])";

    // The word in small letters, or with a capital at the place of an identifier; "the Translator" in prose and the plural are names.
    private const string TranslatorWord = @"(?m)(?:translator|(?<=[a-z.:""])Translator|Translator(?=[A-Z""]|,\r?$))(?![a-z])";

    private const string TranslatorReason = "the role and the address of the writer host that only translates";

    private const string OptionsReason = "a type of the options library";

    /// <summary>The uses of an ordinary word of the code that is also a name: the file, the text of the use and why it stays.</summary>
    public static readonly IReadOnlyList<(string File, string Use, string Reason)> Exempt =
    [
        (WordList, @"(?m)^(?:monitor|translator)s?(?=\r?$)", "entries of the list of ordinary English words"),
        ("src/LabRadio.AudioOutput.Host/AudioOutputTokenAuthentication.cs", @"\bIOptionsMonitor<", OptionsReason),
        ("src/LabRadio.Director.Host/Newsroom/ReadOnlyTokenAuthentication.cs", @"\bIOptionsMonitor<", OptionsReason),
        ("src/LabRadio.ServiceDefaults/Authentication/ControlTokenAuthenticationHandler.cs", @"\bIOptionsMonitor<", OptionsReason),
        ("src/LabRadio.Director.Host/Configuration/WriterClientSettings.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Director.Host/Station/StatusReply.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Director.Host/Station/StationStatus.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Director.Host/Writer/WriterClient.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Director.Host/Writer/WriterReadiness.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Shared/Personas/PersonaCard.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Writer.Host/Agent/WriterService.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Writer.Host/Configuration/ModelSettings.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Writer.Host/Model/WriterPrompt.cs", TranslatorWord, TranslatorReason),
        ("src/LabRadio.Writer.Host/WriterApp.cs", TranslatorWord, TranslatorReason),
    ];

    private static readonly IReadOnlyList<(string Name, Regex Pattern)> s_names =
    [
        .. PersonaCards.Load().Cards.Select(card => card.Name).Select(name => (name, new Regex(
            WordStart + string.Join(Gap, name.Split(' ', '-').Select(word => $"(?i:{word})")) + WordEnd,
            RegexOptions.CultureInvariant))),
    ];

    /// <summary>The number of names that are looked for.</summary>
    public static int NameCount => s_names.Count;

    /// <summary>Returns each name in the path or the text of a file, as <c>line: name</c>; line 0 is the path.</summary>
    public static IReadOnlyList<string> Names(string relativePath, string source)
    {
        if (relativePath.StartsWith(CardFolder, StringComparison.Ordinal) && relativePath.EndsWith(".json", StringComparison.Ordinal))
        {
            return [];
        }

        // A mark takes the place of an exempt use, so that the words around it do not join into a name.
        string text = relativePath + "\n" + Exempt
            .Where(exempt => exempt.File == relativePath)
            .Aggregate(source, (rest, exempt) => Regex.Replace(rest, exempt.Use, "#", RegexOptions.CultureInvariant));
        return
        [
            .. s_names.SelectMany(name => name.Pattern.Matches(text)
                .Select(match => $"{text.AsSpan(0, match.Index).Count('\n')}: {name.Name}")),
        ];
    }
}

/// <summary>Enforces that the period names stand under <c>src/</c> only in the card files.</summary>
public sealed class PeriodNameScanTests
{
    /// <summary>A name as words or as an identifier is reported in each kind of file.</summary>
    [Theory]
    [InlineData("src/A/B.cs", "// The Duty Editor chooses.", "Duty Editor")]
    [InlineData("src/A/B.cs", "/// The duty\r\n    /// editor chooses.", "Duty Editor")]
    [InlineData("src/A/B.cs", "class DutyEditor;", "Duty Editor")]
    [InlineData("src/A/B.cs", "IDutyEditorSettings settings;", "Duty Editor")]
    [InlineData("src/A/B.cs", "var dutyEditor = 1;", "Duty Editor")]
    [InlineData("src/A/B.cs", "\"duty_editor\"", "Duty Editor")]
    [InlineData("src/A/B.cs", "const int DUTY_EDITOR = 1;", "Duty Editor")]
    [InlineData("src/A/B.css", ".duty-editor { }", "Duty Editor")]
    [InlineData("src/A/B.js", "/* the programme\n * planner */", "Programme Planner")]
    [InlineData("src/A/B.csproj", "<Description>Copytaster</Description>", "Copytaster")]
    [InlineData("src/A/B.json", "{ \"role\": \"newsreader\" }", "Newsreader")]
    [InlineData("src/A/B.txt", "Ask the Language Supervisors.", "Language Supervisor")]
    [InlineData("src/A/B.sh", "monitor_start", "Monitor")]
    [InlineData("src/A/B.cs", "MonitorRole role;", "Monitor")]
    [InlineData("src/A/B.cs", "IOptionsMonitor<Options> options;", "Monitor")]
    [InlineData("src/A/B.cs", "string translator = url;", "Translator")]
    [InlineData("src/LabRadio.Shared/Personas/Cards/Rules.cs", "// The Duty Editor chooses.", "Duty Editor")]
    public void Names_PlantedText_ReportsTheName(string relativePath, string source, string expected)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = PeriodNameScanner.Names(relativePath, text);

        // Assert
        Assert.Equal(expected, Assert.Single(found).Split(": ")[1]);
    }

    /// <summary>Letters that only continue a word, the card files and the exempt uses are not reported.</summary>
    [Theory]
    [InlineData("src/A/B.cs", "monitoring of the monitored host")]
    [InlineData("src/A/B.cs", "a translatorial note")]
    [InlineData("src/A/B.cs", "the duty of an editor")]
    [InlineData("src/LabRadio.Shared/Personas/Cards/story_choice.json", "\"name\": \"Duty Editor\"")]
    [InlineData("src/LabRadio.Director.Host/Newsroom/ReadOnlyTokenAuthentication.cs", "IOptionsMonitor<Options> options,")]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "this._translator = TranslatorBaseUrl;")]
    [InlineData("src/LabRadio.Shared/Personas/PersonaCard.cs", "    Writer,\r\n    Translator,\r\n    Speech,")]
    [InlineData("src/LabRadio.Director.Host/Gate/Data/common-words.txt", "monitor\r\nmonitors\r\ntranslator\r\n")]
    public void Names_AllowedText_ReportsNothing(string relativePath, string source)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = PeriodNameScanner.Names(relativePath, text);

        // Assert
        Assert.Empty(found);
    }

    /// <summary>An exempt use does not hide another name, or the same word in another use, of its file.</summary>
    [Theory]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "_translator = newsreader;", "1: Newsreader")]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "// the Translator chooses", "1: Translator")]
    [InlineData("src/LabRadio.Director.Host/Writer/WriterClient.cs", "// the translators choose", "1: Translator")]
    [InlineData("src/LabRadio.Director.Host/Newsroom/ReadOnlyTokenAuthentication.cs", "\n// the Monitor hears", "2: Monitor")]
    [InlineData("src/LabRadio.Director.Host/Gate/Data/common-words.txt", "the translator", "1: Translator")]
    [InlineData("src/A/Newsreader.cs", "", "0: Newsreader")]
    public void Names_OtherUseInAnExemptFileOrInThePath_ReportsLineAndName(string relativePath, string source, string expected)
    {
        // Arrange
        string text = source;

        // Act
        IReadOnlyList<string> found = PeriodNameScanner.Names(relativePath, text);

        // Assert
        Assert.Equal([expected], found);
    }

    /// <summary>No file under <c>src/</c> holds a name outside the card files, and each exempt use is still there.</summary>
    [Fact]
    public void Repository_Source_HoldsPeriodNamesOnlyInTheCardFiles()
    {
        // Arrange
        string root = GplIsolationTests.FindRepositoryRoot();
        List<string> violations = [];

        // Act
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!relative.Split('/').Any(part => part is "bin" or "obj"))
            {
                violations.AddRange(PeriodNameScanner.Names(relative, File.ReadAllText(file)).Select(found => $"{relative}:{found}"));
            }
        }

        // Assert
        Assert.Equal(16, PeriodNameScanner.NameCount);
        Assert.True(violations.Count == 0, $"{violations.Count} period name(s):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
        Assert.All(PeriodNameScanner.Exempt, exempt => Assert.Matches(exempt.Use, File.ReadAllText(Path.Combine(root, exempt.File))));
    }
}
