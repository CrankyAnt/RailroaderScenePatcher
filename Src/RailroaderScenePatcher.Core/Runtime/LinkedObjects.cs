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
    sealed class Linked(MilestoneLink link)
    {
        internal readonly MilestoneLink Link = link;
        internal bool Hidden;
    }

    readonly Dictionary<object, Linked> objects = new(ByIdentity.Instance);
    readonly List<object> failed = new();

    internal void Link(object target, MilestoneLink link) => objects[target] = new Linked(link);

    internal void Update(ITrackPoseScene tracks)
    {
        foreach (var pair in objects)
        {
            var linked = pair.Value;
            try
            {
                var hidden = !linked.Link.Shows(tracks.BuildOf(linked.Link.Segment));
                if (hidden == linked.Hidden)
                    continue;
                if (hidden)
                    visibility.Hide(pair.Key);
                else
                    visibility.Show(pair.Key);
                linked.Hidden = hidden;
            }
            catch (Exception e)
            {
                failed.Add(pair.Key);
                PatcherLog.Warning(
                    "The patcher couldn't show an object only from when "
                        + linked.Link.Display
                        + ". The object stays visible. "
                        + PatcherLog.ReportToAuthor,
                    e
                );
            }
        }
        foreach (var target in failed)
        {
            objects.Remove(target);
            Show(target);
        }
        failed.Clear();
        visibility.Refresh();
    }

    internal void Release()
    {
        foreach (var pair in objects)
            if (pair.Value.Hidden)
                Show(pair.Key);
        objects.Clear();
    }

    void Show(object target)
    {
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
