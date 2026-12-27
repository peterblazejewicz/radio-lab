// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Configuration;

namespace LabRadio.Shared.Configuration;

/// <summary>The setting of the control token, which the hosts and the clients of their trusted routes share.</summary>
public static class ControlTokenSetting
{
    /// <summary>Configuration key of the control token.</summary>
    public const string Key = "LabRadio:ControlToken";

    /// <summary>The <c>Authorization</c> scheme under which a caller presents the control token.</summary>
    public const string BearerScheme = "Bearer";

    private const int MinLength = 32;

    /// <summary>Reads the control token, or adds a failure that names the key when it is missing or too short.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The token, or null when it is missing or too short.</returns>
    public static string? Read(IConfiguration configuration, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (configuration[Key] is { Length: >= MinLength } token)
        {
            return token;
        }

        failures.Add($"{Key} is missing or shorter than {MinLength} characters.");
        return null;
    }
}
