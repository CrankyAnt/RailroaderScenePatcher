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

    (ObjectSelection Of, string Change, int Frame, (string? Disable, string? Enable) Refusals)? activityRead;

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

    internal void DrawObject(UIPanelBuilder builder, ObjectSelection selection)
    {
        builder.AddSegmentedControlCompact(
            segments =>
            {
                foreach (var mode in SupportedEdits.AllObjectModes)
                    segments
                        .AddSegment(InspectorLayout.ObjectModeLabel(mode), false, () => { })
                        .Inactive(true)
                        .Tooltip(InspectorLayout.ObjectModeLabel(mode), EditReasons.SeveralSelected);
            },
            true
        );
        var placements = selection.Objects.Select(EnteredEdits.PivotValues).ToArray();
        var shown = Enumerable
            .Range(0, EnteredEditValues.AxisColumns.Length * 2)
            .Select(i => Shared(placements.Select(values => values[i])))
            .ToArray();
        void Values(string caption, string unit, int first) =>
            ui.ValueRow(
                builder,
                caption,
                unit,
                EnteredEditValues.AxisColumns,
                shown,
                first,
                EditReasons.SeveralSelected,
                null,
                _ => true
            );
        Values(EnteredEditValues.PivotPosition, EnteredEditValues.PlacementUnits[0], 0);
        builder.Spacer(6f);
        Values(EnteredEditValues.PlacementGroups[1], EnteredEditValues.PlacementUnits[1], 3);
        ScenePatcherUi
            .Field(
                builder,
                "Enabled",
                Shared(selection.Objects.Select(entry => LiveSceneReads.OwnActivity(entry) ? "Yes" : "No"))
            )
            .Tooltip("Enabled", "Whether the selected objects themselves are enabled.");
    }

    internal UiAct[] ObjectActs(ObjectSelection selection, InspectorSnapshot view)
    {
        var refusals = ActivityRefusals(selection, view);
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

    (string? Disable, string? Enable) ActivityRefusals(ObjectSelection selection, InspectorSnapshot view)
    {
        if (
            activityRead is { } read
            && ReferenceEquals(read.Of, selection)
            && read.Change == view.Save.Change.Stamp
            && Time.frameCount < read.Frame + RefusalFrames
        )
            return read.Refusals;
        string? disable = null,
            enable = null;
        foreach (var entry in selection.Objects)
        {
            var activity = SupportedEdits.Find(SupportedEdits.Of(entry, activityFacts(entry)), EditKind.Activity);
            var block = view.Inspected.EditBlock(entry);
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
        activityRead = (selection, view.Save.Change.Stamp, Time.frameCount, (disable, enable));
        return (disable, enable);
    }

    internal static UiAct[] FooterActs() =>
        new[]
        {
            ScenePatcherUi.Slot(DuplicateState.Label, DuplicateState.Tip, EditReasons.SeveralSelected, () => { }),
            InspectorLayout.RemoveModificationSlot("", EditReasons.SeveralSelected, () => { }),
        };
}
