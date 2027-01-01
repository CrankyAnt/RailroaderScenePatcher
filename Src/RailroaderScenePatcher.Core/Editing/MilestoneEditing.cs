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

public enum MilestoneMark
{
    Removed,
    Completed,
}

public sealed class MilestoneEditing
{
    readonly PatchEngine engine;
    readonly Func<IReadOnlyList<SectionEntry>> ownEntries;
    readonly Func<string, EntrySection, string, string, JToken?, Outcome> change;
    readonly Func<string, string, bool, Func<ObjectVariants, ObjectVariants>, Outcome> changeLinks;
    readonly Func<string, IReadOnlyList<string>, Func<string, Outcome>, Outcome> changeTogether;

    internal MilestoneEditing(
        PatchEngine engine,
        Func<IReadOnlyList<SectionEntry>> ownEntries,
        Func<string, EntrySection, string, string, JToken?, Outcome> change,
        Func<string, string, bool, Func<ObjectVariants, ObjectVariants>, Outcome> changeLinks,
        Func<string, IReadOnlyList<string>, Func<string, Outcome>, Outcome> changeTogether
    )
    {
        this.engine = engine;
        this.ownEntries = ownEntries;
        this.change = change;
        this.changeLinks = changeLinks;
        this.changeTogether = changeTogether;
    }

    internal ModFeatureCatalogue Catalogue { get; set; } = ModFeatureCatalogue.Unreadable;

    public bool HasOwnLinksOrMarks => ownEntries().Count != 0;

    public string? LinkProblem(MilestoneLink link) => engine.LinkProblem(link);

    public string? ProblemOf(LinkedObject linked) =>
        linked.Native is { } native ? engine.NativeLinkProblem(native, linked.Link) : LinkProblem(linked.Link);

    public LinkableSegment? LinkableSegment(string id) =>
        engine.SceneTracks?.BuildOf(id) is { } build
            ? new LinkableSegment(id, build, engine.Milestones?.MilestoneOf(id))
            : null;

    public IReadOnlyList<LinkableSegment> SegmentsOf(string? milestone) =>
        ((milestone == null ? null : engine.Milestones?.SegmentsOf(milestone)) ?? Array.Empty<string>())
            .Select(LinkableSegment)
            .OfType<LinkableSegment>()
            .Where(segment => segment.Moments.Count != 0)
            .OrderBy(segment => segment.Kind == TrackKind.Track)
            .ThenBy(segment => segment.Id, StringComparer.Ordinal)
            .ToArray();

    public string? MilestoneIdOf(string segment) =>
        engine.Milestones?.MilestoneOf(segment)?.Id ?? engine.Milestones?.ActivationOf(segment);

    public static IReadOnlyList<MomentKind> MomentsOf(MilestoneKind kind, IReadOnlyList<LinkableSegment> segments) =>
        !kind.HasStart() ? new[] { MomentKind.Completed }
        : segments.Count == 0 ? new[] { MomentKind.Started, MomentKind.Completed }
        : new[] { MomentKind.Started, MomentKind.BuildPhase, MomentKind.Completed };

    public string? RefusalOf(MilestoneLink link) => engine.RefusalOf(link)?.Error;

    public string? ReplacedBy(MilestoneLink link) =>
        link.Replaces is { } native && link.TakesPlaceOf(native, engine.Milestones) ? native : null;

    public IReadOnlyList<(string Id, string Name, MilestoneKind Kind)> Listed() =>
        new[] { MilestoneKind.Construction, MilestoneKind.Activation, MilestoneKind.Delivery }
            .SelectMany(kind => MilestonesOf(kind).Select(milestone => (milestone.Id, milestone.Name, kind)))
            .ToArray();

