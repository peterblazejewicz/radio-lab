// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;

namespace LabRadio.Director.Host.Writer;

/// <summary>
/// The frozen writer prompt <c>writer-v2-title.txt</c>, an embedded resource (FR-010, research.md R8). The hash is taken over the
/// raw bytes; CRLF becomes LF only after it. A hash mismatch or a missing section is reported in <see cref="Failure"/>, and the
/// start-up checks stop start-up on it.
/// </summary>
internal sealed class WriterPrompt
{
    /// <summary>The SHA-256 of the frozen prompt, from the G3 record.</summary>
    public const string Sha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";

    /// <summary>The placeholder of the item title in the user section.</summary>
    public const string TitlePlaceholder = "{title}";

    /// <summary>The manifest name of the embedded prompt.</summary>
    internal const string Resource = "LabRadio.Director.Host.Writer.writer-v2-title.txt";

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

    /// <summary>Gets the <c>[system]</c> section, trimmed: the agent instructions.</summary>
    public string Instructions { get; }

    /// <summary>Gets the <c>[user]</c> section, trimmed, with the <see cref="TitlePlaceholder"/>.</summary>
    public string UserTemplate { get; }

    /// <summary>Gets the reason the prompt is not the frozen one, or null.</summary>
    public string? Failure { get; }

    /// <summary>Loads the embedded prompt.</summary>
    /// <returns>The prompt.</returns>
    public static WriterPrompt LoadEmbedded() => FromBytes(ReadEmbeddedBytes());

    /// <summary>Reads the raw bytes of the embedded prompt.</summary>
    /// <returns>The bytes.</returns>
    public static byte[] ReadEmbeddedBytes()
    {
        using Stream stream = typeof(WriterPrompt).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The embedded resource {Resource} is missing.");
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Parses a prompt from its raw bytes.</summary>
    /// <param name="bytes">The raw bytes.</param>
    /// <returns>The prompt with its failure, if any.</returns>
    public static WriterPrompt FromBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string[] lines = Encoding.UTF8.GetString(bytes).TrimStart(ByteOrderMark).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int system = Array.FindIndex(lines, l => l.Trim() == SystemMarker);
        int user = system < 0 ? -1 : Array.FindIndex(lines, system + 1, l => l.Trim() == UserMarker);
        if (system < 0 || user < 0)
        {
            return new WriterPrompt(hash, string.Empty, string.Empty, "The writer prompt has no [system] line followed by a [user] line.");
        }

        string instructions = string.Join('\n', lines[(system + 1)..user]).Trim();
        string userTemplate = string.Join('\n', lines[(user + 1)..]).Trim();
        string? failure = hash == Sha256 ? null : $"The writer prompt SHA-256 is {hash}, not the frozen {Sha256}.";
        return new WriterPrompt(hash, instructions, userTemplate, failure);
    }

    /// <summary>Renders the user message for an item title.</summary>
    /// <param name="title">The item title.</param>
    /// <returns>The user message.</returns>
    public string RenderUser(string title) => this.UserTemplate.Replace(TitlePlaceholder, title, StringComparison.Ordinal);
}
