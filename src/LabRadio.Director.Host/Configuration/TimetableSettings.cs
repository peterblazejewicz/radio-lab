// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>One entry of the timetable: a block that every broadcast day has.</summary>
/// <param name="Start">The local start; the block lasts until the start of the next entry, the last one until the end of the on-air hours.</param>
/// <param name="News">Whether the block has news.</param>
/// <param name="Pairs">Whether the block has sentence pairs.</param>
/// <param name="Shows">The feed ids of the lasting shows that the block takes episodes from; empty for a repeat.</param>
/// <param name="Repeats">The start of the entry whose episodes the block repeats; null for a block with shows of its own.</param>
internal sealed record TimetableEntry(TimeOnly Start, bool News, bool Pairs, IReadOnlyList<string> Shows, TimeOnly? Repeats);

/// <summary>
/// The timetable <c>LabRadio:Timetable:&lt;n&gt;:*</c>, numbered from 0 with no gap and the same for every day, or an empty text, with
/// which nothing is scheduled. Failures name the key, never the value.
/// </summary>
internal sealed class TimetableSettings
{
    /// <summary>Configuration key of the timetable; an entry is <c>LabRadio:Timetable:&lt;n&gt;</c>.</summary>
    public const string TimetableKey = "LabRadio:Timetable";

    /// <summary>Entry field of the local start of the block.</summary>
    public const string StartField = "Start";

    /// <summary>Entry field of the news of the block.</summary>
    public const string NewsField = "News";

    /// <summary>Entry field of the sentence pairs of the block.</summary>
    public const string PairsField = "Pairs";

    /// <summary>Entry section of the shows of the block; the feed id of a show is <c>Shows:&lt;m&gt;</c>.</summary>
    public const string ShowsField = "Shows";

    /// <summary>Entry field of the start of the entry that the block repeats.</summary>
    public const string RepeatsField = "Repeats";

    private const int MaxNewsBlocks = 4;

    private static readonly string[] s_fields = [StartField, NewsField, PairsField, ShowsField, RepeatsField];

    /// <summary>Gets the entries in the order of the list, which is that of their starts; empty when nothing is scheduled.</summary>
    public IReadOnlyList<TimetableEntry> Entries { get; private set; } = [];

    /// <summary>Returns the configuration key of one field of an entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="field">The field.</param>
    /// <returns>The key <c>LabRadio:Timetable:&lt;index&gt;:&lt;field&gt;</c>.</returns>
    public static string Key(int index, string field) => $"{EntryKey(index)}:{field}";

    /// <summary>Returns the configuration key of one show of an entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="show">The show index.</param>
    /// <returns>The key <c>LabRadio:Timetable:&lt;index&gt;:Shows:&lt;show&gt;</c>.</returns>
    public static string ShowKey(int index, int show) => string.Create(CultureInfo.InvariantCulture, $"{Key(index, ShowsField)}:{show}");

    /// <summary>Counts the entries with news, also in a timetable that is not valid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The number of blocks with news on each broadcast day.</returns>
    public static int CountNewsBlocks(IConfiguration configuration) =>
        configuration.GetSection(TimetableKey).GetChildren().Count(e => bool.TryParse(e[NewsField], out bool news) && news);

    /// <summary>
    /// Reads the timetable from configuration and returns the keys that are missing or invalid. The checks of the whole list follow only
    /// when every entry can be read and the programme settings, which report their own failures, are valid.
    /// </summary>
    /// <param name="configuration">The configuration; the checks also read the on-air hours, the preparation lead and the feed list.</param>
    /// <returns>The failure messages; empty when the timetable is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        string? text = configuration[TimetableKey];
        bool hasEntries = configuration.GetSection(TimetableKey).GetChildren().Any();
        if (hasEntries ? text is not null : text is not "")
        {
            failures.Add($"{TimetableKey} must have entries, or be set to an empty text when nothing is scheduled.");
        }

        // Only a podcast feed may have a kind, so the kind alone tells a lasting show.
        HashSet<string> lastingShows = [.. configuration.GetSection(FeedListSettings.FeedsKey).GetChildren()
            .Where(f => f[FeedListSettings.KindField] == FeedListSettings.LastingKind)
            .Select(f => f[FeedListSettings.IdField])
            .OfType<string>()];
        List<TimetableEntry> entries = [.. SettingParser.ReadListIndices(configuration, TimetableKey, failures)
            .Select(index => ReadEntry(configuration, index, lastingShows, failures))];
        ProgrammeSettings programme = new();
        if (failures.Count == 0 && programme.Populate(configuration).Count == 0)
        {
            CheckTimes(entries, programme, failures);
            CheckNewsAndRepeats(entries, programme, failures);
            this.Entries = entries;
        }

