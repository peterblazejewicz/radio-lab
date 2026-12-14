// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Storage;

namespace LabRadio.Speech.Host.Synthesis;

/// <summary>
/// The <c>speak</c> operation without A2A (research.md R6): text cap on the request text, written-form expansion
/// (<see cref="SpokenForm"/>), word check on the spoken text, one synthesis at a time with the store checked after the
/// lock, synthesis on a dedicated thread under a hard-limit watchdog, output check, store. The audio key, the word check
/// and the output check use the spoken text.
/// </summary>
/// <param name="wordCheck">The front-end word check.</param>
/// <param name="synthesiser">The synthesis engine.</param>
/// <param name="store">The audio store.</param>
/// <param name="profileHash">The synthesis profile hash.</param>
/// <param name="maxCharacters">The character cap.</param>
/// <param name="hardLimit">The longest time one synthesis may take.</param>
/// <param name="timeProvider">The clock of the watchdog.</param>
/// <param name="logger">The logger.</param>
/// <param name="exitProcess">Called when a synthesis outlives <paramref name="hardLimit"/>; in production it exits the process.</param>
internal sealed partial class SpeechService(
    WordCheck wordCheck,
    ISynthesiser synthesiser,
    AudioStore store,
    string profileHash,
    int maxCharacters,
    TimeSpan hardLimit,
    TimeProvider timeProvider,
    ILogger<SpeechService> logger,
    Action exitProcess) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Renders the spoken form of the text, or returns the stored audio of the same spoken text and profile. A failed
    /// expansion rule is logged and the request text is spoken unexpanded.
    /// </summary>
    /// <param name="idempotencyKey">The validated call key, echoed in the reply.</param>
    /// <param name="text">The request text.</param>
    /// <param name="cancellationToken">Cancels the wait for the lock; a running synthesis is not cancelled.</param>
    /// <returns>The reply envelope: a result or a typed error.</returns>
    public async Task<SpeechEnvelope> SpeakAsync(string idempotencyKey, string text, CancellationToken cancellationToken)
    {
        if (text.Trim().Length == 0 || text.Length > maxCharacters)
        {
            return this.Fail(idempotencyKey, SpeechErrorCode.InvalidText, string.Create(CultureInfo.InvariantCulture, $"length={text.Length}"));
        }

        string spoken = SpokenForm.Expand(text, out string? failedRule);
        if (failedRule is not null)
        {
            LogExpansionFailed(logger, failedRule);
        }

        if (!wordCheck.TryPhonemize(spoken, out int[][]? phonemes, out string? failedWord))
        {
            return this.Fail(idempotencyKey, SpeechErrorCode.NoPhonemes, failedWord);
        }

        string id = AudioStore.KeyFor(profileHash, spoken);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (store.TryGetSeconds(id, out double stored))
            {
                LogStored(logger, id);
                return SpeechEnvelope.Success(idempotencyKey, id, stored);
            }

            long started = timeProvider.GetTimestamp();
            float[] samples = await this.SynthesiseAsync(phonemes).ConfigureAwait(false);
            TimeSpan elapsed = timeProvider.GetElapsedTime(started);
            if (samples.Length == 0)
            {
                return this.Fail(idempotencyKey, SpeechErrorCode.SynthesisFailed, null);
            }

            string? check = OutputCheck.Check(samples, spoken.Length, phonemes.Length);
            if (check is not null)
            {
                return this.Fail(idempotencyKey, SpeechErrorCode.VerifyFailed, check);
            }

            double seconds = store.Save(id, samples);
            LogSynthesised(logger, id, seconds, elapsed.TotalSeconds);
            return SpeechEnvelope.Success(idempotencyKey, id, seconds);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    private async Task<float[]> SynthesiseAsync(int[][] phonemes)
    {
        TaskCompletionSource<float[]> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The native call cannot be cancelled: past the hard limit the host exits and the service manager restarts it.
        using ITimer watchdog = timeProvider.CreateTimer(_ => this.OnHardLimit(), null, hardLimit, Timeout.InfiniteTimeSpan);
        Thread thread = new(() =>
        {
            try
            {
                done.SetResult(synthesiser.Synthesise(phonemes));
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "speech-synthesis",
        };
        thread.Start();
        return await done.Task.ConfigureAwait(false);
    }

    private void OnHardLimit()
    {
        LogHardLimit(logger, hardLimit.TotalSeconds);
        exitProcess();
    }

    private SpeechEnvelope Fail(string idempotencyKey, SpeechErrorCode code, string? detail)
    {
        LogFailed(logger, code);
        return SpeechEnvelope.Failure(idempotencyKey, code, detail);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "speak: stored audio {Id} returned without synthesis.")]
    private static partial void LogStored(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "speak: synthesised {Id}, {Seconds} s of audio in {SynthesisSeconds} s.")]
    private static partial void LogSynthesised(ILogger logger, string id, double seconds, double synthesisSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "speak: failed with {Code}.")]
    private static partial void LogFailed(ILogger logger, SpeechErrorCode code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "speak: written-form rule {Rule} failed; the request text is spoken unexpanded.")]
    private static partial void LogExpansionFailed(ILogger logger, string rule);

    [LoggerMessage(Level = LogLevel.Critical, Message = "speak: a synthesis call outlived the hard limit of {HardLimitSeconds} s; the host exits.")]
    private static partial void LogHardLimit(ILogger logger, double hardLimitSeconds);
}
