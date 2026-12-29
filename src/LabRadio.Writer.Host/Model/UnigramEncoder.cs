// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Writer.Host.Configuration;

namespace LabRadio.Writer.Host.Model;

/// <summary>
/// Turns a prompt into the token ids of the first translation model, from the <c>tokenizer.json</c> of the model's publisher: a
/// Unigram vocabulary, whose best split of a text is the one with the highest sum of scores, with byte fallback. The vocabulary inside
/// the model file splits words differently, so the model server gets ids and no text.
/// </summary>
internal sealed class UnigramEncoder
{
    /// <summary>The SHA-256 of the tokenizer file with which the translations were measured.</summary>
    public const string Sha256 = "7d59e63a3188c11f74698e68ecb2360471536f1218ca3a01b13e619e8d19f18a";

    /// <summary>The character that stands for a space in the pieces.</summary>
    private const char SpaceMark = '\u2581';

    /// <summary>How far the score of a character that no piece holds lies below the lowest score of the vocabulary, as in the tokenizer library.</summary>
    private const double UnknownPenalty = 10;

    private readonly Dictionary<string, int> _addedTokens;
    private readonly Regex _addedToken;
    private readonly Dictionary<string, (int Id, double Score)> _pieces;
    private readonly int[] _byteIds;
    private readonly int _longestPiece;
    private readonly double _unknownScore;

    private UnigramEncoder(JsonElement tokenizer)
    {
        this._addedTokens = tokenizer.GetProperty("added_tokens").EnumerateArray()
            .ToDictionary(token => token.GetProperty("content").GetString()!, token => token.GetProperty("id").GetInt32(), StringComparer.Ordinal);

        // The group makes the split keep the tokens; the longest one first, because one can be the start of another.
        this._addedToken = new Regex($"({string.Join('|', this._addedTokens.Keys.OrderByDescending(token => token.Length).Select(Regex.Escape))})", RegexOptions.CultureInvariant);

        // The id of a piece is its place in the list.
        this._pieces = tokenizer.GetProperty("model").GetProperty("vocab").EnumerateArray()
            .Select((piece, id) => (Text: piece[0].GetString()!, Id: id, Score: piece[1].GetDouble()))
            .ToDictionary(piece => piece.Text, piece => (piece.Id, piece.Score), StringComparer.Ordinal);
        this._unknownScore = this._pieces.Values.Min(piece => piece.Score) - UnknownPenalty;

        // Neither an added token nor a byte piece is a piece of text: a title that holds the name of one is split like any other text.
        this._byteIds = new int[byte.MaxValue + 1];
        for (int value = 0; value < this._byteIds.Length; value++)
        {
            this._pieces.Remove(string.Create(CultureInfo.InvariantCulture, $"<0x{value:X2}>"), out (int Id, double Score) piece);
            this._byteIds[value] = piece.Id;
        }

        foreach (string token in this._addedTokens.Keys)
        {
            this._pieces.Remove(token);
        }

        this._longestPiece = this._pieces.Keys.Max(piece => piece.Length);
    }

    /// <summary>Loads the tokenizer file.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="expectedSha256">The SHA-256 that the file must have.</param>
    /// <returns>The encoder.</returns>
    /// <exception cref="StartupCheckException">The file cannot be read or is another one; the message names the setting, never the path.</exception>
    public static UnigramEncoder Load(string path, string expectedSha256)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type only: the message of a file error holds the path.
            throw new StartupCheckException($"{ModelSettings.TokenizerFileKey} names a file that cannot be read ({ex.GetType().Name}).");
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return hash == expectedSha256
            ? new UnigramEncoder(JsonElement.Parse(bytes))
            : throw new StartupCheckException($"{ModelSettings.TokenizerFileKey} names a file with the SHA-256 {hash}, not {expectedSha256}.");
    }

    /// <summary>Encodes a prompt. An added token counts in the template only, so a title cannot end the turn of the user.</summary>
    /// <param name="template">The template, with the <see cref="WriterPrompt.TitlePlaceholder"/>.</param>
    /// <param name="title">The title.</param>
    /// <returns>The token ids.</returns>
    public IReadOnlyList<int> Encode(string template, string title)
    {
        List<int> ids = [];
        foreach (string part in this._addedToken.Split(template))
        {
            if (this._addedTokens.TryGetValue(part, out int id))
            {
                ids.Add(id);
            }
            else
            {
                this.AddPieces(part.Replace(WriterPrompt.TitlePlaceholder, title, StringComparison.Ordinal).Replace(' ', SpaceMark), ids);
            }
        }

        return ids;
    }

    /// <summary>Adds the ids of the split with the highest sum of scores; of two equal sums the one with the longer last piece wins, as in the tokenizer library.</summary>
    private void AddPieces(string text, List<int> ids)
    {
        Dictionary<string, (int Id, double Score)>.AlternateLookup<ReadOnlySpan<char>> pieces = this._pieces.GetAlternateLookup<ReadOnlySpan<char>>();

        // For each end of a piece, the best split of the text before it: its score, where its last piece starts, and the id of that piece, or null for a character that no piece holds.
        (double Score, int Start, int? Id)[] best = new (double, int, int?)[text.Length + 1];
        Array.Fill(best, (double.NegativeInfinity, 0, null), 1, text.Length);
        int next;
        for (int start = 0; start < text.Length; start = next)
        {
            next = start + CharacterLength(text, start);
            bool known = false;
            int longest = Math.Min(this._longestPiece, text.Length - start);
            for (int length = 1; length <= longest; length++)
            {
                if (pieces.TryGetValue(text.AsSpan(start, length), out (int Id, double Score) piece))
                {
                    known |= start + length == next;
                    Offer(start + length, start, piece.Score, piece.Id);
                }
            }

            if (!known)
            {
                Offer(next, start, this._unknownScore, null);
            }
        }

        Stack<(int Start, int End, int? Id)> path = [];
        for (int end = text.Length; end > 0; end = best[end].Start)
        {
            path.Push((best[end].Start, end, best[end].Id));
        }

        foreach ((int start, int end, int? id) in path)
        {
            if (id is { } known)
            {
                ids.Add(known);
            }
            else
            {
                ids.AddRange(Encoding.UTF8.GetBytes(text[start..end]).Select(value => this._byteIds[value]));
            }
        }

        void Offer(int end, int start, double score, int? id)
        {
            if (best[start].Score + score > best[end].Score)
            {
                best[end] = (best[start].Score + score, start, id);
            }
        }
    }

    /// <summary>The number of UTF-16 units of the character at a place.</summary>
    private static int CharacterLength(string text, int index) => char.IsSurrogatePair(text, index) ? 2 : 1;
}
