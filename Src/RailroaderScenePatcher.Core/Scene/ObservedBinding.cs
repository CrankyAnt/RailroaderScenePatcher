// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene;

/// <summary>One named value of an observed binding.</summary>
public readonly struct ObservedValue {
    internal ObservedValue(string key, string value, FieldKind kind) { Key = key; Value = value; Kind = kind; }
    /// <summary>The caption of the value.</summary>
    public string Key { get; }
    /// <summary>The value as the game stores it.</summary>
    public string Value { get; }
    /// <summary>How the inspector shows the value.</summary>
    public FieldKind Kind { get; }
}

/// <summary>
/// One observed binding: named values under a shared group caption, or a sentence with an optional caption.
/// The inspector shows the parts as fields; <see cref="Line"/> is the same binding as the one line of text the inventory lists and compares.
/// </summary>
public sealed class ObservedBinding {
    /// <summary>The caption of the marker binding note.</summary>
    public const string MarkerNoteCaption = "Marker binding note";

    ObservedBinding(string group, IReadOnlyList<ObservedValue> values, string? caption, string? text) {
        Group = group;
        Values = values;
        Caption = caption;
        Text = text;
        Line = text == null ? (group.Length == 0 ? "" : group + " ") + String.Join("; ", values.Select(pair => pair.Key + "=" + pair.Value))
            : caption == null ? text : caption + ": " + text;
    }

    /// <summary>The caption the values share, such as <c>Marker</c>; empty when each key is a caption of its own.</summary>
    public string Group { get; }
    /// <summary>The named values in observed order; empty for a sentence.</summary>
    public IReadOnlyList<ObservedValue> Values { get; }
    /// <summary>The caption of a sentence, or null.</summary>
    public string? Caption { get; }
    /// <summary>The sentence, or null when the binding holds values.</summary>
    public string? Text { get; }
    /// <summary>The binding as one line of text.</summary>
    public string Line { get; }

    /// <summary>The field caption of one of <see cref="Values"/>.</summary>
    public string FieldCaption(ObservedValue value) => Group.Length == 0 ? value.Key : Group + " " + value.Key;

    /// <summary>Named values under <paramref name="group"/>.</summary>
    public static ObservedBinding Of(string group, params (string Key, string Value)[] values) =>
        Of(group, values.Select(value => (value.Key, value.Value, FieldKind.Plain)).ToArray());

    internal static ObservedBinding Of(string group, params (string Key, string Value, FieldKind Kind)[] values) =>
        new(group, Array.AsReadOnly(values.Select(value => new ObservedValue(value.Key, value.Value, value.Kind)).ToArray()), null, null);

    /// <summary>A sentence, shown under <paramref name="caption"/> when there is one.</summary>
    public static ObservedBinding Sentence(string text, string? caption = null) =>
        new("", Array.Empty<ObservedValue>(), caption, text);

    /// <inheritdoc/>
    public override string ToString() => Line;
}
