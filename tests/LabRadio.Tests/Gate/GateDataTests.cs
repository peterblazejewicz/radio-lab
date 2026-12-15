// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the gate data files: the stop list and the alias table (research.md R11, SC-003).</summary>
public sealed class GateDataTests : IDisposable
{
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-gate-data-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An alias table of 21 rows is refused (SC-003: alias table over 20 rows).</summary>
    [Fact]
    public void FromLines_AliasTableOf21Rows_IsRefused()
    {
        // Arrange
        string[] rows = [.. Enumerable.Range(1, 21).Select(i => $"Form{i}A = Form{i}B")];

        // Act
        GateData data = GateData.FromLines(["of"], rows);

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
        GateData data = GateData.FromLines(["of"], rows);

        // Assert
        Assert.Empty(data.Failures);
        Assert.Equal(20, data.AliasRows.Count);
    }

    /// <summary>An alias row with one form is refused.</summary>
    [Fact]
    public void FromLines_OneFormRow_IsRefused()
    {
        // Arrange & Act
        GateData data = GateData.FromLines(["of"], ["Lone Form"]);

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
        GateData data = GateData.FromLines(stop, alias);

        // Assert
        Assert.Empty(data.Failures);
        Assert.Equal(["of"], data.StopWords);
        Assert.Single(data.AliasRows);
    }

    /// <summary>The stop list and the alias table load from the embedded resources.</summary>
    [Fact]
    public void LoadEmbedded_DataFiles_LoadWithoutFailures()
    {
        // Arrange & Act
        GateData data = GateData.LoadEmbedded();

        // Assert
        Assert.Empty(data.Failures);
        Assert.Contains("the", data.StopWords);
        Assert.Contains("japanese", data.StopWords);
        Assert.Contains("december", data.StopWords);
        Assert.DoesNotContain("tokyo", data.StopWords);
        Assert.Equal(9, data.AliasRows.Count);
    }

    /// <summary>An alias table over 20 rows stops start-up with exit 78 (SC-003).</summary>
    [Fact]
    public async Task Start_AliasTableOver20Rows_StopsWithExit78Async()
    {
        // Arrange
        string[] rows = [.. Enumerable.Range(1, 21).Select(i => $"Form{i}A = Form{i}B")];
        GateData broken = GateData.FromLines(["of"], rows);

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
        GateData broken = GateData.FromLines(["of"], ["Lone Form"]);

        // Act
        (int exitCode, _) = await DirectorTestHost.RunStartupAsync(
            DirectorTestHost.ValidConfig(this._stateRoot, s_speech),
            builder => builder.Services.AddSingleton(broken));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
    }

    /// <summary>The wire list loads from its embedded file with the gate data loader; header and comment lines are skipped (research.md R11).</summary>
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
