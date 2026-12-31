// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Pairs.Import.Audio;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Pairs.Import.Fetch;
using LabRadio.Pairs.Import.Pool;
using LabRadio.Shared.Configuration;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Storage;
using LabRadio.Shared.Text;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import;

/// <summary>One entry of the hand-written story list. A field that is missing is empty here, and a null of the file stays null.</summary>
/// <param name="Id">The id of the story.</param>
/// <param name="Title">The Japanese title.</param>
/// <param name="TitleEn">The English title.</param>
/// <param name="AudioUrl">The <c>https</c> address of the recording.</param>
/// <param name="Source">The public address that the credit links to.</param>
/// <param name="Credit">The credit line.</param>
/// <param name="Licence">The name of the licence.</param>
internal sealed record StoryListEntry(string Id = "", string Title = "", string TitleEn = "", string AudioUrl = "", string Source = "", string Credit = "", string Licence = "");

/// <summary>
/// One import of the recorded stories with valid settings: the list is read and checked; each recording that is not stored yet is
/// fetched, host by host, under the fetch rules and the state of its host; then every stored recording of the list is normalised and the
/// list of the stories is written new. A stored recording gets no request, so a cancelled run goes on where it was. Each story that is
/// left out is named with its reason, on the console and in the import log, which also gets a start and an end record of the run.
/// </summary>
/// <param name="settings">The validated settings.</param>
/// <param name="ffmpeg">The loudness normalisation, with no cut.</param>
/// <param name="http">The client.</param>
/// <param name="time">The clock.</param>
/// <param name="console">The console of the report.</param>
/// <param name="logger">The logger of the start failures.</param>
internal sealed class StoryImport(ImportSettings settings, FfmpegLoudness ffmpeg, HttpClient http, TimeProvider time, TextWriter console, ILogger logger)
{
    /// <summary>The start of the reason of an entry without a field; the name of the field follows.</summary>
    private const string MissingField = "missing_";

    /// <summary>The reason of an entry with the id of an earlier one.</summary>
    private const string RepeatedId = "repeated_id";

    /// <summary>The reason of an entry with the recording address of an earlier one.</summary>
    private const string RepeatedAudioUrl = "repeated_audio_url";

    /// <summary>The reason of an entry whose recording has no <c>https</c> address.</summary>
    private const string AudioUrlNotHttps = "audio_url_not_https";

    /// <summary>The reason of an entry whose credit link is no <c>https</c> address.</summary>
    private const string SourceNotHttps = "source_not_https";

    /// <summary>The reason of an entry whose English title holds Japanese, which the English voice cannot say.</summary>
    private const string TitleEnJapanese = "title_en_japanese";

    private const string IncompleteHostState = "The clip fetch state of {Host} under import/fetch/ does not hold a complete state.";

    private readonly ImportPaths _paths = new(settings.StateRoot);
    private readonly ImportLog _log = new(new ImportPaths(settings.StateRoot).Log, time);
    private readonly RunCounts _counts = new();
    private readonly List<ClipFetchPolicy> _policies = [];
    private int _leftOut;

    /// <summary>Runs the import to its exit code.</summary>
    /// <param name="cancellationToken">The token of Ctrl+C; its cancellation is thrown.</param>
    /// <returns>The exit code.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        this._paths.Sweep();
        if (await ffmpeg.VersionAsync(cancellationToken).ConfigureAwait(false) is not { } ffmpegVersion)
        {
            logger.LogError(ImportRun.FfmpegDoesNotRun, ImportSettings.FfmpegPathKey);
            return ImportApp.ConfigurationError;
        }

        if (await this.ReadListAsync(cancellationToken).ConfigureAwait(false) is not { } list)
        {
            logger.LogError("{Key} does not hold a JSON list of stories.", ImportSettings.StoryListKey);
            return ImportApp.ConfigurationError;
        }

