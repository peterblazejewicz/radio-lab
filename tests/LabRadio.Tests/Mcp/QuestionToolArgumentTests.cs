// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// The tool <c>answer</c> with an argument that fits no open question: an id that is not known and a choice that the question does not
/// have. Each call gets its typed error, and the list of the open questions stays the same.
/// </summary>
public sealed class QuestionToolArgumentTests
{
    private const string AnswerTool = "answer";
    private const string QuestionId = "question_id";
    private const string Choice = "choice";
    private const string UnknownQuestion = "unknown_question";
    private const string InvalidAnswer = "invalid_answer";

    /// <summary>An id in the form of a question id that was never given is unknown.</summary>
    [Fact]
    public async Task Answer_IdNeverGiven_GivesUnknownQuestionAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await client.CallAsync(AnswerTool, Arguments("0f8fad5bd9cb469fa16570867728950e"));

        // Assert
        AssertError(UnknownQuestion, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>
    /// An id that is missing, null, a number, empty, or the open id with a very long tail is unknown, also when one question is open.
    /// </summary>
    /// <param name="form">The form of the id.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("number")]
    [InlineData("empty")]
    [InlineData("very long")]
    public async Task Answer_IdMissingOrOfAWrongForm_GivesUnknownQuestionAsync(string form)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await client.CallAsync(AnswerTool, WithForm(Arguments(open), QuestionId, form));

        // Assert
        AssertError(UnknownQuestion, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>A text that is none of the choices is refused, also when it differs from one only in its case.</summary>
    /// <param name="choice">The text.</param>
    [Theory]
    [InlineData("maybe")]
    [InlineData("Yes")]
    public async Task Answer_TextThatIsNoChoice_GivesInvalidAnswerAsync(string choice)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await client.CallAsync(AnswerTool, Arguments(open, choice));

        // Assert
        AssertError(InvalidAnswer, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>A choice that is missing, null, a number, empty, or a valid choice with a very long tail is refused.</summary>
    /// <param name="form">The form of the choice.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("number")]
    [InlineData("empty")]
    [InlineData("very long")]
    public async Task Answer_ChoiceMissingOrOfAWrongForm_GivesInvalidAnswerAsync(string form)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await client.CallAsync(AnswerTool, WithForm(Arguments(open), Choice, form));

        // Assert
        AssertError(InvalidAnswer, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    private static Dictionary<string, object?> Arguments(string id, string choice = "yes") =>
        new(StringComparer.Ordinal) { [QuestionId] = id, [Choice] = choice };

    /// <summary>Gives one argument, which holds a valid value, another form; the other argument stays valid.</summary>
    private static Dictionary<string, object?> WithForm(Dictionary<string, object?> arguments, string name, string form)
    {
        if (form == "missing")
        {
            arguments.Remove(name);
            return arguments;
        }

        arguments[name] = form switch
        {
            "null" => null,
            "number" => 1,
            "empty" => string.Empty,
            "very long" => arguments[name] + new string('x', 100_000),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "No such form."),
        };
        return arguments;
    }

    private static void AssertError(string code, McpReply reply)
    {
        string expected = "{\"schema_version\":4,\"error\":\"" + code + "\"}";
        Assert.True(reply.IsError);
        Assert.Equal(expected, reply.Structured!.Value.GetRawText());
        Assert.Equal(expected, reply.Text);
    }

    /// <summary>The whole list of the open questions as JSON text, so two lists with equal texts are equal in every field.</summary>
    private static async Task<string> ListAsync(McpTestClient client) => (await client.CallAsync("pending_questions").ConfigureAwait(false)).Structured!.Value.GetRawText();
}
