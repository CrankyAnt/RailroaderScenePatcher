// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestoneLinkPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    EditSubmit edit,
    (Action<HashSet<string>> Begin, Action Cancel) pick,
    Func<string, IReadOnlyList<string>> segmentsAt,
    MilestoneStepRow steps
)
{
    internal const string SetLink = "Set link",
        ClearLink = "Clear milestone link";
    const string SelectMilestone = "Select a milestone first, or click Track.";
    static readonly FeedbackPlace LinkPlace = new("Milestone link");

    internal readonly struct PresentLink(MilestoneLink link, string? problem, bool own)
    {
        internal MilestoneLink Link { get; } = link;
        internal string? Problem { get; } = problem;
        internal bool Own { get; } = own;
    }

    internal readonly struct LinkSubject(object key, TargetIdentity? target, bool unlocked = false)
    {
        internal object Key { get; } = key;
        internal TargetIdentity? Target { get; } = target;
        internal bool Unlocked { get; } = unlocked;
    }

    internal readonly struct ShownLink(string? milestone, (string Segment, bool Linked)? track = null)
    {
        internal string? Milestone { get; } = milestone;
        internal (string Segment, bool Linked)? Track { get; } = track;
    }

    (object Key, MilestoneLink? Present, IReadOnlyList<string> Followed)? started;
    string? milestone,
        segment;
    MilestoneLink? moment;

    internal bool Picking { get; set; }

    internal bool TakePick(ConfirmedSelection? picked)
    {
        if (!Picking)
            return false;
        Picking = false;
        if (picked?.Identity.Identifier is { } id && attachment()?.Session.Milestones is { } milestones)
            Choose(milestones, id);
        return true;
    }

    void Choose(MilestoneEditing milestones, string id)
    {
        segment = id;
        milestone = milestones.MilestoneIdOf(id);
    }

    void Start(MilestoneEditing milestones, LinkSubject subject, MilestoneLink? present, IReadOnlyList<string> followed)
    {
        if (
            started is { } before
            && ReferenceEquals(before.Key, subject.Key)
            && MilestoneLink.Same(before.Present, present)
            && before.Followed.SequenceEqual(followed, StringComparer.Ordinal)
        )
            return;
        pick.Cancel();
        started = (subject.Key, present, followed);
        moment = present;
        segment = null;
        if (present is { Moment: not LinkMoment.Completed })
            Choose(milestones, present.Source);
        else if (present != null)
            milestone = present.Source;
        else if (followed.Count == 1)
            Choose(milestones, followed[0]);
        else
            milestone = null;
    }

    IReadOnlyList<string> FollowedSegments(TargetIdentity? target)
    {
        var anchor = target == null ? null : attachment()?.Session.FollowingOf(target)?.Anchor;
        return anchor?.Node is { } node ? segmentsAt(node)
            : anchor?.Location is { } at ? new[] { at.Segment }
            : Array.Empty<string>();
    }

    internal ShownLink Draw(UIPanelBuilder builder, SceneObservation inspected, string? block, string? pickBlock)
    {
        ScenePatcherUi.Section(builder, LinkPlace.Name);
        if (attachment()?.Session is not { } session)
        {
            ScenePatcherUi.PlainLabel(builder, EditReasons.EditingLine(block));
            return default;
        }
        var identity = inspected.Identity;
        ShownLink shown;
        try
        {
            var link = session.MilestoneLinkOf(identity);
            shown = DrawEditor(
                builder,
                session.Milestones,
                new LinkSubject(inspected.Handle, identity),
                link == null
                    ? null
                    : new PresentLink(link, session.Milestones.LinkProblem(link), session.HasMilestoneLink(identity)),
                (block, null, pickBlock),
                chosen =>
                    edit(
                        LinkPlace,
                        chosen == null ? ClearLink : SupportedEdits.NameOf(EditKind.MilestoneLink),
                        SessionEdits.SetMilestoneLink(identity, chosen)
                    )
            );
            if (shown.Milestone is { } drawn)
                steps.Draw(builder, drawn);
        }
        catch (Exception e)
        {
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    "The patcher couldn't read the milestone link: "
                        + EditReasons.FullStop(PatcherLog.Reason(e, useBaseException: true))
                )
            );
            return default;
        }
        if (
            identity.Structure
            is StarterPlacementScene.Structure
                or SpawnPoints.Structure
                or ConstructionSceneryScene.Structure
        )
            Note(builder, "This object has nothing to show in the game, so a milestone link has no visible effect.");
        return shown;
    }

    internal ShownLink DrawEditor(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        LinkSubject subject,
        PresentLink? present,
        (string? Edit, string? Set, string? Pick) blocks,
        Action<MilestoneLink?> submit
    )
    {
        var followed = FollowedSegments(subject.Target);
        Start(milestones, subject, present?.Link, followed);
        ScenePatcherUi.PlainLabel(
            builder,
            ScenePatcherUi.Breakable(
                present is { } link ? Sentence("This object", link, milestones)
                : subject.Unlocked
                    ? "This object has no milestone link of its own. Set one only if it should also wait for another moment."
                : "This object has no milestone link, so it doesn't wait for a milestone."
            )
        );
        if (present?.Problem is { } problem)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    "The link has no effect, so the object always shows: "
                        + problem
                        + " Select another milestone, segment, or moment, or clear the link."
                )
            );
        var constructions = milestones.MilestonesOf(MilestoneKind.Construction);
        var deliveries = milestones.MilestonesOf(MilestoneKind.Delivery);
        if (!constructions.Concat(deliveries).Any(option => option.Id == milestone))
            milestone = null;
        var delivers = deliveries.Any(option => option.Id == milestone);
        DrawMilestone(builder, milestones, constructions, deliveries, blocks.Edit);
        var segments = milestone == null ? null : milestones.SegmentsOf(milestone);
        var noTrack =
            segments is not { Count: 0 } ? null
            : delivers ? "This milestone doesn't lay track."
            : "This milestone has no track segments on the map.";
        DrawSegment(builder, milestones, segments, noTrack ?? SelectMilestone, delivers, followed, blocks.Edit);
        ui.ActionRow(
            builder,
            new[]
            {
                noTrack != null
                    ? default
                    : ScenePatcherUi.Slot(
                        "Track",
                        "Select a highlighted track segment in the world and click Confirm. This also selects its milestone.",
                        blocks.Pick,
                        () =>
                            pick.Begin(
                                new HashSet<string>(
                                    (
                                        segments
                                        ?? constructions.Concat(deliveries).SelectMany(o => milestones.SegmentsOf(o.Id))
                                    ).Select(option => option.Id)
                                )
                            ),
                        "Select a track segment"
                    ),
            },
            null
        );
        var chosen = DrawMoment(builder, milestones, delivers, present, blocks.Edit);
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    SetLink,
                    "Show the object from the selected moment on. The object stays in place.",
                    blocks.Edit
                        ?? blocks.Set
                        ?? (
                            chosen == null ? "Select a milestone, segment, and moment first."
                            : MilestoneLink.Same(chosen, present?.Link) ? "The object already has this milestone link."
                            : null
                        ),
                    () => submit(chosen),
                    SupportedEdits.NameOf(EditKind.MilestoneLink)
                ),
                ScenePatcherUi.Slot(
                    "Clear link",
                    "Clear this mod's milestone link and restore the link the object would have without it.",
                    blocks.Edit
                        ?? EditReasons.NothingToClear(present is { Own: true }, "milestone link for this object"),
                    () => submit(null),
                    ClearLink
                ),
            },
            null
        );
        return new ShownLink(
            milestone,
            segment is { } shown
                ? (shown, present?.Link is { Moment: not LinkMoment.Completed } set && set.Source == shown)
                : null
        );
    }

    void DrawMilestone(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        IReadOnlyList<(string Id, string Name)> constructions,
        IReadOnlyList<(string Id, string Name)> deliveries,
        string? block
    )
    {
        var ids = constructions.Concat(deliveries).Select(option => option.Id).ToList();
        Choice(
            builder,
            "Milestone",
            "This map has no construction or delivery milestones.",
            constructions
                .Select(option => MilestoneGroup.LabelOf(MilestoneKind.Construction, option.Name))
                .Concat(deliveries.Select(option => MilestoneGroup.LabelOf(MilestoneKind.Delivery, option.Name)))
                .ToArray(),
            ids.IndexOf(milestone ?? ""),
            block,
            index =>
            {
                milestone = ids[index];
                var segments = index < constructions.Count ? milestones.SegmentsOf(ids[index]) : null;
                segment = segments?.Count == 1 ? segments[0].Id : null;
            }
        );
    }

    void DrawSegment(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        IReadOnlyList<LinkableSegment>? segments,
        string emptyReason,
        bool delivers,
        IReadOnlyList<string> followed,
        string? block
    )
    {
        var options = (
            segments == null
                ? followed
                    .Select(milestones.LinkableSegment)
                    .OfType<LinkableSegment>()
                    .Select(option => (option.Id, option.Label))
                : segments
                    .OrderBy(option => !followed.Contains(option.Id))
                    .Select(option =>
                        (option.Id, Label: option.Name + (followed.Contains(option.Id) ? " · followed track" : ""))
                    )
        )
            .Select(option => ((string?)option.Id, option.Label))
            .ToList();
        if (segment != null && options.All(option => option.Item1 != segment))
            options.Insert(0, (segment, milestones.LinkableSegment(segment)?.Label ?? segment + " · missing"));
        if (delivers && options.Count != 0)
            options.Insert(0, (null, "No segment"));
        Choice(
            builder,
            "Track segment",
            emptyReason,
            options.Select(option => option.Label).ToArray(),
            options.FindIndex(option => option.Item1 == segment),
            block,
            index =>
            {
                if (options[index].Item1 is { } id)
                    Choose(milestones, id);
                else
                    segment = null;
            }
        );
    }

    MilestoneLink? DrawMoment(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        bool delivers,
        PresentLink? present,
        string? block
    )
    {
        var track = segment == null ? null : milestones.LinkableSegment(segment);
        var moments =
            track != null ? track.Moments
            : delivers && segment == null && milestone is { } delivery
                ? new[]
                {
                    present is { Problem: null, Link: { Moment: LinkMoment.Completed } kept } && kept.Source == delivery
                        ? kept
                        : MilestoneLink.Completed(delivery, null),
                }
            : Array.Empty<MilestoneLink>();
        var link = moments.FirstOrDefault(option => option.SameMoment(moment))
            ?? (moments.Count == 1 ? moments[0] : null);
        Choice(
            builder,
            "Moment",
            segment == null && milestone == null ? SelectMilestone
                : segment == null ? "Select a track segment first."
                : track == null ? "This track segment is missing from the map, so it has no moments."
                : "This segment is always present, so it has no moment to select. Select a segment that appears or is built during a milestone.",
            moments.Select(option => option.MomentLabel).ToArray(),
            moments.ToList().FindIndex(option => ReferenceEquals(option, link)),
            block,
            index => moment = moments[index]
        );
        return link;
    }

    void Choice(
        UIPanelBuilder builder,
        string caption,
        string emptyReason,
        string[] options,
        int chosen,
        string? block,
        Action<int> choose
    )
    {
        if (options.Length == 0)
            ScenePatcherUi
                .Field(builder, caption, emptyReason)
                .Height(ScenePatcherUi.ChoiceHeight)
                .GetComponent<LayoutElement>()
                .preferredHeight = -1;
        else
            ui.Choice(builder, caption, options, chosen, block, choose);
    }

    internal static string Sentence(string subject, PresentLink present, MilestoneEditing milestones) =>
        subject
        + (present.Problem != null ? " should show when " : " shows when ")
        + present.Link.Describe(milestones.NameOf)
        + "."
        + (present.Own ? "" : " Another mod sets this link.");

    static void Note(UIPanelBuilder builder, string text) =>
        ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(text) + "</style>");
}
