// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Speech;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Workflow;

/// <summary>One rendering of a text: <c>speak</c>, then the download of its WAV into <c>audio/</c>.</summary>
internal static class SpeechRendering
{
    /// <summary>
    /// Renders a text and stores its WAV; the client and the downloader carry their own single retries. The voice passes on the stored
    /// recording. The reading of the words is a part of the <c>speak</c> call: it fails only when the agent found no phonemes for a word, and
    /// that is then no failure of the voice. A call that fails or is cut for another reason says nothing of the reading.
    /// </summary>
    /// <param name="speech">The speech client.</param>
    /// <param name="downloader">The audio downloader.</param>
    /// <param name="newsroom">The reports of the work for the block, or of a phrase that belongs to none.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The audio id and length, or null when <c>speak</c> or the download failed.</returns>
    public static async Task<PhraseEntry?> RenderAsync(SpeechClient speech, AudioDownloader downloader, NewsroomReports newsroom, string text, CancellationToken cancellationToken)
    {
        using PersonaWork voice = newsroom.Begin(PersonaId.Voice);
        using PersonaWork pronunciation = newsroom.BeginTentative(PersonaId.Pronunciation);
        SpeechCallResult result = await speech.SpeakAsync(text, cancellationToken).ConfigureAwait(false);
        if (result.ErrorCode == SpeechErrorCode.NoPhonemes)
        {
            pronunciation.Fault();
            pronunciation.Done();
            voice.Undo();
        }

        if (result.Status != SpeechCallStatus.Ok || result.Id is null)
        {
            return null;
        }

        pronunciation.Add(1);
        pronunciation.Done();
        string? path = await downloader.DownloadAsync(result.Id, cancellationToken).ConfigureAwait(false);
        if (path is null)
        {
            return null;
        }

        voice.Add(1);
        voice.Done();
        return new PhraseEntry(result.Id, result.Seconds);
    }
}
