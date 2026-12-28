// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Writer.Host.Configuration;

namespace LabRadio.Writer.Host.Model;

/// <summary>
/// A frozen prompt, an embedded resource: that of an operation in a role. A chat prompt has a <c>[system]</c> and a <c>[user]</c>
/// section; the prompt of the first translation model is one template. The hash is taken over the raw bytes; in a chat prompt CRLF
/// becomes LF only after it. A hash mismatch or a missing section is reported in <see cref="Failure"/>, and the start-up checks stop
/// start-up on it.
/// </summary>
internal sealed class WriterPrompt
{
    /// <summary>The SHA-256 of the frozen prompt that writes a text.</summary>
    public const string Sha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";

    /// <summary>The placeholder of the item title in the user section.</summary>
    public const string TitlePlaceholder = "{title}";

    /// <summary>The manifest name of the prompt that writes a text.</summary>
    internal const string Resource = "LabRadio.Writer.Host.Model.writer-v2-title.txt";

    private const string FirstTranslationSha256 = "4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549";
    private const string FirstTranslationResource = "LabRadio.Writer.Host.Model.translate-first.txt";
    private const string SecondTranslationSha256 = "15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed";
    private const string SecondTranslationResource = "LabRadio.Writer.Host.Model.translate-second.txt";

    private const string SystemMarker = "[system]";
    private const string UserMarker = "[user]";

    /// <summary>A leading UTF-8 byte order mark, dropped from the parsed text only; the hash covers the raw bytes.</summary>
    private const char ByteOrderMark = '\uFEFF';

    private WriterPrompt(string hash, string instructions, string userTemplate, string? failure)
    {
        this.Hash = hash;
        this.Instructions = instructions;
        this.UserTemplate = userTemplate;
        this.Failure = failure;
    }

    /// <summary>Gets the lower-case hex SHA-256 of the raw bytes.</summary>
    public string Hash { get; }

    /// <summary>Gets the <c>[system]</c> section, trimmed: the agent instructions; empty in a prompt without sections.</summary>
    public string Instructions { get; }

    /// <summary>Gets the <c>[user]</c> section, trimmed, or the whole text of a prompt without sections, with the <see cref="TitlePlaceholder"/>.</summary>
    public string UserTemplate { get; }

    /// <summary>Gets the reason the prompt is not the frozen one, or null.</summary>
    public string? Failure { get; }

    /// <summary>Loads the prompts of a role, one for each operation that it has.</summary>
    /// <param name="role">The role, <see cref="ModelSettings.WriterRole"/> or <see cref="ModelSettings.TranslatorRole"/>.</param>
    /// <returns>The prompts by operation.</returns>
    public static IReadOnlyDictionary<string, WriterPrompt> ForRole(string role) => role == ModelSettings.TranslatorRole
        ? new Dictionary<string, WriterPrompt>
        {
            [WriteEnvelope.TranslateOp] = FromBytes(ReadEmbeddedBytes(FirstTranslationResource), FirstTranslationSha256, hasSections: false),
        }
        : new Dictionary<string, WriterPrompt>
        {
            [WriteEnvelope.WriteOp] = LoadEmbedded(),
            [WriteEnvelope.TranslateOp] = FromBytes(ReadEmbeddedBytes(SecondTranslationResource), SecondTranslationSha256, hasSections: true),
        };

    /// <summary>Loads the prompt that writes a text.</summary>
    /// <returns>The prompt.</returns>
    public static WriterPrompt LoadEmbedded() => FromBytes(ReadEmbeddedBytes(Resource), Sha256, hasSections: true);

    /// <summary>Reads the raw bytes of an embedded prompt.</summary>
    /// <param name="resource">The manifest name.</param>
    /// <returns>The bytes.</returns>
    public static byte[] ReadEmbeddedBytes(string resource)
    {
        using Stream stream = typeof(WriterPrompt).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The embedded resource {resource} is missing.");
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Parses a prompt from its raw bytes.</summary>
    /// <param name="bytes">The raw bytes.</param>
    /// <param name="expectedSha256">The hash of the frozen prompt.</param>
    /// <param name="hasSections">Whether the prompt has the two sections of a chat prompt; without them the whole text, not trimmed, is the template.</param>
    /// <returns>The prompt with its failure, if any.</returns>
    public static WriterPrompt FromBytes(byte[] bytes, string expectedSha256, bool hasSections)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string? failure = hash == expectedSha256 ? null : $"The writer prompt SHA-256 is {hash}, not the frozen {expectedSha256}.";
        string text = Encoding.UTF8.GetString(bytes);
        if (!hasSections)
        {
            return new WriterPrompt(hash, string.Empty, text, failure);
        }

        string[] lines = text.TrimStart(ByteOrderMark).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int system = Array.FindIndex(lines, l => l.Trim() == SystemMarker);
        int user = system < 0 ? -1 : Array.FindIndex(lines, system + 1, l => l.Trim() == UserMarker);
        if (system < 0 || user < 0)
        {
            return new WriterPrompt(hash, string.Empty, string.Empty, "The writer prompt has no [system] line followed by a [user] line.");
        }

        string instructions = string.Join('\n', lines[(system + 1)..user]).Trim();
        string userTemplate = string.Join('\n', lines[(user + 1)..]).Trim();
        return new WriterPrompt(hash, instructions, userTemplate, failure);
    }

    /// <summary>Renders the user message for an item title.</summary>
    /// <param name="title">The item title.</param>
    /// <returns>The user message.</returns>
    public string RenderUser(string title) => this.UserTemplate.Replace(TitlePlaceholder, title, StringComparison.Ordinal);
}