        return failures;
    }

    private static string EntryKey(int index) => string.Create(CultureInfo.InvariantCulture, $"{TimetableKey}:{index}");

    private static TimetableEntry ReadEntry(IConfiguration configuration, int index, HashSet<string> lastingShows, List<string> failures)
    {
        foreach (IConfigurationSection field in configuration.GetSection(EntryKey(index)).GetChildren())
        {
            if (!s_fields.Contains(field.Key, StringComparer.OrdinalIgnoreCase))
            {
                failures.Add($"{field.Path} is not a field of a block.");
            }
        }

        TimeOnly? start = SettingParser.ReadLocalTime(configuration, Key(index, StartField), failures);
        bool? news = SettingParser.ReadBool(configuration, Key(index, NewsField), failures);
        bool? pairs = SettingParser.ReadBool(configuration, Key(index, PairsField), failures);
        IConfigurationSection shows = configuration.GetSection(Key(index, ShowsField));
        string repeatsKey = Key(index, RepeatsField);
        bool isRepeat = !string.IsNullOrEmpty(configuration[repeatsKey]);
        if (!string.IsNullOrEmpty(shows.Value) || shows.GetChildren().Any() == isRepeat)
        {
            failures.Add($"{shows.Path} must be a list of shows, or be absent in a block with {RepeatsField}; a block has one of the two.");
        }

        List<string> ids = [];
        foreach (int show in SettingParser.ReadListIndices(configuration, shows.Path, failures))
        {
            string id = configuration[ShowKey(index, show)] ?? string.Empty;
            if (!lastingShows.Contains(id))
            {
                failures.Add($"{ShowKey(index, show)} is not the id of a podcast feed with {FeedListSettings.KindField} {FeedListSettings.LastingKind}.");
            }
            else if (ids.Contains(id))
            {
                failures.Add($"{ShowKey(index, show)} repeats an earlier show of the block.");
            }

            ids.Add(id);
        }

        TimeOnly? repeats = isRepeat ? SettingParser.ReadLocalTime(configuration, repeatsKey, failures) : null;
        return new TimetableEntry(start ?? default, news ?? false, pairs ?? false, ids, repeats);
    }

    /// <summary>The blocks fill the on-air hours from their start on, each at least half of the preparation lead long.</summary>
    private static void CheckTimes(List<TimetableEntry> entries, ProgrammeSettings programme, List<string> failures)
    {
        for (int index = 0; index < entries.Count; index++)
        {
            TimeOnly start = entries[index].Start;
            TimeOnly end = index + 1 < entries.Count ? entries[index + 1].Start : programme.OnAirEnd;
            if (index == 0 && start != programme.OnAirStart)
            {
                failures.Add($"{Key(index, StartField)} must be equal to {ProgrammeSettings.OnAirStartKey}.");
            }
            else if (index > 0 && start <= entries[index - 1].Start)
            {
                failures.Add($"{Key(index, StartField)} must be later than the start of the block before.");
            }
            else if (start >= programme.OnAirEnd)
            {
                failures.Add($"{Key(index, StartField)} must be before {ProgrammeSettings.OnAirEndKey}.");
            }
            else if (start < end && end - start < programme.PreparationLead / 2)
            {
                failures.Add($"{Key(index, StartField)} starts a block that is shorter than half of {ProgrammeSettings.PreparationLeadKey}.");
            }
        }
    }

    /// <summary>At most four blocks have news; each block of the second half of the on-air hours repeats a block of the first half, no two the same one.</summary>
    private static void CheckNewsAndRepeats(List<TimetableEntry> entries, ProgrammeSettings programme, List<string> failures)
    {
        TimeOnly middle = programme.OnAirStart.Add((programme.OnAirEnd - programme.OnAirStart) / 2);
        HashSet<TimeOnly> repeated = [];
        int newsBlocks = 0;
        for (int index = 0; index < entries.Count; index++)
        {
            TimetableEntry entry = entries[index];
            if (entry.News && ++newsBlocks > MaxNewsBlocks)
            {
                failures.Add($"{Key(index, NewsField)} gives news to more than {MaxNewsBlocks} blocks.");
            }

            string repeatsKey = Key(index, RepeatsField);
            if (entry.Start < middle)
            {
                if (entry.Repeats is not null)
                {
                    failures.Add($"{repeatsKey} is set, but a block of the first half of the on-air hours has {ShowsField}.");
                }
            }
            else if (entry.Repeats is not { } source)
            {
                failures.Add($"{repeatsKey} is missing; a block of the second half of the on-air hours repeats one of the first half.");
            }
            else if (source >= middle || !entries.Exists(e => e.Start == source))
            {
                failures.Add($"{repeatsKey} is not the {StartField} of a block of the first half of the on-air hours.");
            }
            else if (!repeated.Add(source))
            {
                failures.Add($"{repeatsKey} is the {StartField} of a block that an earlier entry repeats.");
            }
        }
    }
}
