// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum EnteredKind
{
    Placement,
    TrackLocation,
    Segments,
    PadLength,
    TeleportName,
}

public enum EnteredEnd
{
    Enter,
    Leave,
    Escape,
}

public enum EnteredResult
{
    None,
    Unchanged,
    Restored,
    Applied,
    Refused,
}

public sealed class EnteredGroup(
    EnteredKind kind,
    string label,
    string[] texts,
    Func<SceneObservation?, string[]> own,
    Func<SceneObservation, bool> apply
)
{
    public EnteredKind Kind => kind;
    public string Label => label;
    public string[] Texts => texts;

    public string[] Own(SceneObservation? target) => own(target);

    public bool Apply(SceneObservation target) => apply(target);

    public bool Shows(IReadOnlyList<string> values) =>
        kind switch
        {
            EnteredKind.TrackLocation => EnteredEditValues.SameFields(texts, values, EnteredEditValues.BindingIds),
            EnteredKind.Segments => new HashSet<string>(
                ConstructionSegmentEditing.SegmentIds(texts[0]),
                StringComparer.Ordinal
            ).SetEquals(ConstructionSegmentEditing.SegmentIds(values[0])),
            EnteredKind.TeleportName => texts[0].Trim() == values[0].Trim(),
            _ => EnteredEditValues.SameFields(texts, values),
        };

    public bool Valid(int index) =>
        kind switch
        {
            EnteredKind.TrackLocation when index == 0 => !String.IsNullOrWhiteSpace(texts[0]),
            EnteredKind.TrackLocation when index == 1 => texts[1].Trim().ToLowerInvariant() is "a" or "b",
            EnteredKind.Segments => ConstructionSegmentEditing.SegmentIds(texts[0]).Count != 0,
            EnteredKind.TeleportName => true,
            _ => EnteredEditValues.TryParseNumber(texts[index], out var number)
                && !Double.IsNaN(number)
                && !Double.IsInfinity(number),
        };
}

public sealed class EnteredValues(IReadOnlyList<EnteredGroup> groups, Action<SceneObservation> refused)
{
    (EnteredGroup Group, int Index, SceneObservation Target, string Before)? typed;

    public IReadOnlyList<EnteredGroup> Groups => groups;
    public bool Typing => typed != null;

    public bool TypingIn(EnteredKind kind) => typed?.Group.Kind == kind;

    public bool TypingIn(EnteredGroup group, int index) =>
        typed is { } typing && ReferenceEquals(typing.Group, group) && typing.Index == index;

    public void Begin(EnteredGroup group, int index, SceneObservation? target)
    {
        if (target == null || TypingIn(group, index))
            return;
        End(EnteredEnd.Leave);
        typed = (group, index, target, group.Texts[index]);
    }

    public EnteredResult End(EnteredEnd end)
    {
        if (typed is not var (group, index, target, before))
            return EnteredResult.None;
        typed = null;
        var own = group.Own(target);
        if (end == EnteredEnd.Escape)
        {
            group.Texts[index] = own[index];
            return EnteredResult.Restored;
        }
        if (group.Shows(own))
        {
            own.CopyTo(group.Texts, 0);
            return EnteredResult.Unchanged;
        }
        if (end == EnteredEnd.Leave && group.Texts[index] == before)
            return EnteredResult.Unchanged;
        if (!group.Valid(index))
        {
            group.Texts[index] = own[index];
            return EnteredResult.Restored;
        }
        if (group.Apply(target))
            return EnteredResult.Applied;
        refused(target);
        return EnteredResult.Refused;
    }

    public void Select(SceneObservation? current, SceneObservation? next, Action select)
    {
        if (ReferenceEquals(current?.Handle, next?.Handle))
        {
            select();
            if (next != null && typed is { } typing)
                typed = (typing.Group, typing.Index, next, typing.Before);
            return;
        }
        End(EnteredEnd.Leave);
        select();
        Fill(next);
    }

    public void Fill(SceneObservation? target)
    {
        foreach (var group in groups)
        {
            var own = group.Own(target);
            for (var i = 0; i < own.Length; i++)
                if (!TypingIn(group, i))
                    group.Texts[i] = own[i];
        }
    }

    public void Drop() => typed = null;
}
