// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using System.Text.Encodings.Web;
using LabRadio.ServiceDefaults.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LabRadio.AudioOutput.Host;

/// <summary>Accepts <c>Authorization: Bearer &lt;audio output token&gt;</c> when it equals the configured token (compared in fixed time).</summary>
internal sealed class AudioOutputTokenAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AudioOutputSettings> settings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    public const string SchemeName = "AudioOutputToken";

    /// <inheritdoc/>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string presented = PresentedCredential.BearerToken(this.Request);
        if (presented.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.Fail("The token is missing."));
        }

        if (!SecretCompare.FixedTimeEquals(presented, settings.Value.Token))
        {
            return Task.FromResult(AuthenticateResult.Fail("The token is not accepted."));
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    /// <summary>Writes the one line of a refused request, then answers 401.</summary>
    /// <param name="properties">The properties of the challenge.</param>
    /// <returns>A task that completes when the answer is set.</returns>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        PresentedCredential.LogRefused(this.Logger, SchemeName, PresentedCredential.BearerToken(this.Request).Length > 0);
        return base.HandleChallengeAsync(properties);
    }
}