        (List<(StoryListEntry Entry, Uri AudioUrl)> stories, List<StoryLogRecord> faults) = Check(list);
        List<(StoryListEntry Entry, Uri AudioUrl)> missing = [.. stories.Where(s => !File.Exists(this._paths.StorySource(s.AudioUrl)))];
        List<(IGrouping<string, (StoryListEntry Entry, Uri AudioUrl)> Stories, ClipFetchPolicy Policy)> hosts = [];
        foreach (IGrouping<string, (StoryListEntry Entry, Uri AudioUrl)> host in missing.GroupBy(s => s.AudioUrl.Host))
        {
            ClipFetchStateStore store = new(this._paths, host.Key);
            ClipFetchState state;
            try
            {
                state = await store.ReadAsync(time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                logger.LogError(IncompleteHostState, host.Key);
                return ImportApp.ConfigurationError;
            }

            ClipFetchPolicy policy = new(http, settings, host.First().AudioUrl, settings.MaxStoryBytes, store, state, time, this._log, console, logger);
            this._policies.Add(policy);
            hosts.Add((host, policy));
        }

        string importVersion = UserAgent.VersionText(typeof(StoryImport).Assembly.GetName().Version);
        await this._log.RunStartedAsync(importVersion, ffmpegVersion, textLicenceSource: null, joinCounts: null).ConfigureAwait(false);
        string? stopReason = null;
        List<StoryRecord> records = [];
        try
        {
            foreach (StoryLogRecord fault in faults)
            {
                await this.LeaveOutAsync(fault).ConfigureAwait(false);
            }

            foreach ((IGrouping<string, (StoryListEntry Entry, Uri AudioUrl)> host, ClipFetchPolicy policy) in hosts)
            {
                await this.FetchAsync(host, policy, cancellationToken).ConfigureAwait(false);
                stopReason ??= policy.RunStop;
            }

            foreach ((StoryListEntry Entry, Uri AudioUrl) story in stories.Where(s => File.Exists(this._paths.StorySource(s.AudioUrl))))
            {
                if (await this.NormaliseAsync(story.Entry, story.AudioUrl, cancellationToken).ConfigureAwait(false) is { } record)
                {
                    records.Add(record);
                    if (missing.Contains(story))
                    {
                        this._counts.Added++;
                    }
                    else
                    {
                        this._counts.Kept++;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await this.EndLogAsync(ImportRun.Interrupted).ConfigureAwait(false);
            throw;
        }

        this._paths.EmptyWork();
        await JsonLines.WriteAllAsync(this._paths.Stories, records, CancellationToken.None).ConfigureAwait(false);
        await this.EndLogAsync(stopReason).ConfigureAwait(false);
        await console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"Run ended: stored {records.Count}, left out {this._leftOut}.")).ConfigureAwait(false);
        return ImportApp.ExitCodeOf(stopReason);
    }

    /// <summary>
    /// The reason why an entry cannot be used by itself, or null: the first field that is missing or empty, an address that is not
    /// <c>https</c>, or Japanese in the English title.
    /// </summary>
    private static string? Fault(StoryListEntry entry)
    {
        (string Name, string Value)[] fields =
        [
            (nameof(entry.Id), entry.Id),
            (nameof(entry.Title), entry.Title),
            (nameof(entry.TitleEn), entry.TitleEn),
            (nameof(entry.AudioUrl), entry.AudioUrl),
            (nameof(entry.Source), entry.Source),
            (nameof(entry.Credit), entry.Credit),
            (nameof(entry.Licence), entry.Licence),
        ];
        return Array.Find(fields, f => string.IsNullOrWhiteSpace(f.Value)).Name is { } missing ? MissingField + JsonNamingPolicy.SnakeCaseLower.ConvertName(missing)
            : !SettingParser.TryHttpsUrl(entry.AudioUrl, out _) ? AudioUrlNotHttps
            : !SettingParser.TryHttpsUrl(entry.Source, out _) ? SourceNotHttps
            : JapaneseCharacters.ContainsAny(entry.TitleEn) ? TitleEnJapanese
            : null;
    }

    private static StoryLogRecord Record(string storyId) => new(string.Empty, default, storyId, ImportLog.LeftOut, null);

    /// <summary>Reads the story list; null when the file holds no JSON list of objects.</summary>
    private async Task<StoryListEntry[]?> ReadListAsync(CancellationToken cancellationToken)
    {
        FileStream stream = File.OpenRead(settings.StoryList);
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                return await JsonSerializer.DeserializeAsync<StoryListEntry[]>(stream, RecordJson.Options, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // The message of the exception may hold text of the list.
                return null;
            }
        }
    }

    /// <summary>
    /// Splits the list: the entries with a fault of their own, or with the id or the recording address of an earlier one, get the record
    /// that leaves them out; the others are given with their address.
    /// </summary>
    private static (List<(StoryListEntry Entry, Uri AudioUrl)> Stories, List<StoryLogRecord> Faults) Check(StoryListEntry[] list)
    {
        List<(StoryListEntry Entry, Uri AudioUrl)> stories = [];
        List<StoryLogRecord> faults = [];
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<string> audioUrls = new(StringComparer.Ordinal);
        for (int i = 0; i < list.Length; i++)
        {
            StoryListEntry entry = list[i] ?? new StoryListEntry();
            string? reason = Fault(entry)
                ?? (!ids.Add(entry.Id) ? RepeatedId
                    : !audioUrls.Add(new Uri(entry.AudioUrl).AbsoluteUri) ? RepeatedAudioUrl
                    : null);
            if (reason is not null)
            {
                string name = string.IsNullOrWhiteSpace(entry.Id) ? string.Create(CultureInfo.InvariantCulture, $"entry {i + 1}") : entry.Id;
                faults.Add(Record(name) with { Reason = reason });
            }
            else
            {
                stories.Add((entry, new Uri(entry.AudioUrl)));
            }
        }

        return (stories, faults);
    }

