// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LabRadio.ServiceDefaults.Authentication;

/// <summary>Registration of the control-token scheme with a default and a fallback policy.</summary>
public static class ControlTokenAuthenticationExtensions
{
    /// <summary>
    /// Adds the control-token scheme as the default scheme and sets the default and fallback authorization policy to
    /// "authenticated user", so a route mapped without a policy is still refused (FR-019). The token is read from
    /// <c>LabRadio:ControlToken</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddControlTokenAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddAuthentication(ControlTokenAuthenticationHandler.SchemeName)
            .AddScheme<ControlTokenAuthenticationOptions, ControlTokenAuthenticationHandler>(ControlTokenAuthenticationHandler.SchemeName, _ => { });
        services.AddOptions<ControlTokenAuthenticationOptions>(ControlTokenAuthenticationHandler.SchemeName)
            .Configure<IConfiguration>((options, configuration) => options.ExpectedToken = configuration[HostSettings.ControlTokenKey]);

        AuthorizationPolicy policy = new AuthorizationPolicyBuilder(ControlTokenAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser()
            .Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(policy)
            .SetFallbackPolicy(policy);
        return services;
    }
}
