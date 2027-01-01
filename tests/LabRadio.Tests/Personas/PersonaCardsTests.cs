// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using LabRadio.Shared.Personas;

namespace LabRadio.Tests.Personas;

/// <summary>Tests for the card files of the personas and their loader.</summary>
public sealed class PersonaCardsTests
{
    private const string NameReadingLimit = "No code confirms the reading of a name";
    private const string BulletinFile = "bulletin.json";
    private const string BulletinPrefix = "Card bulletin: ";

    /// <summary>Every persona has one card with every field, in the order of the numbers.</summary>
    [Fact]
    public void Load_EmbeddedFiles_Gives16CardsInTheOrderOfTheNumbers()
    {
        // Arrange
        (int, PersonaId, PersonaKind, string, string)[] expected =
        [
            (1, PersonaId.FeedIntake, PersonaKind.Mechanical, "Director", "read_feeds"),
            (2, PersonaId.ItemFilter, PersonaKind.Mechanical, "Director", "filter_items"),
            (3, PersonaId.NewsWriting, PersonaKind.Llm, "Writer", "write!"),
            (4, PersonaId.Bulletin, PersonaKind.Mechanical, "Director", "build_bulletin,check_text"),
            (5, PersonaId.StoryChoice, PersonaKind.Mechanical, "Director", "choose_stories,last_good_bulletin"),
            (6, PersonaId.Continuity, PersonaKind.Mechanical, "Director", "build_running_order,fill_gap,pause_broadcast"),
            (7, PersonaId.Pronunciation, PersonaKind.Mechanical, "Speech", "check_phonemes"),
            (8, PersonaId.Recordings, PersonaKind.Mechanical, "Director", "choose_pairs,download_episode,keep_archive,fill_stock,supply_fill"),
            (9, PersonaId.Voice, PersonaKind.Tool, "Speech", "speak!"),
            (10, PersonaId.Playout, PersonaKind.Mechanical, "Director", "play_programme,record_silence"),
            (11, PersonaId.AsRunRecord, PersonaKind.Mechanical, "Director", "record_as_run"),
            (12, PersonaId.JapaneseHeadlines, PersonaKind.Mechanical, "Director", "read_japanese_headlines"),
            (13, PersonaId.Translation, PersonaKind.Llm, "Writer,Translator", "translate!"),
            (14, PersonaId.TranslationCheck, PersonaKind.Mechanical, "Director", "check_translation"),
            (15, PersonaId.PodcastChoice, PersonaKind.Mechanical, "Director", "choose_episode"),
            (16, PersonaId.Timetable, PersonaKind.Mechanical, "Director", "lay_out_day,dry_run"),
        ];

        // Act
        PersonaCards cards = PersonaCards.Load();

        // Assert
        Assert.Empty(cards.Failures);
        Assert.Equal(
            expected,
            cards.Cards.Select(c => (
                c.Number,
                c.Id,
                c.Kind,
                string.Join(",", c.Hosts),
                string.Join(",", c.Skills.Select(s => s.Callable ? s.Name + "!" : s.Name)))));
        Assert.All(cards.Cards, card =>
        {
            Assert.NotEmpty(card.Name);
            Assert.NotEmpty(card.Responsibility);
            Assert.All(card.Skills, s => Assert.NotEmpty(s.Description));
            Assert.All(card.Skills, s => Assert.NotEmpty(s.Component));
            Assert.NotEmpty(card.Limits);
            Assert.All(card.Limits, l => Assert.NotEmpty(l.Text));
            Assert.All(card.Limits, l => Assert.Equal(l.Mark == LimitMark.Period, l.Source is not null));
        });
    }

