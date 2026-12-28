// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the gate data files: the stop list and the alias table.</summary>
public sealed class GateDataTests : IDisposable
{
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-gate-data-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A word that a headline uses almost only as the name of a place or an organisation is not in the list of common words.</summary>
    /// <param name="word">The word.</param>
    [Theory]
    [InlineData("anchorage")]
    [InlineData("bologna")]
    [InlineData("china")]
    [InlineData("corning")]
    [InlineData("ford")]
    [InlineData("guinea")]
    [InlineData("nestle")]
    [InlineData("oracle")]
    [InlineData("orient")]
    [InlineData("pentagon")]
    [InlineData("phoenix")]
    [InlineData("saga")]
    [InlineData("sears")]
    [InlineData("turkey")]
    [InlineData("twitter")]
    [InlineData("wellington")]
    public void Load_PlaceOrOrganisation_IsNoCommonWord(string word)
    {
        // Arrange & Act
        GateData data = GateData.Load();

        // Assert
        Assert.DoesNotContain(word, data.Translation.CommonWords);
    }

    /// <summary>A name that is also an ordinary word of headlines stays in the list of common words.</summary>
    /// <param name="word">The word.</param>
    [Theory]
    [InlineData("apple")]
    [InlineData("canon")]
    [InlineData("march")]
    [InlineData("pacific")]
    [InlineData("prefectural")]
    public void Load_OrdinaryWord_StaysACommonWord(string word)
    {
        // Arrange & Act
        GateData data = GateData.Load();

        // Assert
        Assert.Contains(word, data.Translation.CommonWords);
    }

    /// <summary>An alias table of 21 rows is refused.</summary>
    [Fact]
    public void FromLines_AliasTableOf21Rows_IsRefused()
    {
        // Arrange
        string[] rows = [.. Enumerable.Range(1, 21).Select(i => $"Form{i}A = Form{i}B")];

        // Act
        GateData data = GateData.FromLines(["of"], rows, TestGate.Data.Translation);

        // Assert
        string failure = Assert.Single(data.Failures);
        Assert.Contains("21", failure, StringComparison.Ordinal);
    }

    /// <summary>An alias table of 20 rows is accepted.</summary>
    [Fact]
    public void FromLines_AliasTableOf20Rows_IsAccepted()
    {
        // Arrange
        string[] rows = [.. Enumerable.Range(1, 20).Select(i => $"Form{i}A = Form{i}B")];

        // Act
        GateData data = GateData.FromLines(["of"], rows, TestGate.Data.Translation);

        // Assert
        Assert.Empty(data.Failures);
        Assert.Equal(20, data.AliasRows.Count);
    }

    /// <summary>An alias row with one form is refused.</summary>
    [Fact]
    public void FromLines_OneFormRow_IsRefused()
    {
        // Arrange & Act
        GateData data = GateData.FromLines(["of"], ["Lone Form"], TestGate.Data.Translation);

        // Assert
        Assert.Single(data.Failures);
    }

    /// <summary><c>#</c> comment lines and the SPDX header lines are skipped.</summary>
    [Fact]
    public void FromLines_CommentAndSpdxLines_AreSkipped()
    {
        // Arrange
        // REUSE-IgnoreStart
        string[] stop = ["# SPDX-FileCopyrightText: The radio-lab contributors", "# SPDX-License-Identifier: Apache-2.0", "# Prepositions", "", "of"];
        string[] alias = ["# SPDX-License-Identifier: Apache-2.0", "# rows", "N. Korea = North Korea"];
        // REUSE-IgnoreEnd

        // Act
        GateData data = GateData.FromLines(stop, alias, TestGate.Data.Translation);

        // Assert
        Assert.Empty(data.Failures);
        Assert.Equal(["of"], data.StopWords);
        Assert.Single(data.AliasRows);
    }

    /// <summary>The stop list and the alias table load from the embedded resources.</summary>
    [Fact]
    public void Load_DataFiles_LoadWithoutFailures()
    {
        // Arrange & Act
        GateData data = GateData.Load();

        // Assert
        Assert.Empty(data.Failures);
        Assert.Contains("the", data.StopWords);
        Assert.Contains("japanese", data.StopWords);
        Assert.Contains("december", data.StopWords);
        Assert.DoesNotContain("tokyo", data.StopWords);
        Assert.Equal(9, data.AliasRows.Count);
    }

