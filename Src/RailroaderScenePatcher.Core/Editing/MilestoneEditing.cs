// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class MilestoneEditing
{
    readonly PatchEngine engine;
    readonly Func<IReadOnlyList<NativeEntry>> ownNatives;
    readonly Func<string, string, string, JToken?, Outcome> change;

    internal MilestoneEditing(
        PatchEngine engine,
        Func<IReadOnlyList<NativeEntry>> ownNatives,
        Func<string, string, string, JToken?, Outcome> change
    )
    {
        this.engine = engine;
        this.ownNatives = ownNatives;
        this.change = change;
    }

    public string? LinkProblem(MilestoneLink link) => engine.LinkProblem(link);

    public string? ProblemOf(LinkedObject linked) =>
        linked.Native is { } native ? engine.NativeLinkProblem(native, linked.Link) : LinkProblem(linked.Link);

    public LinkableSegment? LinkableSegment(string id) =>
        engine.SceneTracks?.BuildOf(id) is { } build
            ? new LinkableSegment(id, build, engine.Milestones?.MilestoneOf(id))
            : null;

    public IReadOnlyList<LinkableSegment> SegmentsOf(string milestone) =>
        (engine.Milestones?.SegmentsOf(milestone) ?? Array.Empty<string>())
            .Select(LinkableSegment)
            .OfType<LinkableSegment>()
            .OrderBy(segment => segment.Kind == TrackKind.Track)
            .ThenBy(segment => segment.Id, StringComparer.Ordinal)
            .ToArray();

    public string? MilestoneIdOf(MilestoneLink link) =>
        link.Moment == LinkMoment.Completed ? link.Source : engine.Milestones?.MilestoneOf(link.Source)?.Id;

    public IReadOnlyList<(string Id, string Name)> ConstructionMilestones() =>
        Named(engine.Milestones?.ConstructionMilestones);

    public IReadOnlyList<(string Id, string Name)> DeliveryMilestones() => Named(engine.Milestones?.DeliveryMilestones);

    static (string Id, string Name)[] Named(IReadOnlyList<(string Id, string Title)>? milestones)
    {
        var listed = milestones ?? Array.Empty<(string, string)>();
        var titles = listed.ToLookup(milestone => milestone.Title, StringComparer.OrdinalIgnoreCase);
        return listed
            .Select(milestone =>
                (
                    milestone.Id,
                    titles[milestone.Title].Count() > 1 ? milestone.Title + " (" + milestone.Id + ")" : milestone.Title
                )
            )
            .ToArray();
    }

    public string NameOf(string id) => DeliveryMilestones().FirstOrDefault(milestone => milestone.Id == id).Name ?? id;

    IEnumerable<LinkedObject> NativeLinks()
    {
        var own = ownNatives().Where(native => native.Link != null).ToArray();
        foreach (var native in own)
            if (native.Link is { } link)
                yield return new LinkedObject(link, native.Name, null, null);
        foreach (var pair in engine.UnderlyingNativeLinks)
            if (!own.Any(native => native.Name == pair.Key))
                yield return new LinkedObject(pair.Value.Link, pair.Key, null, pair.Value.Supplier);
    }

    IEnumerable<LinkedObject> Links()
    {
        var own = engine.Edited?.Linked().ToArray() ?? Array.Empty<PatchEngine.Modification>();
        foreach (var linked in own)
            if (linked.State.Link is { } link)
                yield return new LinkedObject(link, null, linked.Identity, null);
        foreach (var linked in engine.UnderlyingLinks)
            if (
                linked.Modification.State.Link is { } link
                && !own.Any(item => TargetIdentity.SameObject(item.Identity, linked.Modification.Identity))
            )
                yield return new LinkedObject(link, null, linked.Modification.Identity, linked.Supplier);
        foreach (var native in NativeLinks())
            yield return native;
    }

    public IReadOnlyList<LinkedObject> LinkedTo(string milestone) =>
        Links().Where(linked => MilestoneIdOf(linked.Link) == milestone).ToArray();

    public IReadOnlyList<UnlockedObject> UnlockedBy(string deliveryMilestone)
    {
        if (engine.Milestones is not { } milestones || milestones.UnlockOf(deliveryMilestone) is not { } unlock)
            return Array.Empty<UnlockedObject>();
        var links = Links().ToArray();
        var marked = ownNatives().Where(native => native.Removed).Select(native => native.Name).ToArray();
        return unlock
            .Objects.Distinct(StringComparer.Ordinal)
            .Select(name =>
            {
                LinkedObject? replacement = links
                    .Where(linked =>
                        linked.Link.TakesPlaceOf(name, milestones)
                        && (linked.Native is not { } native || engine.NativeObjects?.HasLinkable(native) == true)
                    )
                    .Select(linked => (LinkedObject?)linked)
                    .FirstOrDefault();
                var own = marked.Contains(name, StringComparer.Ordinal);
                return new UnlockedObject(
                    name,
                    engine.NativeObjects?.HasObject(name) != false ? UnlockedState.InMap
                        : own || engine.RemovedByUnderlying(name) ? UnlockedState.Removed
                        : replacement != null ? UnlockedState.Replaced
                        : UnlockedState.Missing,
                    own,
                    replacement
                );
            })
            .ToArray();
    }

    public IReadOnlyList<(string Name, string Kind)> LinkableNatives() =>
        engine.NativeObjects?.Linkable ?? Array.Empty<(string, string)>();

    public string? SelectedNative => engine.NativeObjects?.Selected;

    public LinkedObject? NativeLinkOf(string name) =>
        NativeLinks().Where(linked => linked.Native == name).Select(linked => (LinkedObject?)linked).FirstOrDefault();

    public bool Marks(string name) => ownNatives().Any(native => native.Removed && native.Name == name);

    public Outcome SetNativeLink(string name, MilestoneLink link) =>
        change("Edit milestone link", name, MilestoneLink.Member, link.ToJson());

    public Outcome ClearNativeLink(string name) => change("Clear milestone link", name, MilestoneLink.Member, null);

    public Outcome MarkRemoved(string name) => change("Mark object as removed", name, NativeEntry.RemovedMember, true);

    public Outcome ClearRemoved(string name) => change("Clear removed mark", name, NativeEntry.RemovedMember, null);

    public IReadOnlyList<(string Name, InspectionProblem Problem)> Problems()
    {
        var found = new List<(string, InspectionProblem)>();
        var own = ownNatives();
        var unlocked =
            own.Any(native => native.Removed) && engine.Milestones is { } milestones
                ? new HashSet<string>(
                    milestones.DeliveryMilestones.SelectMany(milestone =>
                        milestones.UnlockOf(milestone.Id)?.Objects ?? Array.Empty<string>()
                    ),
                    StringComparer.Ordinal
                )
                : null;
        foreach (var native in own)
            if (native.Error is { } error)
                found.Add((native.Name, new InspectionProblem(error, InspectionProblemKind.Modification)));
            else if (native.Removed && unlocked?.Contains(native.Name) == false)
                found.Add(
                    (
                        native.Name,
                        new InspectionProblem(
                            "No delivery milestone unlocks Map Editor object "
                                + native.Name
                                + ", which this mod marks as removed. Clear the mark.",
                            InspectionProblemKind.RemovedMark
                        )
                    )
                );
        foreach (var linked in NativeLinks())
            if (linked.Native is { } name && ProblemOf(linked) is { } reason)
                found.Add(
                    (
                        name,
                        new InspectionProblem(
                            (
                                linked.Supplier is { } supplier
                                    ? "The milestone link from " + supplier.DisplayName
                                    : "This mod's milestone link"
                            )
                                + " has no effect on Map Editor object "
                                + name
                                + ": "
                                + reason,
                            InspectionProblemKind.MilestoneLink
                        )
                        {
                            Supplier = linked.Supplier,
                        }
                    )
                );
        return found;
    }
}
