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
        string presented = PresentedCredential.BearerToken(this.Request);
        if (presented.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!SecretCompare.FixedTimeEquals(presented, settings.Value.Token))
        {
            return Task.FromResult(AuthenticateResult.Fail("The token is not accepted."));
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    /// <summary>
    /// Writes the one line of a refused request for the stream, then answers 401 without the address of the sign-in form, which the cookie
    /// scheme of the same policy has put there before. A wrong token beside a valid cookie reaches no challenge, so it writes no line.
    /// </summary>
    /// <param name="properties">The properties of the challenge.</param>
    /// <returns>The completed task.</returns>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        PresentedCredential.LogRefused(this.Logger, SchemeName, PresentedCredential.BearerToken(this.Request).Length > 0);
        this.Response.Headers.Remove(HeaderNames.Location);
        return base.HandleChallengeAsync(properties);
    }
}
