// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class CompactWindowView(
    ScenePatcherUi ui,
    InspectorLayout inspector,
    OutlinerPanel outliner,
    GuidedTaskPanel guided,
    CrossingConnectionsPanel crossing,
    Func<string?> crossingNodeLabel,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    WorldInteraction worldInteraction,
    Func<string[]> bindingFields,
    (
        Func<string[]?> CurrentPlacement,
        Func<bool> HoldsConstructionSegments,
        Func<bool> GroupCenter,
        Func<double[]?> TrackPoint,
        Func<string?> FocusUnavailable,
        Func<bool> Pending,
        Func<string?> EditBlock
    ) reads
)
{
    sealed class CompactView
    {
        internal string Title = "";
        internal Action<UIPanelBuilder> Context = _ => { };
        internal Func<UiAct[]> Acts = Array.Empty<UiAct>;
        internal bool Fills;
    }

    bool IsStarter => selected()?.Identity.Structure == StarterPlacementScene.Structure;
    bool IsPad => selected()?.Identity.Structure == CrossingPadScene.Structure;

    static string TitleOf(InspectorTab tab) =>
        tab switch
        {
            InspectorTab.Placement => "Placement",
            InspectorTab.Connections => "Connections",
            InspectorTab.Changes => "Changes",
            _ => "Object",
        };

    CompactView CurrentView()
    {
        if (guided.Enabled)
            return new CompactView
            {
                Title = "Guided",
                Context = GuidedContext,
                Acts = GuidedActs,
            };
        var tab = inspector.ActiveTab;
        var view = new CompactView { Title = TitleOf(tab) };
        if (selected() is not { } current)
            return view;
        switch (tab)
        {
            case InspectorTab.Placement:
                view.Context = PlacementContext;
                view.Acts = () => inspector.TabActs(InspectorTab.Placement);
                view.Fills = true;
                break;
            case InspectorTab.Connections:
                view.Context = builder => ConnectionsContext(builder, current);
                view.Acts = () => ConnectionsActs(current);
                break;
            case InspectorTab.Changes:
                view.Context = builder => ChangesContext(builder, current);
                view.Acts = ChangesActs;
                break;
            default:
                view.Context = builder => ObjectContext(builder, current);
                view.Acts = ObjectActs;
                break;
        }
        return view;
    }

    internal void Draw(UIPanelBuilder builder)
    {
        ui.ClearTyped();
        inspector.ResetLiveDragVisuals();
        builder.ConfigureLayout(4f);
        inspector.DrawLeftBand(builder, CompactWindowLayout.Width);
        inspector.DrawRightBand(builder);
        if (inspector.Managed is { } managed)
            DrawManaged(builder, managed);
        else
            DrawInspector(builder);
        DrawOutlinerSection(builder);
        builder.Spacer(CompactWindowLayout.GripClearance);
    }

    void DrawManaged(UIPanelBuilder builder, ManagedObject managed)
    {
        inspector.ObjectHeading(builder).Height(ScenePatcherUi.RowHeight);
        if (inspector.StateOf() is { } state)
            InspectorLayout.StateRow(builder, state, kind: true, ScenePatcherUi.RowHeight);
        inspector.DrawManaged(builder, managed, CompactWindowLayout.MessageHeight);
    }

    void DrawInspector(UIPanelBuilder builder)
    {
        var view = CurrentView();
        DrawHeading(builder, view);
        if (view.Fills)
            view.Context(builder);
        else
            DrawContextBlock(builder, view);
        DrawFooter(builder, view);
    }

    void DrawHeading(UIPanelBuilder builder, CompactView view)
    {
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                inspector.ObjectHeading(row).EqualFlexibleWidth(0);
                DrawModeLabel(row, view);
            },
            spacing: 0f
        );
        if (selected() == null)
        {
            var instruction = DuplicateState.EmptyInstruction(crossingNodeLabel());
            if (instruction != null)
                ScenePatcherUi.WrappedLine(builder, instruction);
        }
        else if (inspector.StateOf() is { } state)
            InspectorLayout.StateRow(builder, state, kind: true, ScenePatcherUi.RowHeight);
    }

    void DrawModeLabel(UIPanelBuilder row, CompactView view)
    {
        var inGuided = guided.Enabled;
        var text = inGuided
            ? "<color=" + ScenePatcherUi.Blue + "><b>Guided</b></color>"
            : "<alpha=#99>" + ScenePatcherUi.Literal(view.Title) + "<alpha=#FF>";
        var title = inGuided ? "Guided mode" : "Active tab";
        var tip = inGuided
            ? "Switch to the full window to finish or leave the guided task."
            : "Compact mode follows the " + view.Title + " tab. Switch to the full window to change tabs or modes.";
        var rect = row.AddLabel(text, label => label.alignment = TextAlignmentOptions.Right)
            .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
            .Height(ScenePatcherUi.RowHeight)
            .Tooltip(title, tip);
        rect.Ensure<LayoutElement>().flexibleWidth = 0;
    }

    static void DrawContextBlock(UIPanelBuilder builder, CompactView view)
    {
        var block = builder.VStack(column =>
        {
            column.ConfigureLayout(4f);
            view.Context(column);
        });
        var padding = CompactWindowLayout.ContextPadding(block.childCount, ScenePatcherUi.LineHeight, 4f);
        if (padding > 0)
            builder.Spacer(padding);
    }

    void PlacementContext(UIPanelBuilder builder)
    {
        var collapsed = !ui.LivePresentation.CompactOutlinerShown;
        var body = ui.ScrollBody(
            builder,
            collapsed ? CompactWindowLayout.PlacementCollapsedBody : CompactWindowLayout.PlacementBody,
            inspector.DrawPlacement,
            preferredHeight: CompactWindowLayout.PlacementBody,
            flexibleHeight: collapsed ? 10000 : 0
        );
        CompactWrapLines(body);
    }

    static void CompactWrapLines(RectTransform body)
    {
        foreach (var text in body.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text.overflowMode != TextOverflowModes.Ellipsis || text.textWrappingMode != TextWrappingModes.NoWrap)
                continue;
            if (text.GetComponentInParent<TMP_InputField>() != null)
                continue;
            text.overflowMode = TextOverflowModes.Overflow;
            text.textWrappingMode = TextWrappingModes.Normal;
            var layout = text.GetComponent<LayoutElement>();
            if (layout != null)
            {
                layout.minHeight = -1;
                layout.preferredHeight = -1;
            }
        }
    }

    void ObjectContext(UIPanelBuilder builder, SceneObservation selected)
    {
        inspector.DrawOrigin(builder, withCategory: true);
        var (partOf, groupPath) = inspector.PartLine();
        if (partOf != null)
            ScenePatcherUi.Line(builder, ScenePatcherUi.Literal(partOf), "Group", groupPath, ScenePatcherUi.LineHeight);
        HonestPlacement(builder, selected);
        var problems = inspector.ProblemsOf(selected);
        if (problems.Count == 0)
            return;
        var first = problems[0].Text;
        var suffix = problems.Count > 1 ? " (+" + (problems.Count - 1) + " more)" : "";
        ScenePatcherUi.Line(
            builder,
            "<color=" + ScenePatcherUi.Red + "><b>Problem</b></color> " + ScenePatcherUi.Literal(first + suffix),
            "Detected problems",
            String.Join("\n", problems.Select(problem => problem.Text)),
            ScenePatcherUi.LineHeight
        );
    }

    void ConnectionsContext(UIPanelBuilder builder, SceneObservation selected)
    {
        if (IsStarter)
            StarterLines(builder);
        else if (reads.HoldsConstructionSegments())
            SegmentsContext(builder, selected);
        else if (ObjectOperations.EditsCoverage(selected.Identity))
            CoverageContext(builder, selected);
        else
            BindingContext(builder, selected);
    }

    void SegmentsContext(UIPanelBuilder builder, SceneObservation selected)
    {
        var ids = selected
            .ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)
            .Select(reference => reference.Display(inventory()?.IsStale == true))
            .ToArray();
        var segments = ids.Length == 0 ? "None" : String.Join(", ", ids);
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>SEGMENTS</style> " + ScenePatcherUi.Literal(segments),
            "Construction segments",
            "Current construction segments: " + segments,
            ScenePatcherUi.LineHeight
        );
        PositionOnlyLine(builder);
    }

    void CoverageContext(UIPanelBuilder builder, SceneObservation selected)
    {
        if (crossing.EditorOpen)
        {
            var label = crossing.ActiveCircuitName(selected);
            ScenePatcherUi.Line(
                builder,
                "<b>" + ScenePatcherUi.Literal(label) + "</b>",
                "Crossing coverage",
                "Editing "
                    + label
                    + ". Pick the start and the end of the circuit route in the world. In the full window, check the island span and "
                    + "click Preview before you click Apply.",
                ScenePatcherUi.LineHeight
            );
            var step = crossing.NextStep().Text;
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(step)).Tooltip("Circuit route", step);
            ScenePatcherUi.WrappedLine(
                builder,
                "<style=Footnote>Switch to the full window for Preview, Apply, and Detection spans.</style>"
            );
        }
        else
        {
            PositionOnlyLine(builder);
            ScenePatcherUi.Line(
                builder,
                "<style=Footnote>Switch to the full window to edit coverage.</style>",
                null,
                null,
                ScenePatcherUi.LineHeight
            );
        }
    }

    void BindingContext(UIPanelBuilder builder, SceneObservation selected)
    {
        BindingLine(builder);
        if (worldInteraction.HasPickedBinding)
        {
            var pickedText = CompactWindowLayout.LocationText(bindingFields(), ReferenceStatus.Observed);
            ScenePatcherUi.Line(
                builder,
                "<style=FieldLabel>PICKED</style> " + ScenePatcherUi.Tint(ScenePatcherUi.Green, pickedText),
                "Picked track location",
                "Click Set to use this track location: " + pickedText + ".",
                ScenePatcherUi.LineHeight
            );
        }
        else if (IsPad)
            EnabledLine(builder, selected);
        else
            PositionOnlyLine(builder);
        if (IsPad)
            ScenePatcherUi.Field(
                builder,
                "Pad length",
                selected.PadLength.HasValue ? CrossingPadScene.DisplayLength(selected.PadLength) + " m" : "Unknown"
            );
    }

    void ChangesContext(UIPanelBuilder builder, SceneObservation selected)
    {
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>THIS MOD</style> "
                + inspector.ChangesBadge(inspector.IsChanged(selected), inspector.FailureOf(selected)),
            "Object state",
            InspectorLayout.ChangesStateTip,
            ScenePatcherUi.LineHeight
        );
        if (!(attachment() != null && ChangedSettings(builder, selected)))
            HonestPlacement(builder, selected);
        if (!inspector.HasTerrain)
            return;
        var terrain = inspector.TerrainLine(selected, out var failed);
        ScenePatcherUi.Line(
            builder,
            failed ? ScenePatcherUi.Tint(ScenePatcherUi.Red, terrain) : ScenePatcherUi.Literal(terrain),
            "Terrain",
            terrain,
            ScenePatcherUi.LineHeight
        );
    }

    bool ChangedSettings(UIPanelBuilder builder, SceneObservation selected)
    {
        var lines = inspector.ChangeLines(selected);
        if (lines.Count == 0)
            return false;
        var full = String.Join("\n", lines);
        ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(lines[0])).Tooltip("Changed settings", full);
        if (lines.Count > 1)
            ScenePatcherUi
                .WrappedLine(
                    builder,
                    ScenePatcherUi.Literal(
                        lines.Count == 2 ? lines[1] : lines[1] + " (+" + (lines.Count - 2) + " more)"
                    )
                )
                .Tooltip("Changed settings", full);
        return true;
    }

    void GuidedContext(UIPanelBuilder builder)
    {
        var summary =
            guided.Kind == null
                ? "No guided task selected"
                : GuidedTaskPanel.Name(guided.Kind.Value) + " (" + GuidedTaskPanel.StepTab(guided.Step) + ")";
        ScenePatcherUi.Line(
            builder,
            "<b>" + ScenePatcherUi.Literal(summary) + "</b>",
            "Guided task",
            summary,
            ScenePatcherUi.LineHeight
        );
        if (selected() is { } current)
            HonestPlacement(builder, current);
        if (guided.SnapValues)
        {
            var snapText = ReferenceReadout.Selection(
                worldInteraction.PreparedSnap?.Identity,
                ReferenceStatus.Observed
            );
            ScenePatcherUi.Line(
                builder,
                "<style=FieldLabel>SNAP TARGET</style> " + ScenePatcherUi.Literal(snapText),
                "Snap target",
                snapText,
                ScenePatcherUi.LineHeight
            );
        }
        else if (guided.TrackValues)
        {
            var draft = CompactWindowLayout.LocationText(guided.DraftFields, ReferenceStatus.Stored);
            ScenePatcherUi.Line(
                builder,
                "<style=FieldLabel>DRAFT LOCATION</style> " + ScenePatcherUi.Literal(draft),
                "Draft track location",
                draft,
                ScenePatcherUi.LineHeight
            );
        }
        if (guided.AppliedText is { } applied)
            ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(applied) + "</style>");
        else
            ScenePatcherUi.Line(
                builder,
                "<style=Footnote>"
                    + (
                        guided.Kind == null
                            ? "Choose a task in the full window."
                            : "Switch to the full window to finish this guided task."
                    )
                    + "</style>",
                null,
                null,
                ScenePatcherUi.LineHeight
            );
    }

    void BindingLine(UIPanelBuilder builder)
    {
        var bindingText = ui.StoredBindingReadout();
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>"
                + (IsPad ? "PAD BINDING" : "TRACK BINDING")
                + "</style> "
                + ScenePatcherUi.Literal(bindingText),
            IsPad ? "Crossing pad binding" : "Track binding",
            IsPad
                ? "Track location: " + bindingText + ". Changing this binding rebuilds the pad at the new location."
                : "Track location: " + bindingText + ". Changing a binding does not move the object.",
            ScenePatcherUi.LineHeight
        );
    }

    void HonestPlacement(UIPanelBuilder builder, SceneObservation selected)
    {
        if (IsStarter)
        {
            StarterLines(builder);
            return;
        }
        if (IsPad)
        {
            BindingLine(builder);
            EnabledLine(builder, selected);
            return;
        }
        var values = reads.CurrentPlacement();
        if (values == null || values.Length < 6)
        {
            ScenePatcherUi.Line(
                builder,
                ScenePatcherUi.Literal("This object has no placement of its own."),
                "Placement",
                "This object has no placement of its own.",
                ScenePatcherUi.LineHeight
            );
            EnabledLine(builder, selected);
            return;
        }
        PositionOnlyLine(builder);
        var rotation = EnteredEditValues.RunningLine(
            EnteredEditValues.Axes,
            values.Skip(3).Take(3).ToArray(),
            EnteredEditValues.PlacementUnits[1]
        );
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>ROTATION</style> " + ScenePatcherUi.Literal(rotation),
            "Rotation",
            "Rotation in degrees: " + rotation + ".",
            ScenePatcherUi.LineHeight
        );
        EnabledLine(builder, selected);
    }

    void PositionOnlyLine(UIPanelBuilder builder)
    {
        var values = reads.CurrentPlacement();
        if (values == null || values.Length < 3)
            return;
        var position = EnteredEditValues.RunningLine(
            EnteredEditValues.Axes,
            values.Take(3).ToArray(),
            EnteredEditValues.PlacementUnits[0]
        );
        var center = reads.GroupCenter();
        var caption = EnteredEditValues.PositionCaption(center);
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>" + caption.ToUpperInvariant() + "</style> " + ScenePatcherUi.Literal(position),
            caption,
            center
                ? EnteredEditValues.GroupCenterTip + " Now: " + position + "."
                : "Position in map coordinates: " + position + ".",
            ScenePatcherUi.LineHeight
        );
    }

    void StarterLines(UIPanelBuilder builder)
    {
        var point = reads.TrackPoint();
        var pointText =
            point == null
                ? "None (" + (reads.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) + ")"
                : EnteredEditValues.PositionLine(point);
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>TRACK POINT</style> " + ScenePatcherUi.Literal(pointText),
            "Track point",
            "Map coordinates where the start setup places the front of the car cut: "
                + pointText
                + ". Moving the marker object won't change this point.",
            ScenePatcherUi.LineHeight
        );
        var picked = worldInteraction.HasPickedBinding;
        var locationText = picked
            ? CompactWindowLayout.LocationText(bindingFields(), ReferenceStatus.Observed)
            : ui.StoredBindingReadout();
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>"
                + (picked ? "PICKED LOCATION" : "TRACK LOCATION")
                + "</style> "
                + (
                    picked
                        ? ScenePatcherUi.Tint(ScenePatcherUi.Green, locationText)
                        : ScenePatcherUi.Literal(locationText)
                ),
            picked ? "Picked track location" : "Track location",
            (picked ? "Click Set to use this track location: " : "Track binding: ") + locationText + ".",
            ScenePatcherUi.LineHeight
        );
    }

    static void EnabledLine(UIPanelBuilder builder, SceneObservation selected)
    {
        var text = InspectorLayout.EnabledText(selected);
        ScenePatcherUi.Line(
            builder,
            "<style=FieldLabel>ENABLED</style> " + ScenePatcherUi.Literal(text),
            "Enabled",
            InspectorLayout.EnabledTip + " Now: " + text + ".",
            ScenePatcherUi.LineHeight
        );
    }

    void DrawFooter(UIPanelBuilder builder, CompactView view)
    {
        var area = inspector.DrawMessages(builder, CompactWindowLayout.MessageHeight);
        area.flexibleHeight = ui.LivePresentation.CompactOutlinerShown || !view.Fills ? 10000 : 0;
        var acts =
            worldInteraction.Selection?.Pending != null || worldInteraction.GizmoActive
                ? inspector.FooterActs()
                : view.Acts();
        ui.ActionRow(builder, acts, null);
    }

    UiAct[] GuidedActs() => guided.WorldActsInPlace(reads.Pending() ? "Wait for the scene check to finish." : null);

    UiAct[] ObjectActs() =>
        inspector
            .TabActs(InspectorTab.Object, withDuplicate: false)
            .Concat(inspector.SelectedHasGroup ? new[] { inspector.SelectGroupAct() } : Array.Empty<UiAct>())
            .ToArray();

    UiAct[] ConnectionsActs(SceneObservation selected)
    {
        var coverage = ObjectOperations.EditsCoverage(selected.Identity);
        if (coverage && crossing.EditorOpen)
            return crossing.PickActs();
        if (coverage && attachment() != null)
            return inspector.ReplacementActs();
        if (!IsStarter && !reads.HoldsConstructionSegments() && !inspector.HoldsBinding)
            return coverage ? inspector.ReplacementActs() : Array.Empty<UiAct>();
        var row = inspector.TrackLocationActs(reads.EditBlock());
        return inspector.ReplacementActs().Concat(new[] { row.Set, row.Pick }).ToArray();
    }

    UiAct[] ChangesActs() =>
        inspector
            .TabActs(InspectorTab.Changes)
            .Concat(new[] { inspector.RecheckAct(), inspector.GuideAct() })
            .ToArray();

    void DrawOutlinerSection(UIPanelBuilder builder)
    {
        builder.AddHRule();
        var filter = outliner.SearchText;
        var outlinerFilter = outliner.Filter;
        var filtered = !String.IsNullOrEmpty(filter) || outlinerFilter != OutlinerFilter.All;
        var filterParts = new List<string>();
        if (outlinerFilter != OutlinerFilter.All)
            filterParts.Add(CompactWindowLayout.FilterName(outlinerFilter));
        if (!String.IsNullOrEmpty(filter))
            filterParts.Add("\"" + filter + "\"");
        Func<string, string> countMarkup = summary =>
            filtered
                ? "<style=Footnote><color="
                    + ScenePatcherUi.Amber
                    + ">"
                    + ScenePatcherUi.Literal(summary)
                    + "</color> ("
                    + ScenePatcherUi.Literal(String.Join(", ", filterParts))
                    + ")</style>"
                : "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>";
        var labelTip = filtered
            ? "Active outliner filter: "
                + String.Join(", ", filterParts)
                + ". Switch to the full window to change or reset the filter."
            : "Inactive loaded objects are included.";
        var open = ui.LivePresentation.CompactOutlinerShown;
        var initial = open ? "" : countMarkup(outliner.Summary(outliner.BuildTree(out _)));
        TMP_Text? countLine = null;
        ScenePatcherUi.HRow(builder, row =>
        {
            var countRect = ScenePatcherUi.Line(row, initial, "Objects", labelTip, ScenePatcherUi.RowHeight);
            countRect.EqualFlexibleWidth(0);
            var countText = countRect.GetComponent<TMP_Text>();
            countLine = countText == null ? countRect.GetComponentInChildren<TMP_Text>(true) : countText;
            var toggle = ui.Button(row, open ? "Hide outliner" : "Show outliner", () =>
                ui.LivePresentation.ToggleCompactOutliner()
            );
            ScenePatcherUi.FitButton(toggle, "Hide outliner", "Show outliner");
            toggle.Tooltip(
                open ? "Hide outliner" : "Show outliner",
                open
                    ? "Hide the outliner to leave more of the world in view."
                    : "Show the outliner in the compact window."
            );
        });
        if (!open)
            return;
        var rows = builder
            .VStack(column => outliner.DrawRows(column, countLine, countMarkup))
            .gameObject.AddComponent<LayoutElement>();
        rows.minHeight = rows.preferredHeight = ui.LivePresentation.CompactOutlinerHeight;
        rows.flexibleHeight = 0;
        rows.flexibleWidth = 10000;
    }

    internal void LogSwitch(string state)
    {
        var selection = worldInteraction.Selection;
        var view = CurrentView();
        var contextName = guided.Enabled
            ? view.Title
                + " ("
                + (guided.Kind == null ? "Target" : GuidedTaskPanel.Name(guided.Kind.Value) + "/" + guided.Step)
                + ")"
            : view.Title;
        PatcherLog.Debug(
            "Compact window: "
                + state
                + "; tab="
                + contextName
                + "; inspected="
                + (selected() is not { } current ? "none" : current.DisplayName + " (" + current.Identity.Path + ")")
                + "; pending world choice="
                + (
                    selection?.Pending is not { } pending
                        ? "no"
                        : "yes ("
                            + pending.Kind
                            + ", candidate "
                            + (selection.Find(pending.Candidate) == null ? "none" : "clicked")
                            + ")"
                )
        );
    }
}