    /// <summary>The radio has blocks in the place of one daily programme, so these cards speak of blocks only.</summary>
    /// <param name="id">The card.</param>
    [Theory]
    [InlineData(PersonaId.ItemFilter)]
    [InlineData(PersonaId.StoryChoice)]
    [InlineData(PersonaId.Playout)]
    [InlineData(PersonaId.PodcastChoice)]
    [InlineData(PersonaId.Continuity)]
    [InlineData(PersonaId.Recordings)]
    public void Load_CardOfBlockWork_SaysNothingOfAProgramme(PersonaId id)
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == id);

        // Assert
        Assert.All(TextsOf(card), text => Assert.DoesNotContain("programme", text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A sentence that the radio has made untrue is no longer on its card.</summary>
    /// <param name="id">The card.</param>
    /// <param name="sentence">The sentence, or the untrue part of it.</param>
    [Theory]
    [InlineData(PersonaId.Continuity, "Puts the parts of a programme in order")]
    [InlineData(PersonaId.Continuity, "the podcast episode and the closing line")]
    [InlineData(PersonaId.Continuity, "Builds no programme without the opening line")]
    [InlineData(PersonaId.Recordings, "for a programme")]
    [InlineData(PersonaId.StoryChoice, "decides what airs when there is no fresh news")]
    [InlineData(PersonaId.StoryChoice, "with an English story of the bulletin.")]
    [InlineData(PersonaId.FeedIntake, "Brings in the news items from the feeds")]
    [InlineData(PersonaId.FeedIntake, "Reads the feeds of the publishers at set intervals")]
    [InlineData(PersonaId.AsRunRecord, "when an entry starts and when it ends, with the outcome")]
    [InlineData(PersonaId.AsRunRecord, "Records what aired and how it ended")]
    [InlineData(PersonaId.Timetable, "the episodes that each block would play")]
    public void Load_CardAfterTheChangeToBlocks_HasNoUntrueSentence(PersonaId id, string sentence)
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == id);

        // Assert
        Assert.DoesNotContain(TextsOf(card), text => text.Contains(sentence, StringComparison.Ordinal));
    }

    /// <summary>A card says what the radio does since it has fill, a pause, a stock between the preparations, a dry run and several blocks with news.</summary>
    /// <param name="id">The card.</param>
    /// <param name="start">The start of the limit.</param>
    [Theory]
    [InlineData(PersonaId.Continuity, "Leaves out an opening line that has no recording")]
    [InlineData(PersonaId.Continuity, "Fills a gap on air from stored recordings only")]
    [InlineData(PersonaId.Continuity, "In a pause, begins no entry")]
    [InlineData(PersonaId.Recordings, "Starts no download for the stock while a preparation is due or runs")]
    [InlineData(PersonaId.Recordings, "Gives a story as fill only, and starts each at most twice in the scheduled blocks of a day")]
    [InlineData(PersonaId.Playout, "Starts a block that follows the one before it without a new check of the room speaker, unless an entry or a check failed or the radio has just started.")]
    [InlineData(PersonaId.Playout, "When the room speaker does not answer, tries it again")]
    [InlineData(PersonaId.Timetable, "The dry run changes no file and sends no request")]
    [InlineData(PersonaId.StoryChoice, "Chooses no story or headline again whose text the bulletin check or the translation check dropped. One that the voice could not say,")]
    [InlineData(PersonaId.StoryChoice, "For a scheduled block, uses no last good bulletin of which a story has aired")]
    [InlineData(PersonaId.PodcastChoice, "In a scheduled block, takes a bulletin of a dated show only in the place of omitted news: one, and none that has aired in a scheduled block.")]
    [InlineData(PersonaId.AsRunRecord, "Records what aired and what was left out, but not the text")]
    public void Load_CardOfNewBehaviour_HasAnEnforcedProjectLimit(PersonaId id, string start)
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == id);

        // Assert
        PersonaLimit limit = Assert.Single(card.Limits, l => l.Text.StartsWith(start, StringComparison.Ordinal));
        Assert.Equal(LimitMark.Project, limit.Mark);
        Assert.True(limit.Enforced);
    }

    /// <summary>The skills of the news say what they do since a day has several blocks with news.</summary>
    /// <param name="name">The name of the skill.</param>
    /// <param name="part">A part of its description.</param>
    [Theory]
    [InlineData("choose_stories", "For each block with news")]
    [InlineData("last_good_bulletin", "no other block holds one of its stories")]
    [InlineData("choose_episode", "the bulletins of a dated show come first")]
    [InlineData("read_feeds", "the feed of a dated show before each block with news")]
    public void Load_SkillOfTheNews_SaysWhatItDoesForSeveralBlocks(string name, string part)
    {
        // Arrange & Act
        PersonaSkill skill = Assert.Single(PersonaCards.Load().Cards.SelectMany(c => c.Skills), s => s.Name == name);

        // Assert
        Assert.Contains(part, skill.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// The as-run record also has the entries that were left out, the blocks of which nothing planned has a record and the silences; the dry
    /// run names the chosen episodes and gives the fill as a time.
    /// </summary>
    /// <param name="name">The name of the skill.</param>
    /// <param name="part">A part of its description.</param>
    [Theory]
    [InlineData("record_as_run", "when it ends or is left out, with the outcome")]
    [InlineData("record_as_run", "one record for a whole block when no planned entry of it has a record")]
    [InlineData("record_as_run", "one for each silence")]
    [InlineData("dry_run", "the episodes chosen for each block, the time that fill takes, the time that nothing fills")]
    public void Load_SkillOfARecordOrAReport_SaysAllThatItHolds(string name, string part)
    {
        // Arrange & Act
        PersonaSkill skill = Assert.Single(PersonaCards.Load().Cards.SelectMany(c => c.Skills), s => s.Name == name);

        // Assert
        Assert.Contains(part, skill.Description, StringComparison.Ordinal);
    }

    /// <summary>The recorded stories are recorded material, and the fill has them, and the card says so.</summary>
    [Fact]
    public void Load_RecordingsCard_NamesTheStories()
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == PersonaId.Recordings);

        // Assert
        Assert.Contains("recorded stories", card.Responsibility, StringComparison.Ordinal);
        Assert.Contains("recorded stories", Assert.Single(card.Skills, s => s.Name == "supply_fill").Description, StringComparison.Ordinal);
    }

    /// <summary>The filter leaves out what another block holds, and its card says so.</summary>
    [Fact]
    public void Load_ItemFilterCard_SaysThatItLeavesOutHeldItems()
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == PersonaId.ItemFilter);

        // Assert
        Assert.Contains("another block holds", Assert.Single(card.Skills).Description, StringComparison.Ordinal);
    }

    /// <summary>A repeat takes the episodes of its earlier block before any turn of the shows, and the card says so.</summary>
    [Fact]
    public void Load_PodcastChoiceCard_SaysWhatARepeatBlockTakes()
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == PersonaId.PodcastChoice);

        // Assert
        Assert.Contains(card.Limits, l => l.Text.Contains("A repeat block", StringComparison.Ordinal));
    }

    /// <summary>The card of the pronunciation says that no code confirms the reading of a name.</summary>
    [Fact]
    public void Load_PronunciationCard_SaysThatNoCodeConfirmsTheReadingOfAName()
    {
        // Arrange & Act
        PersonaCard card = Assert.Single(PersonaCards.Load().Cards, c => c.Id == PersonaId.Pronunciation);

        // Assert
        PersonaLimit limit = Assert.Single(card.Limits, l => l.Text.StartsWith(NameReadingLimit, StringComparison.Ordinal));
        Assert.Equal(LimitMark.Project, limit.Mark);
        Assert.False(limit.Enforced);
    }

    /// <summary>The callable skills of a host are those of the cards that name it.</summary>
    /// <param name="host">The host.</param>
    /// <param name="expected">The skill names.</param>
    [Theory]
    [InlineData(PersonaHost.Director, "")]
    [InlineData(PersonaHost.Writer, "write,translate")]
    [InlineData(PersonaHost.Translator, "translate")]
    [InlineData(PersonaHost.Speech, "speak")]
    public void CallableSkills_Host_GivesTheCallableSkillsOfItsCards(PersonaHost host, string expected)
    {
        // Arrange & Act
        IReadOnlyList<PersonaSkill> skills = PersonaCards.Load().CallableSkills(host);

        // Assert
        Assert.Equal(expected, string.Join(",", skills.Select(s => s.Name)));
    }

    /// <summary>A missing card is reported.</summary>
    [Fact]
    public void FromFiles_MissingCard_NamesTheCard()
    {
        // Arrange
        IEnumerable<(string, string)> files = PersonaCards.EmbeddedFiles().Where(f => f.Name != BulletinFile);

        // Act
        PersonaCards cards = PersonaCards.FromFiles(files);

        // Assert
        Assert.Equal(BulletinPrefix + "the card is missing.", Assert.Single(cards.Failures));
        Assert.Equal(15, cards.Cards.Count);
    }

    /// <summary>A second card with the id of a persona is reported once, on the file that is not named after it.</summary>
    [Fact]
    public void FromFiles_SecondCardById_NamesTheCardAndTheField()
    {
        // Arrange
        (string Name, string Text) first = PersonaCards.EmbeddedFiles().Single(f => f.Name == BulletinFile);

        // Its skills have names of their own, so that the id is its only fault.
        string second = Changed(first.Text, card =>
        {
            foreach (JsonNode? skill in card["skills"]!.AsArray())
            {
                skill!["name"] = "second_" + skill["name"]!.GetValue<string>();
                skill["callable"] = false;
            }
        });

        // Act
        PersonaCards cards = PersonaCards.FromFiles([.. PersonaCards.EmbeddedFiles(), ("copy.json", second)]);

        // Assert
        Assert.Equal("Card copy: id: differs from the file name.", Assert.Single(cards.Failures));
        Assert.Equal(16, cards.Cards.Count);
    }

    /// <summary>A second card with the number of a persona is reported once, on the card whose number it is not.</summary>
    [Fact]
    public void FromFiles_SecondCardByNumber_NamesTheCardAndTheField()
    {
        // Arrange & Act
        PersonaCards cards = Broken("item_filter", card => card["number"] = 1);

        // Assert
        Assert.Equal("Card item_filter: number: is not the number of item_filter.", Assert.Single(cards.Failures));
    }

    /// <summary>A missing field is reported with its card.</summary>
    /// <param name="part">The list that holds the field; empty for a field of the card.</param>
    /// <param name="field">The field.</param>
    [Theory]
    [InlineData("", "id")]
    [InlineData("", "number")]
    [InlineData("", "name")]
    [InlineData("", "responsibility")]
    [InlineData("", "kind")]
    [InlineData("", "hosts")]
    [InlineData("", "skills")]
    [InlineData("", "limits")]
    [InlineData("skills", "name")]
    [InlineData("skills", "description")]
    [InlineData("skills", "component")]
    [InlineData("skills", "callable")]
    [InlineData("limits", "text")]
    [InlineData("limits", "mark")]
    [InlineData("limits", "source")]
    [InlineData("limits", "enforced")]
    public void FromFiles_MissingField_NamesTheCardAndTheField(string part, string field)
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card => (part.Length == 0 ? card : card[part]![0]!.AsObject()).Remove(field));

        // Assert
        string path = part.Length == 0 ? field : $"{part}[0].{field}";
        Assert.Equal($"{BulletinPrefix}{path}: is missing.", Assert.Single(cards.Failures));
        Assert.Equal(15, cards.Cards.Count);
    }

    /// <summary>A field with a value that the contract does not allow is reported with its card.</summary>
    /// <param name="path">The field, as the message writes it.</param>
    /// <param name="value">The value in JSON.</param>
    /// <param name="problem">What the message says of the field.</param>
    [Theory]
    [InlineData("name", "\" \"", "is not a text")]
    [InlineData("responsibility", "7", "is not a text")]
    [InlineData("number", "\"4\"", "is not the number of a persona")]
    [InlineData("number", "17", "is not the number of a persona")]
    [InlineData("number", "1.5", "is not the number of a persona")]
    [InlineData("id", "\"weather\"", "is not a known value")]
    [InlineData("kind", "\"human\"", "is not a known value")]
    [InlineData("kind", "\"Mechanical\"", "is not a known value")]
    [InlineData("hosts", "[]", "is not a list with an entry")]
    [InlineData("hosts", "\"director\"", "is not a list with an entry")]
    [InlineData("hosts[0]", "\"display\"", "is not a known value")]
    [InlineData("hosts[0]", "7", "is not a known value")]
    [InlineData("skills", "[]", "is not a list with an entry")]
    [InlineData("skills[0]", "\"build_bulletin\"", "is not a JSON object")]
    [InlineData("skills[0].name", "\"Build-Bulletin\"", "is not in snake case")]
    [InlineData("skills[0].name", "\"buildBulletin\"", "is not in snake case")]
    [InlineData("skills[0].name", "\"build-bulletin\"", "is not in snake case")]
    [InlineData("skills[0].name", "\"build__bulletin\"", "is not in snake case")]
    [InlineData("skills[0].callable", "\"false\"", "is not true or false")]
    [InlineData("skills[0].callable", "true", "is true for a skill that is no operation")]
    [InlineData("limits", "[]", "is not a list with an entry")]
    [InlineData("limits[0]", "\"Never alone.\"", "is not a JSON object")]
    [InlineData("limits[0].mark", "\"house\"", "is not a known value")]
    [InlineData("limits[0].source", "7", "is not a text or null")]
    [InlineData("limits[0].enforced", "null", "is not true or false")]
    public void FromFiles_InvalidValue_NamesTheCardAndTheField(string path, string value, string problem)
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card => Set(card, path, JsonNode.Parse(value)));

        // Assert
        Assert.Equal($"{BulletinPrefix}{path}: {problem}.", Assert.Single(cards.Failures));
    }

    /// <summary>A skill name that another card holds is reported.</summary>
    [Fact]
    public void FromFiles_SkillNameOfAnotherCard_NamesBothCards()
    {
        // Arrange & Act
        PersonaCards cards = Broken("story_choice", card => Set(card, "skills[0].name", "build_bulletin"));

        // Assert
        string failure = Assert.Single(cards.Failures);
        Assert.StartsWith("Card story_choice: skills[0].name: ", failure, StringComparison.Ordinal);
        Assert.Contains("bulletin", failure, StringComparison.Ordinal);
    }

    /// <summary>A file whose name is not its id is reported.</summary>
    [Fact]
    public void FromFiles_FileNameIsNotTheId_NamesTheCardAndTheField()
    {
        // Arrange
        IEnumerable<(string, string)> files = PersonaCards.EmbeddedFiles()
            .Select(f => f.Name == BulletinFile ? ("news.json", f.Text) : f);

        // Act
        PersonaCards cards = PersonaCards.FromFiles(files);

        // Assert
        Assert.StartsWith("Card news: id: ", Assert.Single(cards.Failures), StringComparison.Ordinal);
    }

    /// <summary>A number of another persona is reported on the card that holds it, not on the card of that persona.</summary>
    [Fact]
    public void FromFiles_NumberOfAnotherPersona_NamesTheCardAndTheField()
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card => card["number"] = 2);

        // Assert
        Assert.Equal(BulletinPrefix + "number: is not the number of bulletin.", Assert.Single(cards.Failures));
    }

    /// <summary>A project limit states its source as null; a limit without the field is reported.</summary>
    [Fact]
    public void FromFiles_ProjectLimitWithoutASourceField_NamesTheCardAndTheField()
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card =>
        {
            JsonObject limit = card["limits"]![1]!.AsObject();
            Assert.Equal("project", limit["mark"]!.GetValue<string>());
            limit.Remove("source");
        });

        // Assert
        Assert.Equal(BulletinPrefix + "limits[1].source: is missing.", Assert.Single(cards.Failures));
    }

    /// <summary>A period limit needs its source.</summary>
    /// <param name="source">The source in JSON.</param>
    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    public void FromFiles_PeriodLimitWithoutASource_NamesTheCardAndTheField(string source)
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card =>
        {
            Set(card, "limits[0].mark", "period");
            Set(card, "limits[0].source", JsonNode.Parse(source));
        });

        // Assert
        Assert.Equal(BulletinPrefix + "limits[0].source: is required for a period limit.", Assert.Single(cards.Failures));
    }

    /// <summary>A project limit has no source.</summary>
    [Fact]
    public void FromFiles_ProjectLimitWithASource_NamesTheCardAndTheField()
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card =>
        {
            Set(card, "limits[0].mark", "project");
            Set(card, "limits[0].source", "A book, page 1");
        });

        // Assert
        Assert.Equal(BulletinPrefix + "limits[0].source: must be null for a project limit.", Assert.Single(cards.Failures));
    }

    /// <summary>A file that is no JSON object is reported with its card.</summary>
    /// <param name="text">The text of the file.</param>
    /// <param name="problem">What the message says of the file.</param>
    [Theory]
    [InlineData("{ \"id\": ", "is not valid JSON at line 1")]
    [InlineData("[]", "is not a JSON object")]
    public void FromFiles_NotAJsonObject_NamesTheCardOnOneLine(string text, string problem)
    {
        // Arrange
        IEnumerable<(string, string)> files = PersonaCards.EmbeddedFiles()
            .Select(f => f.Name == BulletinFile ? (f.Name, text) : f);

        // Act
        PersonaCards cards = PersonaCards.FromFiles(files);

        // Assert
        Assert.Equal($"{BulletinPrefix}file: {problem}.", Assert.Single(cards.Failures));
    }

    /// <summary>Every fault of every card is reported at once.</summary>
    [Fact]
    public void FromFiles_FaultsInTwoCards_NamesEachCardAndField()
    {
        // Arrange
        IEnumerable<(string, string)> files = PersonaCards.EmbeddedFiles().Select(f => f.Name switch
        {
            BulletinFile => (f.Name, Changed(f.Text, card => card.Remove("name"))),
            "voice.json" => (f.Name, Changed(f.Text, card => card.Remove("kind"))),
            _ => f,
        });

        // Act
        PersonaCards cards = PersonaCards.FromFiles(files);

        // Assert
        Assert.Collection(
            cards.Failures,
            f => Assert.StartsWith(BulletinPrefix + "name: ", f, StringComparison.Ordinal),
            f => Assert.StartsWith("Card voice: kind: ", f, StringComparison.Ordinal));
    }

    /// <summary>A field that the contract does not name is ignored.</summary>
    [Fact]
    public void FromFiles_UnknownFields_AreIgnored()
    {
        // Arrange & Act
        PersonaCards cards = Broken("bulletin", card =>
        {
            card["colour"] = "blue";
            Set(card, "skills[0].colour", "blue");
        });

        // Assert
        Assert.Empty(cards.Failures);
        Assert.Equal(16, cards.Cards.Count);
    }

    private static string[] TextsOf(PersonaCard card) =>
        [card.Responsibility, .. card.Skills.Select(s => s.Description), .. card.Limits.Select(l => l.Text)];

    private static PersonaCards Broken(string id, Action<JsonObject> change) =>
        PersonaCards.FromFiles(PersonaCards.EmbeddedFiles().Select(f => f.Name == id + ".json" ? (f.Name, Changed(f.Text, change)) : f));

    private static string Changed(string text, Action<JsonObject> change)
    {
        JsonObject card = JsonNode.Parse(text)!.AsObject();
        change(card);
        return card.ToJsonString();
    }

    // The path is that of a failure message: name, list[0] or list[0].name.
    private static void Set(JsonObject card, string path, JsonNode? value)
    {
        string[] parts = path.Split("[0]");
        if (parts.Length == 1)
        {
            card[path] = value;
        }
        else if (parts[1].Length == 0)
        {
            card[parts[0]]![0] = value;
        }
        else
        {
            card[parts[0]]![0]![parts[1][1..]] = value;
        }
    }
}
