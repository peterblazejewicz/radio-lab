// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the LAN page settings: the sign-in token, the cookie lifetime and the sign-in rate limit.</summary>
public sealed class LanPageSettingsTests : IDisposable
{
    private const string TokenKey = "LabRadio:LanPage:Token";
    private const string CookieLifetimeKey = "LabRadio:LanPage:CookieLifetime";
    private const string SignInAttemptsKey = "LabRadio:LanPage:SignInAttempts";
    private const string SignInWindowKey = "LabRadio:LanPage:SignInWindow";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-lan-page-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A token of 31 characters stops start-up with exit 78 and one line that names the key, never the token.</summary>
    [Fact]
    public async Task Start_TokenOneCharacterShort_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        string token = new('t', 31);
        Dictionary<string, string?> values = this.Valid();
        values[TokenKey] = token;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(token, line, StringComparison.Ordinal);
    }

    /// <summary>Each value just outside its range stops start-up with exit 78 and one line that names the key.</summary>
    /// <param name="key">The changed key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(CookieLifetimeKey, "23:59:59")]
    [InlineData(CookieLifetimeKey, "400.00:00:01")]
    [InlineData(SignInAttemptsKey, "0")]
    [InlineData(SignInAttemptsKey, "101")]
    [InlineData(SignInWindowKey, "00:00:59")]
    [InlineData(SignInWindowKey, "1.00:00:01")]
    public async Task Start_EachValueOutOfRange_Exits78AndNamesKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The bounds of every range and a token of exactly 32 characters are accepted and read.</summary>
    /// <param name="lifetime">The cookie lifetime.</param>
    /// <param name="lifetimeDays">The expected cookie lifetime in days.</param>
    /// <param name="attempts">The sign-in attempts.</param>
    /// <param name="window">The sign-in window.</param>
    /// <param name="windowMinutes">The expected sign-in window in minutes.</param>
    [Theory]
    [InlineData("1.00:00:00", 1, 1, "00:01:00", 1)]
    [InlineData("400.00:00:00", 400, 100, "1.00:00:00", 24 * 60)]
    public async Task Start_BoundValues_AreAcceptedAndReadAsync(string lifetime, int lifetimeDays, int attempts, string window, int windowMinutes)
    {
        // Arrange
        string token = new('t', 32);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[TokenKey] = token;
                v[CookieLifetimeKey] = lifetime;
                v[SignInAttemptsKey] = attempts.ToString(CultureInfo.InvariantCulture);
                v[SignInWindowKey] = window;
            }).ConfigureAwait(true);

        // Act
        LanPageSettings settings = host.Services.GetRequiredService<IOptions<LanPageSettings>>().Value;

        // Assert
        Assert.Equal(token, settings.Token);
        Assert.Equal(TimeSpan.FromDays(lifetimeDays), settings.CookieLifetime);
        Assert.Equal(attempts, settings.SignInAttempts);
        Assert.Equal(TimeSpan.FromMinutes(windowMinutes), settings.SignInWindow);
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
