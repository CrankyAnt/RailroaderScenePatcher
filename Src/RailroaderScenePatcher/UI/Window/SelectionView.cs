// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class SelectionView(
    ScenePatcherUi ui,
    InspectorActions act,
    OutlinerPanel outliner,
    Func<SceneObservation, SupportedEdits.Live> activityFacts
)
{
    const string Mixed = "Mixed";
    const int NamesShown = 20,
        RefusalFrames = 30;

    (ObjectSelection Of, string Change, int Frame, (string? Move, string? Disable, string? Enable) Refusals)? read;

    static string Shared(IEnumerable<string> values)
    {
        var different = values.Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return different.Length == 1 ? different[0] : Mixed;
    }

    string NameOf(SceneObservation entry) =>
        OutlinerGrouping.InspectorName(entry, act.Inventory(), outliner.TrackPoint);

    internal void DrawHeading(UIPanelBuilder builder, ObjectSelection selection)
    {
        var names = selection.Objects.Take(NamesShown).Select(NameOf).ToList();
        if (selection.Objects.Count > NamesShown)
            names.Add("and " + (selection.Objects.Count - NamesShown) + " more");
        ScenePatcherUi.HRow(
            builder,
            row =>
                ScenePatcherUi
                    .Heading(
                        row,
                        selection.Objects.Count + " objects selected",
                        "Selected objects",
                        String.Join("\n", names)
                    )
                    .EqualFlexibleWidth(0),
            ScenePatcherUi.RowHeight
        );
        ScenePatcherUi.Line(
            builder,
            "<style=Footnote>"
                + ScenePatcherUi.Literal(
                    Shared(
                        selection.Objects.Select(entry => InventoryPresentationState.ShownFamily(entry, false) ?? "")
                    )
                )
                + "</style>",
            "Category",
            "The category of the selected objects.",
            ScenePatcherUi.RowHeight
        );
    }

    internal void DrawObject(
        UIPanelBuilder builder,
        ObjectSelection selection,
        InspectorSnapshot view,
        ObjectMode shownMode,
        string[] entered
    )
    {
        var refusal = MoveRefusal(selection, view);
        var block = refusal ?? view.Save.EditBlock;
        builder.AddSegmentedControlCompact(
            segments =>
            {
                foreach (var mode in SupportedEdits.AllObjectModes)
                {
                    var chosen = mode;
                    var blocked = SupportedEdits.UsesGizmo(chosen) ? refusal : EditReasons.SeveralSelected;
                    segments
                        .AddSegment(
                            InspectorLayout.ObjectModeLabel(chosen),
                            refusal == null && shownMode == chosen,
                            ui.LivePresentation.Action(() =>
                            {
                                if (blocked == null)
                                    act.ChangeObjectMode(chosen);
                            })
                        )
                        .Inactive(blocked != null)
                        .Tooltip(
                            InspectorLayout.ObjectModeLabel(chosen),
                            SupportedEdits.ObjectModeTip(chosen, ModeDescription(chosen), blocked, block) ?? ""
                        );
                }
            },
            true
        );
        void Change(string caption, int first, string tip) =>
            ui.ValueRow(
                builder,
                caption,
                EnteredEditValues.PlacementUnits[first / 3],
                EnteredEditValues.AxisColumns,
                entered,
                first,
                block,
                tip,
                _ => true
            );
        Change(EnteredEditValues.MoveTogether, 0, "Move all selected objects this far along the map axis.");
        builder.Spacer(6f);
        Change(
            EnteredEditValues.TurnTogether,
            3,
            "Rotate the selected objects as a whole around their shared center. They keep their places relative to each other."
        );
        var placements = selection.Objects.Select(EnteredEdits.PivotValues).ToArray();
        var shown = Enumerable
            .Range(0, EnteredEditValues.AxisColumns.Length * 2)
            .Select(i => Shared(placements.Select(values => values[i])))
            .ToArray();
        void Values(string caption, int first) =>
            ScenePatcherUi.Field(
                builder,
                caption,
                EnteredEditValues.RunningLine(
                    EnteredEditValues.Axes,
                    shown.Skip(first).Take(EnteredEditValues.Axes.Length).ToArray(),
                    EnteredEditValues.PlacementUnits[first / 3]
                )
            );
        Values(EnteredEditValues.PivotPosition, 0);
        Values(EnteredEditValues.PlacementGroups[1], 3);
        ScenePatcherUi
            .Field(
                builder,
                "Enabled",
                Shared(selection.Objects.Select(entry => LiveSceneReads.OwnActivity(entry) ? "Yes" : "No"))
            )
            .Tooltip("Enabled", "Whether the selected objects themselves are enabled.");
    }

    static string? ModeDescription(ObjectMode mode) =>
        mode switch
        {
            ObjectMode.Move => "Move all selected objects with the Move gizmo in the world, or enter a distance below.",
            ObjectMode.Rotate =>
                "Rotate the selected objects as a whole with the Rotate gizmo in the world, or enter an angle below.",
            _ => null,
        };

    internal string? MoveRefusal(ObjectSelection selection, InspectorSnapshot view) => Refusals(selection, view).Move;

    internal UiAct[] ObjectActs(ObjectSelection selection, InspectorSnapshot view)
    {
        var refusals = Refusals(selection, view);
        var enabled = selection.Objects.Count(LiveSceneReads.OwnActivity);
        UiAct Act(string label, string tip, bool active, string? refusal) =>
            ScenePatcherUi.Slot(label, tip, view.Save.EditBlock ?? refusal, () =>
                act.EditTogether(PatcherBehaviour.ActivityPlace, label, SessionEdits.SetActivity(active))
            );
        return new[]
        {
            Act(
                "Disable",
                "Disable all selected objects.",
                false,
                enabled == 0 ? "All selected objects are already disabled." : refusals.Disable
            ),
            Act(
                "Enable",
                "Enable all selected objects, or remove this mod's disable setting so the map and game decide again. The game can still keep them switched off.",
                true,
                enabled == selection.Objects.Count ? "All selected objects are already enabled." : refusals.Enable
            ),
        };
    }

    (string? Move, string? Disable, string? Enable) Refusals(ObjectSelection selection, InspectorSnapshot view)
    {
        if (
            read is { } kept
            && ReferenceEquals(kept.Of, selection)
            && kept.Change == view.Save.Change.Stamp
            && Time.frameCount < kept.Frame + RefusalFrames
        )
            return kept.Refusals;
        string? move = null,
            disable = null,
            enable = null;
        foreach (var entry in selection.Objects)
        {
            var edits = SupportedEdits.Of(entry, activityFacts(entry));
            var activity = SupportedEdits.Find(edits, EditKind.Activity);
            var block = view.Inspected.EditBlock(entry);
            if (move == null && (SupportedEdits.Find(edits, EditKind.Move)?.Reason ?? block) is { } stays)
                move = EditReasons.NotPossibleFor(NameOf(entry), stays);
            if ((activity?.Reason ?? block) is not { } reason)
                continue;
            var named = EditReasons.NotPossibleFor(NameOf(entry), reason);
            var changes = block == null && activity is { Never: false };
            var enabled = LiveSceneReads.OwnActivity(entry);
            if (!changes || enabled)
                disable ??= named;
            if (!changes || !enabled)
                enable ??= named;
        }
        var refusals = (move, disable, enable);
        read = (selection, view.Save.Change.Stamp, Time.frameCount, refusals);
        return refusals;
    }

    internal static UiAct[] FooterActs() =>
        new[]
        {
            ScenePatcherUi.Slot(DuplicateState.Label, DuplicateState.Tip, EditReasons.SeveralSelected, () => { }),
            InspectorLayout.RemoveModificationSlot("", EditReasons.SeveralSelected, () => { }),
        };
}
