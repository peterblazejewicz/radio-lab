// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Pairs.Import.Audio;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Pairs.Import.Fetch;
using LabRadio.Shared.Hosting;
using LabRadio.Shared.Processes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import;

/// <summary>The composition root of the import of the pairs and of that of the stories: the services, the settings check and the exit codes. No telemetry is exported.</summary>
internal static class ImportApp
{
    /// <summary>The argument of the program that chooses the import of the stories.</summary>
    public const string StoriesArgument = "stories";

    /// <summary>The name of the client of both imports.</summary>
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

    /// <summary>The seconds after which a clip is cut.</summary>
    private const int ClipSeconds = 60;

    /// <summary>The seconds of the longest story; a longer one is left out, never cut.</summary>
    private const int MaxStorySeconds = 5400;

    /// <summary>The exit code of a run that ended.</summary>
    /// <param name="stopReason">The reason a host got no further request, or null.</param>
    /// <returns>The exit code.</returns>
    public static int ExitCodeOf(string? stopReason) => stopReason switch
    {
        null => Success,
        ClipFetchPolicy.RobotsUnreachable => RobotsUnreachable,
        _ => SourceStopped,
    };

    /// <summary>Runs the import of the pairs once.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="configure">Adds or replaces services after the production ones.</param>
    /// <param name="console">The console of the progress lines.</param>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> RunAsync(IConfiguration configuration, Action<IServiceCollection> configure, TextWriter console, CancellationToken cancellationToken) =>
        RunAsync(stories: false, configuration, configure, console, cancellationToken);

    /// <summary>Runs the import of the stories once.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="configure">Adds or replaces services after the production ones.</param>
    /// <param name="console">The console of the report.</param>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> RunStoriesAsync(IConfiguration configuration, Action<IServiceCollection> configure, TextWriter console, CancellationToken cancellationToken) =>
        RunAsync(stories: true, configuration, configure, console, cancellationToken);

    private static async Task<int> RunAsync(bool stories, IConfiguration configuration, Action<IServiceCollection> configure, TextWriter console, CancellationToken cancellationToken)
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
            List<string> failures = stories ? settings.PopulateStories(configuration) : settings.Populate(configuration);
            foreach (string failure in failures)
            {
                logger.LogError("{Failure}", failure);
            }

            if (failures.Count > 0)
            {
                return ConfigurationError;
            }

            FfmpegLoudness ffmpeg = new(provider.GetRequiredService<IProcessRunner>(), settings.FfmpegPath, new ImportPaths(settings.StateRoot).Work, settings.LoudnessFloor, stories ? MaxStorySeconds : ClipSeconds, isWhole: stories);
            HttpClient http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);
            TimeProvider time = provider.GetRequiredService<TimeProvider>();
            try
            {
                Task<int> run = stories
                    ? new StoryImport(settings, ffmpeg, http, time, console, logger).RunAsync(cancellationToken)
                    : new ImportRun(settings, ffmpeg, http, time, console, logger).RunAsync(cancellationToken);
                return await run.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // A run of the pairs that was cancelled before it reached its clips, or a run of the stories at any point.
                return Interrupted;
            }
        }
    }
}
