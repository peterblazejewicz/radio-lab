// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Director.Host.Playback;
using LabRadio.Director.Host.Speech;

namespace LabRadio.Director.Host.Ident;

/// <summary>The result of one ident run (contracts/speech-http.md).</summary>
/// <param name="Outcome"><c>played</c>, <c>failed</c> or <c>busy</c>.</param>
/// <param name="Reason">The failure reason when the outcome is <c>failed</c>.</param>
internal sealed record IdentResult(string Outcome, string? Reason = null)
{
    public const string Played = "played";
    public const string Failed = "failed";
    public const string Busy = "busy";

    public const string SpeechUnavailable = "speech_unavailable";
    public const string SpeechError = "speech_error";
    public const string DownloadFailed = "download_failed";
    public const string SinkUnavailable = "sink_unavailable";
}

/// <summary>Runs the ident: render, download, play (data-model.md "Ident run"). One run at a time; no exception leaves it.</summary>
internal sealed class IdentService
{
    /// <summary>The fixed ident text (product content).</summary>
    public const string IdentText = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";

    /// <summary>The name of the activity source of the director host.</summary>
    public const string ActivitySourceName = "labradio.director";

    private static readonly ActivitySource s_source = new(ActivitySourceName);
    private readonly SpeechClient _speech;
    private readonly AudioDownloader _downloader;
    private readonly IAudioPlayer _player;
    private readonly ILogger<IdentService> _logger;
    private int _running;

    /// <summary>Initializes a new instance of the <see cref="IdentService"/> class.</summary>
    /// <param name="speech">The speech client.</param>
    /// <param name="downloader">The audio downloader.</param>
    /// <param name="player">The player.</param>
    /// <param name="logger">The logger.</param>
    public IdentService(SpeechClient speech, AudioDownloader downloader, IAudioPlayer player, ILogger<IdentService> logger)
    {
        this._speech = speech;
        this._downloader = downloader;
        this._player = player;
        this._logger = logger;
    }

    private enum Phase
    {
        Rendering,
        Downloading,
        Playing,
    }

    /// <summary>Runs one ident, or reports <c>busy</c> when one is running.</summary>
    /// <param name="cancellationToken">A token that stops the run when the host stops.</param>
    /// <returns>The outcome; failures are outcomes, not exceptions.</returns>
    public async Task<IdentResult> RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref this._running, 1, 0) != 0)
        {
            return new IdentResult(IdentResult.Busy);
        }

        using Activity? activity = s_source.StartActivity("ident");
        Phase phase = Phase.Rendering;
        IdentResult result;
        string? detail = null;
        try
        {
            SpeechCallResult call = await this._speech.SpeakAsync(IdentText, cancellationToken).ConfigureAwait(false);
            detail = call.Detail;
            if (call.Status != SpeechCallStatus.Ok)
            {
                result = Failed(call.Status == SpeechCallStatus.Unavailable ? IdentResult.SpeechUnavailable : IdentResult.SpeechError);
            }
            else
            {
                phase = Phase.Downloading;
                string? path = await this._downloader.DownloadAsync(call.Id!, cancellationToken).ConfigureAwait(false);
                if (path is null)
                {
                    result = Failed(IdentResult.DownloadFailed);
                }
                else
                {
                    phase = Phase.Playing;
                    result = await this._player.PlayAsync(path, call.Seconds, cancellationToken).ConfigureAwait(false)
                        ? new IdentResult(IdentResult.Played)
                        : Failed(IdentResult.SinkUnavailable);
                }
            }
        }
        catch (Exception ex)
        {
            // Every exception ends the run as a failure of the phase it hit; the host keeps running (SC-005).
            detail = ex.GetType().Name;
            result = Failed(phase switch
            {
                Phase.Rendering => IdentResult.SpeechError,
                Phase.Downloading => IdentResult.DownloadFailed,
                _ => IdentResult.SinkUnavailable,
            });
        }
        finally
        {
            Volatile.Write(ref this._running, 0);
        }

        activity?.SetTag("ident.outcome", result.Outcome);
        activity?.SetTag("ident.reason", result.Reason);
        LogLevel level = result.Outcome == IdentResult.Played ? LogLevel.Information : LogLevel.Warning;
        if (this._logger.IsEnabled(level))
        {
            this._logger.Log(level, "ident outcome={Outcome} reason={Reason} detail={Detail}", result.Outcome, result.Reason ?? "none", detail ?? "none");
        }

        return result;
    }

    private static IdentResult Failed(string reason) => new(IdentResult.Failed, reason);
}
