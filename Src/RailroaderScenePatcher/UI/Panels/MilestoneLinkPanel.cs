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
    const string Missing = " · missing";
    static readonly FeedbackPlace LinkPlace = new("Milestone link");

    internal readonly struct PresentLink(MilestoneLink link, string? problem, bool own)
    {
        internal MilestoneLink Link { get; } = link;
        internal string? Problem { get; } = problem;
        internal bool Own { get; } = own;
    }

    internal readonly struct LinkSubject(
        object key,
        TargetIdentity? target,
        string? listedUnder = null,
        bool unlocked = false
    )
    {
        internal object Key { get; } = key;
        internal TargetIdentity? Target { get; } = target;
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

    readonly struct Offer(IReadOnlyList<LinkableSegment> segments, IReadOnlyList<MomentKind> kinds)
    {
        internal IReadOnlyList<LinkableSegment> Segments { get; } = segments;
        internal IReadOnlyList<MomentKind> Kinds { get; } = kinds;
    }

    (object Key, MilestoneLink? Present, IReadOnlyList<string> Followed)? started;
    readonly MomentChoice appears = new(),
        disappears = new();
    MomentChoice? pickedFor;

    internal bool Picking { get; set; }

    internal bool TakePick(ConfirmedSelection? picked)
    {
        if (!Picking)
            return false;
        Picking = false;
        if (picked?.Identity.Identifier is { } id && pickedFor is { } choice)
            choice.Segment = id;
        return true;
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
        var followedMilestones = followed.Select(milestones.MilestoneIdOf).OfType<string>().Distinct().ToArray();
        var milestone = present?.Milestone ?? (followedMilestones.Length == 1 ? followedMilestones[0] : null);
        Load(appears, present?.Appears);
        Load(disappears, present?.Disappears);

        void Load(MomentChoice choice, MilestoneMoment? moment)
        {
            choice.Kind = moment?.Kind;
            choice.Milestone = moment?.Milestone ?? milestone;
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
        if (choice.Kind is { } kind && !offer.Kinds.Contains(kind))
            choice.Kind = MomentKind.Completed;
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
                : "This object isn't linked to a milestone."
            )
        );
        if (present?.Problem is { } problem)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    (
                        blocks.Set == null
                            ? "The link has no effect, so the object always shows: "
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
        DrawMilestone(builder, milestones, appears, blocks.Edit, id =>
        {
            if (appears.Kind == null || disappears.Kind == null)
                MoveTo(milestones, disappears, id);
            MoveTo(milestones, appears, id);
        });
        var from = OfferOf(milestones, appears.Milestone);
        var until = disappears.Milestone == appears.Milestone ? from : OfferOf(milestones, disappears.Milestone);
        var pickBlock = blocks.Edit ?? blocks.Set ?? blocks.Pick;
        DrawKind(builder, milestones, "Appears", "Already present", appears, from, blocks.Edit);
        DrawConstruction(builder, milestones, appears, from.Segments, blocks.Edit, pickBlock);
        DrawKind(builder, milestones, "Disappears", "Never", disappears, until, blocks.Edit);
        if (appears.Kind != null && disappears.Kind != null)
            DrawMilestone(builder, milestones, disappears, blocks.Edit, id => MoveTo(milestones, disappears, id));
        DrawConstruction(builder, milestones, disappears, until.Segments, blocks.Edit, pickBlock);
        var (start, end) = (MomentOf(appears, from), MomentOf(disappears, until));
        var chosen = Chosen(milestones, start, end, present?.Link);
        var needsTrack =
            appears.Kind == MomentKind.BuildPhase && start == null
            || disappears.Kind == MomentKind.BuildPhase && end == null;
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    SetLink,
                    "Set when the object appears or disappears. The object stays in place.",
                    blocks.Edit
                        ?? blocks.Set
                        ?? (
                            needsTrack ? "Select a track segment and a phase."
                            : chosen == null ? "Select when the object appears or disappears."
                            : MilestoneLink.Same(chosen, present?.Link) ? "The object already has this milestone link."
                            : milestones.RefusalOf(chosen)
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
        var (shown, offer) =
            disappears.Kind != null && disappears.Milestone == subject.ListedUnder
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
    }

    MilestoneLink? Chosen(
        MilestoneEditing milestones,
        MilestoneMoment? from,
        MilestoneMoment? until,
        MilestoneLink? present
    )
    {
        if (from == null && until == null || Unfinished(appears, from) || Unfinished(disappears, until))
            return null;
        return new MilestoneLink(
            from,
            until,
            present != null && MilestoneMoment.Same(from, present.Appears) ? milestones.ReplacedBy(present) : null
        );

        static bool Unfinished(MomentChoice choice, MilestoneMoment? moment) => choice.Kind != null && moment == null;
    }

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
        MomentChoice choice,
        string? block,
        Action<string> choose
    )
    {
        var options = milestones
            .Listed()
            .Select(option => (option.Id, Label: MilestoneGroup.LabelOf(option.Kind, option.Name)))
            .ToList();
        if (choice.Milestone is { } id && options.All(option => option.Id != id))
            options.Insert(0, (id, id + Missing));
        ui.Choice(
            builder,
            "Milestone",
            options.Select(option => option.Label),
            options.FindIndex(option => option.Id == choice.Milestone),
            block,
            index => choose(options[index].Id)
        );
    }

    void DrawKind(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        string caption,
        string unused,
        MomentChoice choice,
        Offer offer,
        string? block
    )
    {
        var options = offer.Kinds.Select(kind => (MomentKind?)kind).Prepend(null).ToList();
        if (!options.Contains(choice.Kind))
            options.Add(choice.Kind);
        ui.Choice(
            builder,
            caption,
            options.Select(kind =>
                kind switch
                {
                    MomentKind.Started => "When the milestone starts",
                    MomentKind.BuildPhase => "During construction",
                    MomentKind.Completed => "When the milestone is completed",
                    _ => unused,
                }
            ),
            options.IndexOf(choice.Kind),
            block ?? (choice.Milestone == null ? "Select a milestone first." : null),
            index =>
            {
                choice.Kind = options[index];
                if (disappears.Kind == null)
                    MoveTo(milestones, disappears, appears.Milestone);
                else if (appears.Kind == null)
                    MoveTo(milestones, appears, disappears.Milestone);
            }
        );
    }

    void DrawConstruction(
        UIPanelBuilder builder,
        MilestoneEditing milestones,
        MomentChoice choice,
        IReadOnlyList<LinkableSegment> segments,
        string? block,
        string? pickBlock
    )
    {
        if (choice.Kind != MomentKind.BuildPhase)
            return;
        var options = segments
            .OrderBy(option => !IsFollowed(option.Id))
            .Select(option => (option.Id, Label: option.Name + (IsFollowed(option.Id) ? " · followed track" : "")))
            .ToList();
        if (choice.Segment is { } id && options.All(option => option.Id != id))
            options.Insert(0, (id, milestones.LinkableSegment(id)?.Name ?? id + Missing));
        ui.Choice(
            builder,
            "Track segment",
            options.Select(option => option.Label),
            options.FindIndex(option => option.Id == choice.Segment),
            block,
            index => choice.Segment = options[index].Id,
            segments.Count == 0
                ? null
                : ScenePatcherUi.Slot(
                    "Track",
                    "Select a highlighted track segment in the world and click Confirm.",
                    pickBlock,
                    () =>
                    {
                        pickedFor = choice;
                        pick.Begin(new HashSet<string>(segments.Select(option => option.Id)));
                    },
                    "Select a track segment"
                )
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
            moments.Select(moment => MilestoneMoment.PhaseLabel(moment.Phase)),
            moments.FindIndex(moment => moment.Phase == choice.Phase),
            block,
            index => choice.Phase = moments[index].Phase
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
