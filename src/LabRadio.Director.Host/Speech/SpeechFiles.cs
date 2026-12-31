// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Speech;

/// <summary>
/// The stored speech files of the audio folder. Each use sets the write time of a file, so that time says since when the file was not
/// used. One lock covers a use and the look at the age with the delete, so a file that is being used is not deleted.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="time">The clock of the write times.</param>
/// <param name="logger">The logger.</param>
internal sealed class SpeechFiles(StateRootPaths paths, TimeProvider time, ILogger<SpeechFiles> logger)
{
    private readonly Lock _lock = new();

    /// <summary>Gets the folder of the files, also that of the downloads in progress.</summary>
    public string Folder => paths.Audio;

    /// <summary>Uses a stored file.</summary>
    /// <param name="id">The audio id.</param>
    /// <returns>The path, or null when the file is missing or no valid WAV.</returns>
    public string? Use(string id)
    {
        lock (this._lock)
        {
            string? path = paths.ValidAudioFile(id);
            if (path is not null)
            {
                this.MarkUsed(path);
            }

            return path;
        }
    }

    /// <summary>Moves a complete download to its final name; that is its first use.</summary>
    /// <param name="id">The audio id.</param>
    /// <param name="part">The path of the download.</param>
    /// <returns>The path of the stored file.</returns>
    public string Store(string id, string part)
    {
        string path = paths.AudioFile(id);
        lock (this._lock)
        {
            File.Move(part, path, overwrite: true);
            this.MarkUsed(path);
        }

        return path;
    }

    /// <summary>
    /// Deletes a file that was not used since an instant. A file that is being read: Linux takes the name away and the read goes on;
    /// Windows refuses the delete, and the next clean-up tries again.
    /// </summary>
    /// <param name="id">The audio id.</param>
    /// <param name="oldest">The oldest last use with which a file stays.</param>
    /// <returns>True when the file was deleted.</returns>
    public bool DeleteUnused(string id, DateTimeOffset oldest)
    {
        string path = paths.AudioFile(id);
        try
        {
            lock (this._lock)
            {
                if (File.GetLastWriteTimeUtc(path) >= oldest.UtcDateTime)
                {
                    return false;
                }

                File.Delete(path);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Unused speech file not deleted ({Failure}).", ex.GetType().Name);
            return false;
        }
    }

    private void MarkUsed(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, time.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Write time of a speech file not set ({Failure}).", ex.GetType().Name);
        }
    }
}
