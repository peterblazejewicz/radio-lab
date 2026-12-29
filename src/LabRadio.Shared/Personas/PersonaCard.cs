// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Personas;

/// <summary>What does the work of a persona.</summary>
public enum PersonaKind
{
    /// <summary>A language model.</summary>
    Llm,

    /// <summary>A tool with a model of its own, not a language model.</summary>
    Tool,

    /// <summary>Code only.</summary>
    Mechanical,
}

/// <summary>A host that a persona works in.</summary>
public enum PersonaHost
{
    /// <summary>The director host.</summary>
    Director,

    /// <summary>The writer host.</summary>
    Writer,

    /// <summary>The second instance of the writer host, which translates.</summary>
    Translator,

    /// <summary>The speech host.</summary>
    Speech,
}

/// <summary>Where a limit of a persona comes from.</summary>
public enum LimitMark
{
    /// <summary>A rule of the period, with its source.</summary>
    Period,

    /// <summary>A decision of this project.</summary>
    Project,
}

/// <summary>The card of one persona.</summary>
/// <param name="Id">The persona.</param>
/// <param name="Name">The name of the persona.</param>
/// <param name="Responsibility">What the persona is responsible for, in one sentence.</param>
/// <param name="Kind">What does the work.</param>
/// <param name="Hosts">The hosts that the persona works in.</param>
/// <param name="Skills">What the persona does.</param>
/// <param name="Limits">What the persona does not do or is held to.</param>
public sealed record PersonaCard(
    PersonaId Id,
    string Name,
    string Responsibility,
    PersonaKind Kind,
    IReadOnlyList<PersonaHost> Hosts,
    IReadOnlyList<PersonaSkill> Skills,
    IReadOnlyList<PersonaLimit> Limits)
{
    /// <summary>Gets the number of the persona.</summary>
    public int Number => (int)this.Id;
}

/// <summary>One skill of a persona.</summary>
/// <param name="Name">The name, unique over all cards; that of the operation for a callable skill.</param>
/// <param name="Description">What the skill does.</param>
/// <param name="Component">The name of the class that does it.</param>
/// <param name="Callable">Whether another host can call it.</param>
public sealed record PersonaSkill(string Name, string Description, string Component, bool Callable);

/// <summary>One limit of a persona.</summary>
/// <param name="Text">The limit.</param>
/// <param name="Mark">Where it comes from.</param>
/// <param name="Source">The source of a period limit; null for a project limit.</param>
/// <param name="Enforced">Whether code enforces it.</param>
public sealed record PersonaLimit(string Text, LimitMark Mark, string? Source, bool Enforced);
