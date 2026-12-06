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
                ? "Guided mode is active. Switch to the full window to finish or leave the guided task."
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
            inspector.DrawOrigin(builder);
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
                var addition = host.CrossingConnections.ActiveAddition;
                var label = addition == null ? "Circuit " + circuit : "Detection addition " + addition;
                ui.Line(builder, "<b>" + ScenePatcherUi.Literal(label) + "</b>", "Crossing coverage", "Editing " + label + ". Choose the From end of each role in the world, then switch to the full window to set the To ends, preview, and apply.", ScenePatcherUi.LineHeight);
                var fields = host.CrossingConnections.FormValues;
                var roles = Enumerable.Range(0, CircuitCoverage.Roles.Length).Select(role => {
                    var from = fields[CoverageFormFields.First(role, false)]; var to = fields[CoverageFormFields.First(role, true)];
                    var distinct = new[] { from, to }.Where(id => !String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
                    var segments = distinct.Length == 0 ? "None" : String.Join(" to ", distinct.Select(id => ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Unverified)));
                    return CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + ": " + segments;
                }).ToArray();
                var roleDetails = String.Join("\n", roles);
                foreach (var role in roles) ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(role)).Tooltip("Role segments", roleDetails);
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
            if (changed && host.Attachment != null) ChangedSettings(builder);
            else HonestPlacement(builder);
            if (!inspector.HasTerrain) return;
            var terrain = inspector.TerrainLine(out var failed);
            ui.Line(builder, failed ? ScenePatcherUi.Tint(ScenePatcherUi.Red, terrain) : ScenePatcherUi.Literal(terrain), "Terrain", terrain, ScenePatcherUi.LineHeight);
        }

        void ChangedSettings(UIPanelBuilder builder) {
            IReadOnlyList<string> lines = null;
            try { lines = host.Attachment.Session.Changes(host.Selected.Identity); } catch { }
            if (lines == null || lines.Count == 0) return;
            var full = String.Join("\n", lines);
            ui.Line(builder, ScenePatcherUi.Literal(lines[0]), "Changed settings", full, ScenePatcherUi.LineHeight);
            if (lines.Count == 1) return;
            var second = lines.Count == 2 ? lines[1] : lines[1] + " (+" + (lines.Count - 2) + " more)";
            ui.Line(builder, ScenePatcherUi.Literal(second), "Changed settings", full, ScenePatcherUi.LineHeight);
        }

        void GuidedContext(UIPanelBuilder builder) {
            var summary = host.Guided.Kind == null ? "No task chosen yet" : GuidedTaskPanel.Name(host.Guided.Kind.Value) + " (" + host.Guided.Step + ")";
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
                host.IsPad ? "Track location: " + bindingText + ". The pad is generated along this binding and moves by it, not by its object position."
                    : "Track location: " + bindingText + ". Changing a binding does not move the object.", ScenePatcherUi.LineHeight);
        }

        void HonestPlacement(UIPanelBuilder builder) {
            if (host.IsStarter) { StarterLines(builder); return; }
            if (host.IsPad) { BindingLine(builder); EnabledLine(builder); return; }
            if (inspector.IsController) {
                ui.Line(builder, ScenePatcherUi.Literal("Construction controller: no editable placement or activity."), "Controller",
                    "This controller sets visibility from its construction segments on the Connections tab.", ScenePatcherUi.LineHeight);
                return;
            }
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
            ui.Line(builder, "<style=FieldLabel>POSITION</style> " + ScenePatcherUi.Literal(position), "Position", "Position in map coordinates: " + position + ".", ScenePatcherUi.LineHeight);
        }

        void StarterLines(UIPanelBuilder builder) {
            var point = host.InspectedTrackPoint();
            var pointText = point == null
                ? "None (" + (host.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) + ")"
                : CommandBand.RunningLine(CommandBand.Axes, point.Select(CommandBand.Number).ToArray(), CommandBand.PlacementUnits[0]);
            ui.Line(builder, "<style=FieldLabel>TRACK POINT</style> " + ScenePatcherUi.Literal(pointText), "Track point",
                "Where the start setup places the front of this marker's car cut, in map coordinates: " + pointText + ". The marker's object position is not used.", ScenePatcherUi.LineHeight);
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
            ui.ActionRow(builder, acts, null);
        }

        UiAct[] GuidedActs() => host.Guided.WorldActsInPlace(host.Requests.Pending ? "Wait for the scene check to finish." : null);

        UiAct[] ObjectActs() {
            var acts = new List<UiAct>(inspector.TabActs(ScenePatcherUi.ObjectTab).Where(act => act.Label != DuplicateState.Label));
            if (OutlinerGrouping.GroupPathOf(host.Inventory?.Entries, host.Selected) != null) acts.Add(inspector.SelectGroupAct());
            if (InventoryPresentationState.HeldBy(host.Selected) != null) acts.Add(inspector.SelectControllerAct());
            return acts.ToArray();
        }

        UiAct[] ConnectionsActs() {
            var coverage = CommandBand.EditsCoverage(host.Selected.Identity);
            if (coverage && host.CrossingConnections.ActiveCircuit != null)
                return Enumerable.Range(0, CircuitCoverage.Roles.Length).Select(role => inspector.CoverageRoleAct(role, CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]), inspector.CoveragePickBlock)).ToArray();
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
                toggle.Tooltip(open ? "Hide outliner" : "Show outliner", open ? "Hide the outliner to leave more of the world in view." : "Show the outliner in this rail.");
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
