// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the MCP settings: the largest page of the history tool.</summary>
public sealed class McpSettingsTests : IDisposable
{
    private const string HistoryMaxPageSizeKey = "LabRadio:Mcp:HistoryMaxPageSize";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-mcp-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A page size just outside 1 to 1000, or one with a sign, stops start-up with exit 78 and one line that names the key.</summary>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("+64")]
    public async Task Start_HistoryMaxPageSizeOutOfRange_Exits78AndNamesKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[HistoryMaxPageSizeKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(HistoryMaxPageSizeKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The bounds 1 and 1000 are accepted and read.</summary>
    /// <param name="size">The page size.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public async Task Start_HistoryMaxPageSizeAtBound_IsAcceptedAndReadAsync(int size)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => v[HistoryMaxPageSizeKey] = size.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(true);

        // Act
        McpSettings settings = host.Services.GetRequiredService<IOptions<McpSettings>>().Value;

        // Assert
        Assert.Equal(size, settings.HistoryMaxPageSize);
    }
}
