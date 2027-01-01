// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

[Flags]
internal enum SelectionKeys
{
    None = 0,
    Add = 1 << 0,
    Remove = 1 << 1,
    SelectInWorld = 1 << 2,
}

internal enum SelectionClick
{
    Select,
    Add,
    Remove,
    Ignore,
}

internal sealed class ObjectSelection
{
    internal static readonly ObjectSelection None = new(Array.Empty<SceneObservation>(), null, null);

    ObjectSelection(IReadOnlyList<SceneObservation> objects, SceneObservation? anchor, object? subject)
    {
        Objects = objects;
        Anchor = anchor;
        Subject = subject;
    }

    internal IReadOnlyList<SceneObservation> Objects { get; }
    internal object? Subject { get; }
    internal bool Any => Objects.Count != 0;
    internal bool Several => Objects.Count > 1;
    internal SceneObservation? Single => Objects.Count == 1 ? Objects[0] : null;
    internal SceneObservation? Anchor { get; }

    internal static ObjectSelection Of(SceneObservation? entry) =>
        entry == null ? None : new(new[] { entry }, entry, entry.Handle);

    static ObjectSelection Of(IReadOnlyList<SceneObservation> objects, SceneObservation anchor) =>
        objects.Count > 1 ? new(objects, anchor, new object())
        : objects.Count == 1 ? Of(objects[0])
        : None;

    internal bool Contains(SceneObservation entry) => Objects.Any(entry.IsSameObject);

    internal bool IsSame(ObjectSelection other) =>
        ReferenceEquals(this, other)
        || Objects.Count == other.Objects.Count
            && Objects.Zip(other.Objects, (own, others) => ReferenceEquals(own, others)).All(same => same);

    internal ObjectSelection With(SceneObservation entry) =>
        Contains(entry) ? this : Of(Objects.Append(entry).ToArray(), entry);

    internal ObjectSelection Without(SceneObservation entry)
    {
        var left = Objects.Where(kept => !kept.IsSameObject(entry)).ToArray();
        return left.Length == Objects.Count ? this : Of(left, left.Length == 0 ? entry : left[left.Length - 1]);
    }

    internal ObjectSelection Toggled(SceneObservation entry) => Contains(entry) ? Without(entry) : With(entry);

    internal ObjectSelection Through(SceneObservation entry, IReadOnlyList<SceneObservation> listed)
    {
        var from = Anchor == null ? -1 : IndexOf(listed, Anchor);
        var to = IndexOf(listed, entry);
        if (from < 0 || to < 0)
            return Of(entry);
        var first = Math.Min(from, to);
        return Of(listed.Skip(first).Take(Math.Max(from, to) - first + 1).ToArray(), listed[from]);
    }

    static int IndexOf(IReadOnlyList<SceneObservation> listed, SceneObservation entry)
    {
        for (var i = 0; i < listed.Count; i++)
            if (listed[i].IsSameObject(entry))
                return i;
        return -1;
    }

    internal ObjectSelection Updated(Func<SceneObservation, SceneObservation?> now)
    {
        var anchor = Anchor;
        var objects = new List<SceneObservation>();
        foreach (var entry in Objects)
        {
            if (now(entry) is not { } updated)
                continue;
            objects.Add(updated);
            if (ReferenceEquals(entry, Anchor))
                anchor = updated;
        }
        return objects.Count == 0 || anchor == null ? None
            : objects.Count == Objects.Count ? new(objects, anchor, Subject)
            : Of(objects, objects.Any(anchor.IsSameObject) ? anchor : objects[objects.Count - 1]);
    }

    internal static SelectionClick ClickWith(SelectionKeys keys, bool selected) =>
        keys.HasFlag(SelectionKeys.Add) ? SelectionClick.Add
        : !keys.HasFlag(SelectionKeys.Remove) ? SelectionClick.Select
        : selected ? SelectionClick.Remove
        : keys.HasFlag(SelectionKeys.SelectInWorld) ? SelectionClick.Select
        : SelectionClick.Ignore;
}
