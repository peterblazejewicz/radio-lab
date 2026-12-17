// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Source;

/// <summary>The definition of the one M1 feed; its URL comes from <c>Feed:Url</c>.</summary>
internal static class MainichiFeed
{
    /// <summary>The feed id.</summary>
    public const string FeedId = "mainichi-en";

    /// <summary>The source name of every item; also the credit of news entries.</summary>
    public const string SourceName = "The Mainichi";

    /// <summary>The feed's own credit in a bracketed lead credit; not wire copy.</summary>
    public const string OwnCredit = "Mainichi";

    /// <summary>Gets the fetch interval of the feed: the etiquette's one declaration, referenced, not held.</summary>
    public static TimeSpan FetchInterval => FetchEtiquette.Interval;
}
