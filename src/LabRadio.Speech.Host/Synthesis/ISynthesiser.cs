// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LabRadio.Speech.Host.Synthesis;

/// <summary>The native synthesis engine; one call at a time. Tests replace it with a fake.</summary>
internal interface ISynthesiser
{
    /// <summary>Synthesises phonemes; blocks until the native call returns.</summary>
    /// <param name="phonemes">One codepoint array per sentence, none empty.</param>
    /// <returns>Mono samples at 24 kHz; empty when the engine failed.</returns>
    float[] Synthesise(int[][] phonemes);
}
