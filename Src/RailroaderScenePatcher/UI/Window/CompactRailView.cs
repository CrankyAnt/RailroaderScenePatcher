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
    // The content of the compact window: the command bands, the inspected object's heading, a few context lines for
    // the tab that is active in the full window, the message area, one action row and the outliner.
    // The rail follows the full window's tab or guided task; it has no tab strip of its own.
    internal sealed class CompactRailView {
        // What the rail shows for one tab or for the guided task.
        sealed class CompactView {
            internal string Title;
            internal Action<UIPanelBuilder> Context;
            internal Func<UiAct[]> Acts;
            // The context is a scroll view that takes the height the rail has left.
            internal bool Fills;
        }

        const string NoOwnPlacement = "This object has no placement of its own.";
        const string CoverageTip = ". Pick the start and the end of the circuit route in the world. In the full window, " +
            "check the island span and click Preview before you click Apply.";
        const string TrackPointTip = ". Moving the marker object won't change this point.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;

        internal CompactRailView(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
        }

        internal void Draw(UIPanelBuilder builder) {
            ui.ClearTyped();
            inspector.PlacementTab.Gizmo.ForgetLiveRows();
            inspector.Messages.ForgetDragLines();
            builder.ConfigureLayout(4f);
            var view = CurrentView();
            inspector.Bands.DrawLeft(builder, CompactRail.Width);
            inspector.Bands.DrawRight(builder);
            DrawHeading(builder, view);
            if (FillsRail(view)) view.Context(builder);
            else DrawContextBlock(builder, view);
            DrawFooter(builder, view);
            DrawOutlinerSection(builder);
            builder.Spacer(CompactRail.GripClearance);
        }

        internal void LogSwitch(string state) {
            var view = CurrentView();
            var tab = host.Guided.Enabled ? $"{view.Title} ({GuidedProgress()})" : view.Title;
            var selected = host.Inspected.Row;
            var inspected = selected == null ? "none" : $"{selected.DisplayName} ({selected.Identity.Path})";
            PatcherLog.Debug($"Compact window: {state}; tab={tab}; inspected={inspected}; pending world choice={PendingChoice()}");
        }

        string GuidedProgress() {
            if (host.Guided.Kind == null) return "Target";
            return $"{GuidedTaskPanel.Name(host.Guided.Kind.Value)}/{host.Guided.Step}";
        }

        string PendingChoice() {
            var pending = host.Input.Selection?.Pending;
            if (pending == null) return "no";
            var candidate = host.Input.Selection.Find(pending.Candidate) == null ? "none" : "clicked";
            return $"yes ({pending.Kind}, candidate {candidate})";
        }

        CompactView CurrentView() {
            if (host.Guided.Enabled) return new CompactView { Title = "Guided", Context = GuidedContext, Acts = GuidedActs };
            switch (inspector.ActiveTab) {
                case ScenePatcherUi.PlacementTab:
                    return new CompactView {
                        Title = "Placement",
                        Context = PlacementContext,
                        Acts = () => inspector.PlacementTab.Acts(),
                        Fills = true,
                    };
                case ScenePatcherUi.ConnectionsTab:
                    return new CompactView { Title = "Connections", Context = ConnectionsContext, Acts = ConnectionsActs };
                case ScenePatcherUi.ChangesTab:
                    return new CompactView { Title = "Changes", Context = ChangesContext, Acts = ChangesActs };
                default:
                    return new CompactView { Title = "Object", Context = ObjectContext, Acts = ObjectActs };
            }
        }

        bool FillsRail(CompactView view) => view.Fills && host.Inspected.Row != null;

        void DrawHeading(UIPanelBuilder builder, CompactView view) {
            var heading = inspector.Heading;
            ui.HRow(builder, row => {
                if (host.Inspected.Row == null) host.Duplicate.EmptyHeading(row).EqualFlexibleWidth(0);
                else heading.DrawName(row).EqualFlexibleWidth(0);
                DrawModeLabel(row, view);
            }, spacing: 0f);
            if (host.Inspected.Row != null) {
                heading.StateRow(builder, heading.State(), kind: true, ScenePatcherUi.RowHeight);
                return;
            }
            var instruction = DuplicateState.EmptyInstruction(host.Duplicate.CrossingNodeLabel());
            if (instruction != null) ScenePatcherUi.WrappedLine(builder, instruction);
        }

        // The name of the tab or mode the rail follows, at the right of the heading.
        void DrawModeLabel(UIPanelBuilder row, CompactView view) {
            var guided = host.Guided.Enabled;
            var text = guided
                ? $"<color={ScenePatcherUi.Blue}><b>Guided</b></color>"
                : $"<alpha=#99>{ScenePatcherUi.Literal(view.Title)}<alpha=#FF>";
            var title = guided ? "Guided mode" : "Active tab";
            var tip = guided
                ? "Switch to the full window to finish or leave the guided task."
                : $"Compact mode follows the {view.Title} tab. Switch to the full window to change tabs or modes.";
            var label = row.AddLabel(text, tmp => tmp.alignment = TextAlignmentOptions.Right)
                .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                .Height(ScenePatcherUi.RowHeight)
                .Tooltip(title, tip);
            label.Ensure<LayoutElement>().flexibleWidth = 0;
        }

        // The context lines, padded to the height of the usual number of lines so the rows below stay in place.
        void DrawContextBlock(UIPanelBuilder builder, CompactView view) {
            var block = builder.VStack(column => {
                column.ConfigureLayout(4f);
                if (host.Guided.Enabled || host.Inspected.Row != null) view.Context(column);
            });
            var padding = CompactRail.ContextPadding(block.childCount, ScenePatcherUi.LineHeight, 4f);
            if (padding > 0) builder.Spacer(padding);
        }

        // One context line; a line too long for the rail shortens, and its tooltip has the whole text.
        RectTransform ContextLine(UIPanelBuilder builder, string markup, string title, string tip) =>
            ui.Line(builder, markup, title, tip, ScenePatcherUi.LineHeight);

        // A context line that starts with a small caption.
        void CaptionedLine(UIPanelBuilder builder, string caption, string valueMarkup, string title, string tip) =>
            ContextLine(builder, $"<style=FieldLabel>{caption}</style> {valueMarkup}", title, tip);

        void FootnoteLine(UIPanelBuilder builder, string text) => ContextLine(builder, $"<style=Footnote>{text}</style>", null, null);

        void PlacementContext(UIPanelBuilder builder) {
            var outlinerHidden = !ui.Presentation.Rail.OutlinerShown;
            var minimumHeight = outlinerHidden ? CompactRail.PlacementCollapsedBody : CompactRail.PlacementBody;
            var body = ui.ScrollBody(
                builder, minimumHeight, inspector.PlacementTab.Draw,
                preferredHeight: CompactRail.PlacementBody, flexibleHeight: outlinerHidden ? 10000 : 0);
            WrapShortenedLines(body);
        }

        // The rail is narrow: a line of the Placement tab that would shorten with an ellipsis wraps instead.
        static void WrapShortenedLines(RectTransform body) {
            foreach (var text in body.GetComponentsInChildren<TMP_Text>(true)) {
                var shortens = text.overflowMode == TextOverflowModes.Ellipsis && text.textWrappingMode == TextWrappingModes.NoWrap;
                if (!shortens || text.GetComponentInParent<TMP_InputField>() != null) continue;
                text.overflowMode = TextOverflowModes.Overflow;
                text.textWrappingMode = TextWrappingModes.Normal;
                var layout = text.GetComponent<LayoutElement>();
                if (layout == null) continue;
                layout.minHeight = -1;
                layout.preferredHeight = -1;
            }
        }

        void ObjectContext(UIPanelBuilder builder) {
            // Origin and category share one line, so the compact context keeps its height.
            inspector.ObjectTab.DrawOrigin(builder, withCategory: true);
            // The group's name, as in the full view; Select group sits in the action row below.
            var (partOf, groupPath) = inspector.Group.PartLine();
            if (partOf != null) ContextLine(builder, ScenePatcherUi.Literal(partOf), "Group", groupPath);
            DrawPlacement(builder);
            var problems = host.Inspected.Row.Problems;
            if (problems.Count == 0) return;
            var more = problems.Count > 1 ? $" (+{problems.Count - 1} more)" : "";
            var markup = $"<color={ScenePatcherUi.Red}><b>Problem</b></color> {ScenePatcherUi.Literal(problems[0] + more)}";
            ContextLine(builder, markup, "Detected problems", String.Join("\n", problems));
        }

        void ConnectionsContext(UIPanelBuilder builder) {
            if (host.Inspected.IsStarter) DrawStarterLines(builder);
            else if (host.Inspected.HoldsConstructionSegments) SegmentsContext(builder);
            else if (CommandBand.EditsCoverage(host.Inspected.Row.Identity)) CoverageContext(builder);
            else BindingContext(builder);
        }

        void SegmentsContext(UIPanelBuilder builder) {
            var ids = host.Inspected.Row.ConnectionReferences
                .Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)
                .Select(reference => reference.Display(host.Scan.Inventory?.IsStale == true))
                .ToArray();
            var segments = ids.Length == 0 ? "None" : String.Join(", ", ids);
            var tip = $"Current construction segments: {segments}";
            CaptionedLine(builder, "SEGMENTS", ScenePatcherUi.Literal(segments), "Construction segments", tip);
            DrawPosition(builder);
        }

        // While a circuit is edited: its name and the next step of picking its route.
        void CoverageContext(UIPanelBuilder builder) {
            if (host.CrossingConnections.ActiveCircuit == null) {
                DrawPosition(builder);
                FootnoteLine(builder, "Switch to the full window to edit coverage.");
                return;
            }
            var circuit = host.CrossingConnections.ActiveCircuitName();
            var markup = $"<b>{ScenePatcherUi.Literal(circuit)}</b>";
            ContextLine(builder, markup, "Crossing coverage", $"Editing {circuit}{CoverageTip}");
            var step = host.CrossingConnections.NextStep();
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(step)).Tooltip("Circuit route", step);
        }

        void BindingContext(UIPanelBuilder builder) {
            DrawBinding(builder);
            if (host.Picked.Shown) DrawPickedLocation(builder, "PICKED");
            else if (host.Inspected.IsPad) DrawEnabled(builder);
            else DrawPosition(builder);
            if (!host.Inspected.IsPad) return;
            var length = host.Inspected.Row.PadLength;
            ui.Field(builder, "Pad length", length.HasValue ? $"{CrossingPadScene.DisplayLength(length)} m" : "Unknown");
        }

        void ChangesContext(UIPanelBuilder builder) {
            var badges = inspector.ModChanges.InspectedBadgeMarkup();
            CaptionedLine(builder, "THIS MOD", badges, "Object state", ModChangeState.StateTip);
            var drewChanges = host.Editor.Attachment != null && DrawChangedSettings(builder);
            if (!drewChanges) DrawPlacement(builder);
            if (!inspector.TerrainReadout.Applies) return;
            var (terrain, failed) = inspector.TerrainReadout.Line();
            var terrainMarkup = failed ? ScenePatcherUi.Tint(ScenePatcherUi.Red, terrain) : ScenePatcherUi.Literal(terrain);
            ContextLine(builder, terrainMarkup, "Terrain", terrain);
        }

        // The changed settings, including the modification of the group an unchanged part moves with; false when
        // there are none. At most two lines show: the second one counts the lines that are left out.
        bool DrawChangedSettings(UIPanelBuilder builder) {
            var lines = ChangeLines();
            if (lines == null || lines.Count == 0) return false;
            var all = String.Join("\n", lines);
            // Wrapped, so a long line such as a group's modification still shows its from and to values.
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(lines[0])).Tooltip("Changed settings", all);
            if (lines.Count == 1) return true;
            var second = lines.Count == 2 ? lines[1] : $"{lines[1]} (+{lines.Count - 2} more)";
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(second)).Tooltip("Changed settings", all);
            return true;
        }

        // Null when the session can't answer.
        IReadOnlyList<string> ChangeLines() {
            try {
                var selected = host.Inspected.Row;
                var inGroup = host.GroupPiece.Inspected(selected) != null;
                return GroupChanges.ChangeLines(host.Editor.Attachment.Session, host.Scan.Inventory?.Entries, selected, inGroup);
            } catch {
                return null;
            }
        }

        void GuidedContext(UIPanelBuilder builder) {
            var guided = host.Guided;
            var chosen = guided.Kind != null;
            var summary = chosen ? $"{GuidedTaskPanel.Name(guided.Kind.Value)} ({guided.Step})" : "No guided task selected";
            ContextLine(builder, $"<b>{ScenePatcherUi.Literal(summary)}</b>", "Guided task", summary);
            if (host.Inspected.Row != null) DrawPlacement(builder);
            if (guided.SnapValues) {
                var target = ReferenceReadout.Selection(host.Snapping.Prepared?.Identity, ReferenceStatus.Observed);
                CaptionedLine(builder, "SNAP TARGET", ScenePatcherUi.Literal(target), "Snap target", target);
            } else if (guided.TrackValues) {
                var draft = CompactRail.LocationText(guided.DraftFields, ReferenceStatus.Unverified);
                CaptionedLine(builder, "DRAFT LOCATION", ScenePatcherUi.Literal(draft), "Draft track location", draft);
            }
            FootnoteLine(builder, chosen ? "Switch to the full window to finish this guided task." : "Choose a task in the full window.");
        }

        // Where the object stands, in the lines its kind has: a starter marker shows its track point and location,
        // a crossing pad its binding, and every other object its position and rotation.
        void DrawPlacement(UIPanelBuilder builder) {
            if (host.Inspected.IsStarter) {
                DrawStarterLines(builder);
                return;
            }
            if (host.Inspected.IsPad) {
                DrawBinding(builder);
                DrawEnabled(builder);
                return;
            }
            var values = host.Fields.CurrentPlacement();
            if (values == null || values.Length < 6) {
                ContextLine(builder, ScenePatcherUi.Literal(NoOwnPlacement), "Placement", NoOwnPlacement);
                DrawEnabled(builder);
                return;
            }
            DrawPosition(builder);
            var rotation = CommandBand.RunningLine(CommandBand.Axes, values.Skip(3).Take(3).ToArray(), CommandBand.PlacementUnits[1]);
            CaptionedLine(builder, "ROTATION", ScenePatcherUi.Literal(rotation), "Rotation", $"Rotation in degrees: {rotation}.");
            DrawEnabled(builder);
        }

        // A member of a group shows the centre of its group as its position.
        void DrawPosition(UIPanelBuilder builder) {
            var values = host.Fields.CurrentPlacement();
            if (values == null || values.Length < 3) return;
            var position = CommandBand.RunningLine(CommandBand.Axes, values.Take(3).ToArray(), CommandBand.PlacementUnits[0]);
            var groupCenter = host.GroupPiece.Inspected(host.Inspected.Row) != null;
            var caption = CommandBand.PositionCaption(groupCenter);
            var tip = groupCenter
                ? $"{CommandBand.GroupCenterTip} Now: {position}."
                : $"Position in map coordinates: {position}.";
            CaptionedLine(builder, caption.ToUpperInvariant(), ScenePatcherUi.Literal(position), caption, tip);
        }

        void DrawBinding(UIPanelBuilder builder) {
            var binding = ui.StoredBindingReadout();
            var value = ScenePatcherUi.Literal(binding);
            if (host.Inspected.IsPad) {
                var tip = $"Track location: {binding}. Changing this binding rebuilds the pad at the new location.";
                CaptionedLine(builder, "PAD BINDING", value, "Crossing pad binding", tip);
            } else {
                var tip = $"Track location: {binding}. Changing a binding does not move the object.";
                CaptionedLine(builder, "TRACK BINDING", value, "Track binding", tip);
            }
        }

        // The track location the user picked in the world, which Set takes.
        void DrawPickedLocation(UIPanelBuilder builder, string caption) {
            var picked = CompactRail.LocationText(host.Fields.Binding, ReferenceStatus.Observed);
            var value = ScenePatcherUi.Tint(ScenePatcherUi.Green, picked);
            CaptionedLine(builder, caption, value, "Picked track location", $"Picked track location ready for Set: {picked}.");
        }

        void DrawStarterLines(UIPanelBuilder builder) {
            var point = host.Starter.TrackPoint();
            var pointText = point == null
                ? $"None ({host.Starter.FocusUnavailable() ?? StarterPlacements.NoTrackPoint})"
                : CommandBand.RunningLine(CommandBand.Axes, point.Select(CommandBand.Number).ToArray(), CommandBand.PlacementUnits[0]);
            var pointTip = $"Map coordinates where the start setup places the front of the car cut: {pointText}{TrackPointTip}";
            CaptionedLine(builder, "TRACK POINT", ScenePatcherUi.Literal(pointText), "Track point", pointTip);
            if (host.Picked.Shown) {
                DrawPickedLocation(builder, "PICKED LOCATION");
                return;
            }
            var location = ui.StoredBindingReadout();
            CaptionedLine(builder, "TRACK LOCATION", ScenePatcherUi.Literal(location), "Track location", $"Track binding: {location}.");
        }

        void DrawEnabled(UIPanelBuilder builder) {
            var enabled = inspector.Activity.EnabledText();
            var tip = $"Whether this object is active in the scene: {enabled}.";
            CaptionedLine(builder, "ENABLED", ScenePatcherUi.Literal(enabled), "Enabled", tip);
        }

        // Without the outliner, a context that fills the rail takes the height, so the message area keeps its own.
        void DrawFooter(UIPanelBuilder builder, CompactView view) {
            var area = inspector.Messages.Draw(builder, CompactRail.MessageHeight);
            area.flexibleHeight = ui.Presentation.Rail.OutlinerShown || !FillsRail(view) ? 10000 : 0;
            ui.ActionRow(builder, FooterActs(view), null);
        }

        // A pending world choice and a gizmo drag take over the action row, as they do in the full window.
        UiAct[] FooterActs(CompactView view) {
            var choosing = host.Input.Selection?.Pending != null;
            if (choosing || host.PlacementGizmo.Controller?.Active == true) return inspector.Footer.Acts();
            var nothingToActOn = host.Inspected.Row == null && !host.Guided.Enabled;
            return nothingToActOn ? Array.Empty<UiAct>() : view.Acts();
        }

        UiAct[] GuidedActs() => host.Guided.WorldActsInPlace(host.Requests.Pending ? "Wait for the scene check to finish." : null);

        // Duplicate needs the full window's form, so the rail leaves it out.
        UiAct[] ObjectActs() {
            var acts = inspector.ObjectTab.Acts().Where(act => act.Label != DuplicateState.Label).ToList();
            if (inspector.Group.HasGroup) acts.Add(inspector.Group.SelectAct());
            return acts.ToArray();
        }

        UiAct[] ConnectionsActs() {
            var tab = inspector.ConnectionsTab;
            var coverage = CommandBand.EditsCoverage(host.Inspected.Row.Identity);
            if (coverage && host.CrossingConnections.ActiveCircuit != null) return host.CrossingConnections.PickActs();
            if (coverage && host.Editor.Attachment != null) return tab.ReplacementActs();
            var holdsLocation = host.Inspected.IsStarter || host.Inspected.HoldsConstructionSegments || host.Inspected.HoldsBinding;
            if (!holdsLocation) return coverage ? tab.ReplacementActs() : Array.Empty<UiAct>();
            var row = tab.LocationActs(host.Blocks.EditBlock());
            return tab.ReplacementActs().Concat(new[] { row.Set, row.Pick }).ToArray();
        }

        UiAct[] ChangesActs() {
            var modification = inspector.Modification;
            return inspector.ChangesTab.Acts().Concat(new[] { modification.RecheckAct(), modification.GuideAct() }).ToArray();
        }

        // The object count with the active filter, the button that shows or hides the rows, and the rows.
        void DrawOutlinerSection(UIPanelBuilder builder) {
            builder.AddHRule();
            var outliner = host.Outliner;
            var rail = ui.Presentation.Rail;
            var filter = ActiveFilter();
            Func<string, string> countMarkup = summary => CountMarkup(summary, filter);
            var countTip = filter == null
                ? "Inactive loaded objects are included."
                : $"Active outliner filter: {filter}. Switch to the full window to change or reset the filter.";
            var open = rail.OutlinerShown;
            // The rows fill in the count when they are built; without rows the count comes from the tree.
            var count = open ? "" : countMarkup(outliner.Summary(outliner.BuildTree(out _)));
            TMP_Text countLine = null;
            ui.HRow(builder, row => {
                var countRect = ui.Line(row, count, "Objects", countTip, ScenePatcherUi.RowHeight);
                countRect.EqualFlexibleWidth(0);
                countLine = countRect.GetComponent<TMP_Text>() ?? countRect.GetComponentInChildren<TMP_Text>(true);
                DrawOutlinerToggle(row, open);
            });
            if (!open) return;
            var rows = builder.VStack(column => outliner.DrawRows(column, countLine, countMarkup)).gameObject.AddComponent<LayoutElement>();
            rows.minHeight = rail.OutlinerHeight;
            rows.preferredHeight = rail.OutlinerHeight;
            rows.flexibleHeight = 0;
            rows.flexibleWidth = 10000;
        }

        void DrawOutlinerToggle(UIPanelBuilder row, bool open) {
            var label = open ? "Hide outliner" : "Show outliner";
            var tip = open ? "Hide the outliner to leave more of the world in view." : "Show the outliner in the compact window.";
            var toggle = ui.Button(row, label, () => ui.Presentation.Rail.ToggleOutliner());
            ui.FitButton(toggle, "Hide outliner", "Show outliner");
            toggle.Tooltip(label, tip);
        }

        // The outliner's filter and search text as one phrase; null when the outliner lists every object.
        string ActiveFilter() {
            var parts = new List<string>();
            var filter = host.Outliner.Filter;
            var search = host.Outliner.SearchText;
            if (filter != OutlinerFilter.All) parts.Add(CompactRail.FilterName(filter));
            if (!String.IsNullOrEmpty(search)) parts.Add($"\"{search}\"");
            return parts.Count == 0 ? null : String.Join(", ", parts);
        }

        // A filtered count is amber and names the filter.
        static string CountMarkup(string summary, string filter) {
            var count = ScenePatcherUi.Literal(summary);
            if (filter == null) return $"<style=Footnote>{count}</style>";
            return $"<style=Footnote><color={ScenePatcherUi.Amber}>{count}</color> ({ScenePatcherUi.Literal(filter)})</style>";
        }
    }
}
