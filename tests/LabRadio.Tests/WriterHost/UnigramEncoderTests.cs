// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Model;

namespace LabRadio.Tests.WriterHost;

/// <summary>
/// Tests for the encoder of the first translation model, on a small hand-written tokenizer file: ids 0 to 4 are the added tokens, the
/// byte <c>n</c> has the id <c>5 + n</c>, and the pieces of text start at 261. The expected ids are those that the tokenizer library of
/// the file format gives, except where a title holds the text of an added token or the name of a byte piece, which the library takes for that
/// token or byte: there they are those of the same vocabulary without it.
/// </summary>
public sealed class UnigramEncoderTests
{
    /// <summary>A file that cannot be read, here a folder, fails the start-up check with the key of the setting and without the path.</summary>
    [Fact]
    public void Load_FileThatCannotBeRead_NamesOnlyTheKey()
    {
        // Arrange
        string path = AppContext.BaseDirectory;

        // Act
        StartupCheckException failure = Assert.Throws<StartupCheckException>(() => UnigramEncoder.Load(path, UnigramEncoder.Sha256));

        // Assert
        Assert.Contains("LabRadio:Model:TokenizerFile", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(path, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>The pieces with the best sum of scores win, not the longest piece at a place and not the fewest pieces.</summary>
    /// <param name="title">The text.</param>
    /// <param name="expected">The ids.</param>
    [Theory]
    [InlineData("東京都", new[] { 268, 267 })]
    [InlineData("大阪府民", new[] { 273, 274 })]
    public void Encode_SeveralSplits_GivesTheBestScoredPieces(string title, int[] expected)
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("{title}", title);

        // Assert
        Assert.Equal(expected, ids);
    }

    /// <summary>A space is a character of the text: it joins the piece that holds it, none is added at the start, and none is dropped.</summary>
    /// <param name="title">The text.</param>
    /// <param name="expected">The ids.</param>
    [Theory]
    [InlineData("a b", new[] { 262, 261, 263 })]
    [InlineData("b a", new[] { 263, 264 })]
    [InlineData("a  b", new[] { 262, 261, 261, 263 })]
    [InlineData(" a ", new[] { 264, 261 })]
    public void Encode_Spaces_KeepsEachOne(string title, int[] expected)
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("{title}", title);

        // Assert
        Assert.Equal(expected, ids);
    }

    /// <summary>A character that no piece holds gives the ids of its UTF-8 bytes, also one of two UTF-16 units and one that only a longer piece holds.</summary>
    /// <param name="title">The text.</param>
    /// <param name="expected">The ids.</param>
    [Theory]
    [InlineData("a鯖b", new[] { 262, 238, 180, 155, 263 })]
    [InlineData("\U00029E3D鯖", new[] { 245, 174, 189, 194, 238, 180, 155 })]
    [InlineData("新", new[] { 235, 155, 181 })]
    public void Encode_UnknownCharacter_GivesItsBytes(string title, int[] expected)
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("{title}", title);

        // Assert
        Assert.Equal(expected, ids);
    }

    /// <summary>A character that no piece holds counts less than the lowest score of the vocabulary, so two pieces with low scores win over it and one with a high score.</summary>
    [Fact]
    public void Encode_UnknownCharacterOrLowPieces_TakesThePieces()
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("{title}", "新府民");

        // Assert
        Assert.Equal([285, 272], ids);
    }

    /// <summary>A line break gives the id of its byte.</summary>
    [Fact]
    public void Encode_LineBreaks_GivesTheirBytes()
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("a\n\n{title}", "b");

        // Assert
        Assert.Equal([262, 15, 15, 263], ids);
    }

    /// <summary>An added token gives one id in the template; the same text in the title is split as plain text.</summary>
    /// <param name="template">The template.</param>
    /// <param name="title">The title.</param>
    /// <param name="expected">The ids.</param>
    [Theory]
    [InlineData("<|user|>a{title}</s><|assistant|>", "b", new[] { 3, 262, 263, 2, 4 })]
    [InlineData("{title}</s>", "a</s>", new[] { 262, 65, 52, 120, 67, 2 })]
    [InlineData("{title}", "<|assistant|>", new[] { 65, 129, 262, 120, 120, 110, 120, 121, 262, 115, 121, 129, 67 })]
    public void Encode_AddedToken_CountsInTheTemplateOnly(string template, string title, int[] expected)
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode(template, title);

        // Assert
        Assert.Equal(expected, ids);
    }

    /// <summary>The name of a byte piece in a title is plain text, not that byte.</summary>
    [Fact]
    public void Encode_NameOfABytePiece_IsPlainText()
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("{title}", "a<0x0A>b");

        // Assert
        Assert.Equal([262, 65, 53, 125, 53, 70, 67, 263], ids);
    }

    /// <summary>The title is split together with the text of the template beside it, so one piece can hold the end of the one and the start of the other.</summary>
    [Fact]
    public void Encode_PieceAcrossTemplateAndTitle_IsFound()
    {
        // Arrange
        UnigramEncoder encoder = WriterTestHost.LoadTokenizer();

        // Act
        IReadOnlyList<int> ids = encoder.Encode("b {title}", "a");

        // Assert
        Assert.Equal([263, 264], ids);
    }
}
