// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Startup;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>The fakes every director test host needs, registered after <c>AddDirector</c>.</summary>
internal static class DirectorTestServices
{
    /// <summary>
    /// Registers a clock-sync probe that reports synchronised, so start-up does not wait on the real clock, and leaves the feed
    /// source service out, so no host test fetches unless it opts in with <see cref="AddFeedSourceService"/>.
    /// </summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddDirectorTestServices(this IServiceCollection services)
    {
        ServiceDescriptor? source = services.SingleOrDefault(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(FeedSourceService));
        if (source is not null)
        {
            services.Remove(source);
        }

        return services.AddSingleton<ITimeSyncProbe>(sp => new FakeTimeSyncProbe(sp.GetRequiredService<TimeProvider>()));
    }

    /// <summary>Opts a test host in to the feed source service that <see cref="AddDirectorTestServices"/> leaves out.</summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddFeedSourceService(this IServiceCollection services) =>
        services.AddHostedService<FeedSourceService>();
}
