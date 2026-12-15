// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Net;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Speech;

/// <summary>Fetches the stored audio of the speech host into the director's own folder (FR-015, data-model.md "Director audio copy").</summary>
internal sealed class AudioDownloader
{
    /// <summary>The name of the HTTP client that carries the token and the download timeout.</summary>
    public const string HttpClientName = "speech-download";

    private const int RiffHeaderLength = 12;
    private readonly HttpClient _http;
    private readonly string _directory;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly ILogger<AudioDownloader> _logger;

    /// <summary>Initializes a new instance of the <see cref="AudioDownloader"/> class.</summary>
    /// <param name="http">The HTTP client; its base address is the speech base URL.</param>
    /// <param name="directory">The folder of the audio copies.</param>
    /// <param name="timeout">The longest time one attempt may take, body included.</param>
    /// <param name="time">The clock of the attempt timeout.</param>
    /// <param name="logger">The logger.</param>
    public AudioDownloader(HttpClient http, string directory, TimeSpan timeout, TimeProvider time, ILogger<AudioDownloader> logger)
    {
        this._http = http;
        this._directory = directory;
        this._timeout = timeout;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Deletes the part files that an interrupted download left behind.</summary>
    public void DeletePartFiles()
    {
        if (!Directory.Exists(this._directory))
        {
            return;
        }

        foreach (string part in Directory.EnumerateFiles(this._directory, "*.part"))
        {
            File.Delete(part);
        }
    }

    /// <summary>Makes sure a valid copy of the audio exists locally; one retry after a failed attempt.</summary>
    /// <param name="id">The audio id (64 lower-case hexadecimal characters).</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The path of the copy, or null when the download failed.</returns>
    public async Task<string?> DownloadAsync(string id, CancellationToken cancellationToken)
    {
        if (!SpeechEnvelopeCodec.IsValidId(id))
        {
            return null;
        }

        Directory.CreateDirectory(this._directory);
        string final = Path.Combine(this._directory, id + ".wav");
        if (File.Exists(final))
        {
            if (HasValidRiffSize(final))
            {
                return final;
            }

            this._logger.LogWarning("Stored audio copy rejected: RIFF size does not match the file size; downloading again.");
            File.Delete(final);
        }

        string part = Path.Combine(this._directory, id + ".part");
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                // The HttpClient timeout ends at the response headers; this token also bounds the body.
                using CancellationTokenSource attemptTimeout = new(this._timeout, this._time);
                using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, attemptTimeout.Token);
                if (await this.TryFetchAsync(id, part, bounded.Token).ConfigureAwait(false))
                {
                    File.Move(part, final, overwrite: true);
                    return final;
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

    /// <summary>Whether a file starts with <c>RIFF</c> and its RIFF size matches the file size.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>True for a valid WAV copy.</returns>
    internal static bool HasValidRiffSize(string path)
    {
        // Delete sharing: a rename into place holds a handle with delete access for a moment after the new name appears.
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        Span<byte> header = stackalloc byte[RiffHeaderLength];
        return file.ReadAtLeast(header, RiffHeaderLength, throwOnEndOfStream: false) == RiffHeaderLength
            && header[..4].SequenceEqual("RIFF"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8L == file.Length;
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
        using HttpResponseMessage response = await this._http.GetAsync(new Uri(SpeechEnvelope.AudioRoutePrefix.TrimStart('/') + id, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        long? declared = response.Content.Headers.ContentLength;
        if (response.StatusCode != HttpStatusCode.OK || declared is null or < RiffHeaderLength)
        {
            this._logger.LogWarning("Audio download refused: status {Status}, length declared {Declared}.", (int)response.StatusCode, declared is not null);
            return false;
        }

        using (FileStream file = new(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            file.Flush(flushToDisk: true);
        }

        if (new FileInfo(part).Length != declared || !HasValidRiffSize(part))
        {
            this._logger.LogWarning("Audio download rejected: size or RIFF header does not match.");
            return false;
        }

        return true;
    }
}
