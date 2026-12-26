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
        SetLink = "Set link",
        NoLink = "This object has no milestone link, so it doesn't wait for a milestone.",
        OtherStates =
            "In the Map Editor, everything is built by default. To see another state, use the game's Track window (Ctrl+Shift+T) or View.",
        RepairLinkTip = "Open the Connections tab to select another segment or milestone, or clear the link.";
    const string ClearLink = "Clear milestone link";
    static readonly FeedbackPlace LinkPlace = new("Milestone link");

    object? draftOf;
    MilestoneLink? draftFrom;

    internal LinkDraft Draft { get; } = new(ui, beginPick);

    void ReadDraft(object handle, MilestoneLink? current)
    {
        if (ReferenceEquals(draftOf, handle) && MilestoneLink.Same(draftFrom, current))
            return;
        draftOf = handle;
        draftFrom = current;
        Draft.Clear();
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
                    ? NoLink
                    : PresentLink(
                        "This object",
                        current,
                        session.Milestones,
                        problem != null,
                        !session.HasMilestoneLink(identity)
                    );
            deliveries = session.Milestones.DeliveryMilestones();
            var followed =
                following?.Anchor.Node is { } node ? segmentsAt(node)
                : following?.Anchor.Location is { } at ? new[] { at.Segment }
                : Array.Empty<string>();
            var linked = current is { Moment: not LinkMoment.Completed } ? current.Source : null;
            segments = new[] { Draft.Segment, linked }
                .OfType<string>()
                .Concat(followed)
                .Distinct(StringComparer.Ordinal)
                .Select(id => (Id: id, Track: session.Milestones.LinkableSegment(id)))
                .Select(option => (option.Id, option.Track?.Label ?? option.Id + " · missing", option.Track))
                .ToArray();
            chosen = Draft.Segment ?? linked ?? (followed.Count == 1 ? followed[0] : null);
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
                        + " Select another segment, moment, or milestone, or clear the link."
                )
            );
        var completes = Draft.DrawSource(builder, current?.Moment == LinkMoment.Completed);
        var link = completes
            ? Draft.DrawDelivery(builder, deliveries, current, problem != null, block)
            : Draft.DrawSegment(builder, segments, chosen, current, block, pickBlock);
        ui.ActionRow(
            builder,
            new[]
            {
                SetAct(
                    block ?? (completes && link == null ? "Select a delivery milestone first." : null),
                    link,
                    current,
                    () =>
                        edit(
                            LinkPlace,
                            SupportedEdits.NameOf(EditKind.MilestoneLink),
                            SessionEdits.SetMilestoneLink(identity, link)
                        )
                ),
                ScenePatcherUi.Slot(
                    "Clear link",
                    "Clear this mod's milestone link and restore the link the object would have without it.",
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

    internal static string PresentLink(
        string subject,
        MilestoneLink link,
        MilestoneEditing milestones,
        bool faulty,
        bool otherMod
    ) =>
        subject
        + (faulty ? " should show when " : " shows when ")
        + link.Describe(milestones.NameOf)
        + "."
        + (otherMod ? " Another mod sets this link." : "");

    internal static UiAct SetAct(string? block, MilestoneLink? link, MilestoneLink? present, Action set) =>
        ScenePatcherUi.Slot(
            SetLink,
            "Show the object from the selected moment on. The object stays in place.",
            block
                ?? (
                    link == null ? "Select a track segment and a moment first."
                    : MilestoneLink.Same(link, present) ? "The object already has this milestone link."
                    : null
                ),
            set,
            SupportedEdits.NameOf(EditKind.MilestoneLink)
        );

    internal static void Note(UIPanelBuilder builder, string text) =>
        ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(text) + "</style>");
}
