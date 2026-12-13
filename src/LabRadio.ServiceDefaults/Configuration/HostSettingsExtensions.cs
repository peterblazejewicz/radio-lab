// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LabRadio.ServiceDefaults.Configuration;

/// <summary>Registers, validates and applies <see cref="HostSettings"/>.</summary>
public static class HostSettingsExtensions
{
    /// <summary>
    /// Binds <see cref="HostSettings"/>, validates it on start (the failure names the keys only) and makes Kestrel
    /// listen on the configured loopback address and port.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddLabRadioHostSettings(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<HostSettings>()
            .Configure<IConfiguration>((settings, configuration) => settings.Populate(configuration))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<HostSettings>, HostSettingsValidator>();
        builder.Services.AddOptions<KestrelServerOptions>()
            .Configure<IOptions<HostSettings>>((kestrel, settings) => kestrel.Listen(settings.Value.BindAddress, settings.Value.Port));
        return builder;
    }

    private sealed class HostSettingsValidator(IConfiguration configuration) : IValidateOptions<HostSettings>
    {
        public ValidateOptionsResult Validate(string? name, HostSettings options)
        {
            List<string> failures = new HostSettings().Populate(configuration);
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