    /// <summary>Fetches the recordings of one host, one at a time. A stop of the host, now or in an earlier run, leaves out the stories that are not there yet.</summary>
    private async Task FetchAsync(IGrouping<string, (StoryListEntry Entry, Uri AudioUrl)> host, ClipFetchPolicy policy, CancellationToken cancellationToken)
    {
        if (policy.RunStop is { } stored)
        {
            logger.LogError("The source {Host} is stopped ({StopReason}); delete its fetch state to allow requests again.", host.Key, stored);
        }
        else
        {
            RobotsLogStatus robots = await policy.ReadRobotsAsync(cancellationToken).ConfigureAwait(false);
            await console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"robots.txt of {host.Key}: {RecordJson.NameOf(robots)}; crawl delay {policy.Delay.TotalSeconds} s")).ConfigureAwait(false);
        }

        foreach ((StoryListEntry entry, Uri audioUrl) in host)
        {
            string? stop = policy.RunStop;
            ClipFetch fetch = stop is not null ? new ClipFetch(null, stop) : await policy.FetchStoryAsync(audioUrl, cancellationToken).ConfigureAwait(false);
            if (fetch.Body is { } body)
            {
                await AtomicFile.WriteAsync(this._paths.StorySource(audioUrl), (stream, token) => stream.WriteAsync(body, token).AsTask(), CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                StoryLogRecord record = Record(entry.Id) with { Reason = fetch.Reason, HttpStatus = fetch.HttpStatus, FinalHost = fetch.FinalHost };
                await this.LeaveOutAsync(record, stop is null ? policy.BackoffNote() : string.Empty).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Normalises a stored recording; a passing WAV enters the folder of the stories under its SHA-256. Null when it did not pass.</summary>
    private async Task<StoryRecord?> NormaliseAsync(StoryListEntry entry, Uri audioUrl, CancellationToken cancellationToken)
    {
        string source = this._paths.StorySource(audioUrl);
        Normalisation result = await ffmpeg.NormaliseAsync(source, cancellationToken).ConfigureAwait(false);
        StoryLogRecord record = Record(entry.Id) with { Reason = result.Reason, Before = result.Before, After = result.After, GainDb = result.GainDb, StderrTail = result.StderrTail };
        if (result is not { Reason: null, Wav: { } wav, Seconds: { } seconds, After: { } after, Before: { } before })
        {
            // With no channel count the recording itself could not be decoded, and a stored one is never asked for again.
            string note = result is { Reason: FfmpegLoudness.MeasureFailed, SourceChannels: null }
                ? $"; delete {Path.GetRelativePath(this._paths.Root, source).Replace(Path.DirectorySeparatorChar, '/')} before a new download"
                : string.Empty;
            this._counts.Dropped++;
            await this.LeaveOutAsync(record, note).ConfigureAwait(false);
            return null;
        }

        string audioKey = PoolStore.AudioKeyOf(await File.ReadAllBytesAsync(wav, CancellationToken.None).ConfigureAwait(false));
        Directory.CreateDirectory(this._paths.StoryAudio);
        File.Move(wav, Path.Combine(this._paths.StoryAudio, StateRootLayout.WavFile(audioKey)), overwrite: true);
        await this._log.StoryAsync(record with { Result = ImportLog.Stored, Seconds = seconds, AudioKey = audioKey }).ConfigureAwait(false);
        await console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"story {entry.Id}: stored, {before.ILufs:0.0} -> {after.ILufs:0.0} LUFS, {seconds:0.0} s")).ConfigureAwait(false);
        return new StoryRecord(entry.Id, entry.Title, entry.TitleEn, audioKey, seconds, entry.Source, entry.Credit, entry.Licence);
    }

    /// <summary>
    /// Appends <c>run_ended</c>. Added are the stories of the list whose recording this run fetched, kept those whose recording was
    /// there; dropped are those that the normalisation left out, failed all others that were left out.
    /// </summary>
    private Task EndLogAsync(string? stopReason)
    {
        this._counts.Stored = this._counts.Added;
        this._counts.Failed = this._leftOut - this._counts.Dropped;
        return this._log.RunEndedAsync(this._counts, this._policies.Min(p => p.MinRequestGap), stopReason);
    }

    private async Task LeaveOutAsync(StoryLogRecord record, string note = "")
    {
        this._leftOut++;
        await this._log.StoryAsync(record).ConfigureAwait(false);
        string status = record.Reason == ClipFetchPolicy.HttpStatusFailure ? string.Create(CultureInfo.InvariantCulture, $" {record.HttpStatus}") : string.Empty;
        await console.WriteLineAsync($"story {record.StoryId}: left out ({record.Reason}{status}){note}").ConfigureAwait(false);
    }
}
