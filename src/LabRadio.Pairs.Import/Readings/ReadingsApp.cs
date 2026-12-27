// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using DotNetG2P;
using DotNetG2P.MeCab;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>
/// The composition root of the readings command: the services, the settings check and the exit codes, which are those of
/// <see cref="ImportApp"/> beside <see cref="ModelServerUnreachable"/>. It has no clip client and exports no telemetry.
/// </summary>
internal static class ReadingsApp
{
    /// <summary>The argument of the program that chooses this command.</summary>
    public const string Argument = "readings";

    /// <summary>The exit code of a model server that does not answer at the start or refuses the connection later.</summary>
    public const int ModelServerUnreachable = 75;

    /// <summary>Runs the command once.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="configure">Adds or replaces services after the production ones.</param>
    /// <param name="console">The console of the progress lines.</param>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> RunAsync(IConfiguration configuration, Action<IServiceCollection> configure, TextWriter console, CancellationToken cancellationToken)
    {
        ReadingSettings settings = new();
        List<string> failures = settings.Populate(configuration);
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ITokenizer>(_ => new MeCabTokenizer(settings.DictionaryPath));
        configure(services);
        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ReadingsApp).FullName!);
            foreach (string failure in failures)
            {
                logger.LogError("{Failure}", failure);
            }

            if (failures.Count > 0)
            {
                return ImportApp.ConfigurationError;
            }

            ITokenizer analyser;
            try
            {
                analyser = provider.GetRequiredService<ITokenizer>();
            }
            catch (Exception ex)
            {
                // A damaged file fails in the library in many ways, and some of its messages hold the path.
                logger.LogError("{Key}: the analyser cannot load the dictionary ({Failure}).", ReadingSettings.DictionaryPathKey, ex.GetType().Name);
                return ImportApp.ConfigurationError;
            }

            TimeProvider time = provider.GetRequiredService<TimeProvider>();
            using ReadingJudge judge = new(settings.JudgeUrl, settings.JudgeModel, settings.JudgeTimeout, time);
            return await new ReadingsRun(settings, analyser, judge, time, console, logger).RunAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
