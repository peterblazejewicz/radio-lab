// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace LabRadio.Director.Host.Programme;

/// <summary>The newest checkpoint of a programme.</summary>
/// <param name="Info">The key of the checkpoint for the workflow package; its session id is the programme id.</param>
/// <param name="Build">The stamp of the build that wrote it; a run resumes only when it equals <see cref="BuildStamp.Current"/>.</param>
/// <param name="Step">The number of the superstep that it follows.</param>
/// <param name="Finished">Whether no message is queued: the run had ended, and a resume would wait for input that never comes.</param>
internal sealed record StoredCheckpoint(CheckpointInfo Info, string Build, int Step, bool Finished);

/// <summary>
/// The checkpoints of the programme workflow, one file each in <c>checkpoints/&lt;programme_id&gt;/</c>, named
/// <c>&lt;sequence&gt;-&lt;checkpoint id&gt;.json</c>. The sequence gives the order, so there is no index file that could disagree with
/// the folder. Files are written atomically: a cut write leaves the older checkpoints whole.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of a failed write.</param>
internal sealed class CheckpointStore(StateRootPaths paths, ILogger<CheckpointStore> logger) : JsonCheckpointStore
{
    private const char SequenceEnd = '-';

    /// <summary>
    /// Writes a checkpoint after the newest one of the programme. A failed write is logged and not thrown: an exception from the store
    /// would end the run, which can go on without this checkpoint.
    /// </summary>
    /// <param name="sessionId">The programme id.</param>
    /// <param name="value">The checkpoint of the workflow package, stored unchanged.</param>
    /// <param name="parent">The checkpoint before it; not stored, the sequence gives the order.</param>
    /// <returns>The key of the checkpoint, also when its file could not be written.</returns>
    public override async ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        CheckpointInfo info = new(sessionId, Guid.NewGuid().ToString("N"));
        try
        {
            int sequence = this.Files(sessionId).Select(f => f.Sequence).LastOrDefault() + 1;
            string name = sequence.ToString("D6", CultureInfo.InvariantCulture) + SequenceEnd + info.CheckpointId + StateRootPaths.JsonExtension;
            await AtomicFile.WriteJsonAsync(Path.Combine(paths.ProgrammeCheckpoints(sessionId), name), new CheckpointFile(BuildStamp.Current, value), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Checkpoint of {ProgrammeId} not written ({Failure}); the preparation goes on without it.", sessionId, ex.GetType().Name);
        }

        return info;
    }

    /// <summary>Reads one checkpoint of a programme.</summary>
    /// <param name="sessionId">The programme id.</param>
    /// <param name="key">The key of the checkpoint.</param>
    /// <returns>The checkpoint of the workflow package.</returns>
    /// <exception cref="KeyNotFoundException">The folder holds no such checkpoint.</exception>
    /// <exception cref="JsonException">The file is damaged.</exception>
    public override async ValueTask<JsonElement> RetrieveCheckpointAsync(string sessionId, CheckpointInfo key)
    {
        string? path = this.Files(sessionId).Where(f => f.Info.Equals(key)).Select(f => f.Path).FirstOrDefault();
        CheckpointFile? file = path is null ? null : await AtomicFile.ReadJsonAsync<CheckpointFile>(path, CancellationToken.None).ConfigureAwait(false);
        return file?.Checkpoint ?? throw new KeyNotFoundException($"No checkpoint {key.CheckpointId} of {sessionId}.");
    }

    /// <summary>Lists the checkpoints of a programme.</summary>
    /// <param name="sessionId">The programme id.</param>
    /// <param name="withParent">Ignored: the workflow package never asks for the children of one checkpoint.</param>
    /// <returns>The keys, oldest first; empty when the programme has no folder.</returns>
    public override ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null) =>
        ValueTask.FromResult<IEnumerable<CheckpointInfo>>([.. this.Files(sessionId).Select(f => f.Info)]);

    /// <summary>Reads the newest checkpoint of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The checkpoint, or null when the programme has none.</returns>
    /// <exception cref="JsonException">The file is damaged: it is no JSON or lacks a member that the resume needs.</exception>
    public async Task<StoredCheckpoint?> ReadNewestAsync(string programmeId, CancellationToken cancellationToken)
    {
        (_, CheckpointInfo? info, string? path) = this.Files(programmeId).LastOrDefault();
        CheckpointFile? file = path is null ? null : await AtomicFile.ReadJsonAsync<CheckpointFile>(path, cancellationToken).ConfigureAwait(false);
        if (file is null)
        {
            return null;
        }

        PackageCheckpoint checkpoint = file.Checkpoint.Deserialize<PackageCheckpoint>(StateJson.Options) ?? throw new JsonException("The checkpoint is null.");
        StateJson.EnsureComplete(checkpoint);
        return new StoredCheckpoint(info!, file.Build, checkpoint.StepNumber, checkpoint.RunnerData.QueuedMessages.Values.All(messages => messages.Count == 0));
    }

    /// <summary>The checkpoint files of a programme by sequence, oldest first; a file with another form of name is passed over.</summary>
    private IEnumerable<(int Sequence, CheckpointInfo Info, string Path)> Files(string programmeId)
    {
        string folder = paths.ProgrammeCheckpoints(programmeId);
        List<(int Sequence, CheckpointInfo Info, string Path)> files = [];
        foreach (string path in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*" + SequenceEnd + "*" + StateRootPaths.JsonExtension) : [])
        {
            string[] name = Path.GetFileNameWithoutExtension(path).Split(SequenceEnd, 2);
            if (int.TryParse(name[0], NumberStyles.None, CultureInfo.InvariantCulture, out int sequence) && name[1].Length > 0)
            {
                files.Add((sequence, new CheckpointInfo(programmeId, name[1]), path));
            }
        }

        return files.OrderBy(f => f.Sequence);
    }

    /// <summary>The content of a checkpoint file.</summary>
    /// <param name="Build">The stamp of the build that wrote it.</param>
    /// <param name="Checkpoint">The checkpoint of the workflow package.</param>
    private sealed record CheckpointFile(string Build, JsonElement Checkpoint);

    /// <summary>The members of the package's checkpoint that the director reads, by the names that the package gives them.</summary>
    /// <param name="StepNumber">The superstep number.</param>
    /// <param name="RunnerData">The state of the runner.</param>
    private sealed record PackageCheckpoint([property: JsonPropertyName("stepNumber")] int StepNumber, [property: JsonPropertyName("runnerData")] PackageRunnerData RunnerData);

    /// <summary>The runner state of the package's checkpoint.</summary>
    /// <param name="QueuedMessages">The messages of the next superstep by receiver.</param>
    private sealed record PackageRunnerData([property: JsonPropertyName("queuedMessages")] IReadOnlyDictionary<string, IReadOnlyList<JsonElement>> QueuedMessages);
}
