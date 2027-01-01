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
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestoneLinkPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    EditSubmit edit,
    (Action<HashSet<string>, Action<string>> Begin, Action Cancel) pick,
    Func<string, IReadOnlyList<string>> segmentsAt,
    MilestoneStepRow steps
)
{
    internal const string SetLink = "Set link",
        ClearLink = "Clear milestone link";
    const string Missing = " · missing",
        SelectMoment = "Select a moment",
        SelectSegment = "Select a track segment",
        SelectPhase = "Select a phase";
    static readonly FeedbackPlace LinkPlace = new("Milestone link");

    internal readonly struct PresentLink(MilestoneLink link, string? problem, bool own)
    {
        internal MilestoneLink Link { get; } = link;
        internal string? Problem { get; } = problem;
        internal bool Own { get; } = own;
    }

    internal readonly struct PresentLinks
    {
        internal PresentLinks(IReadOnlyList<PresentLink?> links)
        {
            var first = links[0];
            Several = links.Count > 1;
            Mixed = links.Any(link => !MilestoneLink.Same(link?.Link, first?.Link));
            Shared =
                Mixed || first is not { } shared
                    ? null
                    : new PresentLink(shared.Link, shared.Problem, links.All(link => link is { Own: true }));
            AnyOwn = links.Any(link => link is { Own: true });
        }

        internal PresentLink? Shared { get; }
        internal bool Several { get; }
        internal bool Mixed { get; }
        internal bool AnyOwn { get; }
    }

    internal readonly struct LinkSubject(
        IReadOnlyList<object> key,
        IReadOnlyList<TargetIdentity> targets,
        string? listedUnder = null,
        bool unlocked = false
    )
    {
        internal IReadOnlyList<object> Key { get; } = key;
        internal IReadOnlyList<TargetIdentity> Targets { get; } = targets;
        internal string? ListedUnder { get; } = listedUnder;
        internal bool Unlocked { get; } = unlocked;
    }

    internal readonly struct ShownLink(
        string? milestone,
        bool namesTwo = false,
        IReadOnlyList<(string Segment, bool Linked)>? tracks = null
    )
    {
        internal string? Milestone { get; } = milestone;
        internal bool NamesTwo { get; } = namesTwo;
        internal IReadOnlyList<(string Segment, bool Linked)> Tracks => tracks ?? Array.Empty<(string, bool)>();
    }

    sealed class MomentChoice
    {
        internal string? Milestone,
            Segment,
            Phase;
        internal MomentKind? Kind;
    }

    sealed class MilestoneOption(string? id, string label) : TMP_Dropdown.OptionData(label)
    {
        internal string? Id { get; } = id;
    }

    readonly struct Offer(IReadOnlyList<LinkableSegment> segments, IReadOnlyList<MomentKind> kinds)
    {
        internal IReadOnlyList<LinkableSegment> Segments { get; } = segments;
        internal IReadOnlyList<MomentKind> Kinds { get; } = kinds;
    }

    (IReadOnlyList<object> Key, MilestoneLink? Present, IReadOnlyList<string> Followed)? started;
    readonly MomentChoice appears = new(),
        disappears = new();
    string? lastMilestone;

    internal void RememberMilestone(MilestoneLink link) => lastMilestone = link.Milestone;

    internal void Reset() => lastMilestone = null;

    void Start(MilestoneEditing milestones, LinkSubject subject, PresentLinks links, IReadOnlyList<string> followed)
    {
        var present = links.Shared?.Link;
        if (
            started is { } before
            && before.Key.SequenceEqual(subject.Key)
            && MilestoneLink.Same(before.Present, present)
            && before.Followed.SequenceEqual(followed, StringComparer.Ordinal)
        )
            return;
        pick.Cancel();
        started = (subject.Key, present, followed);
        var followedMilestones = followed.Select(milestones.MilestoneIdOf).OfType<string>().Distinct().ToArray();
        Load(appears, present?.Appears);
        Load(disappears, present?.Disappears);
        if (present == null && !links.Mixed && followedMilestones.Length == 1)
            MoveTo(milestones, appears, followedMilestones[0]);

        void Load(MomentChoice choice, MilestoneMoment? moment)
        {
            choice.Kind = moment?.Kind;
            choice.Milestone = moment?.Milestone;
            choice.Segment = moment?.Segment ?? OnlySegment(milestones.SegmentsOf(choice.Milestone));
            choice.Phase = moment?.Phase;
        }
    }

    string? OnlySegment(IReadOnlyList<LinkableSegment> segments)
    {
        var followed = segments.Where(option => IsFollowed(option.Id)).ToArray();
        var options = followed.Length == 0 ? segments : followed;
        return options.Count == 1 ? options[0].Id : null;
    }

    bool IsFollowed(string segment) => started?.Followed.Contains(segment) == true;

    void MoveTo(MilestoneEditing milestones, MomentChoice choice, string? milestone)
    {
        if (choice.Milestone == milestone)
            return;
        var offer = OfferOf(milestones, milestone);
        choice.Milestone = milestone;
        choice.Segment = OnlySegment(offer.Segments);
        if (choice.Kind is not { } kind || !offer.Kinds.Contains(kind))
            choice.Kind = offer.Kinds.Count == 1 ? offer.Kinds[0] : null;
        if (milestone == null)
            choice.Phase = null;
    }

    static Offer OfferOf(MilestoneEditing milestones, string? milestone)
    {
        var segments = milestones.SegmentsOf(milestone);
        return new Offer(
            segments,
            milestones
                .Listed()
                .Where(option => option.Id == milestone)
                .SelectMany(option => MilestoneEditing.MomentsOf(option.Kind, segments))
                .ToArray()
        );
    }

    string[] FollowedSegments(IReadOnlyList<TargetIdentity> targets) =>
        targets.SelectMany(FollowedSegments).Distinct(StringComparer.Ordinal).ToArray();

    IReadOnlyList<string> FollowedSegments(TargetIdentity target)
    {
        var anchor = attachment()?.Session.FollowingOf(target)?.Anchor;
        return anchor?.Node is { } node ? segmentsAt(node)
            : anchor?.Location is { } at ? new[] { at.Segment }
            : Array.Empty<string>();
    }

    void Submit(MilestoneLink? chosen) =>
        edit(
            LinkPlace,
            chosen == null ? ClearLink : SupportedEdits.NameOf(EditKind.MilestoneLink),
            SessionEdits.SetMilestoneLink(chosen),
            new()
            {
                Completed = applied =>
                {
                    if (applied && chosen != null)
                        RememberMilestone(chosen);
                },
            }
        );

    static LinkSubject SubjectOf(IReadOnlyList<SceneObservation> inspected) =>
        new(inspected.Select(entry => entry.Handle).ToArray(), inspected.Select(entry => entry.Identity).ToArray());

    PresentLinks PresentLinksOf(IReadOnlyList<TargetIdentity> targets)
    {
        if (attachment()?.Session is not { } session)
            return new PresentLinks(new PresentLink?[targets.Count]);
        var links = session.MilestoneLinksOf(targets);
        var problem = links[0] is { } first ? session.Milestones.LinkProblem(first) : null;
        return new PresentLinks(
            links
                .Zip(targets, (link, target) =>
                    link == null ? (PresentLink?)null : new(link, problem, session.HasMilestoneLink(target))
                )
                .ToArray()
        );
    }

    internal UiAct[] TabActions(IReadOnlyList<SceneObservation> inspected, string? block)
    {
        if (attachment()?.Session is not { } session)
            return Array.Empty<UiAct>();
        try
        {
            var subject = SubjectOf(inspected);
            var present = PresentLinksOf(subject.Targets);
            Start(session.Milestones, subject, present, FollowedSegments(subject.Targets));
            return EditorActions(session.Milestones, present, (block, null, null), Submit);
        }
        catch
        {
            return Array.Empty<UiAct>();
        }
    }

    internal ShownLink Draw(
        UIPanelBuilder builder,
        IReadOnlyList<SceneObservation> inspected,
        string? block,
        string? pickBlock
    )
    {
        if (attachment()?.Session is not { } session)
        {
            ScenePatcherUi.PlainLabel(builder, EditReasons.EditingLine(block));
            return default;
        }
        ShownLink shown;
        try
        {
            var subject = SubjectOf(inspected);
            shown = DrawEditor(
                builder,
                session.Milestones,
                subject,
                PresentLinksOf(subject.Targets),
                (block, null, pickBlock),
                Submit,
                inlineActions: false
            );
            if (shown.Milestone is { } drawn)
                steps.Draw(builder, drawn, shown.NamesTwo ? session.Milestones.NameOf(drawn) : null);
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
            inspected.All(entry =>
                entry.Identity.Structure
                    is StarterPlacementScene.Structure
                        or SpawnPoints.Structure
                        or ConstructionSceneryScene.Structure
            )
        )
            Note(
                builder,
                inspected.Count > 1
                    ? "These objects have nothing to show in the game, so a milestone link has no visible effect."
                    : "This object has nothing to show in the game, so a milestone link has no visible effect."
            );
        return shown;
    }

    internal ShownLink DrawEditor(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        LinkSubject subject,
        PresentLinks links,
        (string? Edit, string? Set, string? Pick) blocks,
        Action<MilestoneLink?> submit,
        bool inlineActions = true
    )
    {
        var present = links.Shared;
        var followed = FollowedSegments(subject.Targets);
        Start(milestones, subject, links, followed);
        var from = OfferOf(milestones, appears.Milestone);
        var until = disappears.Milestone == appears.Milestone ? from : OfferOf(milestones, disappears.Milestone);
        var pickBlock = blocks.Edit ?? blocks.Set ?? blocks.Pick;
        var untouched = links.Mixed && appears.Milestone == null && disappears.Milestone == null;
        DrawSection("Appears", "appears", appears, from, lastMilestone);
        DrawSection("Disappears", "disappears", disappears, until, appears.Milestone ?? lastMilestone);
        if (inlineActions)
            ui.ActionRow(builder, EditorActions(milestones, links, blocks, submit), null);
        ScenePatcherUi.PlainLabel(
            builder,
            ScenePatcherUi.Breakable(
                links.Mixed
                    ? "Mixed: the selected objects have different milestone links. Setting a link replaces all of them."
                : present is { } link
                    ? Sentence(links.Several ? "Each selected object" : "This object", link, milestones)
                : links.Several ? "None of the selected objects is linked to a milestone."
                : subject.Unlocked
                    ? "This object has no milestone link of its own. Set one only if it should also wait for another moment."
                : "This object isn't linked to a milestone."
            )
        );
        if (present?.Problem is { } problem)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    (
                        blocks.Set == null
                            ? "The link has no effect, so the "
                                + (links.Several ? "objects always show: " : "object always shows: ")
                            : "The link has no effect: "
                    )
                        + problem
                        + (
                            blocks.Set == null
                                ? " Select another milestone, segment, or moment, or clear the link."
                                : " Put the object back in the Map Editor"
                                    + (present is { Own: true } ? ", or clear the link." : ".")
                        )
                )
            );
        var (shown, offer) =
            disappears.Milestone != null && (appears.Milestone == null || disappears.Milestone == subject.ListedUnder)
                ? (disappears, until)
                : (appears, from);
        return new ShownLink(
            offer.Kinds.Count != 0 ? shown.Milestone : null,
            appears.Milestone != null && disappears.Milestone != null && appears.Milestone != disappears.Milestone,
            new[] { (Choice: appears, present?.Link.Appears), (Choice: disappears, present?.Link.Disappears) }
                .Where(track => track.Choice is { Kind: MomentKind.BuildPhase, Segment: not null })
                .GroupBy(
                    track => track.Choice.Segment ?? "",
                    (id, tracks) => (id, tracks.Any(track => track.Item2?.Segment == id))
                )
                .ToArray()
        );

        void DrawSection(string title, string moves, MomentChoice choice, Offer offer, string? first)
        {
            ScenePatcherUi.Section(builder, title, divider: false);
            DrawMilestone(builder, milestones, moves, choice, first, blocks.Edit, untouched);
            if (choice.Milestone == null)
                return;
            DrawKind(builder, moves, choice, offer, blocks.Edit);
            if (choice.Kind == MomentKind.BuildPhase)
                DrawConstruction(builder, milestones, moves, choice, offer.Segments, blocks.Edit, pickBlock);
        }
    }

    UiAct[] EditorActions(
        MilestoneEditing milestones,
        PresentLinks links,
        (string? Edit, string? Set, string? Pick) blocks,
        Action<MilestoneLink?> submit
    )
    {
        var present = links.Shared;
        var from = OfferOf(milestones, appears.Milestone);
        var until = disappears.Milestone == appears.Milestone ? from : OfferOf(milestones, disappears.Milestone);
        var (start, end) = (MomentOf(appears, from), MomentOf(disappears, until));
        var unfinished = Unfinished(appears, from, start)
            ?? Unfinished(disappears, until, end)
            ?? (start == null && end == null ? "Select a milestone." : null);
        var chosen =
            unfinished != null
                ? null
                : new MilestoneLink(
                    start,
                    end,
                    present?.Link is { } before && MilestoneMoment.Same(start, before.Appears)
                        ? milestones.ReplacedBy(before)
                        : null
                );
        return new[]
        {
            ScenePatcherUi.Slot(
                SetLink,
                links.Several
                    ? "Set when the selected objects appear or disappear. The objects stay in place."
                    : "Set when the object appears or disappears. The object stays in place.",
                blocks.Edit
                    ?? blocks.Set
                    ?? (
                        chosen == null ? unfinished
                        : MilestoneLink.Same(chosen, present?.Link)
                            ? links.Several ? "All selected objects already have this milestone link."
                                : "The object already has this milestone link."
                        : milestones.RefusalOf(chosen)
                    ),
                () => submit(chosen),
                SupportedEdits.NameOf(EditKind.MilestoneLink)
            ),
            ScenePatcherUi.Slot(
                "Clear link",
                links.Several
                    ? "Clear this mod's milestone links and restore the links the objects would have without them."
                    : "Clear this mod's milestone link and restore the link the object would have without it.",
                blocks.Edit
                    ?? EditReasons.NothingToClear(
                        links.AnyOwn,
                        links.Several ? "milestone link for these objects" : "milestone link for this object"
                    ),
                () => submit(null),
                ClearLink
            ),
        };
    }

    static string? Unfinished(MomentChoice choice, Offer offer, MilestoneMoment? moment) =>
        choice.Milestone == null || moment != null ? null
        : offer.Kinds.Count == 0 ? "Select a different milestone."
        : choice.Kind != MomentKind.BuildPhase || !offer.Kinds.Contains(MomentKind.BuildPhase) ? SelectMoment + "."
        : offer.Segments.All(option => option.Id != choice.Segment) ? SelectSegment + "."
        : SelectPhase + ".";

    static MilestoneMoment? MomentOf(MomentChoice choice, Offer offer)
    {
        if (choice is not { Milestone: { } id, Kind: { } kind } || !offer.Kinds.Contains(kind))
            return null;
        return kind switch
        {
            MomentKind.Started => MilestoneMoment.Started(id),
            MomentKind.BuildPhase => offer
                .Segments.Where(option => option.Id == choice.Segment)
                .SelectMany(option => option.Moments)
                .FirstOrDefault(moment => moment.Phase == choice.Phase),
            _ => MilestoneMoment.Completed(id),
        };
    }

    void DrawMilestone(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        string moves,
        MomentChoice choice,
        string? first,
        string? block,
        bool mixed
    )
    {
        var listed = milestones.Listed();
        var options = new List<TMP_Dropdown.OptionData> { new MilestoneOption(null, "No milestone") };
        if (choice.Milestone is { } id && listed.All(milestone => milestone.Id != id))
            options.Add(new MilestoneOption(id, id + Missing));
        AddMilestones(listed.Where(milestone => milestone.Id == first));
        foreach (var section in listed.GroupBy(milestone => milestone.Kind))
        {
            options.Add(new ListHeading(MilestoneGroup.HeadingOf(section.Key)));
            AddMilestones(section);
        }
        ui.Choice(
            builder,
            "Milestone",
            "The milestone that determines when the object " + moves + ".",
            options,
            mixed
                ? -1
                : options.FindIndex(option => option is MilestoneOption milestone && milestone.Id == choice.Milestone),
            block,
            index =>
            {
                if (options[index] is MilestoneOption picked)
                    MoveTo(milestones, choice, picked.Id);
            },
            unchosen: SelectionView.Mixed
        );

        void AddMilestones(IEnumerable<(string Id, string Name, MilestoneKind Kind)> added) =>
            options.AddRange(added.Select(milestone => new MilestoneOption(milestone.Id, milestone.Name)));
    }

    void DrawKind(UIPanelBuilder builder, string moves, MomentChoice choice, Offer offer, string? block)
    {
        var options = offer.Kinds.ToList();
        if (choice.Kind is { } chosen && !options.Contains(chosen))
            options.Add(chosen);
        ui.Choice(
            builder,
            "Moment",
            "The milestone moment when the object " + moves + ".",
            options.Select(kind =>
                kind switch
                {
                    MomentKind.Started => "When the milestone starts",
                    MomentKind.BuildPhase => "During construction",
                    _ => "When the milestone is completed",
                }
            ),
            options.FindIndex(kind => kind == choice.Kind),
            block,
            index => choice.Kind = options[index],
            unchosen: SelectMoment
        );
    }

    void DrawConstruction(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        string moves,
        MomentChoice choice,
        IReadOnlyList<LinkableSegment> segments,
        string? block,
        string? pickBlock
    )
    {
        var options = segments
            .OrderBy(option => !IsFollowed(option.Id))
            .Select(option => (option.Id, Label: option.Name))
            .ToList();
        if (choice.Segment is { } id && options.All(option => option.Id != id))
            options.Insert(0, (id, milestones.LinkableSegment(id)?.Name ?? id + Missing));
        ui.Choice(
            builder,
            "Segment",
            "The track segment whose construction determines when the object " + moves + ".",
            options.Select(option => option.Label),
            options.FindIndex(option => option.Id == choice.Segment),
            block,
            index => choice.Segment = options[index].Id,
            segments.Count == 0
                ? null
                : ScenePatcherUi.Slot(
                    "Track",
                    "Select a highlighted track segment in the world to fill in the segment. Click Set link to apply the link.",
                    pickBlock,
                    () =>
                        pick.Begin(new HashSet<string>(segments.Select(option => option.Id)), segment =>
                            choice.Segment = segment
                        ),
                    SelectSegment
                ),
            SelectSegment
        );
        var moments = segments
            .Where(option => option.Id == choice.Segment)
            .SelectMany(option => option.Moments)
            .ToList();
        if (moments.Count == 0)
            return;
        ui.Choice(
            builder,
            "Phase",
            "The object " + moves + " when this build phase is finished.",
            moments.Select(moment => MilestoneMoment.PhaseLabel(moment.Phase)),
            moments.FindIndex(moment => moment.Phase == choice.Phase),
            block,
            index => choice.Phase = moments[index].Phase,
            unchosen: SelectPhase
        );
    }

    internal static string Sentence(string subject, PresentLink present, MilestoneEditing milestones) =>
        subject
        + " "
        + present.Link.Describe(milestones.NameOf, hasEffect: present.Problem == null)
        + "."
        + (present.Own ? "" : " Another mod sets this link.");

    static void Note(UIPanelBuilder builder, string text) =>
        ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(text) + "</style>");
}
