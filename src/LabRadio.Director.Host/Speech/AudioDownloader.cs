// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Speech;

/// <summary>Fetches the stored audio of the speech host into the director's own folder.</summary>
internal sealed class AudioDownloader
{
    /// <summary>The name of the HTTP client that carries the token and the download timeout.</summary>
    public const string HttpClientName = "speech-download";

    private readonly HttpClient _http;
    private readonly SpeechFiles _files;
    private readonly string _directory;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly CallLocks _locks;
    private readonly ILogger<AudioDownloader> _logger;

    /// <summary>Initializes a new instance of the <see cref="AudioDownloader"/> class.</summary>
    /// <param name="http">The HTTP client; its base address is the speech base URL.</param>
    /// <param name="files">The stored speech files; a download uses the one that it finds or writes.</param>
    /// <param name="timeout">The longest time one attempt may take, body included.</param>
    /// <param name="time">The clock of the attempt timeout.</param>
    /// <param name="locks">The locks that every downloader of the host shares.</param>
    /// <param name="logger">The logger.</param>
    public AudioDownloader(HttpClient http, SpeechFiles files, TimeSpan timeout, TimeProvider time, CallLocks locks, ILogger<AudioDownloader> logger)
    {
        this._http = http;
        this._files = files;
        this._directory = files.Folder;
        this._timeout = timeout;
        this._time = time;
        this._locks = locks;
        this._logger = logger;
    }

    /// <summary>Deletes the part files that an interrupted download left behind.</summary>
    public void DeletePartFiles()
    {
        if (!Directory.Exists(this._directory))
        {
            return;
        }

        foreach (string part in Directory.EnumerateFiles(this._directory, "*" + StateRootLayout.PartExtension))
        {
            File.Delete(part);
        }
    }

    /// <summary>
    /// Makes sure a valid copy of the audio exists locally; one retry after a failed attempt. Downloads of one id go one after another,
    /// because they write to one part file, so the later one finds the file of the earlier one; the time limits start after the wait.
    /// </summary>
    /// <param name="id">The audio id (64 lower-case hexadecimal characters).</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The path of the copy, or null when the download failed.</returns>
    public async Task<string?> DownloadAsync(string id, CancellationToken cancellationToken)
    {
        if (!SpeechEnvelopeCodec.IsValidId(id))
        {
            return null;
        }

        SemaphoreSlim turn = this._locks.Downloads.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? path = await this.DownloadInTurnAsync(id, cancellationToken).ConfigureAwait(false);
            if (path is not null)
            {
                // From now on a download of the id only finds the file, so nothing is left to lock. After a failure the next one still writes.
                this._locks.Downloads.TryRemove(KeyValuePair.Create(id, turn));
            }

            return path;
        }
        finally
        {
            turn.Release();
        }
    }

    private async Task<string?> DownloadInTurnAsync(string id, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(this._directory);
        if (this._files.Use(id) is { } stored)
        {
            return stored;
        }

        string invalid = Path.Combine(this._directory, StateRootLayout.WavFile(id));
        if (File.Exists(invalid))
        {
            this._logger.LogWarning("Stored audio copy rejected: not a valid WAV; downloading again.");
            File.Delete(invalid);
        }

        string part = Path.Combine(this._directory, id + StateRootLayout.PartExtension);
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using CancellationTokenSource attemptTimeout = new(this._timeout, this._time);
                using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, attemptTimeout.Token);
                if (await this.TryFetchAsync(id, part, bounded.Token).ConfigureAwait(false))
                {
                    return this._files.Store(id, part);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                && ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                this._logger.LogWarning("Audio download attempt {Attempt} failed ({Failure}).", attempt, ex.GetType().Name);
            }

            DeleteQuietly(part);
        }

        return null;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start-up deletes leftover part files.
        }
    }

    private async Task<bool> TryFetchAsync(string id, string part, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await this._http.GetAsync(new Uri(SpeechEnvelope.AudioRoutePrefix + id, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        long? declared = response.Content.Headers.ContentLength;
        if (response.StatusCode != HttpStatusCode.OK || declared is null or < StoredWav.HeaderLength)
        {
            this._logger.LogWarning("Audio download refused: status {Status}, length declared {Declared}.", (int)response.StatusCode, declared is not null);
            return false;
        }

        using (FileStream file = new(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            file.Flush(flushToDisk: true);
        }

        if (new FileInfo(part).Length != declared || !StoredWav.TryReadSeconds(part, out _))
        {
            this._logger.LogWarning("Audio download rejected: wrong size or not a valid WAV.");
            return false;
        }

        return true;
    }
}
