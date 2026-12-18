// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Pairs.Import.Exports;

/// <summary>The text licence of a pair: CC0 only when the CC0 export lists both sentences, else the licence of the sentence data.</summary>
internal static class TextLicence
{
    /// <summary>The text licence when both sentences are in the CC0 export.</summary>
    public const string Cc0 = "CC0 1.0";

    /// <summary>The text licence of the other sentence data.</summary>
    public const string CcBy = "CC BY 2.0 FR";

    /// <summary>The logged text licence source when the CC0 export is present.</summary>
    public const string Cc0ExportSource = "cc0_export";

    /// <summary>The logged text licence source when the CC0 export is absent: every pair is CC BY.</summary>
    public const string CcByOnlySource = "cc_by_only";

    /// <summary>The text licence of a pair.</summary>
    /// <param name="cc0">The CC0 sentence ids, or null when the CC0 export is absent.</param>
    /// <param name="japaneseId">The Japanese sentence id.</param>
    /// <param name="englishId">The English sentence id.</param>
    /// <returns>The licence.</returns>
    public static string Of(IReadOnlySet<long>? cc0, long japaneseId, long englishId) =>
        cc0?.Contains(japaneseId) == true && cc0.Contains(englishId) ? Cc0 : CcBy;

    /// <summary>The logged text licence source.</summary>
    /// <param name="cc0">The CC0 sentence ids, or null when the CC0 export is absent.</param>
    /// <returns>The source.</returns>
    public static string Source(IReadOnlySet<long>? cc0) => cc0 is null ? CcByOnlySource : Cc0ExportSource;
}
