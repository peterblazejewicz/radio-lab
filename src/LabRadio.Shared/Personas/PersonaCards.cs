// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.Contracts;

namespace LabRadio.Shared.Personas;

/// <summary>
/// The cards of the personas, read from the embedded card files. A file that breaks a rule gives no card and is reported
/// in <see cref="Failures"/>; a host stops its start-up on a failure.
/// </summary>
public sealed partial class PersonaCards
{
    private const string ResourcePrefix = "LabRadio.Shared.Personas.Cards.";

    private PersonaCards(IReadOnlyList<PersonaCard> cards, IReadOnlyList<string> failures)
    {
        this.Cards = cards;
        this.Failures = failures;
    }

    /// <summary>Gets the valid cards in the order of the numbers.</summary>
    public IReadOnlyList<PersonaCard> Cards { get; }

    /// <summary>Gets one line for each faulty card and field; empty when the cards are complete and valid.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>Loads the embedded card files.</summary>
    /// <returns>The cards with their failures.</returns>
    public static PersonaCards Load() => FromFiles(EmbeddedFiles());

    /// <summary>Gets the skills that another host can call, of the cards that name a host.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The skills in the order of the numbers of their personas.</returns>
    public IReadOnlyList<PersonaSkill> CallableSkills(PersonaHost host) =>
        [.. this.Cards.Where(card => card.Hosts.Contains(host)).SelectMany(card => card.Skills).Where(skill => skill.Callable)];

    /// <summary>Checks the cards for a host that others call: the callable skills of its cards must be the operations that it serves.</summary>
    /// <param name="host">The host.</param>
    /// <param name="operations">The operations that the host serves.</param>
    /// <returns>
    /// Empty when skills and operations agree. With card <see cref="Failures"/> only those are given, because a faulty card has no
    /// skills here; else one line for each operation that no card has and each callable skill that is no operation of the host.
    /// </returns>
    public IReadOnlyList<string> HostFailures(PersonaHost host, IEnumerable<string> operations)
    {
        if (this.Failures.Count > 0)
        {
            return this.Failures;
        }

        string[] skills = [.. this.CallableSkills(host).Select(skill => skill.Name)];
        return
        [
            .. operations.Except(skills).Select(op => $"Operation {op}: no card of the host {RecordJson.NameOf(host)} has it as a callable skill."),
            .. skills.Except(operations).Select(skill => $"Callable skill {skill}: it is no operation of the host {RecordJson.NameOf(host)}."),
        ];
    }

