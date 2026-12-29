// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using LabRadio.Contracts;
using LabRadio.Shared.Personas;
using Xunit.v3;

namespace LabRadio.Tests.Personas;

/// <summary>Says which skill of a persona card a test covers. The test must run the class that does it.</summary>
/// <param name="name">The name of the skill on the card.</param>
/// <param name="component">The class that does it.</param>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SkillAttribute(string name, Type component) : Attribute
{
    /// <summary>Gets the name of the skill on the card.</summary>
    public string Name { get; } = name;

    /// <summary>Gets the class that does the skill.</summary>
    public Type Component { get; } = component;
}

/// <summary>A test that covers a skill.</summary>
/// <param name="Name">The class and the method.</param>
/// <param name="Skill">The skill.</param>
/// <param name="Fact">The attribute that makes the method a test.</param>
internal sealed record MarkedTest(string Name, SkillAttribute Skill, IFactAttribute Fact);

/// <summary>Compares the skills of the persona cards with the code of the hosts and with the tests.</summary>
internal static class SkillCheck
{
    /// <summary>Finds the tests that cover a skill.</summary>
    /// <param name="types">The types of the test project.</param>
    /// <returns>The tests.</returns>
    public static IReadOnlyList<MarkedTest> TestsOf(IEnumerable<Type> types) =>
        [.. from method in types.SelectMany(type => type.GetMethods())
            let skill = method.GetCustomAttribute<SkillAttribute>()
            let fact = method.GetCustomAttributes().OfType<IFactAttribute>().FirstOrDefault()
            where skill is not null && fact is not null
            select new MarkedTest($"{method.DeclaringType!.Name}.{method.Name}", skill, fact)];

    /// <summary>
    /// Checks that the class of each skill is in a host of its card and that a test covers the skill with that class. It reads the
    /// attributes only: it sees no skip of a data row or from inside a test, and not whether the test really runs the class.
    /// </summary>
    /// <param name="cards">The cards.</param>
    /// <param name="tests">The tests that cover a skill.</param>
    /// <returns>One line for each fault; empty when each skill is tied to code that a test runs.</returns>
    public static IReadOnlyList<string> Faults(IReadOnlyCollection<PersonaCard> cards, IReadOnlyCollection<MarkedTest> tests)
    {
        List<string> faults = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (PersonaCard card in cards)
        {
            Type[] types = [.. card.Hosts.SelectMany(host => AssemblyOf(host).GetTypes())];
            foreach (PersonaSkill skill in card.Skills)
            {
                names.Add(skill.Name);
                if (FaultOf(skill, types, [.. tests.Where(test => test.Skill.Name == skill.Name)]) is { } fault)
                {
                    faults.Add($"Card {RecordJson.NameOf(card.Id)}: skill {skill.Name}: {fault}.");
                }
            }
        }

        faults.AddRange(tests
            .Where(test => !names.Contains(test.Skill.Name))
            .Select(test => $"Test {test.Name}: skill {test.Skill.Name}: is on no card that this test project checks."));
        return faults;
    }

    private static string? FaultOf(PersonaSkill skill, Type[] hostTypes, MarkedTest[] tests)
    {
        Type[] components = [.. hostTypes.Where(type => type.Name == skill.Component)];
        if (components.Length == 0)
        {
            return $"no host of the card has a type {skill.Component}";
        }

        if (tests.Length == 0)
        {
            return "no test names it";
        }

        if (tests.FirstOrDefault(test => !components.Contains(test.Skill.Component)) is { } other)
        {
            return $"{other.Name} names {other.Skill.Component}, not {skill.Component}";
        }

        // A condition for the skip does not matter: the test must run on every machine.
        return tests.All(test => test.Fact.Skip is not null || test.Fact.Explicit) ? "every test that names it is skipped" : null;
    }

    private static Assembly AssemblyOf(PersonaHost host) => Assembly.Load(host switch
    {
        PersonaHost.Director => "LabRadio.Director.Host",
        PersonaHost.Writer or PersonaHost.Translator => "LabRadio.Writer.Host",
        PersonaHost.Speech => "LabRadio.Speech.Host",
        _ => throw new ArgumentOutOfRangeException(nameof(host), host.ToString()),
    });
}

/// <summary>
/// Ties the skills of the persona cards to code. Both test projects compile this file: that of the speech host checks the cards
/// that name this host, the other one the rest, because only the first may reference the speech host.
/// </summary>
public sealed class SkillTests
{
    /// <summary>Each skill of the cards of this test project names a class of its host, and a test that runs covers it.</summary>
    [Fact]
    public void Faults_CardsOfThisTestProject_AreNone()
    {
        // Arrange
        Assembly project = typeof(SkillTests).Assembly;
        bool speech = project.GetName().Name == "LabRadio.Speech.Host.Tests";
        PersonaCard[] cards = [.. PersonaCards.Load().Cards.Where(card => card.Hosts.Contains(PersonaHost.Speech) == speech)];

        // Act
        IReadOnlyList<string> faults = SkillCheck.Faults(cards, SkillCheck.TestsOf(project.GetTypes()));

        // Assert
        Assert.True(faults.Count == 0, $"{faults.Count} fault(s):{Environment.NewLine}{string.Join(Environment.NewLine, faults)}");
    }
}
