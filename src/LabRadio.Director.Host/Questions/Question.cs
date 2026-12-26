// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Questions;

/// <summary>A question to the operator.</summary>
/// <param name="Text">The text that is shown.</param>
/// <param name="Choices">The closed list of choices, compared exactly.</param>
/// <param name="Default">The choice of an expired question, one of <paramref name="Choices"/>.</param>
internal sealed record Question(string Text, IReadOnlyList<string> Choices, string Default)
{
    private const string NotSure = "not_sure";

    /// <summary>The one question that the director asks. Its answer changes nothing in a programme.</summary>
    public static readonly Question Stub = new("Is the room speaker loud enough?", ["yes", "no", NotSure], NotSure);
}
