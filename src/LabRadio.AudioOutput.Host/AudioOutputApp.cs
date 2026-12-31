// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Shared.Processes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;

namespace LabRadio.AudioOutput.Host;

/// <summary>Registers and maps the audio output agent: settings, authentication, telemetry, the speaker and its MCP tools.</summary>
internal static class AudioOutputApp
{
    /// <summary>The telemetry service name of the agent.</summary>
    private const string ServiceName = "labradio.audio-output";

    /// <summary>Registers every service of the agent.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddAudioOutput(this WebApplicationBuilder builder)
    {
        IServiceCollection services = builder.Services;
        services.AddOptions<AudioOutputSettings>()
            .Configure<IConfiguration>((settings, configuration) => settings.Populate(configuration))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AudioOutputSettings>, AudioOutputSettingsValidator>();
        services.AddListenAddresses(
            AudioOutputSettings.PortKey,
            configuration => [IPAddress.Loopback, .. BindAddressList.Read(configuration, AudioOutputSettings.BindAddressesKey, [])]);
        builder.AddLabRadioTelemetry(ServiceName);

        // Both write lines for each request, the first with the full URL, where a client may have put a token. The log is for the changes.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("ModelContextProtocol", LogLevel.Warning);

        services.AddTokenAuthentication<AuthenticationSchemeOptions, AudioOutputTokenAuthentication>(AudioOutputTokenAuthentication.SchemeName);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<SinkCommands>();
        services.AddSingleton<SpeakerStore>();
        services.AddSingleton<Speaker>();
        services.AddHostedService(sp => sp.GetRequiredService<Speaker>());

        // Stateless Streamable HTTP: no session is kept between requests, so the transport runs no timer.
        services.AddMcpServer()
            .WithHttpTransport(transport => transport.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<SpeakerTools>(RecordJson.Options);
        return builder;
    }

    /// <summary>Adds authentication and maps the MCP route, which needs the token of the agent.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static WebApplication MapAudioOutput(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapMcp(SpeakerState.Route).RequireAuthorization();
        return app;
    }
}
