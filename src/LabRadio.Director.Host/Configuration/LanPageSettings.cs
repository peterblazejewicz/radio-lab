// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the LAN page sign-in. Failures name the key, never the value.</summary>
internal sealed class LanPageSettings
{
    /// <summary>Configuration key of the sign-in token.</summary>
    public const string TokenKey = "LabRadio:LanPage:Token";

    /// <summary>Configuration key of the lifetime of the sign-in cookie.</summary>
    public const string CookieLifetimeKey = "LabRadio:LanPage:CookieLifetime";

    /// <summary>Configuration key of the failed sign-in attempts allowed per window.</summary>
    public const string SignInAttemptsKey = "LabRadio:LanPage:SignInAttempts";

    /// <summary>Configuration key of the window of the sign-in attempts.</summary>
    public const string SignInWindowKey = "LabRadio:LanPage:SignInWindow";

    /// <summary>The fewest characters of a token.</summary>
    internal const int MinTokenLength = 32;

    private const int MinSignInAttempts = 1;
    private const int MaxSignInAttempts = 100;

    private static readonly TimeSpan s_minCookieLifetime = TimeSpan.FromDays(1);
    private static readonly TimeSpan s_maxCookieLifetime = TimeSpan.FromDays(400);
    private static readonly TimeSpan s_minSignInWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_maxSignInWindow = TimeSpan.FromDays(1);

    /// <summary>Gets the sign-in token (at least 32 characters, unlike the control token).</summary>
    public string Token { get; private set; } = null!;

    /// <summary>Gets the lifetime of the sign-in cookie (1 to 400 days).</summary>
    public TimeSpan CookieLifetime { get; private set; }

    /// <summary>Gets the failed sign-in attempts allowed per window (1 to 100).</summary>
    public int SignInAttempts { get; private set; }

    /// <summary>Gets the window of the sign-in attempts (1 min to 1 day).</summary>
    public TimeSpan SignInWindow { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        string? token = configuration[TokenKey];
        if (token is not { Length: >= MinTokenLength })
        {
            failures.Add($"{TokenKey} is missing or shorter than {MinTokenLength} characters.");
        }
        else if (SameSecret(token, configuration[HostSettings.ControlTokenKey]))
        {
            failures.Add($"{TokenKey} must differ from {HostSettings.ControlTokenKey}.");
        }
        else
        {
            this.Token = token;
        }

        this.CookieLifetime = SettingParser.ReadDuration(configuration, CookieLifetimeKey, s_minCookieLifetime, s_maxCookieLifetime, failures) ?? default;

        if (SettingParser.TryWholeNumber(configuration[SignInAttemptsKey], out int attempts)
            && attempts is >= MinSignInAttempts and <= MaxSignInAttempts)
        {
            this.SignInAttempts = attempts;
        }
        else
        {
            failures.Add($"{SignInAttemptsKey} is missing or not a whole number from {MinSignInAttempts} to {MaxSignInAttempts}.");
        }

        this.SignInWindow = SettingParser.ReadDuration(configuration, SignInWindowKey, s_minSignInWindow, s_maxSignInWindow, failures) ?? default;
        return failures;
    }

    /// <summary>Whether another secret is configured and equals the token; compared in fixed time.</summary>
    /// <param name="token">The token.</param>
    /// <param name="other">The other secret, or null when none is configured.</param>
    /// <returns>Whether the two are equal.</returns>
    internal static bool SameSecret(string token, string? other) =>
        other is not null && SecretCompare.FixedTimeEquals(token, other);
}
