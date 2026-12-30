// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using System.Text.Encodings.Web;
using LabRadio.Director.Host.Configuration;
using LabRadio.ServiceDefaults.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// Accepts <c>Authorization: Bearer &lt;read-only token&gt;</c> when it equals the configured token (compared in fixed time). Only the
/// policy of the newsroom stream names this scheme, so the token opens no other route.
/// </summary>
internal sealed class ReadOnlyTokenAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<ReadOnlyTokenSettings> settings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    public const string SchemeName = "ReadOnlyToken";

    /// <inheritdoc/>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = this.Request.Headers.Authorization;
        if (header?.StartsWith(ControlTokenAuthenticationHandler.BearerPrefix, StringComparison.OrdinalIgnoreCase) != true)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!SecretCompare.FixedTimeEquals(header[ControlTokenAuthenticationHandler.BearerPrefix.Length..].Trim(), settings.Value.Token))
        {
            this.Logger.LogWarning("Credential {Credential} present but not accepted.", SchemeName);
            return Task.FromResult(AuthenticateResult.Fail("The token is not accepted."));
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    /// <summary>Answers 401 without the address of the sign-in form, which the cookie scheme of the same policy has put there before.</summary>
    /// <param name="properties">The properties of the challenge.</param>
    /// <returns>The completed task.</returns>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        this.Response.Headers.Remove(HeaderNames.Location);
        return base.HandleChallengeAsync(properties);
    }
}
