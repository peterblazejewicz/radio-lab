// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Personas;

/// <summary>
/// The personas that have a card. The value is the number of the persona; the name, in snake case, is the id in its card
/// file and the file name.
/// </summary>
public enum PersonaId
{
    /// <summary>Reads the feeds.</summary>
    FeedIntake = 1,

    /// <summary>Filters the feed items.</summary>
    ItemFilter = 2,

    /// <summary>Writes the news text.</summary>
    NewsWriting = 3,

    /// <summary>Builds and checks the bulletin.</summary>
    Bulletin = 4,

    /// <summary>Chooses the stories.</summary>
    StoryChoice = 5,

    /// <summary>Builds the running order.</summary>
    Continuity = 6,

    /// <summary>Checks the phonemes of a text.</summary>
    Pronunciation = 7,

    /// <summary>Keeps the recorded material.</summary>
    Recordings = 8,

    /// <summary>Speaks the texts.</summary>
    Voice = 9,

    /// <summary>Plays the programme.</summary>
    Playout = 10,

    /// <summary>Records what went on air.</summary>
    AsRunRecord = 11,

    /// <summary>Reads the Japanese headlines.</summary>
    JapaneseHeadlines = 12,

    /// <summary>Translates headlines.</summary>
    Translation = 13,

    /// <summary>Checks a translation.</summary>
    TranslationCheck = 14,

    /// <summary>Chooses the podcast episode.</summary>
    PodcastChoice = 15,

    /// <summary>Lays out the blocks of a broadcast day.</summary>
    Timetable = 16,
}
