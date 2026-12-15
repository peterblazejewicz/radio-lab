// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Startup;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>The fakes every director test host needs, registered after <c>AddDirector</c>.</summary>
internal static class DirectorTestServices
{
    /// <summary>Registers a clock-sync probe that reports synchronised, so start-up does not wait on the real clock.</summary>
    /// <param name="services">The services of the director host.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddDirectorTestServices(this IServiceCollection services) =>
        services.AddSingleton<ITimeSyncProbe>(sp => new FakeTimeSyncProbe(sp.GetRequiredService<TimeProvider>()));
}