    /// <summary>The embedded card files, in the order of their names.</summary>
    /// <returns>The name and the text of each file.</returns>
    internal static IReadOnlyList<(string Name, string Text)> EmbeddedFiles()
    {
        Assembly assembly = typeof(PersonaCards).Assembly;
        return [.. assembly.GetManifestResourceNames()
            .Where(resource => resource.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(resource =>
            {
                using StreamReader reader = new(assembly.GetManifestResourceStream(resource)!);
                return (resource[ResourcePrefix.Length..], reader.ReadToEnd());
            })];
    }

    /// <summary>Builds the cards from card files and checks that each persona has exactly one.</summary>
    /// <param name="files">The name and the text of each file.</param>
    /// <returns>The cards with their failures.</returns>
    internal static PersonaCards FromFiles(IEnumerable<(string Name, string Text)> files)
    {
        Loader loader = new();
        foreach ((string name, string text) in files)
        {
            loader.Read(name, text);
        }

        return loader.Finish();
    }

    [GeneratedRegex(@"^[a-z][a-z0-9]*(_[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SnakeCase();

    /// <summary>Reads the files one by one and keeps what the checks over all cards need.</summary>
    private sealed class Loader
    {
        private static readonly string[] s_operations = [WriteEnvelope.WriteOp, WriteEnvelope.TranslateOp, SpeechEnvelope.SpeakOp];

        private readonly List<PersonaCard> _cards = [];
        private readonly List<string> _failures = [];

        // The personas that a file names by its name or its id: a faulty card is not also a missing one.
        private readonly HashSet<PersonaId> _named = [];
        private readonly Dictionary<string, string> _skillNames = new(StringComparer.Ordinal);
        private string _card = string.Empty;

        public void Read(string fileName, string text)
        {
            this._card = Path.GetFileNameWithoutExtension(fileName);
            if (TryParseName(this._card, out PersonaId named))
            {
                this._named.Add(named);
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(text);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    this.Fail("file", "is not a JSON object");
                    return;
                }

                this.ReadCard(document.RootElement);
            }
            catch (JsonException ex)
            {
                // The message of the exception may hold line breaks, and the failures are written on one line.
                this.Fail("file", $"is not valid JSON at line {ex.LineNumber + 1}");
            }
        }

        public PersonaCards Finish()
        {
            foreach (PersonaId id in Enum.GetValues<PersonaId>().Where(id => !this._named.Contains(id)))
            {
                this._failures.Add($"Card {RecordJson.NameOf(id)}: the card is missing.");
            }

            return new PersonaCards([.. this._cards.OrderBy(card => card.Number)], this._failures);
        }

        private static bool TryParseName<TEnum>(string name, out TEnum value)
            where TEnum : struct, Enum
        {
            foreach (TEnum candidate in Enum.GetValues<TEnum>())
            {
                if (RecordJson.NameOf(candidate) == name)
                {
                    value = candidate;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private void ReadCard(JsonElement root)
        {
            int before = this._failures.Count;

            PersonaId? id = this.EnumField<PersonaId>(root, string.Empty, "id");
            if (id is { } known)
            {
                this._named.Add(known);
                // File names are unique, so this and the check of the number also leave no room for a second card of a persona.
                if (this._card != RecordJson.NameOf(known))
                {
                    this.Fail("id", "differs from the file name");
                }
            }

            this.ReadNumber(root, id);
            string? name = this.TextField(root, string.Empty, "name");
            string? responsibility = this.TextField(root, string.Empty, "responsibility");
            PersonaKind? kind = this.EnumField<PersonaKind>(root, string.Empty, "kind");
            List<PersonaHost> hosts = [.. this.Items(root, "hosts").Select(item => this.ReadHost(item.Element, item.Path)).OfType<PersonaHost>()];
            List<PersonaSkill> skills = [.. this.Items(root, "skills").Select(item => this.ReadSkill(item.Element, item.Path)).OfType<PersonaSkill>()];
            List<PersonaLimit> limits = [.. this.Items(root, "limits").Select(item => this.ReadLimit(item.Element, item.Path)).OfType<PersonaLimit>()];

            if (this._failures.Count == before)
            {
                this._cards.Add(new PersonaCard(id!.Value, name!, responsibility!, kind!.Value, hosts, skills, limits));
            }
        }

        private void ReadNumber(JsonElement root, PersonaId? id)
        {
            if (!this.TryField(root, string.Empty, "number", out JsonElement value))
            {
                return;
            }

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number) || !Enum.IsDefined((PersonaId)number))
            {
                this.Fail("number", "is not the number of a persona");
                return;
            }

            if (id is { } known && number != (int)known)
            {
                this.Fail("number", $"is not the number of {RecordJson.NameOf(known)}");
            }
        }

        private PersonaHost? ReadHost(JsonElement value, string path) =>
            this.Known<PersonaHost>(value.ValueKind == JsonValueKind.String ? value.GetString() : null, path);

        private TEnum? Known<TEnum>(string? text, string path)
            where TEnum : struct, Enum
        {
            if (text is not null && TryParseName(text, out TEnum value))
            {
                return value;
            }

            this.Fail(path, "is not a known value");
            return null;
        }

        private PersonaSkill? ReadSkill(JsonElement value, string path)
        {
            if (!this.IsObject(value, path))
            {
                return null;
            }

            string prefix = path + ".";
            string? name = this.TextField(value, prefix, "name");
            string? description = this.TextField(value, prefix, "description");
            string? component = this.TextField(value, prefix, "component");
            bool? callable = this.BoolField(value, prefix, "callable");
            if (name is not null)
            {
                if (!SnakeCase().IsMatch(name))
                {
                    this.Fail(prefix + "name", "is not in snake case");
                }
                else if (!this._skillNames.TryAdd(name, this._card))
                {
                    this.Fail(prefix + "name", $"is also a skill of the card {this._skillNames[name]}");
                }
                else if (callable == true && !s_operations.Contains(name))
                {
                    this.Fail(prefix + "callable", "is true for a skill that is no operation");
                }
            }

            return name is null || description is null || component is null || callable is null
                ? null
                : new PersonaSkill(name, description, component, callable.Value);
        }

        private PersonaLimit? ReadLimit(JsonElement value, string path)
        {
            if (!this.IsObject(value, path))
            {
                return null;
            }

            string prefix = path + ".";
            string? text = this.TextField(value, prefix, "text");
            LimitMark? mark = this.EnumField<LimitMark>(value, prefix, "mark");
            bool? enforced = this.BoolField(value, prefix, "enforced");
            string? source = null;
            if (this.TryField(value, prefix, "source", out JsonElement element))
            {
                source = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
                if (element.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                {
                    this.Fail(prefix + "source", "is not a text or null");
                }
                else if (mark == LimitMark.Period && string.IsNullOrWhiteSpace(source))
                {
                    this.Fail(prefix + "source", "is required for a period limit");
                }
                else if (mark == LimitMark.Project && source is not null)
                {
                    this.Fail(prefix + "source", "must be null for a project limit");
                }
            }

            return text is null || mark is null || enforced is null ? null : new PersonaLimit(text, mark.Value, source, enforced.Value);
        }

        private IEnumerable<(JsonElement Element, string Path)> Items(JsonElement card, string name)
        {
            if (!this.TryField(card, string.Empty, name, out JsonElement value))
            {
                return [];
            }

            if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            {
                this.Fail(name, "is not a list with an entry");
                return [];
            }

            return value.EnumerateArray().Select((element, index) => (element, $"{name}[{index}]"));
        }

        private string? TextField(JsonElement owner, string prefix, string name)
        {
            if (!this.TryField(owner, prefix, name, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
            {
                return value.GetString();
            }

            this.Fail(prefix + name, "is not a text");
            return null;
        }

        private bool? BoolField(JsonElement owner, string prefix, string name)
        {
            if (!this.TryField(owner, prefix, name, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            this.Fail(prefix + name, "is not true or false");
            return null;
        }

        private TEnum? EnumField<TEnum>(JsonElement owner, string prefix, string name)
            where TEnum : struct, Enum =>
            this.TextField(owner, prefix, name) is { } text ? this.Known<TEnum>(text, prefix + name) : null;

        private bool TryField(JsonElement owner, string prefix, string name, out JsonElement value)
        {
            if (owner.TryGetProperty(name, out value))
            {
                return true;
            }

            this.Fail(prefix + name, "is missing");
            return false;
        }

        private bool IsObject(JsonElement value, string path)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                return true;
            }

            this.Fail(path, "is not a JSON object");
            return false;
        }

        private void Fail(string field, string problem) => this._failures.Add($"Card {this._card}: {field}: {problem}.");
    }
}
