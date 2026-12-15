// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The canonical <c>item_id</c> (FR-001; data-model.md <c>FeedItem.item_id</c>): <c>rdf:about</c>, else <c>link</c>, as an absolute
/// <c>http</c> or <c>https</c> URI with scheme and host in lower case and the fragment removed. Other schemes are not ids: on Linux a
/// root-relative path parses as an absolute <c>file</c> URI.
/// </summary>
internal static class ItemIds
{
    /// <summary>Every part of an absolute URI except the fragment.</summary>
    private const UriComponents WithoutFragment = UriComponents.AbsoluteUri & ~UriComponents.Fragment;

    /// <summary>The canonical id of an item.</summary>
    /// <param name="about">The <c>rdf:about</c> value, or null.</param>
    /// <param name="link">The <c>link</c> value, or null.</param>
    /// <returns>The id; null when neither value is an absolute http(s) URI (the item is skipped).</returns>
    public static string? Canonical(string? about, string? link) => Absolute(about) ?? Absolute(link);

    private static string? Absolute(string? text) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.GetComponents(WithoutFragment, UriFormat.UriEscaped)
            : null;
}