    (string Id, string Name)[] MilestonesOf(MilestoneKind kind)
    {
        var listed = engine.Milestones?.MilestonesOf(kind) ?? Array.Empty<(string, string)>();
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

    public string NameOf(string id) => Listed().FirstOrDefault(milestone => milestone.Id == id).Name ?? id;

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
        var ownNative = ownEntries().Where(entry => entry.Link != null).ToArray();
        foreach (var native in ownNative)
            if (native.Link is { } link)
                yield return new LinkedObject(link, native.Name, null, null);
        foreach (var pair in engine.UnderlyingNativeLinks)
            if (!ownNative.Any(native => native.Name == pair.Key))
                yield return new LinkedObject(pair.Value.Link, pair.Key, null, pair.Value.Supplier);
    }

    public MilestoneOrder? ReadOrder() =>
        engine.Milestones is { } milestones ? new MilestoneOrder(milestones.ReadOrder()) : null;

    public NativeSelection? Selection => engine.NativeObjects?.Selection;

    public void SelectObject(string? native) => engine.NativeObjects?.SelectObject(native);

    public double[]? PositionOf(string native) => engine.NativeObjects?.PositionOf(native);

    public double[]? CentralPlaceOf(string milestone)
    {
        var places = (engine.Milestones?.PlacesOf(milestone) ?? Array.Empty<double[]>())
            .Concat(UnlocksOf(milestone).Select(PositionOf).OfType<double[]>())
            .ToArray();
        if (places.Length == 0)
            return null;
        var mean = Enumerable.Range(0, 3).Select(axis => places.Average(place => place[axis])).ToArray();
        return places.OrderBy(place => place.Zip(mean, (at, middle) => (at - middle) * (at - middle)).Sum()).First();
    }

    public bool InMap(string native) => engine.NativeObjects?.HasObject(native) != false;

    public MilestoneObject Unlisted(string? native, TargetIdentity? target) =>
        new(native, target, native == null ? null : engine.NativeObjects?.KindOf(native));

    public IReadOnlyList<MilestoneGroup> Groups()
    {
        var links = Links().ToArray();
        var entries = ownEntries().ToDictionary(entry => entry.Key, StringComparer.Ordinal);
        var milestones = Milestones();
        var markable = Markable(milestones);
        var linkedTo = links
            .SelectMany(linked => linked.Link.Milestones.Select(milestone => (milestone, linked)))
            .ToLookup(pair => pair.milestone, pair => pair.linked);
        var groups = milestones
            .Select(milestone => Group(milestone.Id, milestone.Name, milestone.Kind, milestone.Unlocks))
            .ToList();
        var listed = new HashSet<string?>(groups.Select(group => group.Id));
        var others = links
            .Where(linked => !linked.Link.Milestones.Any(listed.Contains))
            .Select(linked => Read(linked.Native, linked, null))
            .ToList();
        var shown = new HashSet<string?>(
            groups.SelectMany(group => group.Objects).Concat(others).Select(o => o.Native)
        );
        others.AddRange(
            entries
                .Values.Where(entry =>
                    entry.Section == EntrySection.NativeObjects
                    && (entry.Marked || entry.Links.NamesModFeatures || entry.Error != null)
                    && !shown.Contains(entry.Name)
                )
                .Select(entry => Read(entry.Name, null, null))
        );
        groups.AddRange(
            entries
                .Values.Where(entry => entry.Section == EntrySection.Milestones && !listed.Contains(entry.Name))
                .Select(entry => Group(entry.Name, entry.Name, null, Array.Empty<string>()))
        );
        if (others.Count != 0)
            groups.Add(new MilestoneGroup(null, "No milestone", null, others));
        return groups;

        MilestoneGroup Group(string id, string name, MilestoneKind? kind, IReadOnlyList<string> unlocks)
        {
            entries.TryGetValue(EntrySection.Milestones.Key(id), out var entry);
            return new(
                id,
                name,
                kind,
                unlocks
                    .Select(native => Read(native, LinkOf(native), (id, name)))
                    .Concat(
                        linkedTo[id]
                            .Where(linked => linked.Native == null || !unlocks.Contains(linked.Native))
                            .Select(linked => Read(linked.Native, linked, null))
                    )
                    .ToArray()
            )
            {
                Marked = entry?.Marked == true,
                MarkModFeatures = entry?.MarkModFeatures ?? Array.Empty<ModFeature>(),
                MarkedByAnotherMod = engine.MarkedByUnderlying(EntrySection.Milestones, id),
                Unreadable = entry?.Error != null,
                Problems = entry == null ? Array.Empty<InspectionProblem>() : ProblemsOf(entry, markable).ToArray(),
            };
        }

        LinkedObject? LinkOf(string native) =>
            links.Where(linked => linked.Native == native).Select(linked => (LinkedObject?)linked).FirstOrDefault();

        MilestoneObject Read(string? native, LinkedObject? link, (string Id, string Name)? unlockedBy)
        {
            var entry =
                native != null && entries.TryGetValue(EntrySection.NativeObjects.Key(native), out var known)
                    ? known
                    : null;
            UnlockedState? state = entry?.Marked == true ? UnlockedState.Removed : null;
            LinkedObject? replacement = null;
            var problems = new List<InspectionProblem>();
            if (unlockedBy is { } milestone && native != null)
            {
                (state, replacement) = StateOf(native, entry, links);
                if (state == UnlockedState.Missing)
                    problems.Add(MissingFrom(milestone.Name));
            }
            if (entry != null)
                problems.AddRange(ProblemsOf(entry, markable));
            if (link is { } linked && FaultOf(linked) is { } fault)
                problems.Add(fault);
            return new MilestoneObject(
                native,
                link?.Target,
                native == null ? null : engine.NativeObjects?.KindOf(native)
            )
            {
                Link = link,
                LinkedHere =
                    link is { } own && (unlockedBy == null || own.Link.Milestones.Contains(unlockedBy.Value.Id)),
                State = state,
                Replacement = replacement,
                Marked = entry?.Marked == true,
                MarkModFeatures = entry?.MarkModFeatures ?? Array.Empty<ModFeature>(),
                LinkModFeatures = entry?.Links.ModFeatures ?? ObjectModFeatures.None,
                Unreadable = entry?.Error != null,
                Disabled = native != null && engine.NativeObjects?.IsDisabled(native) == true,
                Problems = problems,
            };
        }
    }