    /// <summary>An alias table over 20 rows stops start-up with exit 78.</summary>
    [Fact]
    public async Task Start_AliasTableOver20Rows_StopsWithExit78Async()
    {
        // Arrange
        string[] rows = [.. Enumerable.Range(1, 21).Select(i => $"Form{i}A = Form{i}B")];
        GateData broken = GateData.FromLines(["of"], rows, TestGate.Data.Translation);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(broken));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(errors, e => e.Contains("alias", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A one-form alias row stops start-up with exit 78.</summary>
    [Fact]
    public async Task Start_OneFormAliasRow_StopsWithExit78Async()
    {
        // Arrange
        GateData broken = GateData.FromLines(["of"], ["Lone Form"], TestGate.Data.Translation);

        // Act
        (int exitCode, _) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(broken));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
    }

    /// <summary>A word for an institution that is there twice is reported with the word, in the lines of two kinds and in one line.</summary>
    /// <param name="lines">The lines of the list.</param>
    [Theory]
    [InlineData("school schools", "hospital school")]
    [InlineData("school schools school", "hospital")]
    public void FromLines_RepeatedInstitutionWord_IsReported(params string[] lines)
    {
        // Arrange & Act
        TranslationData data = TranslationData.FromLines(["人"], ["一時"], ["東京 = Tokyo"], ["half"], lines, ["the"], ["010"]);

        // Assert
        Assert.Equal("The list of institution words has a repeated word (school).", Assert.Single(data.Failures));
    }

    /// <summary>Each empty list for a translated headline is reported, and the shipped ones have no failure.</summary>
    [Fact]
    public void FromLines_EmptyTranslationLists_AreReported()
    {
        // Arrange
        string[] comment = ["# nothing"];

        // Act
        TranslationData data = TranslationData.FromLines(comment, comment, comment, comment, comment, comment, comment);

        // Assert
        Assert.Equal(
            [
                "The list of number counters is empty.",
                "The list of number exceptions is empty.",
                "The list of Japanese names is empty.",
                "The list of unread number words is empty.",
                "The list of institution words is empty.",
                "The list of common words is empty.",
                "The list of allowed sections is empty.",
            ],
            data.Failures);
        Assert.Empty(TestGate.Data.Translation.Failures);
    }

    /// <summary>An empty list for a translated headline stops start-up with exit 78 and names the list.</summary>
    [Fact]
    public async Task Start_EmptyTranslationList_StopsWithExit78Async()
    {
        // Arrange
        TranslationData empty = TranslationData.FromLines(["人"], ["一連"], ["東京 = Tokyo"], ["half"], ["school"], [], ["010"]);
        GateData broken = GateData.FromLines(["of"], ["N. Korea = North Korea"], empty);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(broken));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(errors, e => e.Contains("common words", StringComparison.Ordinal));
    }

    /// <summary>Without the file of common words beside the program, start-up stops with exit 78 and names the list.</summary>
    [Fact]
    public async Task Start_CommonWordsFileMissing_StopsWithExit78Async()
    {
        // Arrange
        GateData missing = GateData.Load(Path.Combine(this._stateRoot, "common-words.txt"));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(missing));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(errors, e => e.Contains("common words", StringComparison.Ordinal));
    }

    /// <summary>The shipped list of allowed sections has four codes, each once.</summary>
    [Fact]
    public void Load_AllowedSections_AreTheFourCheckedOnes()
    {
        // Arrange & Act
        IReadOnlySet<string> sections = TestGate.Data.Translation.Sections;

        // Assert
        Assert.Equal(["010", "040", "050", "310"], sections.Order(StringComparer.Ordinal));
    }

    /// <summary>A repeated section is reported.</summary>
    [Fact]
    public void FromLines_RepeatedSection_IsReported()
    {
        // Arrange & Act
        TranslationData data = TranslationData.FromLines(["人"], ["一連"], ["東京 = Tokyo"], ["half"], ["school"], ["word"], ["010", "040", "010"]);

        // Assert
        Assert.Equal(["The list of allowed sections has a repeated code."], data.Failures);
    }

    /// <summary>The wire list loads from its embedded file with the gate data loader; header and comment lines are skipped.</summary>
    [Fact]
    public void LoadWireCredits_EmbeddedFile_HoldsTheWireList()
    {
        // Arrange & Act
        WireCredits wire = GateData.LoadWireCredits();

        // Assert
        Assert.Equal(
            ["Kyodo", "Kyodo News", "AP", "Associated Press", "Reuters", "AFP", "Agence France-Presse", "Jiji", "Jiji Press", "Bloomberg", "Yonhap", "Xinhua"],
            wire.Credits);
    }

    /// <summary>An empty wire list stops start-up with exit 78 and names the list.</summary>
    [Fact]
    public async Task Start_EmptyWireList_StopsWithExit78Async()
    {
        // Arrange
        WireCredits empty = new([]);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(empty));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(errors, e => e.Contains("wire", StringComparison.OrdinalIgnoreCase));
    }
}
