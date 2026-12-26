// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public interface IObjectVisibility
{
    void Hide(object target);
    void Show(object target);
    void Refresh();
}

internal sealed class LinkedObjects(IObjectVisibility visibility)
{
    sealed class Linked(MilestoneLink link, object? target = null)
    {
        internal readonly MilestoneLink Link = link;
        internal object? Target = target;
        internal bool Hidden,
            Failed;
    }

    readonly Dictionary<object, Linked> objects = new(ByIdentity.Instance);
    readonly Dictionary<string, Linked> natives = new(StringComparer.Ordinal);

    internal void Link(object target, MilestoneLink link) => objects[target] = new Linked(link, target);

    internal void LinkNative(string name, MilestoneLink link) => natives[name] = new Linked(link);

    internal void Update(ITrackPoseScene tracks, INativeObjectScene? nativeObjects)
    {
        foreach (var linked in objects.Values)
            Update(linked, tracks);
        if (nativeObjects != null)
            foreach (var pair in natives)
                Update(pair.Value, tracks, () => nativeObjects.Find(pair.Key));
        visibility.Refresh();
    }

    void Update(Linked linked, ITrackPoseScene tracks, Func<object?>? find = null)
    {
        if (linked.Failed)
            return;
        try
        {
            if (find != null)
                Retarget(linked, find());
            if (linked.Target is not { } target)
                return;
            var hidden = !linked.Link.Shows(tracks.BuildOf(linked.Link.Segment));
            if (hidden == linked.Hidden)
                return;
            if (hidden)
                visibility.Hide(target);
            else
                visibility.Show(target);
            linked.Hidden = hidden;
        }
        catch (Exception e)
        {
            linked.Failed = true;
            PatcherLog.Warning(
                "The patcher couldn't show an object only from when "
                    + linked.Link.Display
                    + ". The object stays visible. "
                    + PatcherLog.ReportToAuthor,
                e
            );
            Show(linked);
        }
    }

    void Retarget(Linked linked, object? target)
    {
        if (ReferenceEquals(target, linked.Target))
            return;
        if (linked.Hidden)
            Show(linked);
        linked.Target = target;
    }

    internal void Release()
    {
        foreach (var linked in objects.Values)
            if (linked.Hidden)
                Show(linked);
        foreach (var linked in natives.Values)
            if (linked.Hidden)
                Show(linked);
        objects.Clear();
        natives.Clear();
    }

    void Show(Linked linked)
    {
        linked.Hidden = false;
        if (linked.Target is not { } target)
            return;
        try
        {
            visibility.Show(target);
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't show a linked object again. " + PatcherLog.ReportToAuthor, e);
        }
    }
}