    public IEnumerable<InspectionProblem> Problems()
    {
        var links = Links().ToArray();
        var entries = ownEntries();
        var milestones = Milestones();
        foreach (var milestone in milestones)
        foreach (var native in milestone.Unlocks)
        {
            var key = EntrySection.NativeObjects.Key(native);
            if (
                StateOf(native, entries.FirstOrDefault(entry => entry.Key == key), links).State == UnlockedState.Missing
            )
                yield return MissingFrom(milestone.Name);
        }
        var markable = Markable(milestones);
        foreach (var problem in entries.SelectMany(entry => ProblemsOf(entry, markable)))
            yield return problem;
        foreach (var linked in links)
            if (FaultOf(linked) is { } fault)
                yield return fault;
    }

    (string Id, string Name, MilestoneKind Kind, string[] Unlocks)[] Milestones() =>
        Listed()
            .Select(milestone =>
                (
                    milestone.Id,
                    milestone.Name,
                    milestone.Kind,
                    milestone.Kind == MilestoneKind.Delivery ? UnlocksOf(milestone.Id) : Array.Empty<string>()
                )
            )
            .ToArray();

    static HashSet<string> Markable(
        IReadOnlyList<(string Id, string Name, MilestoneKind Kind, string[] Unlocks)> milestones
    ) =>
        new(
            milestones.SelectMany(milestone =>
                milestone
                    .Unlocks.Select(EntrySection.NativeObjects.Key)
                    .Append(EntrySection.Milestones.Key(milestone.Id))
            ),
            StringComparer.Ordinal
        );

