// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Pairs.Import.Audio;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Shared.Hosting;
using LabRadio.Shared.Processes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import;

/// <summary>The composition root of the import: the services, the settings check and the exit codes. No telemetry is exported.</summary>
internal static class ImportApp
{
    /// <summary>The name of the clip client.</summary>
    public const string HttpClientName = "labradio.clips";

    /// <summary>The exit code of a run that ended; failed clips are logged and tried by the next run.</summary>
    public const int Success = 0;

    /// <summary>The exit code of a stopped source (403 or 451, now or stored).</summary>
    public const int SourceStopped = 69;

    /// <summary>The exit code of an unreachable robots.txt.</summary>
    public const int RobotsUnreachable = 75;

    /// <summary>The exit code of a missing or invalid setting or input, or of an FFmpeg that does not run.</summary>
    public const int ConfigurationError = ExitCodes.ConfigurationError;

    /// <summary>The exit code of an interrupted run (Ctrl+C).</summary>
    public const int Interrupted = 130;

    /// <summary>Runs the import once.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="configure">Adds or replaces services after the production ones.</param>
    /// <param name="console">The console of the progress lines.</param>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> RunAsync(IConfiguration configuration, Action<IServiceCollection> configure, TextWriter console, CancellationToken cancellationToken)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddHttpClient(HttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None });
        configure(services);
        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ImportApp).FullName!);
            ImportSettings settings = new();
            List<string> failures = settings.Populate(configuration);
            foreach (string failure in failures)
            {
                logger.LogError("{Failure}", failure);
            }

            if (failures.Count > 0)
            {
                return ConfigurationError;
            }

            FfmpegLoudness ffmpeg = new(provider.GetRequiredService<IProcessRunner>(), settings.FfmpegPath, new ImportPaths(settings.StateRoot).Work, settings.LoudnessFloor);
            ImportRun run = new(
                settings,
                ffmpeg,
                provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
                provider.GetRequiredService<TimeProvider>(),
                console,
                logger);
            try
            {
                return await run.RunAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelled before the run reached its clips, for example during ffmpeg -version or the fetch state read.
                return Interrupted;
            }
        }
    }
}
