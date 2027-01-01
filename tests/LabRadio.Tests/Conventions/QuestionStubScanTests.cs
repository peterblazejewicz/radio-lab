// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Licensing;

namespace LabRadio.Tests.Conventions;

/// <summary>Enforces that no trace of the removed question stub comes back.</summary>
public sealed class QuestionStubScanTests
{
    /// <summary>
    /// No file under <c>src/</c>, neither the sample environment file nor the read-me, names a tool, the route, a setting or a type of the
    /// removed question stub.
    /// </summary>
    [Fact]
    public void Repository_ProductSampleAndReadme_HaveNoUseOfTheQuestionStub()
    {
        // Arrange
        string[] traces =
        [
            "pending_questions", "/control/ask", "LabRadio:Question", "LabRadio__Question", "QuestionSettings", "QuestionTools",
            "PendingQuestions", "QuestionSweeper", "QuestionTrigger", "QuestionWorkflow", "QuestionEndExecutor", "OpenQuestion", "AskOutcome",
            "AskResult", "Director.Host.Questions", "unknown_question", "already_answered", "invalid_answer", "question_failed",
        ];
        string root = GplIsolationTests.FindRepositoryRoot();
        string[] files =
        [
            .. Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")),
            Path.Combine(root, "deploy", "labradio.env.example"),
            Path.Combine(root, "README.md"),
        ];

        // Act
        List<string> uses = [];
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            uses.AddRange(traces.Where(t => text.Contains(t, StringComparison.Ordinal)).Select(t => $"{Path.GetRelativePath(root, file)}: {t}"));
        }

        // Assert
        Assert.True(uses.Count == 0, $"{uses.Count} use(s) of the question stub:{Environment.NewLine}{string.Join(Environment.NewLine, uses)}");
    }
}
