// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime;

public interface IObjectVisibility
{
    void Hide(object target);
    void Show(object target);
    void Refresh();
}

internal sealed class MilestoneLinks
{
    internal readonly Dictionary<object, MilestoneLink> Objects;
    internal readonly Dictionary<string, MilestoneLink> Natives;
    internal readonly HashSet<string> Removed;

    internal MilestoneLinks(MilestoneLinks? from = null)
    {
        Objects = new(from?.Objects ?? new(), ByIdentity.Instance);
        Natives = new(from?.Natives ?? new(), StringComparer.Ordinal);
        Removed = new(from?.Removed ?? new(), StringComparer.Ordinal);
    }

    internal void Add(IEnumerable<SectionEntry> entries)
    {
        foreach (var native in entries.Where(entry => entry.Section == EntrySection.NativeObjects))
        {
            if (native.Link is { } link)
                Natives[native.Name] = link;
            if (native.Marked)
                Removed.Add(native.Name);
        }
    }
}

internal sealed class LinkedObjects
{
    sealed class Linked(MilestoneLink link, object? target)
    {
        internal readonly MilestoneLink Link = link;
        internal object? Target = target;
        internal bool Hidden,
            Failed;
    }

    readonly Dictionary<object, Linked> objects = new(ByIdentity.Instance);
    readonly Dictionary<string, Linked> natives = new(StringComparer.Ordinal);
    HashSet<string> removed = new(StringComparer.Ordinal);

    internal IObjectVisibility? Visibility { get; set; }

    internal void Follow(MilestoneLinks links)
    {
        Follow(objects, links.Objects, target => target);
        Follow(natives, links.Natives, _ => null);
        removed = links.Removed;
    }

    void Follow<TKey>(
        Dictionary<TKey, Linked> followed,
        Dictionary<TKey, MilestoneLink> links,
        Func<TKey, object?> targetOf
    )
        where TKey : class
    {
        foreach (var gone in followed.Where(pair => !links.ContainsKey(pair.Key)).ToArray())
        {
            if (gone.Value.Hidden)
                Show(gone.Value);
            followed.Remove(gone.Key);
        }
        foreach (var pair in links)
            if (!followed.TryGetValue(pair.Key, out var before))
                followed.Add(pair.Key, new Linked(pair.Value, targetOf(pair.Key)));
            else if (!MilestoneLink.Same(before.Link, pair.Value))
                followed[pair.Key] = new Linked(pair.Value, before.Target) { Hidden = before.Hidden };
    }

    internal bool AccountsFor(string missing, INativeObjectScene? nativeObjects, IMilestoneScene? milestones) =>
        removed.Contains(missing)
        || objects.Values.Any(linked => linked.Link.TakesPlaceOf(missing, milestones))
        || natives.Any(pair =>
            pair.Value.Link.TakesPlaceOf(missing, milestones) && nativeObjects?.HasLinkable(pair.Key) == true
        );

    internal void Update(ITrackPoseScene tracks, INativeObjectScene? nativeObjects, IMilestoneScene? milestones)
    {
        if (Visibility is not { } visibility)
            return;
        foreach (var linked in objects.Values)
            Update(visibility, linked, tracks, milestones);
        if (nativeObjects != null)
            foreach (var pair in natives)
                Update(visibility, pair.Value, tracks, milestones, () => nativeObjects.Find(pair.Key));
        visibility.Refresh();
    }

    void Update(
        IObjectVisibility visibility,
        Linked linked,
        ITrackPoseScene tracks,
        IMilestoneScene? milestones,
        Func<object?>? find = null
    )
    {
        if (linked.Failed)
            return;
        try
        {
            if (find != null)
                Retarget(linked, find());
            if (linked.Target is not { } target)
                return;
            var hidden = !linked.Link.In(tracks, milestones).Shows;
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
                "The patcher couldn't hide an object until "
                    + linked.Link.Describe()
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

    void Show(Linked linked)
    {
        linked.Hidden = false;
        if (linked.Target is not { } target)
            return;
        try
        {
            Visibility?.Show(target);
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't show a linked object again. " + PatcherLog.ReportToAuthor, e);
        }
    }
}
