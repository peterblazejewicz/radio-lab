// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>One recorded story in Japanese, in the list <c>stories/stories.jsonl</c>.</summary>
/// <param name="Id">The id of the story; unique in the list.</param>
/// <param name="Title">The Japanese title.</param>
/// <param name="TitleEn">The English title, written by hand.</param>
/// <param name="AudioKey">The SHA-256 of the normalised WAV, 64 lower-case hexadecimal characters; the recording is <c>stories/audio/&lt;audio_key&gt;.wav</c>.</param>
/// <param name="Seconds">The length of the normalised WAV; greater than 0.</param>
/// <param name="Source">The public address of the recording.</param>
/// <param name="Credit">The credit line; it names the collection, not a private person.</param>
/// <param name="Licence">The name of the licence.</param>
public sealed record StoryRecord(string Id, string Title, string TitleEn, string AudioKey, double Seconds, string Source, string Credit, string Licence);
