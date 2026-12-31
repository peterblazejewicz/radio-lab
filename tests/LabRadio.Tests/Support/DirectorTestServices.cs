// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Startup;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LabRadio.Tests.Support;

/// <summary>The fakes every director test host needs, registered after <c>AddDirector</c>.</summary>
internal static class DirectorTestServices
{
    /// <summary>
    /// Registers a clock-sync probe that reports synchronised, so start-up does not wait on the real clock, and an available
    /// <see cref="FakeEpisodeMeter"/>, so no host test loads the system audio library. Leaves the feed source service, the
    /// preparation scheduler, the fixed phrases, the stock of episodes, the layout of the day and the clean-up of the state root out, so no
    /// host test fetches, prepares, speaks, fills or removes by itself, or waits for the start or the end of the day, unless it opts in with
    /// <see cref="AddFeedSourceService"/> or <see cref="AddPreparationScheduler"/>, or registers <see cref="StationPhrases"/>,
    /// <see cref="EpisodeStock"/>, <see cref="DayLayout"/> or <see cref="StateCleanup"/>.
    /// </summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddDirectorTestServices(this IServiceCollection services)
    {
        foreach (ServiceDescriptor hosted in services.Where(d => d.ServiceType == typeof(IHostedService)
            && (d.ImplementationType == typeof(FeedSourceService) || d.ImplementationType == typeof(PreparationScheduler)
                || d.ImplementationFactory is Func<IServiceProvider, StationPhrases>
                || d.ImplementationType == typeof(EpisodeStock) || d.ImplementationType == typeof(DayLayout)
                || d.ImplementationType == typeof(StateCleanup))).ToList())
        {
            services.Remove(hosted);
        }

        services.RemoveAll<IEpisodeMeter>();
        services.AddSingleton<IEpisodeMeter>(new FakeEpisodeMeter());
        return services.AddSingleton<ITimeSyncProbe>(sp => new FakeTimeSyncProbe(sp.GetRequiredService<TimeProvider>()));
    }

    /// <summary>Opts a test host in to the preparation scheduler that <see cref="AddDirectorTestServices"/> leaves out.</summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddPreparationScheduler(this IServiceCollection services) =>
        services.AddHostedService<PreparationScheduler>();

    /// <summary>Opts a test host in to the feed source service that <see cref="AddDirectorTestServices"/> leaves out.</summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddFeedSourceService(this IServiceCollection services) =>
        services.AddHostedService<FeedSourceService>();

    /// <summary>
    /// Leaves playout out of a test host, for tests that need the as-run log for themselves and have no block on air: with an empty timetable
    /// playout waits on no timer, so a test cannot see when it has read the log.
    /// </summary>
    /// <param name="services">The services of the director host.</param>
    public static void RemovePlayout(this IServiceCollection services) =>
        services.Remove(services.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationFactory is Func<IServiceProvider, PlayoutService>));
}
