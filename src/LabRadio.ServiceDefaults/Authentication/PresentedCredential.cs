// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace LabRadio.ServiceDefaults.Authentication;

/// <summary>What the credential schemes share: the bearer token that a request presents, and the log line of a refused request.</summary>
public static class PresentedCredential
{
    private const string BearerPrefix = ControlTokenSetting.BearerScheme + " ";

    /// <summary>Reads the token after the bearer prefix of the <c>Authorization</c> header.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The token; an empty text when the request presents none.</returns>
    public static string BearerToken(HttpRequest request)
    {
        string? header = request.Headers.Authorization;
        return header?.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) == true
            ? header[BearerPrefix.Length..].Trim()
            : string.Empty;
    }

    /// <summary>Writes the one line of a refused request: the name of the credential and whether the request had one, never its value.</summary>
    /// <param name="logger">The logger of the scheme.</param>
    /// <param name="credential">The name of the credential.</param>
    /// <param name="isPresented">Whether the request had the credential.</param>
    public static void LogRefused(ILogger logger, string credential, bool isPresented) =>
        logger.LogWarning("Credential {Credential} {Presence}; request refused.", credential, isPresented ? "present but not accepted" : "missing");
}
