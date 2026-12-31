// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using System.Text.Encodings.Web;
using LabRadio.Shared.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LabRadio.ServiceDefaults.Authentication;

/// <summary>Options of <see cref="ControlTokenAuthenticationHandler"/>.</summary>
public sealed class ControlTokenAuthenticationOptions : AuthenticationSchemeOptions
{
    /// <summary>Gets or sets the expected control token. It comes from configuration; when empty, every request is refused.</summary>
    public string? ExpectedToken { get; set; }
}

/// <summary>Accepts <c>Authorization: Bearer &lt;control token&gt;</c> when it equals the configured token (SHA-256, then a fixed-time comparison).</summary>
public sealed class ControlTokenAuthenticationHandler(
    IOptionsMonitor<ControlTokenAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<ControlTokenAuthenticationOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    public const string SchemeName = "ControlToken";

    /// <summary>The <c>Authorization</c> scheme under which a caller presents the control token.</summary>
    public const string BearerScheme = ControlTokenSetting.BearerScheme;

    private const string CredentialName = "ControlToken";

    /// <inheritdoc/>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (string.IsNullOrEmpty(this.Options.ExpectedToken))
        {
            return Task.FromResult(AuthenticateResult.Fail("The server token is not configured."));
        }

        string presented = PresentedCredential.BearerToken(this.Request);
        if (presented.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.Fail("The token is missing."));
        }

        if (!SecretCompare.FixedTimeEquals(presented, this.Options.ExpectedToken))
        {
            return Task.FromResult(AuthenticateResult.Fail("The token is not accepted."));
        }

        if (this.Logger.IsEnabled(LogLevel.Debug))
        {
            this.Logger.LogDebug("Credential {Credential} present and accepted.", CredentialName);
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "lab-service")], SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    /// <summary>
    /// Writes why the request is refused, then answers 401. The line is written here and not at the check of the token: the scheme is the
    /// default one, so it also checks requests that another credential opens, and only a refused request reaches the challenge.
    /// </summary>
    /// <param name="properties">The properties of the challenge.</param>
    /// <returns>A task that completes when the answer is set.</returns>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (string.IsNullOrEmpty(this.Options.ExpectedToken))
        {
            this.Logger.LogError("Credential {Credential} is not configured on the server; request refused.", CredentialName);
        }
        else
        {
            PresentedCredential.LogRefused(this.Logger, CredentialName, PresentedCredential.BearerToken(this.Request).Length > 0);
        }

        return base.HandleChallengeAsync(properties);
    }
}
