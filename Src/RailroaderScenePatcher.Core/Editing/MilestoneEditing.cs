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
        link.Moment == LinkMoment.Completed ? link.Source : MilestoneIdOf(link.Source);

    public string? MilestoneIdOf(string segment) => engine.Milestones?.MilestoneOf(segment)?.Id;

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
        var ownNative = ownNatives().Where(native => native.Link != null).ToArray();
        foreach (var native in ownNative)
            if (native.Link is { } link)
                yield return new LinkedObject(link, native.Name, null, null);
        foreach (var pair in engine.UnderlyingNativeLinks)
            if (!ownNative.Any(native => native.Name == pair.Key))
                yield return new LinkedObject(pair.Value.Link, pair.Key, null, pair.Value.Supplier);
    }

    public NativeSelection? Selection => engine.NativeObjects?.Selection;

    public void SelectObject(string? native) => engine.NativeObjects?.SelectObject(native);

    public double[]? PositionOf(string native) => engine.NativeObjects?.PositionOf(native);

    public bool InMap(string native) => engine.NativeObjects?.HasObject(native) != false;

    public MilestoneObject Unlisted(string? native, TargetIdentity? target) =>
        new(native, target, native == null ? null : engine.NativeObjects?.KindOf(native));

    public IReadOnlyList<MilestoneGroup> Groups()
    {
        var links = Links().ToArray();
        var entries = ownNatives().ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        var constructions = ConstructionMilestones();
        var deliveries = DeliveryMilestones()
            .Select(milestone => (milestone.Id, milestone.Name, Unlocks: UnlocksOf(milestone.Id)))
            .ToArray();
        var unlocked = new HashSet<string>(
            deliveries.SelectMany(milestone => milestone.Unlocks),
            StringComparer.Ordinal
        );
        var linkedTo = links.ToLookup(linked => MilestoneIdOf(linked.Link));
        var groups = constructions
            .Select(milestone => Group(milestone.Id, milestone.Name, true, Array.Empty<string>()))
            .Concat(deliveries.Select(milestone => Group(milestone.Id, milestone.Name, false, milestone.Unlocks)))
            .ToList();
        var listed = new HashSet<string?>(groups.Select(group => group.Id));
        var others = links
            .Where(linked => !listed.Contains(MilestoneIdOf(linked.Link)))
            .Select(linked => Read(linked.Native, linked, null))
            .ToList();
        var shown = new HashSet<string?>(
            groups.SelectMany(group => group.Objects).Concat(others).Select(o => o.Native)
        );
        others.AddRange(
            entries
                .Values.Where(entry => (entry.Removed || entry.Error != null) && !shown.Contains(entry.Name))
                .Select(entry => Read(entry.Name, null, null))
        );
        if (others.Count != 0)
            groups.Add(new MilestoneGroup(null, "No milestone", false, others));
        return groups;

        MilestoneGroup Group(string id, string name, bool constructs, IReadOnlyList<string> unlocks) =>
            new(
                id,
                name,
                constructs,
                unlocks
                    .Select(native => Read(native, LinkOf(native), (id, name)))
                    .Concat(
                        linkedTo[id]
                            .Where(linked => linked.Native == null || !unlocks.Contains(linked.Native))
                            .Select(linked => Read(linked.Native, linked, null))
                    )
                    .ToArray()
            );

        LinkedObject? LinkOf(string native) =>
            links.Where(linked => linked.Native == native).Select(linked => (LinkedObject?)linked).FirstOrDefault();

        MilestoneObject Read(string? native, LinkedObject? link, (string Id, string Name)? unlockedBy)
        {
            var entry = native != null && entries.TryGetValue(native, out var known) ? known : null;
            UnlockedState? state = entry?.Removed == true ? UnlockedState.Removed : null;
            LinkedObject? replacement = null;
            var problems = new List<InspectionProblem>();
            if (unlockedBy is { } milestone && native != null)
            {
                (state, replacement) = StateOf(native, entry, links);
                if (state == UnlockedState.Missing)
                    problems.Add(MissingFrom(milestone.Name));
            }
            if (entry != null)
                problems.AddRange(ProblemsOf(entry, unlocked));
            if (link is { } linked && FaultOf(linked) is { } fault)
                problems.Add(fault);
            return new MilestoneObject(
                native,
                link?.Target,
                native == null ? null : engine.NativeObjects?.KindOf(native)
            )
            {
                Link = link,
                LinkedHere = link is { } own && (unlockedBy == null || MilestoneIdOf(own.Link) == unlockedBy.Value.Id),
                State = state,
                Replacement = replacement,
                Marked = entry?.Removed == true,
                Unreadable = entry?.Error != null,
                Disabled = native != null && engine.NativeObjects?.IsDisabled(native) == true,
                Problems = problems,
            };
        }
    }

    public IEnumerable<InspectionProblem> Problems()
    {
        var links = Links().ToArray();
        var entries = ownNatives();
        var unlocked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, name) in DeliveryMilestones())
        foreach (var native in UnlocksOf(id))
        {
            unlocked.Add(native);
            if (
                StateOf(native, entries.FirstOrDefault(entry => entry.Name == native), links).State
                == UnlockedState.Missing
            )
                yield return MissingFrom(name);
        }
        foreach (var problem in entries.SelectMany(entry => ProblemsOf(entry, unlocked)))
            yield return problem;
        foreach (var linked in links)
            if (FaultOf(linked) is { } fault)
                yield return fault;
    }

    string[] UnlocksOf(string deliveryMilestone) =>
        (engine.Milestones?.UnlockOf(deliveryMilestone)?.Objects ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    (UnlockedState State, LinkedObject? Replacement) StateOf(
        string native,
        NativeEntry? entry,
        IEnumerable<LinkedObject> links
    )
    {
        if (InMap(native))
            return (UnlockedState.InMap, null);
        if (entry?.Removed == true || engine.RemovedByUnderlying(native))
            return (UnlockedState.Removed, null);
        var replacement = links
            .Where(linked =>
                linked.Link.TakesPlaceOf(native, engine.Milestones)
                && (linked.Native is not { } name || engine.NativeObjects?.HasLinkable(name) == true)
            )
            .Select(linked => (LinkedObject?)linked)
            .FirstOrDefault();
        return (replacement != null ? UnlockedState.Replaced : UnlockedState.Missing, replacement);
    }

    static InspectionProblem MissingFrom(string deliveryMilestone) =>
        new(
            "Delivery milestone "
                + deliveryMilestone
                + " unlocks this object, but it's missing from the map. Set a replacement or mark it as removed.",
            InspectionProblemKind.MissingObject
        );

    static IEnumerable<InspectionProblem> ProblemsOf(NativeEntry entry, HashSet<string> unlocked)
    {
        if (entry.Error is { } error)
            yield return new InspectionProblem(error, InspectionProblemKind.Modification);
        if (entry.Removed && !unlocked.Contains(entry.Name))
            yield return new InspectionProblem(
                "This mod marks this object as removed, but no delivery milestone unlocks it. Clear the mark.",
                InspectionProblemKind.RemovedMark
            );
    }

    InspectionProblem? FaultOf(LinkedObject linked) =>
        ProblemOf(linked) is { } reason
            ? new InspectionProblem(
                (
                    linked.Supplier is { } supplier
                        ? "The milestone link from " + supplier.DisplayName
                        : "This mod's milestone link"
                )
                    + " has no effect, so the object always shows: "
                    + reason,
                InspectionProblemKind.MilestoneLink
            )
            {
                Supplier = linked.Supplier,
            }
            : null;

    public Outcome SetNativeLink(string name, MilestoneLink link) =>
        change("Edit milestone link", name, MilestoneLink.Member, link.ToJson());

    public Outcome ClearNativeLink(string name) => change("Clear milestone link", name, MilestoneLink.Member, null);

    public Outcome MarkRemoved(string name) => change("Mark object as removed", name, NativeEntry.RemovedMember, true);

    public Outcome ClearRemoved(string name) => change("Clear removed mark", name, NativeEntry.RemovedMember, null);
}
