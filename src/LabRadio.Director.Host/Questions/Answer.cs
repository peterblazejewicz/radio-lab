// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Questions;

/// <summary>The answer to a <see cref="Question"/>.</summary>
/// <param name="Choice">One of the choices of the question.</param>
/// <param name="Expired">True when the host gave the default because nobody answered in time.</param>
internal sealed record Answer(string Choice, bool Expired);
