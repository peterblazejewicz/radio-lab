// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace LabRadio.Display;

/// <summary>The application: the two colours, the language and the one template that the window needs, without a theme.</summary>
internal sealed class DisplayApp : Application
{
    /// <summary>The colour of every text.</summary>
    public static readonly ImmutableSolidColorBrush Ink = new(Color.FromRgb(0xF2, 0xF2, 0xF2));

    /// <summary>The colour behind every text.</summary>
    public static readonly ImmutableSolidColorBrush Background = new(Color.FromRgb(0x10, 0x14, 0x18));

    /// <summary>The language of the font and of every text.</summary>
    public static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

    /// <summary>
    /// Asks the machine for a font with Japanese. This must be its first question about a font: the library keeps the family that it found
    /// for another language and would give that one for Japanese too.
    /// </summary>
    /// <returns>The font, or null when no font of the machine has Japanese.</returns>
    public static Typeface? JapaneseFace() =>
        FontManager.Current.TryMatchCharacter('直', FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, fontFamily: null, Japanese, out Typeface face) ? face : null;

    /// <inheritdoc/>
    public override void Initialize() => this.Styles.Add(new Style(selector => selector.Is<TopLevel>())
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<TopLevel>((window, names) => new Border
            {
                Background = Background,
                Child = new ContentPresenter
                {
                    Name = "PART_ContentPresenter",
                    [~ContentPresenter.ContentProperty] = window[~ContentControl.ContentProperty],
                }.RegisterInNameScope(names),
            })),
        },
    });
}

/// <summary>The log of the library, for one purpose: an error while it draws is not thrown but only written there.</summary>
/// <param name="fail">Takes the type of each such error, on the thread that draws.</param>
internal sealed class DrawingErrors(Action<string> fail) : ILogSink
{
    /// <inheritdoc/>
    public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Error && area == LogArea.Visual;

    /// <inheritdoc/>
    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => this.Log(level, area, source, messageTemplate, []);

    /// <inheritdoc/>
    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        // The library asks IsEnabled before each entry. The type only: a message can hold a path.
        fail(propertyValues.OfType<Exception>().FirstOrDefault()?.GetType().Name ?? level.ToString());
    }
}
