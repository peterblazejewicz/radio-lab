// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Assets;
using LabRadio.Speech.Host.Configuration;
using LabRadio.Speech.Host.Storage;
using SherpaOnnx;

namespace LabRadio.Speech.Host.Synthesis;

/// <summary>Kokoro English through sherpa-onnx (research.md R5): phoneme codepoints in, 24 kHz float samples out.</summary>
internal sealed class KokoroSynthesiser : ISynthesiser, IDisposable
{
    private readonly OfflineTts _tts;
    private readonly int _sid;
    private readonly float _speed;

    /// <summary>Initializes a new instance of the <see cref="KokoroSynthesiser"/> class and loads the model.</summary>
    /// <param name="settings">The model folder, voice, speed and thread count.</param>
    public KokoroSynthesiser(SpeechSettings settings)
    {
        OfflineTtsConfig config = new();
        config.Model.Kokoro.Model = Path.Combine(settings.ModelDir, AssetManifest.ModelFile);
        config.Model.Kokoro.Voices = Path.Combine(settings.ModelDir, AssetManifest.VoicesFile);
        config.Model.Kokoro.Tokens = Path.Combine(settings.ModelDir, AssetManifest.TokensFile);
        config.Model.Kokoro.LengthScale = 1.0f;
        config.Model.NumThreads = settings.NumThreads;
        config.Model.Provider = "cpu";
        this._tts = new OfflineTts(config);
        this._sid = settings.Sid;
        this._speed = (float)settings.Speed;
        if (this._tts.SampleRate != AudioStore.SampleRate)
        {
            throw new InvalidOperationException($"The model sample rate is {this._tts.SampleRate} Hz, not {AudioStore.SampleRate} Hz.");
        }
    }

    /// <inheritdoc/>
    public float[] Synthesise(int[][] phonemes)
    {
        OfflineTtsGenerationConfig generation = new() { Sid = this._sid, Speed = this._speed, PhonemeCodepoints = phonemes };
        OfflineTtsGeneratedAudio audio = this._tts.GenerateWithConfig(string.Empty, generation, null!);
        try
        {
            return audio.Samples;
        }
        finally
        {
            audio.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._tts.Dispose();
}
