// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Shared.Personas;

namespace LabRadio.Tests.Personas;

/// <summary>Tests for the check of the skills over broken copies of a card and over tests that do not fit it.</summary>
public sealed class SkillCheckTests
{
    private const string Skill = "check_translation";
    private const string Prefix = "Card translation_check: skill check_translation: ";
    private const string TestName = "GateTests.Choose_CleanText_Passes";
    private static readonly PersonaCard s_card = PersonaCards.Load().Cards.Single(card => card.Id == PersonaId.TranslationCheck);

    /// <summary>A skill whose class is in the host of its card and has a test that runs is no fault, also beside a skipped test.</summary>
    [Fact]
    public void Faults_TestThatRunsBesideASkippedOne_AreNone()
    {
        // Arrange & Act
        IReadOnlyList<string> faults = SkillCheck.Faults([s_card], [Test(new FactAttribute { Skip = "Later." }), Test(new FactAttribute())]);

        // Assert
        Assert.Empty(faults);
    }

    /// <summary>A component that is no class of the product is reported.</summary>
    [Fact]
    public void Faults_ComponentThatDoesNotExist_NamesTheCardAndTheSkill()
    {
        // Arrange
        PersonaCard card = s_card with { Skills = [s_card.Skills[0] with { Component = "NoSuchGate" }] };

        // Act
        IReadOnlyList<string> faults = SkillCheck.Faults([card], [Test(new FactAttribute())]);

        // Assert
        Assert.Equal([Prefix + "no host of the card has a type NoSuchGate."], faults);
    }

    /// <summary>A component of a host that the card does not name is reported.</summary>
    [Fact]
    public void Faults_ComponentOfAnotherHost_NamesTheCardAndTheSkill()
    {
        // Arrange
        PersonaCard card = s_card with { Hosts = [PersonaHost.Writer, PersonaHost.Translator] };

        // Act
        IReadOnlyList<string> faults = SkillCheck.Faults([card], [Test(new FactAttribute())]);

        // Assert
        Assert.Equal([Prefix + "no host of the card has a type TranslationGate."], faults);
    }

    /// <summary>A skill that no test names is reported.</summary>
    [Fact]
    public void Faults_SkillWithoutATest_NamesTheCardAndTheSkill()
    {
        // Arrange & Act
        IReadOnlyList<string> faults = SkillCheck.Faults([s_card], []);

        // Assert
        Assert.Equal([Prefix + "no test names it."], faults);
    }

    /// <summary>A test that names the skill with another class is reported, also beside one with the right class.</summary>
    [Fact]
    public void Faults_TestWithAnotherType_NamesTheCardAndTheSkill()
    {
        // Arrange
        MarkedTest other = new("OtherTests.Check_Text_Passes", new SkillAttribute(Skill, typeof(RestatementGate)), new FactAttribute());

        // Act
        IReadOnlyList<string> faults = SkillCheck.Faults([s_card], [Test(new FactAttribute()), other]);

        // Assert
        Assert.Equal([Prefix + "OtherTests.Check_Text_Passes names LabRadio.Director.Host.Gate.RestatementGate, not TranslationGate."], faults);
    }

    /// <summary>A skill whose only test does not run in a full test run is reported.</summary>
    /// <param name="skip">The reason to skip the test; null for none.</param>
    /// <param name="isExplicit">Whether the test runs only on request.</param>
    [Theory]
    [InlineData("Later.", false)]
    [InlineData(null, true)]
    public void Faults_OnlyTestIsSkipped_NamesTheCardAndTheSkill(string? skip, bool isExplicit)
    {
        // Arrange & Act
        IReadOnlyList<string> faults = SkillCheck.Faults([s_card], [Test(new FactAttribute { Skip = skip, Explicit = isExplicit })]);

        // Assert
        Assert.Equal([Prefix + "every test that names it is skipped."], faults);
    }

    /// <summary>A test whose skill is on none of the cards is reported.</summary>
    [Fact]
    public void Faults_SkillNameOnNoCard_NamesTheTestAndTheSkill()
    {
        // Arrange
        MarkedTest stale = new(TestName, new SkillAttribute("old_name", typeof(TranslationGate)), new FactAttribute());

        // Act
        IReadOnlyList<string> faults = SkillCheck.Faults([s_card], [Test(new FactAttribute()), stale]);

        // Assert
        Assert.Equal(["Test " + TestName + ": skill old_name: is on no card that this test project checks."], faults);
    }

    /// <summary>A marked method that is no test is not counted.</summary>
    [Fact]
    public void TestsOf_MarkedMethodThatIsNoTest_IsNotCounted()
    {
        // Arrange & Act
        IReadOnlyList<MarkedTest> tests = SkillCheck.TestsOf([typeof(MarkedHelper)]);

        // Assert
        Assert.Empty(tests);
    }

    private static MarkedTest Test(FactAttribute fact) => new(TestName, new SkillAttribute(Skill, typeof(TranslationGate)), fact);

    /// <summary>Holds a method that has the attribute and is no test.</summary>
    private static class MarkedHelper
    {
        [Skill("helper_only", typeof(TranslationGate))]
        public static void Help()
        {
        }
    }
}
