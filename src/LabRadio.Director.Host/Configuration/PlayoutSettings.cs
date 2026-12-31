// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The playout settings but for the lead-in, the margin and the sink, which are in <see cref="DirectorSettings"/>. Failures name the key,
/// never the value.
/// </summary>
internal sealed class PlayoutSettings
{
    /// <summary>Configuration key of the interval between readiness probes.</summary>
    public const string ProbeIntervalKey = "LabRadio:Playback:ProbeInterval";

    /// <summary>Configuration key of the idle gap from which the lead-in is played again (0 = before every entry).</summary>
    public const string IdleGapLimitKey = "LabRadio:Playback:IdleGapLimit";

    /// <summary>Configuration key of the gain of speech entries in dB.</summary>
    public const string SpeechGainKey = "LabRadio:Playback:Gain:Speech";

    /// <summary>Configuration key of the gain of the Japanese Tatoeba clips in dB.</summary>
    public const string TatoebaGainKey = "LabRadio:Playback:Gain:Tatoeba";

    /// <summary>Configuration key of the gain of podcast episodes in dB.</summary>
    public const string PodcastGainKey = "LabRadio:Playback:Gain:Podcast";

    private const double MinGainDb = -40;
    private const double MaxGainDb = 0;

    private static readonly TimeSpan s_minProbeInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxProbeInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_minIdleGapLimit = TimeSpan.Zero;
    private static readonly TimeSpan s_maxIdleGapLimit = TimeSpan.FromSeconds(60);

    /// <summary>Gets the interval between readiness probes (1 s to 10 min).</summary>
    public TimeSpan ProbeInterval { get; private set; }

    /// <summary>Gets the idle gap from which the lead-in is played again (0 to 60 s; 0 = before every entry).</summary>
    public TimeSpan IdleGapLimit { get; private set; }

    /// <summary>Gets the gain of speech entries (−40 to 0 dB; a positive value stops start-up).</summary>
    public double SpeechGainDb { get; private set; }

    /// <summary>Gets the gain of the Japanese Tatoeba clips and of the stories, which have the same loudness (−40 to 0 dB; a positive value stops start-up).</summary>
    public double TatoebaGainDb { get; private set; }

    /// <summary>Gets the gain of podcast episodes (−40 to 0 dB; a positive value stops start-up).</summary>
    public double PodcastGainDb { get; private set; }

    /// <summary>The gain of an entry in dB.</summary>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="showGainDb">The gain of its show, which an episode has on top; 0 for an entry of no show.</param>
    /// <returns>The gain.</returns>
    public double GainOf(EntryKind kind, double showGainDb) => kind switch
    {
        EntryKind.PairJapanese or EntryKind.Story => this.TatoebaGainDb,
        EntryKind.Episode => this.PodcastGainDb + showGainDb,
        _ => this.SpeechGainDb,
    };

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        this.ProbeInterval = SettingParser.ReadDuration(configuration, ProbeIntervalKey, s_minProbeInterval, s_maxProbeInterval, failures) ?? default;
        this.IdleGapLimit = SettingParser.ReadDuration(configuration, IdleGapLimitKey, s_minIdleGapLimit, s_maxIdleGapLimit, failures) ?? default;

        this.SpeechGainDb = ReadGain(configuration, SpeechGainKey, failures) ?? default;
        this.TatoebaGainDb = ReadGain(configuration, TatoebaGainKey, failures) ?? default;
        this.PodcastGainDb = ReadGain(configuration, PodcastGainKey, failures) ?? default;
        return failures;
    }

    /// <summary>Reads a gain of −40 to 0 dB, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The gain, or null when it is missing or invalid.</returns>
    internal static double? ReadGain(IConfiguration configuration, string key, List<string> failures)
    {
        if (double.TryParse(configuration[key], NumberStyles.Float, CultureInfo.InvariantCulture, out double gain)
            && gain is >= MinGainDb and <= MaxGainDb)
        {
            return gain;
        }

        failures.Add($"{key} is missing or not a number of dB from {MinGainDb} to {MaxGainDb}; a positive gain is refused.");
        return null;
    }
}