    string[] UnlocksOf(string deliveryMilestone) =>
        (engine.Milestones?.UnlocksOf(deliveryMilestone) ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    (UnlockedState State, LinkedObject? Replacement) StateOf(
        string native,
        SectionEntry? entry,
        IEnumerable<LinkedObject> links
    )
    {
        if (InMap(native))
            return (UnlockedState.InMap, null);
        if (entry?.Marked == true || engine.MarkedByUnderlying(EntrySection.NativeObjects, native))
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

    IEnumerable<InspectionProblem> ProblemsOf(SectionEntry entry, HashSet<string> markable)
    {
        if (entry.Error is { } error)
            yield return new InspectionProblem(error, InspectionProblemKind.Modification);
        if (entry.Marked && !markable.Contains(entry.Key))
            yield return new InspectionProblem(
                entry.Section == EntrySection.Milestones
                    ? "This mod marks this milestone as completed, but it isn't on this map. Clear the mark."
                    : "This mod marks this object as removed, but no delivery milestone unlocks it. Clear the mark.",
                InspectionProblemKind.Mark
            );
        foreach (
            var problem in ModFeatureProblems
                .MissingFrom(
                    entry.Section == EntrySection.Milestones
                        ? "This milestone's completed mark"
                        : "This object's removed mark",
                    Catalogue.MissingFrom(entry.MarkModFeatures)
                )
                .Concat(
                    ModFeatureProblems.MissingFrom("This object", Catalogue.MissingFrom(entry.Links.ModFeatures.All))
                )
        )
            yield return problem;
        if (entry.Links.Clashes(Catalogue) is { Count: > 0 } clashes)
            yield return new InspectionProblem(
                LinksDisagree(Catalogue.NameOf(clashes[0].First), Catalogue.NameOf(clashes[0].Last)),
                InspectionProblemKind.ModFeatures
            );
    }

    static string LinksDisagree(string first, string last) =>
        $"{first} and {last} can be on together, but this object has different milestone links for them. While both are on, the milestone link tied to {last} applies, because it comes last in the list of mod features.";

    InspectionProblem? FaultOf(LinkedObject linked) =>
        ProblemOf(linked) is { } reason
            ? new InspectionProblem(
                (
                    linked.Supplier is { } supplier
                        ? "The milestone link from " + supplier.DisplayName
                        : "This mod's milestone link"
                )
                    + (
                        linked.Native is { } native && engine.NativeObjects?.HasLinkable(native) == false
                            ? " has no effect: "
                            : " has no effect, so the object always shows: "
                    )
                    + reason,
                InspectionProblemKind.MilestoneLink
            )
            {
                Supplier = linked.Supplier,
            }
            : null;

    public Outcome SetNativeLink(string name, MilestoneLink link) =>
        engine.RefusalOf(link)
        ?? changeLinks(PatchEditingSession.LinkStep(link), name, false, links => LinkVariants.Edited(links, link));

    public Outcome ClearNativeLink(string name) =>
        changeLinks(PatchEditingSession.LinkStep(null), name, true, links => LinkVariants.Edited(links, null));

    public Outcome SetNativeLinks(IReadOnlyList<string> natives, MilestoneLink? link) =>
        changeTogether(PatchEditingSession.LinkStep(link), natives, native =>
            link == null ? ClearNativeLink(native) : SetNativeLink(native, link)
        );

    public Outcome AddModFeature(IReadOnlyList<string> natives, ModFeature feature) =>
        changeTogether(PatchEditingSession.AddFeatureStep, natives, native => AddModFeature(native, feature));

    public Outcome RemoveModFeatures(IReadOnlyList<string> natives, IReadOnlyList<ModFeature> features) =>
        changeTogether(PatchEditingSession.RemoveFeatureStep, natives, native => RemoveModFeatures(native, features));

    public Outcome RepairModFeature(IReadOnlyList<string> natives, ModFeature missing, ModFeature? by) =>
        changeTogether(PatchEditingSession.RepairStep(by), natives, native => RepairModFeature(native, missing, by));

    public Outcome ChooseModFeatures(IReadOnlyList<string> natives, IReadOnlyList<ModFeature> features) =>
        changeTogether(
            PatchEditingSession.ChooseFeatureStep,
            natives.Where(native => LinkModFeaturesOf(native).Variants.Count != 0).ToArray(),
            native =>
                ChooseModFeatures(
                    native,
                    LinkModFeaturesOf(native).GoesWith(features) ? features : Array.Empty<ModFeature>()
                )
        );

    ObjectModFeatures LinkModFeaturesOf(string native) =>
        ownEntries().FirstOrDefault(entry => entry.Key == EntrySection.NativeObjects.Key(native))?.Links.ModFeatures
        ?? ObjectModFeatures.None;

    public Outcome AddModFeature(string native, ModFeature feature) =>
        changeLinks(PatchEditingSession.AddFeatureStep, native, false, links => links.Adding(feature, new JObject()));

    public Outcome RemoveModFeatures(string native, IReadOnlyList<ModFeature> features) =>
        changeLinks(PatchEditingSession.RemoveFeatureStep, native, false, links => links.Removing(features));

    public Outcome RepairModFeature(string native, ModFeature missing, ModFeature? by) =>
        changeLinks(PatchEditingSession.RepairStep(by), native, false, links => links.Repaired(missing, by));

    public Outcome ChooseModFeatures(string native, IReadOnlyList<ModFeature> features) =>
        changeLinks(PatchEditingSession.ChooseFeatureStep, native, false, links => links.Choosing(features));

    internal void FollowRename(string from, string to)
    {
        var key = EntrySection.NativeObjects.Key(from);
        if (from == to || ownEntries().FirstOrDefault(entry => entry.Key == key)?.Links is not { Any: true } links)
            return;
        var outcome = changeLinks("Edit milestone link", to, false, _ => links);
        if (outcome.Applied)
            outcome = changeLinks("Clear milestone link", from, true, held => held.None);
        if (!outcome.Applied)
            PatcherLog.Warning(
                "The milestone link of " + from + " couldn't follow the rename to " + to + ". " + outcome.Error
            );
    }

    public Outcome MarkRemoved(string name) => Mark("Mark object as removed", EntrySection.NativeObjects, name, true);

    public Outcome ClearRemoved(string name) => Mark("Clear removed mark", EntrySection.NativeObjects, name, null);

    public Outcome MarkCompleted(string milestone) =>
        Mark("Mark milestone as completed", EntrySection.Milestones, milestone, true);

    public Outcome ClearCompleted(string milestone) =>
        Mark("Clear completed mark", EntrySection.Milestones, milestone, null);

    public Outcome AddModFeature(MilestoneMark mark, string name, ModFeature feature) =>
        ChangeModFeatures("Add mod feature", mark, name, features => ModFeature.Adding(features, feature));

    public Outcome RemoveModFeature(MilestoneMark mark, string name, ModFeature feature) =>
        ChangeModFeatures("Remove mod feature", mark, name, features =>
            ModFeature.Removing(features, new[] { feature })
        );

    public Outcome RepairModFeature(MilestoneMark mark, string name, ModFeature missing, ModFeature? by) =>
        ChangeModFeatures(PatchEditingSession.RepairStep(by), mark, name, features =>
        {
            var held = ObjectModFeatures.OfMark(features);
            return by == null ? ModFeature.Removing(features, held.Holding(missing))
                : held.CanReplace(missing, by) ? ModFeature.Replacing(features, missing, by)
                : null;
        });

    Outcome ChangeModFeatures(
        string action,
        MilestoneMark kind,
        string name,
        Func<IReadOnlyList<ModFeature>, IEnumerable<ModFeature>?> next
    )
    {
        var section = kind == MilestoneMark.Removed ? EntrySection.NativeObjects : EntrySection.Milestones;
        var key = section.Key(name);
        if (ownEntries().FirstOrDefault(entry => entry.Key == key) is not { Marked: true } marked)
            return Refused("This mod doesn't mark " + name + " as " + section.Mark + ".");
        if (next(marked.MarkModFeatures) is not { } named)
            return Refused(ObjectModFeatures.AlreadyUsed);
        var mark = new JObject();
        ModFeature.Write(mark, named);
        return Mark(action, section, name, mark.HasValues ? mark : true);
    }

    static Outcome Refused(string error) => new() { Error = error, Failure = FailureKind.Refused };

    Outcome Mark(string action, EntrySection section, string name, JToken? mark) =>
        change(action, section, name, section.Mark, mark);
}
