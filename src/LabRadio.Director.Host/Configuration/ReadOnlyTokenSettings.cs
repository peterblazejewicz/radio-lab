// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The setting of the read-only token, with which a program opens the newsroom stream and nothing else. Failures name the key, never the value.</summary>
internal sealed class ReadOnlyTokenSettings
{
    /// <summary>Configuration key of the read-only token.</summary>
    public const string TokenKey = "LabRadio:ReadOnlyToken";

    /// <summary>Gets the read-only token (at least 32 characters, unlike the control token and the sign-in token of the page).</summary>
    public string Token { get; private set; } = null!;

    /// <summary>Reads the setting from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when the setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        string? token = configuration[TokenKey];
        if (token is not { Length: >= LanPageSettings.MinTokenLength })
        {
            return [$"{TokenKey} is missing or shorter than {LanPageSettings.MinTokenLength} characters."];
        }

        foreach (string otherKey in (string[])[HostSettings.ControlTokenKey, LanPageSettings.TokenKey])
        {
            if (LanPageSettings.SameSecret(token, configuration[otherKey]))
            {
                return [$"{TokenKey} must differ from {otherKey}."];
            }
        }

        this.Token = token;
        return [];
    }
}
