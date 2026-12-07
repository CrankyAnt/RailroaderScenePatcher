// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    internal sealed class CompactRailView {
        sealed class CompactView {
            internal string Title;
            internal Action<UIPanelBuilder> Context;
            internal Func<UiAct[]> Acts;
            internal bool Fills;
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;

        internal CompactRailView(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host; this.ui = ui; this.inspector = inspector;
        }

        CompactView CurrentView() {
            if (host.Guided.Enabled) return new CompactView { Title = "Guided", Context = GuidedContext, Acts = GuidedActs };
            switch (inspector.ActiveTab) {
                case ScenePatcherUi.PlacementTab: return new CompactView { Title = "Placement", Context = PlacementContext, Acts = () => inspector.TabActs(ScenePatcherUi.PlacementTab), Fills = true };
                case ScenePatcherUi.ConnectionsTab: return new CompactView { Title = "Connections", Context = ConnectionsContext, Acts = ConnectionsActs };
                case ScenePatcherUi.ChangesTab: return new CompactView { Title = "Changes", Context = ChangesContext, Acts = ChangesActs };
                default: return new CompactView { Title = "Object", Context = ObjectContext, Acts = ObjectActs };
            }
        }

        internal void Draw(UIPanelBuilder builder) {
            ui.ClearTyped();
            inspector.ResetLiveDragVisuals();
            builder.ConfigureLayout(4f);
            var view = CurrentView();
            inspector.DrawLeftBand(builder, CompactRail.Width);
            inspector.DrawRightBand(builder);
            DrawHeading(builder, view);
            if (FillsRail(view)) view.Context(builder);
            else DrawContextBlock(builder, view);
            DrawFooter(builder, view);
            DrawOutlinerSection(builder);
            builder.Spacer(CompactRail.GripClearance);
        }

        void DrawHeading(UIPanelBuilder builder, CompactView view) {
            ui.HRow(builder, row => {
                if (host.Selected == null) host.Duplicate.EmptyHeading(row).EqualFlexibleWidth(0);
                else inspector.ObjectHeading(row).EqualFlexibleWidth(0);
                DrawModeLabel(row, view);
            }, spacing: 0f);
            var state = inspector.StateLine(out var states);
            if (host.Selected == null) {
                var instruction = DuplicateState.EmptyInstruction(host.Duplicate.CrossingNodeLabel());
                if (instruction != null) ScenePatcherUi.WrappedLine(builder, instruction);
            } else inspector.StateLineRow(builder, state, states);
        }

        void DrawModeLabel(UIPanelBuilder row, CompactView view) {
            var guided = host.Guided.Enabled;
            var text = guided ? "<color=" + ScenePatcherUi.Blue + "><b>Guided</b></color>" : "<alpha=#99>" + ScenePatcherUi.Literal(view.Title) + "<alpha=#FF>";
            var title = guided ? "Guided mode" : "Active tab";
            var tip = guided
                ? "Switch to the full window to finish or leave the guided task."
                : "Compact mode follows the " + view.Title + " tab. Switch to the full window to change tabs or modes.";
            var rect = row.AddLabel(text, label => label.alignment = TextAlignmentOptions.Right)
                .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap).Height(ScenePatcherUi.RowHeight).Tooltip(title, tip);
            rect.Ensure<LayoutElement>().flexibleWidth = 0;
        }

        void DrawContextBlock(UIPanelBuilder builder, CompactView view) {
            var block = builder.VStack(column => {
                column.ConfigureLayout(4f);
                if (host.Guided.Enabled || host.Selected != null) view.Context(column);
            });
            var padding = CompactRail.ContextPadding(block.childCount, ScenePatcherUi.LineHeight, 4f);
            if (padding > 0) builder.Spacer(padding);
        }

        void PlacementContext(UIPanelBuilder builder) {
            var collapsed = !ui.Presentation.CompactOutlinerShown;
            var minHeight = collapsed ? CompactRail.PlacementCollapsedBody : CompactRail.PlacementBody;
            var body = ui.ScrollBody(builder, minHeight, inspector.DrawPlacement,
                preferredHeight: CompactRail.PlacementBody, flexibleHeight: collapsed ? 10000 : 0);
            CompactWrapLines(body);
        }

        static void CompactWrapLines(RectTransform body) {
            foreach (var text in body.GetComponentsInChildren<TMP_Text>(true)) {
                if (text.overflowMode != TextOverflowModes.Ellipsis || text.textWrappingMode != TextWrappingModes.NoWrap) continue;
                if (text.GetComponentInParent<TMP_InputField>() != null) continue;
                text.overflowMode = TextOverflowModes.Overflow; text.textWrappingMode = TextWrappingModes.Normal;
                var layout = text.GetComponent<LayoutElement>();
                if (layout != null) { layout.minHeight = -1; layout.preferredHeight = -1; }
            }
        }

        void ObjectContext(UIPanelBuilder builder) {
            // Origin and category share one line, so the compact context keeps its height.
            inspector.DrawOrigin(builder, withCategory: true);
            // The group's name, as in the full view; Select group sits in the action row below.
            var (partOf, groupPath) = inspector.PartLine();
            if (partOf != null) ui.Line(builder, ScenePatcherUi.Literal(partOf), "Group", groupPath, ScenePatcherUi.LineHeight);
            HonestPlacement(builder);
            var selected = host.Selected;
            if (selected.Problems.Count == 0) return;
            var first = selected.Problems[0];
            var suffix = selected.Problems.Count > 1 ? " (+" + (selected.Problems.Count - 1) + " more)" : "";
            ui.Line(builder, "<color=" + ScenePatcherUi.Red + "><b>Problem</b></color> " + ScenePatcherUi.Literal(first + suffix),
                "Detected problems", String.Join("\n", selected.Problems), ScenePatcherUi.LineHeight);
        }

        void ConnectionsContext(UIPanelBuilder builder) {
            if (host.IsStarter) StarterLines(builder);
            else if (host.HoldsConstructionSegments) SegmentsContext(builder);
            else if (CommandBand.EditsCoverage(host.Selected.Identity)) CoverageContext(builder);
            else BindingContext(builder);
        }

        void SegmentsContext(UIPanelBuilder builder) {
            var ids = host.Selected.ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)
                .Select(reference => reference.Display(host.Inventory?.IsStale == true)).ToArray();
            var segments = ids.Length == 0 ? "None" : String.Join(", ", ids);
            ui.Line(builder, "<style=FieldLabel>SEGMENTS</style> " + ScenePatcherUi.Literal(segments), "Construction segments", "Current construction segments: " + segments, ScenePatcherUi.LineHeight);
            PositionOnlyLine(builder);
        }

        void CoverageContext(UIPanelBuilder builder) {
            var circuit = host.CrossingConnections.ActiveCircuit;
            if (circuit != null) {
                var label = host.CrossingConnections.ActiveCircuitName();
                ui.Line(builder, "<b>" + ScenePatcherUi.Literal(label) + "</b>", "Crossing coverage", "Editing " + label + ". Select the circuit route in the world. In the full window, check the island span and click Preview before you click Apply.", ScenePatcherUi.LineHeight);
                var route = host.CrossingConnections.RouteSummary();
                ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(route)).Tooltip("Circuit route", route);
            } else {
                PositionOnlyLine(builder);
                ui.Line(builder, "<style=Footnote>Switch to the full window to edit coverage.</style>", null, null, ScenePatcherUi.LineHeight);
            }
        }

        void BindingContext(UIPanelBuilder builder) {
            BindingLine(builder);
            if (host.HasPickedBinding) {
                var pickedText = CompactRail.LocationText(host.BindingFields, ReferenceStatus.Observed);
                ui.Line(builder, "<style=FieldLabel>PICKED</style> " + ScenePatcherUi.Tint(ScenePatcherUi.Green, pickedText), "Picked track location", "Picked track location ready for Set: " + pickedText + ".", ScenePatcherUi.LineHeight);
            } else if (host.IsPad) EnabledLine(builder);
            else PositionOnlyLine(builder);
            if (host.IsPad) {
                var length = host.Selected.PadLength;
                ui.Field(builder, "Pad length", length.HasValue ? CrossingPadScene.DisplayLength(length) + " m" : "Unknown");
            }
        }

        void ChangesContext(UIPanelBuilder builder) {
            var changed = inspector.IsChanged(host.Selected);
            var shownFailure = inspector.FailureOf(host.Selected);
            ui.Line(builder, "<style=FieldLabel>THIS MOD</style> " + inspector.ChangesBadge(changed, shownFailure), "Object state", InspectorLayout.ChangesStateTip, ScenePatcherUi.LineHeight);
            if (!(host.Attachment != null && ChangedSettings(builder))) HonestPlacement(builder);
            if (!inspector.HasTerrain) return;
            var terrain = inspector.TerrainLine(out var failed);
            ui.Line(builder, failed ? ScenePatcherUi.Tint(ScenePatcherUi.Red, terrain) : ScenePatcherUi.Literal(terrain), "Terrain", terrain, ScenePatcherUi.LineHeight);
        }

        // The changed settings, including the modification of the group an unchanged part moves with; false when there are none.
        bool ChangedSettings(UIPanelBuilder builder) {
            IReadOnlyList<string> lines = null;
            try { lines = InventoryPresentationState.ChangeLines(host.Attachment.Session, host.Inventory?.Entries, host.Selected, host.InspectedGroupPiece(host.Selected) != null); } catch { }
            if (lines == null || lines.Count == 0) return false;
            var full = String.Join("\n", lines);
            // Wrapped, so a long line such as a group's modification still shows its from and to values.
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(lines[0])).Tooltip("Changed settings", full);
            if (lines.Count == 1) return true;
            var second = lines.Count == 2 ? lines[1] : lines[1] + " (+" + (lines.Count - 2) + " more)";
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(second)).Tooltip("Changed settings", full);
            return true;
        }

        void GuidedContext(UIPanelBuilder builder) {
            var summary = host.Guided.Kind == null ? "No guided task selected" : GuidedTaskPanel.Name(host.Guided.Kind.Value) + " (" + host.Guided.Step + ")";
            ui.Line(builder, "<b>" + ScenePatcherUi.Literal(summary) + "</b>", "Guided task", summary, ScenePatcherUi.LineHeight);
            if (host.Selected != null) HonestPlacement(builder);
            if (host.Guided.SnapValues) {
                var snapText = ReferenceReadout.Selection(host.PreparedSnap?.Identity, ReferenceStatus.Observed);
                ui.Line(builder, "<style=FieldLabel>SNAP TARGET</style> " + ScenePatcherUi.Literal(snapText), "Snap target", snapText, ScenePatcherUi.LineHeight);
            } else if (host.Guided.TrackValues) {
                var draft = CompactRail.LocationText(host.Guided.DraftFields, ReferenceStatus.Unverified);
                ui.Line(builder, "<style=FieldLabel>DRAFT LOCATION</style> " + ScenePatcherUi.Literal(draft), "Draft track location", draft, ScenePatcherUi.LineHeight);
            }
            ui.Line(builder, "<style=Footnote>" + (host.Guided.Kind == null ? "Choose a task in the full window." : "Switch to the full window to finish this guided task.") + "</style>", null, null, ScenePatcherUi.LineHeight);
        }

        void BindingLine(UIPanelBuilder builder) {
            var bindingText = ui.StoredBindingReadout();
            ui.Line(builder, "<style=FieldLabel>" + (host.IsPad ? "PAD BINDING" : "TRACK BINDING") + "</style> " + ScenePatcherUi.Literal(bindingText),
                host.IsPad ? "Crossing pad binding" : "Track binding",
                host.IsPad ? "Track location: " + bindingText + ". Changing this binding rebuilds the pad at the new location."
                    : "Track location: " + bindingText + ". Changing a binding does not move the object.", ScenePatcherUi.LineHeight);
        }

        void HonestPlacement(UIPanelBuilder builder) {
            if (host.IsStarter) { StarterLines(builder); return; }
            if (host.IsPad) { BindingLine(builder); EnabledLine(builder); return; }
            var values = host.CurrentPlacement();
            if (values == null || values.Length < 6) {
                ui.Line(builder, ScenePatcherUi.Literal("This object has no placement of its own."), "Placement", "This object has no placement of its own.", ScenePatcherUi.LineHeight);
                EnabledLine(builder);
                return;
            }
            PositionOnlyLine(builder);
            var rotation = CommandBand.RunningLine(CommandBand.Axes, values.Skip(3).Take(3).ToArray(), CommandBand.PlacementUnits[1]);
            ui.Line(builder, "<style=FieldLabel>ROTATION</style> " + ScenePatcherUi.Literal(rotation), "Rotation", "Rotation in degrees: " + rotation + ".", ScenePatcherUi.LineHeight);
            EnabledLine(builder);
        }

        void PositionOnlyLine(UIPanelBuilder builder) {
            var values = host.CurrentPlacement();
            if (values == null || values.Length < 3) return;
            var position = CommandBand.RunningLine(CommandBand.Axes, values.Take(3).ToArray(), CommandBand.PlacementUnits[0]);
            var center = host.InspectedGroupPiece(host.Selected) != null;
            var caption = CommandBand.PositionCaption(center);
            ui.Line(builder, "<style=FieldLabel>" + caption.ToUpperInvariant() + "</style> " + ScenePatcherUi.Literal(position), caption,
                center ? CommandBand.GroupCenterTip + " Now: " + position + "." : "Position in map coordinates: " + position + ".", ScenePatcherUi.LineHeight);
        }

        void StarterLines(UIPanelBuilder builder) {
            var point = host.InspectedTrackPoint();
            var pointText = point == null
                ? "None (" + (host.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) + ")"
                : CommandBand.RunningLine(CommandBand.Axes, point.Select(CommandBand.Number).ToArray(), CommandBand.PlacementUnits[0]);
            ui.Line(builder, "<style=FieldLabel>TRACK POINT</style> " + ScenePatcherUi.Literal(pointText), "Track point",
                "Map coordinates where the start setup places the front of the car cut: " + pointText + ". Moving the marker object won't change this point.", ScenePatcherUi.LineHeight);
            var picked = host.HasPickedBinding;
            var locationText = picked ? CompactRail.LocationText(host.BindingFields, ReferenceStatus.Observed) : ui.StoredBindingReadout();
            ui.Line(builder, "<style=FieldLabel>" + (picked ? "PICKED LOCATION" : "TRACK LOCATION") + "</style> " + (picked ? ScenePatcherUi.Tint(ScenePatcherUi.Green, locationText) : ScenePatcherUi.Literal(locationText)),
                picked ? "Picked track location" : "Track location",
                (picked ? "Picked track location ready for Set: " : "Stored track binding: ") + locationText + ".", ScenePatcherUi.LineHeight);
        }

        void EnabledLine(UIPanelBuilder builder) {
            var text = inspector.EnabledText();
            ui.Line(builder, "<style=FieldLabel>ENABLED</style> " + ScenePatcherUi.Literal(text), "Enabled", "Whether this object is active in the scene: " + text + ".", ScenePatcherUi.LineHeight);
        }

        bool FillsRail(CompactView view) => view.Fills && host.Selected != null;

        void DrawFooter(UIPanelBuilder builder, CompactView view) {
            var area = inspector.DrawMessages(builder, CompactRail.MessageHeight);
            area.flexibleHeight = ui.Presentation.CompactOutlinerShown || !FillsRail(view) ? 10000 : 0;
            var acts = host.Selection?.Pending != null || host.Gizmo?.Active == true ? inspector.FooterActs()
                : host.Selected == null && !host.Guided.Enabled ? Array.Empty<UiAct>() : view.Acts();
            // While the circuit route is picked, Finish route takes the place of Cancel: both end the world choice, and the route text names Finish route.
            if (host.Selection?.Pending != null && host.CrossingConnections.PickingRoute)
                acts = acts.Select(act => act.Label == "Cancel" ? host.CrossingConnections.RouteAct() : act).ToArray();
            ui.ActionRow(builder, acts, null);
        }

        UiAct[] GuidedActs() => host.Guided.WorldActsInPlace(host.Requests.Pending ? "Wait for the scene check to finish." : null);

        UiAct[] ObjectActs() {
            var acts = new List<UiAct>(inspector.TabActs(ScenePatcherUi.ObjectTab).Where(act => act.Label != DuplicateState.Label));
            if (inspector.SelectedHasGroup) acts.Add(inspector.SelectGroupAct());
            return acts.ToArray();
        }

        UiAct[] ConnectionsActs() {
            var coverage = CommandBand.EditsCoverage(host.Selected.Identity);
            if (coverage && host.CrossingConnections.ActiveCircuit != null)
                return new[] { host.CrossingConnections.RouteAct(), host.CrossingConnections.IslandAct() };
            if (coverage && host.Attachment != null) return inspector.ReplacementActs();
            if (!host.IsStarter && !host.HoldsConstructionSegments && !inspector.HoldsBinding) return coverage ? inspector.ReplacementActs() : Array.Empty<UiAct>();
            var row = inspector.TrackLocationActs(host.EditBlock());
            return inspector.ReplacementActs().Concat(new[] { row.Set, row.Pick }).ToArray();
        }

        UiAct[] ChangesActs() => inspector.TabActs(ScenePatcherUi.ChangesTab).Concat(new[] { inspector.RecheckAct(), inspector.GuideAct() }).ToArray();

        void DrawOutlinerSection(UIPanelBuilder builder) {
            builder.AddHRule();
            var filter = host.Outliner.SearchText;
            var outlinerFilter = host.Outliner.Filter;
            var filtered = !String.IsNullOrEmpty(filter) || outlinerFilter != OutlinerFilter.All;
            var filterParts = new List<string>();
            if (outlinerFilter != OutlinerFilter.All) filterParts.Add(CompactRail.FilterName(outlinerFilter));
            if (!String.IsNullOrEmpty(filter)) filterParts.Add("\"" + filter + "\"");
            Func<string, string> countMarkup = summary => filtered
                ? "<style=Footnote><color=" + ScenePatcherUi.Amber + ">" + ScenePatcherUi.Literal(summary) + "</color> (" + ScenePatcherUi.Literal(String.Join(", ", filterParts)) + ")</style>"
                : "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>";
            var labelTip = filtered
                ? "Active outliner filter: " + String.Join(", ", filterParts) + ". Switch to the full window to change or reset the filter."
                : "Inactive loaded objects are included.";
            var open = ui.Presentation.CompactOutlinerShown;
            var initial = open ? "" : countMarkup(host.Outliner.Summary(host.Outliner.BuildTree(out _)));
            TMP_Text countLine = null;
            ui.HRow(builder, row => {
                var countRect = ui.Line(row, initial, "Objects", labelTip, ScenePatcherUi.RowHeight);
                countRect.EqualFlexibleWidth(0);
                countLine = countRect.GetComponent<TMP_Text>() ?? countRect.GetComponentInChildren<TMP_Text>(true);
                var toggle = ui.Button(row, open ? "Hide outliner" : "Show outliner", () => ui.Presentation.ToggleCompactOutliner());
                ui.FitButton(toggle, "Hide outliner", "Show outliner");
                toggle.Tooltip(open ? "Hide outliner" : "Show outliner", open ? "Hide the outliner to leave more of the world in view." : "Show the outliner in the compact window.");
            });
            if (!open) return;
            var outliner = builder.VStack(column => host.Outliner.DrawRows(column, countLine, countMarkup)).gameObject.AddComponent<LayoutElement>();
            outliner.minHeight = outliner.preferredHeight = ui.Presentation.CompactOutlinerHeight;
            outliner.flexibleHeight = 0; outliner.flexibleWidth = 10000;
        }

        internal void LogSwitch(string state) {
            var pending = host.Selection?.Pending;
            var view = CurrentView();
            var contextName = host.Guided.Enabled ? view.Title + " (" + (host.Guided.Kind == null ? "Target" : GuidedTaskPanel.Name(host.Guided.Kind.Value) + "/" + host.Guided.Step) + ")" : view.Title;
            PatcherLog.Debug("Compact window: " + state + "; tab=" + contextName +
                "; inspected=" + (host.Selected == null ? "none" : host.Selected.DisplayName + " (" + host.Selected.Identity.Path + ")") +
                "; pending world choice=" + (pending == null ? "no" : "yes (" + pending.Kind + ", candidate " + (host.Selection.Find(pending.Candidate) == null ? "none" : "clicked") + ")"));
        }
    }
}
