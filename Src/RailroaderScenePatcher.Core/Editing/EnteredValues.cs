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
    Waiting,
    Applied,
    Refused,
}

public sealed class EnteredGroup(
    EnteredKind kind,
    string label,
    string[] texts,
    Func<SceneObservation?, string[]> own,
    Func<SceneObservation, string[], bool> apply
)
{
    public EnteredKind Kind => kind;
    public string Label => label;
    public string[] Texts => texts;

    public string[] Own(SceneObservation? target) => own(target);

    public bool Apply(SceneObservation target, string[] entered) => apply(target, entered);

    public bool Shows(IReadOnlyList<string> entered, IReadOnlyList<string> values) =>
        kind switch
        {
            EnteredKind.TrackLocation => EnteredEditValues.SameFields(entered, values, EnteredEditValues.BindingIds),
            EnteredKind.Segments => new HashSet<string>(
                ConstructionSegmentEditing.SegmentIds(entered[0]),
                StringComparer.Ordinal
            ).SetEquals(ConstructionSegmentEditing.SegmentIds(values[0])),
            EnteredKind.TeleportName => entered[0].Trim() == values[0].Trim(),
            _ => EnteredEditValues.SameFields(entered, values),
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

public sealed class EnteredValues(
    IReadOnlyList<EnteredGroup> groups,
    Func<SceneObservation?> selected,
    Func<bool> busy,
    Func<SceneObservation, SceneObservation> current,
    Action<SceneObservation> refused
)
{
    sealed class WaitingValue(EnteredGroup group, SceneObservation target, string?[] entered)
    {
        internal EnteredGroup Group => group;
        internal SceneObservation Target => target;
        internal string?[] Entered => entered;
        internal List<Action> Next { get; } = new();

        internal bool IsFor(EnteredGroup other, SceneObservation? row) =>
            ReferenceEquals(group, other) && ReferenceEquals(target.Handle, row?.Handle);
    }

    readonly List<WaitingValue> waiting = new();
    (EnteredGroup Group, int Index, SceneObservation Target, string Before)? typed;
    bool releasing;

    public IReadOnlyList<EnteredGroup> Groups => groups;
    public bool Typing => typed != null;

    public bool TypingIn(EnteredKind kind) => typed?.Group.Kind == kind;

    public bool TypingIn(EnteredGroup group, int index) =>
        typed is { } typing && ReferenceEquals(typing.Group, group) && typing.Index == index;

    public void Begin(EnteredGroup group, int index)
    {
        if (selected() is not { } target || TypingIn(group, index))
            return;
        End(EnteredEnd.Leave);
        typed = (group, index, target, group.Texts[index]);
    }

    public EnteredResult End(EnteredEnd end)
    {
        if (typed is not var (group, index, target, before))
            return EnteredResult.None;
        typed = null;
        var texts = group.Texts;
        var old = WithWaiting(group, target);
        if (end == EnteredEnd.Escape)
        {
            texts[index] = old[index];
            return EnteredResult.Restored;
        }
        if (group.Shows(texts, old))
        {
            old.CopyTo(texts, 0);
            return EnteredResult.Unchanged;
        }
        if (end == EnteredEnd.Leave && texts[index] == before)
            return EnteredResult.Unchanged;
        if (!group.Valid(index))
        {
            texts[index] = old[index];
            return EnteredResult.Restored;
        }
        waiting.Add(
            new WaitingValue(
                group,
                target,
                texts.Select((text, i) => i == index || text != old[i] ? text : null).ToArray()
            )
        );
        var result = Release();
        return waiting.Count == 0 ? result : EnteredResult.Waiting;
    }

    public EnteredResult Land() => releasing ? EnteredResult.None : End(EnteredEnd.Leave);

    public bool LandBefore(Action next)
    {
        if (releasing)
            return true;
        End(EnteredEnd.Leave);
        if (waiting.Count == 0)
            return true;
        waiting[waiting.Count - 1].Next.Add(next);
        return false;
    }

    public EnteredResult Release()
    {
        var result = EnteredResult.None;
        if (releasing)
            return result;
        releasing = true;
        try
        {
            while (waiting.Count != 0 && !busy())
            {
                var value = waiting[0];
                waiting.RemoveAt(0);
                result = Apply(value);
                foreach (var next in value.Next)
                    next();
            }
        }
        finally
        {
            releasing = false;
        }
        return result;
    }

    EnteredResult Apply(WaitingValue value)
    {
        var group = value.Group;
        var target = current(value.Target);
        var before = WithWaiting(group, selected());
        var drafts = group.Texts.Select((text, i) => text != before[i] ? text : null).ToArray();
        var own = group.Own(target);
        var entered = own.Select((text, i) => value.Entered[i] ?? text).ToArray();
        var result =
            group.Shows(entered, own) ? EnteredResult.Unchanged
            : group.Apply(target, entered) ? EnteredResult.Applied
            : EnteredResult.Refused;
        if (result == EnteredResult.Refused)
        {
            foreach (var later in waiting.Where(later => later.IsFor(group, target)))
                for (var i = 0; i < entered.Length; i++)
                    later.Entered[i] ??= value.Entered[i];
            refused(target);
        }
        var shown = selected();
        var ofTarget = ReferenceEquals(shown?.Handle, target.Handle);
        var now = WithWaiting(group, shown);
        for (var i = 0; i < now.Length; i++)
            if (!TypingIn(group, i))
                group.Texts[i] =
                    !ofTarget ? drafts[i] ?? now[i]
                    : result == EnteredResult.Refused ? LastWaiting(group, shown, i) ?? entered[i]
                    : now[i];
        return result;
    }

    string? LastWaiting(EnteredGroup group, SceneObservation? target, int index) =>
        waiting.LastOrDefault(value => value.IsFor(group, target) && value.Entered[index] != null)?.Entered[index];

    string[] WithWaiting(EnteredGroup group, SceneObservation? target) =>
        group.Own(target).Select((own, i) => LastWaiting(group, target, i) ?? own).ToArray();

    public void Select(SceneObservation? next, Action select)
    {
        if (ReferenceEquals(selected()?.Handle, next?.Handle))
        {
            select();
            if (next != null && typed is { } typing)
                typed = (typing.Group, typing.Index, next, typing.Before);
            return;
        }
        End(EnteredEnd.Leave);
        select();
        Fill();
    }

    public void Fill()
    {
        var target = selected();
        foreach (var group in groups)
        {
            var values = WithWaiting(group, target);
            for (var i = 0; i < values.Length; i++)
                if (!TypingIn(group, i))
                    group.Texts[i] = values[i];
        }
    }

    public void Drop()
    {
        typed = null;
        waiting.Clear();
    }
}
