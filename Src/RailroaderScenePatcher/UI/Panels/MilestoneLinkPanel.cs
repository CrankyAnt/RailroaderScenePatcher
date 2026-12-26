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
    Action beginPick,
    Func<string, IReadOnlyList<string>> segmentsAt
)
{
    internal const string RepairLink = "Repair milestone link",
        OtherStates =
            "In the Map Editor, everything is built by default. To see another state, use the game's Track window (Shift+Ctrl+T) or View.",
        RepairLinkTip = "Open the Connections tab to choose another segment or milestone, or to clear the link.";
    const string ClearLink = "Clear milestone link";
    static readonly FeedbackPlace LinkPlace = new("Milestone link");

    object? draftOf;
    MilestoneLink? draftFrom;
    bool? completion;
    string? delivery;

    internal SegmentMomentChoice Track { get; } = new(ui, beginPick);

    void ReadDraft(object handle, MilestoneLink? current)
    {
        if (ReferenceEquals(draftOf, handle) && MilestoneLink.Same(draftFrom, current))
            return;
        draftOf = handle;
        draftFrom = current;
        completion = null;
        delivery = null;
        Track.Clear();
    }

    internal void Draw(
        UIPanelBuilder builder,
        SceneObservation inspected,
        FollowingPlacement? following,
        string? block,
        string? pickBlock
    )
    {
        ScenePatcherUi.Section(builder, LinkPlace.Name);
        if (attachment()?.Session is not { } session)
        {
            ScenePatcherUi.PlainLabel(builder, EditReasons.EditingLine(block));
            return;
        }
        var identity = inspected.Identity;
        MilestoneLink? current;
        string? problem;
        string shown;
        IReadOnlyList<(string Id, string Name)> deliveries;
        (string Id, string Label, LinkableSegment? Track)[] segments;
        string? chosen;
        try
        {
            current = session.MilestoneLinkOf(identity);
            ReadDraft(inspected.Handle, current);
            problem = current == null ? null : session.Milestones.LinkProblem(current);
            shown =
                current == null
                    ? "This object has no milestone link, so it doesn't wait for a milestone."
                    : "This object shows when "
                        + current.Describe(session.Milestones.NameOf)
                        + "."
                        + (session.HasMilestoneLink(identity) ? "" : " Another mod sets this link.");
            deliveries = session.Milestones.DeliveryMilestones();
            var followed =
                following?.Anchor.Node is { } node ? segmentsAt(node)
                : following?.Anchor.Location is { } at ? new[] { at.Segment }
                : Array.Empty<string>();
            var linked = current is { Moment: not LinkMoment.Completed } ? current.Source : null;
            segments = new[] { Track.Segment, linked }
                .OfType<string>()
                .Concat(followed)
                .Distinct(StringComparer.Ordinal)
                .Select(id => (Id: id, Track: session.Milestones.LinkableSegment(id)))
                .Select(option => (option.Id, option.Track?.Label ?? option.Id + " · missing", option.Track))
                .ToArray();
            chosen = Track.Segment ?? linked ?? (followed.Count == 1 ? followed[0] : null);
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
            return;
        }
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(shown));
        if (problem != null)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    "The link has no effect, so the object always shows: "
                        + problem
                        + " Choose another segment, moment, or milestone, or clear the link."
                )
            );
        var completes = completion ?? current?.Moment == LinkMoment.Completed;
        ui.TwoSegmentSwitch(
            builder,
            "Track segment",
            !completes,
            () => completion = false,
            "Show the object from a moment in the construction of a track segment.",
            "Delivery milestone",
            completes,
            () => completion = true,
            "Show the object when the player completes a delivery milestone.",
            compact: true
        );
        var link = completes
            ? DrawDelivery(builder, deliveries, current, problem != null, block)
            : Track.Draw(builder, segments, chosen, current, block, pickBlock);
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Set link",
                    "Show the object from the chosen moment. The object stays in place.",
                    block
                        ?? (
                            link == null
                                ? completes
                                    ? "Choose a delivery milestone first."
                                    : "Choose a track segment and a moment first."
                                : MilestoneLink.Same(link, current)
                                    ? "The object already has this milestone link."
                                    : null
                        ),
                    () =>
                        edit(
                            LinkPlace,
                            SupportedEdits.NameOf(EditKind.MilestoneLink),
                            SessionEdits.SetMilestoneLink(identity, link)
                        ),
                    SupportedEdits.NameOf(EditKind.MilestoneLink)
                ),
                ScenePatcherUi.Slot(
                    "Clear link",
                    "Clear this mod's milestone link and restore the one the object would have without this setting.",
                    block
                        ?? EditReasons.NothingToClear(
                            session.HasMilestoneLink(identity),
                            "milestone link for this object"
                        ),
                    () => edit(LinkPlace, ClearLink, SessionEdits.SetMilestoneLink(identity, null)),
                    ClearLink
                ),
            },
            null
        );
        Note(builder, OtherStates);
        if (
            identity.Structure
            is StarterPlacementScene.Structure
                or SpawnPoints.Structure
                or ConstructionSceneryScene.Structure
        )
            Note(builder, "This object has nothing to show in the game, so a milestone link has no visible effect.");
    }

    MilestoneLink? DrawDelivery(
        UIPanelBuilder builder,
        IReadOnlyList<(string Id, string Name)> deliveries,
        MilestoneLink? current,
        bool faulty,
        string? block
    )
    {
        if (deliveries.Count == 0)
        {
            ScenePatcherUi.PlainLabel(builder, "This map has no delivery milestones.");
            return null;
        }
        var kept = current?.Moment == LinkMoment.Completed ? current : null;
        var id = delivery ?? kept?.Source;
        var chosen = deliveries.ToList().FindIndex(option => option.Id == id);
        ui.Choice(
            builder,
            "Delivery milestone",
            "The object shows when the player completes this milestone.",
            deliveries.Select(option => option.Name),
            chosen,
            block,
            index => delivery = deliveries[index].Id
        );
        return chosen < 0 ? null
            : kept?.Source == id && !faulty ? kept
            : MilestoneLink.Completed(deliveries[chosen].Id, null);
    }

    internal static void Note(UIPanelBuilder builder, string text) =>
        ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(text) + "</style>");
}
