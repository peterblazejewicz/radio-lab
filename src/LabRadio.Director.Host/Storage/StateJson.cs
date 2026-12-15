// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Reflection;
using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Storage;

/// <summary>
/// Reads a state-root record strictly (contracts/state-root.md "Read"): the <see cref="RecordJson.Options"/> form, every constructor
/// parameter present, and no null where the record type does not allow one, in its members or in the elements of its collections. An
/// incomplete record is a <see cref="JsonException"/>, as malformed JSON is, so each reader handles both the same way.
/// </summary>
internal static class StateJson
{
    /// <summary>Gets the read options: <see cref="RecordJson.Options"/> with required constructor parameters and nullable annotations respected.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Checks a deserialized record and the records it holds for nulls that their types do not allow.</summary>
    /// <param name="value">The record.</param>
    /// <exception cref="JsonException">A member or a collection element is null where its type does not allow null.</exception>
    public static void EnsureComplete(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        NullabilityInfoContext context = new();
        Check(value, context);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new(RecordJson.Options)
        {
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private static void Check(object value, NullabilityInfoContext context)
    {
        if (!IsRecord(value.GetType()))
        {
            return;
        }

        foreach (PropertyInfo property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod is null)
            {
                continue;
            }

            NullabilityInfo info = context.Create(property);
            CheckValue(property.GetValue(value), info, property.Name, context);
        }
    }

    private static void CheckValue(object? value, NullabilityInfo info, string name, NullabilityInfoContext context)
    {
        if (value is null)
        {
            if (info.ReadState == NullabilityState.NotNull)
            {
                throw new JsonException($"The state record is incomplete: {name} is null.");
            }

            return;
        }

        if (value is string)
        {
            return;
        }

        if (value is IDictionary dictionary)
        {
            NullabilityInfo? element = info.GenericTypeArguments.Length == 2 ? info.GenericTypeArguments[1] : null;
            foreach (object? item in dictionary.Values)
            {
                CheckElement(item, element, name, context);
            }

            return;
        }

        if (value is IEnumerable sequence)
        {
            NullabilityInfo? element = info.ElementType ?? (info.GenericTypeArguments.Length == 1 ? info.GenericTypeArguments[0] : null);
            foreach (object? item in sequence)
            {
                CheckElement(item, element, name, context);
            }

            return;
        }

        Check(value, context);
    }

    private static void CheckElement(object? item, NullabilityInfo? element, string name, NullabilityInfoContext context)
    {
        if (item is null)
        {
            if (element?.ReadState == NullabilityState.NotNull)
            {
                throw new JsonException($"The state record is incomplete: {name} holds a null element.");
            }

            return;
        }

        Check(item, context);
    }

    /// <summary>Whether a type is one of this solution's records: only those are walked, never framework types.</summary>
    private static bool IsRecord(Type type) =>
        type.Namespace?.StartsWith("LabRadio.", StringComparison.Ordinal) == true && !type.IsEnum;
}
