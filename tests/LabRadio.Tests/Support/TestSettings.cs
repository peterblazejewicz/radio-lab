// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>Settings objects read from the valid test configuration, for tests that build services by hand.</summary>
internal static class TestSettings
{
    /// <summary>The placeholder speech base URL: the writer tests have no speech server.</summary>
    private static readonly Uri s_speechPlaceholder = new("http://127.0.0.1:18081/");

    /// <summary>The valid configuration, with the writer base URL and more changes applied.</summary>
    /// <param name="stateRoot">The state root folder.</param>
    /// <param name="writerBaseUrl">The writer base URL, or null for the default.</param>
    /// <param name="change">More changes to the values.</param>
    /// <returns>The configuration.</returns>
    public static IConfiguration Configuration(string stateRoot, Uri? writerBaseUrl = null, Action<Dictionary<string, string?>>? change = null)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speechPlaceholder);
        if (writerBaseUrl is not null)
        {
            values[WriterSettings.BaseUrlKey] = writerBaseUrl.ToString();
        }

        change?.Invoke(values);
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    /// <summary>Reads the writer settings; values out of range stay unset, as <c>Populate</c> leaves them.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The settings.</returns>
    public static IOptions<WriterSettings> Writer(IConfiguration configuration)
    {
        WriterSettings settings = new();
        settings.Populate(configuration);
        return Options.Create(settings);
    }

    /// <summary>Reads the programme settings and asserts that they are valid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The settings.</returns>
    public static IOptions<ProgrammeSettings> Programme(IConfiguration configuration)
    {
        ProgrammeSettings settings = new();
        Assert.Empty(settings.Populate(configuration));
        return Options.Create(settings);
    }

    /// <summary>Reads the director settings and asserts that they are valid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The settings.</returns>
    public static IOptions<DirectorSettings> Director(IConfiguration configuration)
    {
        DirectorSettings settings = new();
        Assert.Empty(settings.Populate(configuration));
        return Options.Create(settings);
    }

    /// <summary>Reads the feed list and asserts that it is valid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="time">The clock of the terms date check.</param>
    /// <returns>The feed list.</returns>
    public static IOptions<FeedListSettings> FeedList(IConfiguration configuration, TimeProvider time)
    {
        FeedListSettings settings = new();
        Assert.Empty(settings.Populate(configuration, time));
        return Options.Create(settings);
    }

    /// <summary>Reads the feed settings; values out of range stay unset, as <c>Populate</c> leaves them.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The settings.</returns>
    public static IOptions<FeedSettings> Feed(IConfiguration configuration)
    {
        FeedSettings settings = new();
        settings.Populate(configuration);
        return Options.Create(settings);
    }

    /// <summary>An item store over a state root with the join window, the feed list and the preparation lead of the valid test configuration.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="time">The clock of the merge and of the suffix of a store renamed aside.</param>
    /// <param name="logger">The logger of the store.</param>
    /// <returns>The store.</returns>
    public static ItemStore CreateItemStore(string stateRoot, TimeProvider time, ILogger<ItemStore> logger)
    {
        IConfiguration configuration = Configuration(stateRoot);
        return new ItemStore(new StateRootPaths(stateRoot), Feed(configuration), FeedList(configuration, time), Programme(configuration), time, logger);
    }
}
