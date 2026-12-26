// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>The success result of <c>write</c>.</summary>
/// <param name="Text">The text of the model; it can be empty.</param>
/// <param name="PromptSha256">The hash of the prompt: 64 lower-case hexadecimal characters.</param>
/// <param name="ModelFile">The file name of the model, without a path.</param>
/// <param name="Source">Where the text came from.</param>
/// <param name="Recorded">Whether the corpus holds the text; true when it came from there.</param>
public sealed record WriteResult(
    string Text,
    string PromptSha256,
    string ModelFile,
    [property: JsonRequired] WriteSource Source,
    [property: JsonRequired] bool Recorded)
{
    /// <summary>Checks the name of a model file: not empty and without a path separator.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when the name is valid.</returns>
    public static bool IsModelFileName([NotNullWhen(true)] string? name) => !string.IsNullOrEmpty(name) && name.IndexOfAny(['/', '\\']) < 0;
}

/// <summary>Where the text of a result came from. On the wire each is its snake_case name.</summary>
public enum WriteSource
{
    /// <summary>The model server answered the call.</summary>
    Model,

    /// <summary>The corpus held a recorded reply.</summary>
    Corpus,
}
