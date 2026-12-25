// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene;

public readonly struct ObservedValue
{
    internal ObservedValue(string key, string value, FieldKind kind)
    {
        Key = key;
        Value = value;
        Kind = kind;
    }

    public string Key { get; }
    public string Value { get; }
    public FieldKind Kind { get; }
}

public sealed class ObservedBinding
{
    public const string MarkerNoteCaption = "Marker binding note";

    ObservedBinding(string group, IReadOnlyList<ObservedValue> values, string? caption, string? text)
    {
        Group = group;
        Values = values;
        Caption = caption;
        Text = text;
        Line =
            text == null
                ? (group.Length == 0 ? "" : group + " ")
                    + String.Join("; ", values.Select(pair => pair.Key + "=" + pair.Value))
            : caption == null ? text
            : caption + ": " + text;
    }

    public string Group { get; }
    public IReadOnlyList<ObservedValue> Values { get; }
    public string? Caption { get; }
    public string? Text { get; }
    public string Line { get; }

    public string FieldCaption(ObservedValue value) => Group.Length == 0 ? value.Key : Group + " " + value.Key;

    public static ObservedBinding Of(string group, params (string Key, string Value)[] values) =>
        Of(group, values.Select(value => (value.Key, value.Value, FieldKind.Plain)).ToArray());

    internal static ObservedBinding Of(string group, params (string Key, string Value, FieldKind Kind)[] values) =>
        new(
            group,
            Array.AsReadOnly(values.Select(value => new ObservedValue(value.Key, value.Value, value.Kind)).ToArray()),
            null,
            null
        );

    public static ObservedBinding Sentence(string text, string? caption = null) =>
        new("", Array.Empty<ObservedValue>(), caption, text);

    internal static bool Same(ObservedBinding a, ObservedBinding b) =>
        a.Group == b.Group
        && a.Caption == b.Caption
        && a.Text == b.Text
        && a.Values.Select(value => (value.Key, value.Value))
            .SequenceEqual(b.Values.Select(value => (value.Key, value.Value)));

    public override string ToString() => Line;
}
