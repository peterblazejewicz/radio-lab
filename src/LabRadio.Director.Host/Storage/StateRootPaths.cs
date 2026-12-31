// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Storage;

/// <summary>The paths of the director state root. Folders are created on first write.</summary>
/// <param name="root">The state root (<c>LabRadio:StateRoot</c>).</param>
internal sealed class StateRootPaths(string root)
{
    private const string SourceFolder = "source";

    /// <summary>The extension of a JSON file.</summary>
    public const string JsonExtension = ".json";

    /// <summary>The extension of a stored episode.</summary>
    public const string Mp3Extension = ".mp3";

    /// <summary>The end of the name of an episode download in progress.</summary>
    public const string EpisodePartSuffix = StateRootLayout.PartExtension + Mp3Extension;

    private const string EpisodesFolder = "episodes";
    private const string ProgrammesFolder = "programmes";
    private const string PlayoutFolder = "playout";
    private const string MuteFile = "mute.json";
    private const string PauseFile = "pause.json";
    private const string DevelopmentRunFile = "development-run.json";
    private const string OnAirFile = "on-air";
    private const string SegmentsExtension = ".segments.json";
    private const string FillOrderExtension = ".fill.json";
    private const string PreparationExtension = ".preparation.json";
    private const string KeysFolder = "keys";
    private const string CheckpointsFolder = "checkpoints";
    private const string ChoicesFile = "choices.json";

    /// <summary>Gets the state root.</summary>
    public string Root { get; } = root;

    /// <summary>Gets the folder of downloaded speech audio, the pair clips and the lead-in WAV.</summary>
    public string Audio => Path.Combine(this.Root, StateRootLayout.AudioFolder);

    /// <summary>Gets the stored WAV of one audio id: speech audio or a pair clip.</summary>
    /// <param name="id">The audio id (64 lower-case hexadecimal characters).</param>
    /// <returns>The path.</returns>
    public string AudioFile(string id) => Path.Combine(this.Audio, StateRootLayout.WavFile(id));

    /// <summary>Gets the stored WAV of an audio id when the id is valid and its file is a valid WAV.</summary>
    /// <param name="id">The audio id.</param>
    /// <returns>The path, or null.</returns>
    public string? ValidAudioFile(string id)
    {
        if (!SpeechEnvelopeCodec.IsValidId(id))
        {
            return null;
        }

        string path = this.AudioFile(id);
        return File.Exists(path) && StoredWav.TryReadSeconds(path, out _) ? path : null;
    }

    /// <summary>Gets the folder of the downloaded podcast episodes and their downloads in progress.</summary>
    public string Episodes => Path.Combine(this.Root, EpisodesFolder);

    /// <summary>Gets the stored MP3 of one episode, named by the SHA-256 of its bytes.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    /// <returns>The path.</returns>
    public string EpisodeFile(string sha256) => Path.Combine(this.Episodes, sha256 + Mp3Extension);

    /// <summary>
    /// Gets the download in progress of one enclosure, named by the SHA-256 of its URL. The name ends like that of an MP3, because the
    /// decoder goes by it when it does not know the first bytes.
    /// </summary>
    /// <param name="urlHash">The SHA-256 of the enclosure URL (64 lower-case hexadecimal characters).</param>
    /// <returns>The path.</returns>
    public string EpisodePart(string urlHash) => Path.Combine(this.Episodes, urlHash + EpisodePartSuffix);

    /// <summary>Gets the pair pool, which only the copy step from the workstation writes.</summary>
    public string PairPool => StateRootLayout.PoolPath(this.Root);

    /// <summary>Gets the list of the recorded stories, which only the copy step from the workstation writes.</summary>
    public string Stories => Path.Combine(this.Root, StateRootLayout.StoriesFolder, StateRootLayout.StoriesFile);

    /// <summary>Gets the stored WAV of one story.</summary>
    /// <param name="id">The audio id (64 lower-case hexadecimal characters).</param>
    /// <returns>The path.</returns>
    public string StoryFile(string id) => Path.Combine(this.Root, StateRootLayout.StoriesFolder, StateRootLayout.AudioFolder, StateRootLayout.WavFile(id));

