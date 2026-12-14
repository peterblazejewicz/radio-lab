// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Ident;
using LabRadio.Director.Host.Playback;
using LabRadio.Director.Host.Speech;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host;

/// <summary>Registers and maps the director host: settings, authentication, telemetry, the speech client and the ident route.</summary>
internal static class DirectorApp
{
    private const string AudioFolder = "audio";

    /// <summary>The telemetry service name of the director host.</summary>
    internal const string ServiceName = "labradio.director";

    /// <summary>Registers every service of the director host.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <param name="isLinux">Whether the PipeWire player is chosen; null reads the OS. A seam for tests.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddDirector(this WebApplicationBuilder builder, bool? isLinux = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddLabRadioHostSettings();
        builder.AddLabRadioTelemetry(ServiceName, IdentService.ActivitySourceName);
        IServiceCollection services = builder.Services;
        services.AddOptions<DirectorSettings>()
            .Configure<IConfiguration>((settings, configuration) => settings.Populate(configuration))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DirectorSettings>, DirectorSettingsValidator>();
        services.AddControlTokenAuthentication();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IProcessRunner, ProcessRunner>();

        services.AddHttpClient<SpeechClient>(SpeechClient.HttpClientName, (sp, http) =>
        {
            http.Timeout = sp.GetRequiredService<IOptions<DirectorSettings>>().Value.CallTimeout;
            http.DefaultRequestHeaders.Authorization = Bearer(sp);
        });
        services.AddHttpClient(AudioDownloader.HttpClientName, (sp, http) =>
        {
            DirectorSettings settings = sp.GetRequiredService<IOptions<DirectorSettings>>().Value;
            http.BaseAddress = settings.SpeechBaseUrl;
            http.Timeout = settings.DownloadTimeout;
            http.DefaultRequestHeaders.Authorization = Bearer(sp);
        }).AddTypedClient((http, sp) => new AudioDownloader(
            http,
            AudioDirectory(sp),
            sp.GetRequiredService<IOptions<DirectorSettings>>().Value.DownloadTimeout,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<AudioDownloader>>()));

        if (isLinux ?? OperatingSystem.IsLinux())
        {
            services.AddSingleton<IAudioPlayer>(sp =>
            {
                DirectorSettings settings = sp.GetRequiredService<IOptions<DirectorSettings>>().Value;
                return new PwPlayPlayer(
                    sp.GetRequiredService<IProcessRunner>(),
                    AudioDirectory(sp),
                    settings.Sink,
                    leadIn: settings.LeadIn,
                    margin: settings.Margin,
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<ILogger<PwPlayPlayer>>());
            });
        }
        else
        {
            services.AddSingleton<IAudioPlayer, NoAudioPlayer>();
        }

        services.AddSingleton<IdentService>();
        services.AddHostedService<PartFileCleanup>();
        return builder;
    }

    /// <summary>Adds authentication and the ident route; every route needs the control token (FR-019).</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static WebApplication MapDirector(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPost("/control/ident", async (IdentService ident, IHostApplicationLifetime lifetime) =>
        {
            IdentResult result = await ident.RunAsync(lifetime.ApplicationStopping).ConfigureAwait(false);
            return Results.Json(new IdentBody(result.Outcome, result.Reason), statusCode: result.Outcome == IdentResult.Busy ? StatusCodes.Status409Conflict : StatusCodes.Status200OK);
        }).RequireAuthorization();
        return app;
    }

    private static AuthenticationHeaderValue Bearer(IServiceProvider services) =>
        new("Bearer", services.GetRequiredService<IOptions<HostSettings>>().Value.ControlToken);

    private static string AudioDirectory(IServiceProvider services) =>
        Path.Combine(services.GetRequiredService<IOptions<HostSettings>>().Value.StateRoot, AudioFolder);

    private sealed record IdentBody(
        string Outcome,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason);

    private sealed class DirectorSettingsValidator(IConfiguration configuration) : IValidateOptions<DirectorSettings>
    {
        public ValidateOptionsResult Validate(string? name, DirectorSettings options)
        {
            List<string> failures = new DirectorSettings().Populate(configuration);
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }

    /// <summary>Deletes part files of an interrupted download before the first run (FR-015).</summary>
    private sealed class PartFileCleanup(AudioDownloader downloader) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            downloader.DeletePartFiles();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
