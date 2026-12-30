// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the setting of the read-only token: its length and its difference from the other two tokens.</summary>
public sealed class ReadOnlyTokenSettingsTests : IDisposable
{
    private const string TokenKey = "LabRadio:ReadOnlyToken";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-read-only-token-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A token of 31 characters stops start-up with exit 78 and one line that names the key, never the token.</summary>
    [Fact]
    public async Task Start_TokenOneCharacterShort_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        string token = new('t', 31);
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[TokenKey] = token;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(token, line, StringComparison.Ordinal);
    }

    /// <summary>A token equal to the control token or to the page token stops start-up with exit 78 and one line that names both keys, never the token.</summary>
    /// <param name="otherKey">The key of the other token.</param>
    [Theory]
    [InlineData("LabRadio:ControlToken")]
    [InlineData("LabRadio:LanPage:Token")]
    public async Task Start_TokenEqualsAnotherToken_Exits78AndNamesOnlyKeysAsync(string otherKey)
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[TokenKey] = values[otherKey];

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenKey, line, StringComparison.Ordinal);
        Assert.Contains(otherKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(values[otherKey]!, line, StringComparison.Ordinal);
    }

    /// <summary>A token of exactly 32 characters is accepted and read.</summary>
    [Fact]
    public async Task Start_TokenOf32Characters_IsAcceptedAndReadAsync()
    {
        // Arrange
        string token = new('t', 32);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer(), adjust: v => v[TokenKey] = token);

        // Act
        ReadOnlyTokenSettings settings = host.Services.GetRequiredService<IOptions<ReadOnlyTokenSettings>>().Value;

        // Assert
        Assert.Equal(token, settings.Token);
    }
}