    /// <summary>Gets the gate results (JSONL, one writer: the gate result log).</summary>
    public string GateResults => Path.Combine(this.Root, "gate", "gate-results.jsonl");

    /// <summary>Gets the last good bulletin.</summary>
    public string LastGoodBulletin => Path.Combine(this.Root, "news", "last-good-bulletin.json");

    /// <summary>Gets the phrase index.</summary>
    public string PhraseIndex => Path.Combine(this.Root, "phrases", "index.json");

    /// <summary>Gets the as-run log (JSONL, one writer: the as-run log service).</summary>
    public string AsRun => Path.Combine(this.Root, "as-run", "as-run.jsonl");

    /// <summary>Gets the folder of the feed sources: one folder for each feed id, and that of the hosts.</summary>
    public string Source => Path.Combine(this.Root, SourceFolder);

    /// <summary>Gets the folder of the fetch states: one file for each host, named by it.</summary>
    public string SourceHosts => Path.Combine(this.Source, "hosts");

    /// <summary>Gets the fetch state of one feed host.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <returns>The path.</returns>
    public string HostState(string host) => Path.Combine(this.SourceHosts, host + JsonExtension);

    /// <summary>Gets the item store of one feed.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <returns>The path.</returns>
    public string Items(string feedId) => Path.Combine(this.Root, SourceFolder, feedId, "items.json");

    /// <summary>Gets the episode store of the podcast feed.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <returns>The path.</returns>
    public string EpisodeStore(string feedId) => Path.Combine(this.Root, SourceFolder, feedId, "episodes.json");

    /// <summary>Gets the folder of the running orders, one file per programme.</summary>
    public string RunningOrders => Path.Combine(this.Root, "running-orders");

    /// <summary>Gets the running order of one programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string RunningOrder(string programmeId) => Path.Combine(this.RunningOrders, programmeId + JsonExtension);

    /// <summary>Gets the fill order of one programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string FillOrder(string programmeId) => Path.Combine(this.RunningOrders, programmeId + FillOrderExtension);

    /// <summary>Gets the preparation counter of one programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string Preparation(string programmeId) => Path.Combine(this.Root, ProgrammesFolder, programmeId + PreparationExtension);

    /// <summary>Gets the folder of the workflow checkpoints, one folder per programme.</summary>
    public string Checkpoints => Path.Combine(this.Root, CheckpointsFolder);

    /// <summary>Gets the folder of the workflow checkpoints of one programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string ProgrammeCheckpoints(string programmeId) => Path.Combine(this.Checkpoints, programmeId);

    /// <summary>Gets the choice file of one programme in preparation, which lies beside its checkpoints.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string Choices(string programmeId) => Path.Combine(this.ProgrammeCheckpoints(programmeId), ChoicesFile);

    /// <summary>Gets the mute state that the director of an earlier build kept; this one only removes the file.</summary>
    public string Mute => Path.Combine(this.Root, PlayoutFolder, MuteFile);

    /// <summary>Gets the pause file, which exists while the broadcast is paused.</summary>
    public string Pause => Path.Combine(this.Root, PlayoutFolder, PauseFile);

    /// <summary>Gets the file of the development run, which exists while one is on.</summary>
    public string DevelopmentRun => Path.Combine(this.Root, PlayoutFolder, DevelopmentRunFile);

    /// <summary>Gets the empty file whose write time says until when the entry on air was heard.</summary>
    public string OnAir => Path.Combine(this.Root, PlayoutFolder, OnAirFile);

    /// <summary>Gets the segment summary of one programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The path.</returns>
    public string Segments(string programmeId) => Path.Combine(this.Root, ProgrammesFolder, programmeId + SegmentsExtension);

    /// <summary>Gets the folder of the data-protection key ring.</summary>
    public string Keys => Path.Combine(this.Root, KeysFolder);

    /// <summary>Gives a path under the state root relative to the root, with forward slashes, so a log line holds no absolute path.</summary>
    /// <param name="path">A path under the state root.</param>
    /// <returns>The relative path.</returns>
    public string Relative(string path) => Path.GetRelativePath(this.Root, path).Replace('\\', '/');
}
