// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the questions to the operator. Failures name the key, never the value.</summary>
internal sealed class QuestionSettings
{
    /// <summary>Configuration key of the time in which a question can be answered.</summary>
    public const string LifetimeKey = "LabRadio:Question:Lifetime";

    /// <summary>Configuration key of the interval between two sweeps for expired questions.</summary>
    public const string SweepIntervalKey = "LabRadio:Question:SweepInterval";

    private static readonly TimeSpan s_minLifetime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_maxLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_minSweepInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>Gets the time in which a question can be answered (10 s to 1 h).</summary>
    public TimeSpan Lifetime { get; private set; }

    /// <summary>Gets the interval between two sweeps for expired questions (1 s to 1 min).</summary>
    public TimeSpan SweepInterval { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        this.Lifetime = SettingParser.ReadDuration(configuration, LifetimeKey, s_minLifetime, s_maxLifetime, failures) ?? default;
        this.SweepInterval = SettingParser.ReadDuration(configuration, SweepIntervalKey, s_minSweepInterval, s_maxSweepInterval, failures) ?? default;
        return failures;
    }
}
