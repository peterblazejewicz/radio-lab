// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Questions;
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
    /// preparation scheduler, the question sweeper and the stock of episodes out, so no host test fetches, prepares, sweeps or fills by
    /// itself unless it opts in with <see cref="AddFeedSourceService"/>, <see cref="AddPreparationScheduler"/> or
    /// <see cref="AddQuestionSweeper"/>, or registers <see cref="EpisodeStock"/>.
    /// </summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddDirectorTestServices(this IServiceCollection services)
    {
        foreach (ServiceDescriptor hosted in services.Where(d => d.ServiceType == typeof(IHostedService)
            && (d.ImplementationType == typeof(FeedSourceService) || d.ImplementationType == typeof(PreparationScheduler)
                || d.ImplementationType == typeof(QuestionSweeper) || d.ImplementationType == typeof(EpisodeStock))).ToList())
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
    /// Opts a test host in to the question sweeper that <see cref="AddDirectorTestServices"/> leaves out: it ends expired questions, and
    /// every session at the host stop.
    /// </summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddQuestionSweeper(this IServiceCollection services) =>
        services.AddHostedService<QuestionSweeper>();
}
