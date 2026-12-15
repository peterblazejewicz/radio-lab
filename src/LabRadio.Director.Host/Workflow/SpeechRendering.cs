// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Speech;

namespace LabRadio.Director.Host.Workflow;

/// <summary>One rendering of a text: <c>speak</c>, then the download of its WAV into <c>audio/</c> (research.md R19).</summary>
internal static class SpeechRendering
{
    /// <summary>Renders a text and stores its WAV; the M0 client and downloader carry their own single retries.</summary>
    /// <param name="speech">The speech client.</param>
    /// <param name="downloader">The audio downloader.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The audio id and length, or null when <c>speak</c> or the download failed.</returns>
    public static async Task<PhraseEntry?> RenderAsync(SpeechClient speech, AudioDownloader downloader, string text, CancellationToken cancellationToken)
    {
        SpeechCallResult result = await speech.SpeakAsync(text, cancellationToken).ConfigureAwait(false);
        if (result.Status != SpeechCallStatus.Ok || result.Id is null)
        {
            return null;
        }

        string? path = await downloader.DownloadAsync(result.Id, cancellationToken).ConfigureAwait(false);
        return path is null ? null : new PhraseEntry(result.Id, result.Seconds);
    }
}
