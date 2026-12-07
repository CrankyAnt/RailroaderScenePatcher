// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    // What a world click in the circuit editor is for: one end of the circuit route, or the place of the island span.
    internal enum CoveragePick { Start, End, Island }

    internal sealed class CrossingConnectionsPanel {
        sealed class CrossingConnectionsState {
            internal string Circuit;
            internal bool EquipmentOpen;
            internal readonly HashSet<string> Details = new HashSet<string>(StringComparer.Ordinal);
        }

        sealed class PreparedCoverage {
            internal string Circuit, Addition, Stamp;
            internal CircuitCoverage Value;
            internal CoveragePreview Preview;
            internal CoverageRoutes Routes;
            internal IReadOnlyList<string> Warnings = Array.Empty<string>();
            string draft;
            internal void CaptureDraft(string stamp) => draft = stamp;
            internal bool Matches(string stamp) => draft == stamp && (Routes == null || Routes.Current);
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly ConditionalWeakTable<object, CrossingConnectionsState> states = new ConditionalWeakTable<object, CrossingConnectionsState>();
        readonly CircuitDraft draft = new CircuitDraft();

        string coverageCircuit, coverageAddition, newAddition = "";
        CoveragePick? choosing;
        bool discardOpen, editorDetached;
        object editorOwner;
        ConfirmedSelection coveragePick;
        PreparedCoverage preparedCoverage;
        CoverageRoutes appliedRoutes, draftRoutes;
        string draftRoutesStamp;
        IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> endMarks;
        int endMarksRevision = -1;

        internal CrossingConnectionsPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        CrossingConnectionsState State => host.Selected == null ? null : states.GetValue(host.Selected.Handle, _ => new CrossingConnectionsState());
        internal string SelectedCircuit => State?.Circuit;
        internal string ActiveCircuit => coverageCircuit;
        internal string ActiveAddition => coverageAddition;
        internal CoveragePick? Choosing { get => choosing; set => choosing = value; }
        internal string PreviewSnapshot => draft.Revision + (preparedCoverage == null ? "" : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error);

        bool DraftDirty => coverageCircuit != null && (!String.IsNullOrEmpty(newAddition) || draft.Changed);
        bool DetachPrepared => preparedCoverage?.Circuit == coverageCircuit && preparedCoverage?.Value?.Kind == CircuitKind.Detached &&
            preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged && preparedCoverage.Matches(draft.Stamp) &&
            preparedCoverage.Stamp == host.Editor.ChangeStamp();

        internal void ClearCircuitSelection() { coverageCircuit = coverageAddition = null; }
        internal void ResetPreview() { choosing = null; preparedCoverage = null; appliedRoutes = null; }

        internal void ShowAppliedRoutes(object target, string circuit) =>
            appliedRoutes = CoverageRoutes.Read(host.World.CrossingCoverageScene, target, circuit, CommandBand.WorldMark.Relation);

        internal CoverageRoutes ShownRoutes() {
            if (host.Inspector.ActiveTab != ScenePatcherUi.ConnectionsTab || host.FilePanel.Locked || host.Guided.Enabled || host.Scan.Inventory?.IsStale == true) return null;
            // The compact window is where the modder picks in the world, so the picked route shows there too.
            var full = !host.Window.Presentation.Rail.Compact;
            if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null) {
                if (coverageCircuit != null) preparedCoverage.Routes.EndMarks = EndMarks();
                return preparedCoverage.Routes;
            }
            if (coverageCircuit != null) return DraftRoutes();
            return full && appliedRoutes?.Current == true ? appliedRoutes : null;
        }

        // The thin line on the track before Preview: the circuit route with its island span, and a mark at each picked end.
        CoverageRoutes DraftRoutes() {
            var stamp = draft.Stamp;
            if (draftRoutesStamp == stamp && draftRoutes?.Current != false) return draftRoutes;
            draftRoutesStamp = stamp;
            var route = draft.Route;
            var island = route == null ? null : draft.EnteredIsland;
            var islandStretches = island == null ? null : route.Stretches(Math.Max(0, island.From), Math.Min(route.Length, island.To));
            draftRoutes = CoverageRoutes.Draft(route?.Stretches(0, route.Length), islandStretches, EndMarks());
            return draftRoutes;
        }

        // A bar across the track at each picked end, so the modder sees in the world which end is which.
        IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks() {
            if (endMarks != null && endMarksRevision == draft.Revision) return endMarks;
            endMarksRevision = draft.Revision;
            var marks = new List<(IReadOnlyList<Vector3>, Color)>();
            foreach (var (at, color) in new[] { (draft.Start, CoverageRoutes.StartColor), (draft.End, CoverageRoutes.EndColor) }) {
                var mark = at == null ? null : CoverageRoutes.EndMark(host.World.TrackPoses, at);
                if (mark != null) marks.Add((mark, color));
            }
            endMarks = marks;
            return endMarks;
        }

        CrossingCoverage ReadCoverage(out string reason) {
            reason = null;
            if (host.Editor.Attachment == null) return null;
            try { return host.Editor.Attachment.Session.Coverages.Current(host.Selected.Identity); }
            catch (Exception e) { reason = PatcherLog.Reason(e, useBaseException: true); return null; }
        }

        ReferenceStatus RefStatus(ReferenceKind kind, string id) => host.Selected.CoverageStatus(kind, id, host.Scan.Inventory?.IsStale == true);

        (SceneObservation Entry, string Name, string Path, string Id)[] CoverageSpans(string key, bool map = true) {
            if (host.World.CrossingCoverageScene == null) return Array.Empty<(SceneObservation, string, string, string)>();
            try {
                return host.World.CrossingCoverageScene.CircuitSpanReferences(host.Selected.Handle, key, map).Select(span => {
                    var component = span.Handle as Component;
                    var entry = component == null ? null : host.Scan.Inventory?.Entries.FirstOrDefault(e =>
                        ReferenceEquals(e.Handle, component.gameObject) && e.Family == SceneFamilies.TrackSpan);
                    var path = component == null ? null : component.gameObject.scene.name + "/" + SceneHierarchy.PathOf(component.transform);
                    return (entry, entry == null ? component?.name : InventoryPresentationState.Name(entry), path, span.Id);
                }).ToArray();
            } catch (Exception) { return Array.Empty<(SceneObservation, string, string, string)>(); }
        }

        Dictionary<string, string> CoverageNames(CrossingCoverage current) {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            if (current == null) return names;
            var native = current.Circuits.Where(c => c.Value.Kind != CircuitKind.Added)
                .Select(c => (c.Key, Island: CoverageSpans(c.Key).ElementAtOrDefault(1))).ToArray();
            for (var i = 0; i < native.Length; i++) {
                var (key, island) = native[i];
                var duplicate = island.Name == null ? Array.Empty<string>() : native.Where(other => other.Key != key &&
                    other.Island.Name == island.Name).Select(other => other.Island.Path).ToArray();
                var qualifier = duplicate.Length == 0 ? null : duplicate.Contains(island.Path) ? island.Path + " / " + island.Id : island.Path;
                names[key] = ReferenceReadout.Circuit(key, RefStatus(ReferenceKind.Span, key), island.Name, qualifier, i + 1);
            }
            foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
                names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
            return names;
        }

        // The name the editor's circuit has in both windows: the circuit's name, or the detection addition with its ID.
        internal string ActiveCircuitName() => coverageCircuit == null ? null : coverageAddition == "" ? "Add detection"
            : coverageAddition != null ? "Detection addition " + coverageAddition : CoverageName(coverageCircuit, ReadCoverage(out _));

        string CoverageName(string key, CrossingCoverage current) => CoverageNames(current).TryGetValue(key, out var name)
            ? name : ReferenceReadout.Circuit(key, RefStatus(ReferenceKind.Span, key));

        internal void Draw(UIPanelBuilder builder) {
            var current = ReadCoverage(out var reason);
            if (coverageCircuit != null) { DrawCircuitEditor(builder, current); return; }

            ui.Section(builder, "At this crossing", false);
            ui.Section(builder, "Crossing coverage", false);
            var state = State;
            if (reason != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, "Coverage unavailable: " + reason));
            if (current != null) {
                if (current.Circuits.Count == 0) ui.PlainLabel(builder, "No detection yet");
                if (state.Circuit != null && current[state.Circuit] == null) state.Circuit = null;
                if (current.Circuits.Count == 1) state.Circuit = current.Circuits[0].Key;
                var names = CoverageNames(current);
                foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                    DrawCircuitSummary(builder, state, circuit.Key, names[circuit.Key], circuit.Value);
                if (current.Residue.Count > 0)
                    builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Owned spans left by an incomplete cleanup: " + String.Join(", ", current.Residue) + ". Click Recheck."));
            }
            DrawMapEquipment(builder, state);
            ui.Section(builder, "Change this crossing");
            DrawLaunchers(builder, current, reason);
            host.Inspector.Bell.Draw(builder);

            var bindings = host.Selected.Bindings.Where(line => !StarterReaders.IsReader(line) && !IsCircuitBinding(line));
            var references = host.Selected.ConnectionReferences.Where(r => !r.Caption.StartsWith("Circuit ", StringComparison.Ordinal));
            ui.ObservedBindings(builder, references, bindings);
        }

        static bool IsCircuitBinding(string line) => line.StartsWith("Circuit ", StringComparison.Ordinal) &&
            CircuitCoverage.Roles.Any(role => line.IndexOf(" " + role + "=", StringComparison.Ordinal) >= 0);

        void DrawCircuitSummary(UIPanelBuilder builder, CrossingConnectionsState state, string key, string name, CircuitCoverage value, bool detachPrepared = false) {
            var detached = detachPrepared || value.Kind == CircuitKind.Detached;
            var tip = detachPrepared ? "Click Apply to detach this circuit."
                : detached ? "This circuit is detached. Expand Details to see its map spans." : "Show where this circuit detects trains.";
            ui.HRow(builder, row => {
                var button = ui.Button(row, name, () => {
                    state.Circuit = key;
                    appliedRoutes = null;
                    if (!detached) ShowAppliedRoutes(host.Selected.Handle, key);
                    ui.Presentation.RequestRefresh();
                }).Tooltip(name, tip);
                button.RectTransform.FlexibleWidth();
                var nativeButton = button.RectTransform.GetComponentInChildren<Button>();
                var colors = nativeButton.colors;
                if (state.Circuit == key) { colors.normalColor = colors.pressedColor; nativeButton.colors = colors; }
            });
            var status = detached ? "Detached" : value.Kind == CircuitKind.Native ? "Map spans" : "Selected tracks";
            if (DetectionAddition.TryRead(key, out var owner, out _) && owner.Length != 0)
                status += " · Added by " + owner + (OwnDetection(key) ? "" : ". Read only.");
            var spans = SpansSummary(value.CurrentRanges ?? value.SpanRanges);
            if (spans != null) status += " · " + spans;
            var expanded = state.Details.Contains(key);
            // The status wraps on its own line, so the Details toggle stays inside the window at the default width.
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(status));
            ui.DisclosureSection(builder, "Details", expanded, () => {
                if (expanded) state.Details.Remove(key); else state.Details.Add(key);
            }, divider: false);
            if (expanded) DrawCircuitDetails(builder, key, value);
        }

        static ICircuitRoutes LiveRoutes() {
            try { return CrossingDetectionTrack.Routes(); } catch (Exception) { return null; }
        }

        // A span's role with the length of track it covers, such as "Island (8.33 m)"; the role alone where the track gives no length.
        static string RoleWithLength(int role, SpanRange range, ICircuitRoutes routes) {
            var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
            var length = range == null ? null : CircuitSpans.Length(range, routes);
            return length == null ? caption : caption + " (" + ReferenceReadout.Metres(Math.Round(length.Value, 2)) + ")";
        }

        // Which spans a circuit has, for its collapsed Details line, such as "3 spans, island 8.33 m".
        static string SpansSummary(IReadOnlyList<SpanRange> ranges) {
            if (ranges == null || ranges.Count == 0) return null;
            var summary = ranges.Count + (ranges.Count == 1 ? " span" : " spans");
            var island = Array.IndexOf(CircuitCoverage.Roles, "island");
            var length = island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()) : null;
            return length == null ? summary : summary + ", island " + ReferenceReadout.Metres(Math.Round(length.Value, 2));
        }

        void DrawCircuitDetails(UIPanelBuilder builder, string key, CircuitCoverage value) {
            var spans = CoverageSpans(key);
            var selectedSpans = value.Kind == CircuitKind.Added || value.Kind == CircuitKind.Tracks ? CoverageSpans(key, map: false) : null;
            var ranges = value.CurrentRanges ?? value.SpanRanges;
            var routes = ranges == null ? null : LiveRoutes();
            for (var i = 0; i < CircuitCoverage.Roles.Length; i++) {
                var span = spans.ElementAtOrDefault(i);
                var current = selectedSpans == null ? default : selectedSpans.ElementAtOrDefault(i);
                var role = ranges == null ? CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]) : RoleWithLength(i, ranges.ElementAtOrDefault(i), routes);
                var name = span.Name ?? current.Name;
                ui.Section(builder, name == null ? role : role + " · " + name, false);
                DrawSpan(span);
                DrawSpan(current);
                if (ranges == null) continue;
                var range = ranges[i];
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Range(range.From, RefStatus(ReferenceKind.Segment, range.From.Segment),
                    range.To, RefStatus(ReferenceKind.Segment, range.To.Segment))));
            }

            void DrawSpan((SceneObservation Entry, string Name, string Path, string Id) span) {
                if (span.Id == null) return;
                var status = RefStatus(ReferenceKind.Span, span.Id);
                ui.PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
                if (span.Entry != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(span.Entry.Identity, status)));
                else if (span.Path != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.TargetPath(span.Path, "Track.TrackSpan", status)));
            }
        }

        void DrawMapEquipment(UIPanelBuilder builder, CrossingConnectionsState state) {
            var equipment = host.Scan.Inventory?.Entries.Where(entry => (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell) &&
                entry.Handle is GameObject part && ReferenceEquals(CrossingDeviceWorld.ControllerOf(part), host.Selected.Handle)).ToArray() ?? Array.Empty<SceneObservation>();
            var title = ModObjects.IsPath(host.Selected.Identity.Path) ? "Crossing equipment" : "Map equipment";
            ui.DisclosureSection(builder, title + " (" + equipment.Length + ")", state.EquipmentOpen, () => state.EquipmentOpen = !state.EquipmentOpen);
            if (!state.EquipmentOpen) return;
            foreach (var entry in equipment) {
                var name = InventoryPresentationState.Name(entry);
                var lights = entry.Bindings.Any(line => line.StartsWith("Mast light ", StringComparison.Ordinal));
                var gate = entry.Bindings.Any(line => line.StartsWith("Mast gate ", StringComparison.Ordinal));
                var label = entry.Family == SceneFamilies.CrossingBell ? "Bell" : lights && gate ? "Lights and gate"
                    : lights ? "Lights" : gate ? "Gate" : null;
                ui.Line(builder, ScenePatcherUi.Literal(label == null ? name : name + " · " + label), name, "Select this part in the outliner to change its placement or activity.");
            }
        }

        bool OwnDetection(string key) => DetectionAddition.TryRead(key, out var owner, out _) &&
            (owner.Length == 0 || owner == host.Editor.Attachment?.Session.ScenePatchFileKey);

        void DrawLaunchers(UIPanelBuilder builder, CrossingCoverage current, string reason) {
            var key = current == null ? null : State.Circuit;
            var addition = DetectionAddition.Id(key);
            var block = host.Inspector.ChoiceBlock ?? host.Blocks.EditBlock() ?? reason;
            var editBlock = block ?? (key == null ? (current?.Circuits.Count > 1 ? "Select a circuit above, then click Edit circuit." : "There is no circuit to edit.")
                : addition != null && !OwnDetection(key) ? "Only the mod that added this detection can edit it." : null);
            ui.ActionRow(builder, new[] {
                ScenePatcherUi.Slot(addition == null ? "Edit circuit" : "Edit detection addition",
                    "Change where the selected circuit detects trains. The editor opens with its current circuit route and island span.", editBlock,
                    () => OpenEditor(key, current[key])),
                ScenePatcherUi.Slot("Add detection", current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                    : "Add detection for an extra track. To move existing detection, use Edit circuit.", block, () => OpenEditor(null, null)),
            }, null);
        }

        void OpenEditor(string key, CircuitCoverage value) {
            ClearPick();
            editorOwner = host.Selected.Handle;
            coverageCircuit = key ?? "";
            coverageAddition = key == null ? "" : DetectionAddition.Id(key);
            newAddition = "";
            preparedCoverage = null;
            appliedRoutes = null;
            ReadForm(value);
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            ui.Presentation.ResetTabScroll();
        }

        internal void CloseForm() {
            ClearPick();
            if (choosing.HasValue && host.Input.Selection?.Pending != null) host.Input.Selection.Cancel();
            coverageCircuit = coverageAddition = null;
            editorOwner = null;
            preparedCoverage = null; appliedRoutes = null; draftRoutes = null; draftRoutesStamp = null;
            newAddition = "";
            choosing = null;
            draft.Open(null, null);
        }

        void ClearPick() {
            if (coveragePick != null && ReferenceEquals(coveragePick, host.Input.Selection?.Confirmed)) host.Input.Selection.Consume();
            coveragePick = null;
        }

        internal void CheckEditorContext() {
            if (coverageCircuit == null || discardOpen) return;
            if (!ReferenceEquals(editorOwner, host.Selected?.Handle)) { CloseForm(); return; }
            if (host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab || host.Guided.Enabled || host.FilePanel.Locked) return;
            var next = host.Inspector.ActiveTab;
            host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab;
            ConfirmDiscard(() => { ReturnToSummary(); host.Inspector.ActiveTab = next; });
        }

        internal void LeaveCircuitEditor(Action next) => ConfirmDiscard(() => {
            if (coverageCircuit != null) {
                if (choosing.HasValue && host.Input.Selection?.Pending != null) host.Choice.Cancel();
                CloseForm();
                ui.Presentation.ResetTabScroll();
            }
            next();
        });

        void BeginPick(CoveragePick pick) {
            if (host.Input.Selection == null || host.Input.Selection.Pending != null) return;
            ClearPick();
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            host.Choice.Begin(SelectionKind.TrackSegment, host.Selected, pick);
            ui.Presentation.RequestRefresh();
        }

        // One end of the circuit route is confirmed: the other end stays, and the route between them is searched again.
        void PickEnd(bool start, TrackLocation at) {
            var owner = host.Selected?.Handle as GameObject;
            IslandSpan Propose(CircuitRoute route) => CircuitRouteWorld.Propose(route, owner, host.World.TrackPoses);
            try { draft.Pick(start, at, CrossingDetectionTrack.Routes(), Propose); }
            catch (Exception e) {
                host.Feedback.Refuse(FeedbackPlace.Coverage, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
                return;
            }
            // The Circuit route section already shows a route fault in red, so the status line stays clear.
            if (draft.RouteFault != null) host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            else host.Feedback.Report(FeedbackPlace.Coverage, NextStep());
        }
        internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection picked) {
            if (!(choosing is CoveragePick pick)) return;
            choosing = null;
            if (coverageCircuit == null || host.Selected == null || picked?.Source?.Equals(SelectionIdentity.SceneObject(host.Selected.Identity)) != true) return;
            coveragePick = picked;
            preparedCoverage = null;
            var at = ClickedLocation(candidate, picked);
            if (at == null) return;
            if (pick != CoveragePick.Island) PickEnd(pick == CoveragePick.Start, at);
            else {
                var problem = draft.Place(at);
                if (problem != null) host.Feedback.Report(FeedbackPlace.Coverage, problem);
            }
        }

        TrackLocation ClickedLocation(SpatialCandidate candidate, ConfirmedSelection picked) {
            const string action = "Track location from the click";
            var segment = picked.Identity.Identifier;
            if (host.World.TrackPoses == null) { host.Feedback.Refuse(FeedbackPlace.Coverage, action, "the track graph is unavailable in this game build, so the patcher can't locate the click on the track"); return null; }
            try {
                var point = host.Input.Selection.ClickedPoint(candidate);
                if (point == null) throw new InvalidOperationException("the patcher couldn't find the clicked point on the segment's curve");
                var at = host.World.TrackPoses.Nearest(segment, SceneCoordinates.ToScene(point.Value));
                if (at == null || at.Segment != segment) throw new InvalidOperationException("the patcher couldn't measure the distance along segment " + segment);
                return at;
            } catch (Exception e) {
                host.Feedback.Refuse(FeedbackPlace.Coverage, action, PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". Click the track again.");
                return null;
            }
        }

        internal void ReadOpenAfterReplay() {
            if (coverageCircuit == null || coverageAddition == "" || host.Editor.Attachment == null || host.Selected?.Identity.Structure != CrossingCoverageScene.Structure) return;
            preparedCoverage = null;
            if (DraftDirty) return;
            try {
                var circuit = host.Editor.Attachment.Session.Coverages.Current(host.Selected.Identity).Circuits.FirstOrDefault(c => c.Key == coverageCircuit);
                if (circuit.Key != null) ReadForm(circuit.Value);
            } catch (Exception) { }
        }

        void ReadForm(CircuitCoverage value) {
            ICircuitTrack routes = null;
            try { routes = CrossingDetectionTrack.Routes(); } catch (Exception) { }
            draft.Open(value, routes);
            draftRoutes = null; draftRoutesStamp = null;
            editorDetached = value?.Kind == CircuitKind.Detached;
        }

        // Why a pick for the circuit can't start; null when it can.
        string CoveragePickBlock {
            get {
                var noWorldSelection = host.Input.Selection == null ? "World selection is unavailable." : null;
                return host.Inspector.ChoiceBlock ?? host.Blocks.EditBlock() ?? noWorldSelection;
            }
        }

        internal UiAct[] PickActs() => new[] {
            ScenePatcherUi.Slot("Pick start",
                "Click the track where the circuit starts, away from the crossing, then click Confirm. The end stays where it is.",
                CoveragePickBlock, () => BeginPick(CoveragePick.Start), "Pick the start of the circuit route"),
            ScenePatcherUi.Slot("Pick end",
                "Click the track where the circuit ends, past the crossing, then click Confirm. The start stays where it is.",
                CoveragePickBlock, () => BeginPick(CoveragePick.End), "Pick the end of the circuit route"),
            ScenePatcherUi.Slot("Place island",
                "Click the circuit route where the road crosses it, then click Confirm. The island span centers on that point.",
                CoveragePickBlock ?? draft.RouteProblem, () => BeginPick(CoveragePick.Island), "Place the island span"),
        };

        // What to do now, step by step; a route fault takes the place of the step.
        internal string NextStep() {
            if (choosing is CoveragePick pick && host.Input.Selection?.Pending != null) {
                switch (pick) {
                    case CoveragePick.Start: return "Click the track where the circuit starts, then click Confirm.";
                    case CoveragePick.End: return "Click the track where the circuit ends, then click Confirm.";
                    default: return "Click the circuit route where the road crosses it, then click Confirm.";
                }
            }
            if (draft.RouteFault != null) return draft.RouteFault.Text;
            if (draft.Start == null) return "Step 1 of 3: " + CircuitDraft.PickStart;
            if (draft.End == null) return "Step 2 of 3: " + CircuitDraft.PickEnd;
            if (draft.Route == null) return draft.RouteProblem;
            if (draft.Island == null) return CircuitDraft.PlaceIsland;
            if (draft.Changed) return "Step 3 of 3: Check the island span, then click Preview.";
            return "This circuit keeps its spans until you pick a new start or end, or move or resize the island span.";
        }

        static string EndLine(string caption, string mark, TrackLocation at) {
            if (at == null) return $"{caption}: not picked yet";
            return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
        }

        string IslandNote() {
            switch (draft.Island.Basis) {
                case IslandBasis.Pad: return "Proposed at the crossing pad on the circuit route.";
                case IslandBasis.Road: return "Proposed where the road crosses the circuit route.";
                case IslandBasis.Click: return "Placed where you clicked.";
                default: return "Current island span.";
            }
        }

        void DrawCircuitEditor(UIPanelBuilder builder, CrossingCoverage current) {
            var creating = coverageAddition == "";
            ui.Section(builder, creating ? "Add detection" : coverageAddition == null ? "Edit circuit" : "Edit detection addition", false);
            if (DetachPrepared && current?[coverageCircuit] is CircuitCoverage circuit) {
                DrawCircuitSummary(builder, State, coverageCircuit, CoverageName(coverageCircuit, current), circuit, detachPrepared: true);
                return;
            }
            if (!creating) ui.PlainLabel(builder, CoverageName(coverageCircuit, current));
            if (editorDetached)
                ui.PlainLabel(builder, "These are the map's own spans. Click Preview, then Apply to use them as selected tracks. Click Clear circuit to restore the coverage without this mod's setting.");
            var block = host.Blocks.EditBlock();
            if (creating) DrawNewDetectionId(builder, current, host.Inspector.ChoiceBlock ?? block);

            ui.Section(builder, "Circuit route");
            var step = NextStep();
            if (draft.RouteFault != null && step == draft.RouteFault.Text)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ScenePatcherUi.Literal(step)));
            else ui.PlainLabel(builder, step);
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("Start", "white", draft.Start)));
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("End", "pink", draft.End)));
            if (draft.Route != null) {
                var segments = draft.Route.Segments;
                var count = segments.Count + (segments.Count == 1 ? " track segment" : " track segments");
                var length = ReferenceReadout.Metres(Math.Round(draft.Route.Length, 1));
                var found = $"The game's route search finds {count} between them ({String.Join(", ", segments)}), {length} of track.";
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(found));
            }
            ui.ActionRow(builder, PickActs(), null);

            if (draft.Route != null && draft.Island != null) {
                ui.ValueRow(builder, "Island span", "m", CircuitDraft.IslandLabels, draft.IslandFields, 0, block,
                    "Measure Center from the start of the circuit route, in meters. Length is the amount of track the island span "
                        + "covers. Each approach span starts at one end of the island span.", _ => true);
                ui.PlainLabel(builder, IslandNote());
            }

            ui.Section(builder, "Detection spans");
            ui.PlainLabel(builder, CircuitParts);
            var prepared = preparedCoverage?.Circuit == coverageCircuit && preparedCoverage.Matches(draft.Stamp) ? preparedCoverage : null;
            var ranges = prepared?.Value?.Ranges ?? (!draft.Changed ? draft.Stored : null);
            var routes = ranges == null ? null : LiveRoutes();
            if (ranges == null) ui.PlainLabel(builder, "Click Preview to see the approach spans and the island span.");
            else for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
                var range = ranges[role];
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(RoleWithLength(role, range, routes) + ": " + ReferenceReadout.Range(range.From, RefStatus(ReferenceKind.Segment, range.From.Segment),
                    range.To, RefStatus(ReferenceKind.Segment, range.To.Segment))));
            }
            if (prepared != null && prepared.Preview.Error == null && !prepared.Preview.Unchanged)
                foreach (var warning in prepared.Warnings) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Warning: " + warning));
        }

        // What each detection span does, from GradeCrossingController.UpdateCircuit.
        internal const string CircuitParts = "The approach spans start the lights and the bell, and then lower the gates, when a train on them is about to reach the crossing. "
            + "The island span keeps the gates down while any car is on it, moving or standing. Approach A and approach B are interchangeable.";

        void DrawNewDetectionId(UIPanelBuilder builder, CrossingCoverage current, string block) {
            ui.IdRow(builder, "Detection addition ID", newAddition, value => { newAddition = value; DraftChanged(); }, block,
                "Use an ID that is unique in this mod's scene patch file.", "Generate detection addition ID",
                "Fill the field with an unused detection addition ID. You can edit the ID.", () => host.Editor.Attachment.Session.Coverages.NewDetectionId(), expand: true);
            string Existing() {
                var id = (newAddition ?? "").Trim();
                return current?.Circuits.Select(c => c.Key).FirstOrDefault(key => OwnDetection(key) && DetectionAddition.Id(key) == id);
            }
            string OpenBlock() => block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
            var open = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Open existing addition", "Open the editor for this detection addition.", null, () => {
                var key = Existing();
                if (block != null || key == null) return;
                ConfirmDiscard(() => {
                    State.Circuit = key;
                    OpenEditor(key, current[key]);
                    host.Feedback.Report(FeedbackPlace.Coverage, "Opened detection addition " + DetectionAddition.Id(key) + ".");
                });
            }), OpenBlock);
            ui.ActionRow(builder, new[] { open }, null);
        }

        void DraftChanged() {
            preparedCoverage = null;
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            ui.FieldsChanged();
            ui.Presentation.RequestRefresh();
        }

        internal void ConfirmDiscard(Action action, bool apply = false) {
            if (!DraftDirty) { action(); return; }
            if (discardOpen) return;
            discardOpen = true;
            var owner = host.Selected?.Handle;
            var circuit = coverageCircuit;
            void Choose(bool discard, Action dismiss) {
                discardOpen = false;
                dismiss();
                if (discard && ReferenceEquals(owner, host.Selected?.Handle) && circuit == coverageCircuit) action();
                ui.Presentation.RequestRefresh();
            }
            try {
                ModalAlertController.Present((builder, dismiss) => {
                    builder.ConfigureLayout(16f);
                    builder.AddLabel("Discard your entered values?");
                    builder.AlertButtons(buttons => {
                        buttons.AddButtonMedium("Keep editing", () => Choose(false, dismiss));
                        buttons.AddButtonMedium(apply ? "Discard and apply" : "Discard", () => Choose(true, dismiss));
                    });
                }, escapeDismisses: true, width: 520, onCancel: dismiss => Choose(false, dismiss));
            } catch (Exception e) {
                discardOpen = false;
                host.Feedback.Refuse(FeedbackPlace.Coverage, "Discard changes", PatcherLog.Reason(e, useBaseException: true));
            }
        }

        void ReturnToSummary() {
            CloseForm();
            ui.Presentation.ResetTabScroll();
            ui.Presentation.RequestRefresh();
        }

        internal UiAct[] EditorActs(string block) {
            if (coverageCircuit == null || host.Editor.Attachment == null) return Array.Empty<UiAct>();
            var circuit = coverageCircuit;
            var identity = host.Selected.Identity;
            var session = host.Editor.Attachment.Session;
            var creating = coverageAddition == "";
            var current = ReadCoverage(out var reason);
            var last = CrossingCoverage.LastCovered(current, circuit);
            var preview = ScenePatcherUi.Slot("Preview", "Check the circuit route and see the spans that Apply would write. Preview changes nothing.", block ?? reason ??
                (DetachPrepared ? "The detach preview is ready. Click Close editor to return without applying it." : null), () => {
                var id = creating ? (newAddition ?? "").Trim() : coverageAddition;
                if (id == "") { RefuseDraft("Preview needs a detection addition ID."); return; }
                if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && DetectionAddition.Id(c.Key) == id) == true) {
                    RefuseDraft("This detection addition already exists. Click Open existing addition."); return;
                }
                CircuitCoverage value; string problem;
                try { value = draft.Value(id != null, CrossingDetectionTrack.Routes(), out problem); }
                catch (Exception e) { value = null; problem = PatcherLog.Reason(e, useBaseException: true); }
                if (value == null) RefuseDraft(problem);
                else Prepare(session, identity, circuit, value, id);
            });
            string ApplyBlock() => block ?? CommandBand.CoverageApplyBlock(preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null
                && preparedCoverage.Matches(draft.Stamp), preparedCoverage?.Preview.Unchanged == true);
            var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () => {
                var prepared = preparedCoverage;
                if (ApplyBlock() != null) return;
                void Run() => Apply(identity, prepared);
                if (prepared.Value == null) ConfirmDiscard(Run, apply: true);
                else Run();
            }), ApplyBlock);
            var close = ScenePatcherUi.Slot(CommandBand.CloseCircuitEditor, "Return to the crossing summary.", host.Inspector.ChoiceBlock, () => ConfirmDiscard(() => {
                host.Feedback.ClearPlace(FeedbackPlace.Coverage);
                ReturnToSummary();
            }));
            if (creating) return new[] { preview, apply, close };
            if (coverageAddition != null)
                return new[] { preview, apply, ScenePatcherUi.Slot("Delete", "Preview the removal. Click Apply to delete this detection addition.",
                    block ?? reason ?? (current?[circuit] == null ? "This addition isn't in the scene patch file yet."
                        : last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null),
                    () => Prepare(session, identity, circuit, null, coverageAddition)), close };
            return new[] { preview, apply,
                ScenePatcherUi.Slot("Detach", "Preview detaching this circuit. Click Apply to stop detection and keep its map spans.",
                    block ?? reason ?? (last ? "This is the last covered circuit. Detaching it would leave the crossing without detection."
                        : DetachPrepared ? "The detach preview is ready." : null),
                    () => Prepare(session, identity, circuit, CircuitCoverage.Detached, null)),
                ScenePatcherUi.Slot(CommandBand.ClearCircuit, "Preview removing this mod's setting for this circuit. Click Apply to restore the coverage without that setting.", block ?? reason,
                    () => Prepare(session, identity, circuit, null, null)),
                close };
        }

        void Prepare(PatchEditingSession session, TargetIdentity identity, string circuit, CircuitCoverage value, string addition) {
            preparedCoverage = null; appliedRoutes = null;
            var current = addition == null ? ReadCoverage(out _) : null;
            var name = addition == null ? CoverageName(circuit, current) : "Detection addition " + addition;
            if (value?.Kind == CircuitKind.Detached && current?[circuit] == null) name = "the selected circuit";
            var stamp = draft.Stamp;
            var draftId = newAddition;
            host.Edits.Queue(FeedbackPlace.Coverage, "Coverage preview", pin => {
                if (coverageCircuit != circuit || newAddition != draftId || stamp != draft.Stamp) return;
                CoveragePreview preview;
                CoverageRoutes routes = null;
                try {
                    preview = addition == null ? session.Coverages.PreviewCoverage(identity, circuit, value, pin(host.Selected)) : session.Coverages.PreviewAddition(identity, addition, value, pin(host.Selected));
                    if (preview.Ranges != null) routes = CoverageRoutes.Preview(preview.Ranges);
                } catch (Exception e) {
                    host.Feedback.Refuse(FeedbackPlace.Coverage, "Coverage preview", PatcherLog.Reason(e, useBaseException: true));
                    host.Window.Presentation?.RequestRefresh();
                    return;
                }
                if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged) {
                    ClearPick();
                    ReadForm(current?[circuit]);
                    routes = CoverageRoutes.Read(host.World.CrossingCoverageScene, host.Selected.Handle, circuit, CommandBand.WorldMark.CandidateSelected);
                }
                // Clear circuit: the route, the island span fields and the drawing show the circuit as Clear leaves it.
                if (value == null && addition == null && preview.Error == null) {
                    ClearPick();
                    var ranges = preview.Ranges;
                    ReadForm(preview.Unchanged ? current?[circuit] : ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]) : null);
                }
                var warnings = preview.Error != null || value?.Ranges == null ? Array.Empty<string>() : Warnings(preview.Ranges ?? value.Ranges);
                preparedCoverage = new PreparedCoverage { Circuit = circuit, Addition = addition, Value = value, Preview = preview, Routes = routes, Warnings = warnings, Stamp = host.Editor.ChangeStamp() };
                preparedCoverage.CaptureDraft(draft.Stamp);
                if (preview.Error != null) host.Feedback.Refuse(FeedbackPlace.Coverage, "Coverage preview", preview.Error);
                else host.Feedback.Report(FeedbackPlace.Coverage, CommandBand.DetectionPreviewMessage(name, preview.Unchanged, addition, value?.Kind, routes != null,
                    retainsOtherCircuits: preview.Lines.Count > 1, warnings: preview.Unchanged ? 0 : warnings.Count));
                host.Window.Presentation?.RequestRefresh();
            });
        }

        // Warnings never block Apply, so a failure to read the pads, roads or controller only leaves them out.
        IReadOnlyList<string> Warnings(IReadOnlyList<SpanRange> ranges) {
            try { return CircuitRouteWorld.Warnings(draft.Route, ranges, host.Selected?.Handle as GameObject, host.World.TrackPoses); }
            catch (Exception e) {
                PatcherLog.Debug("Couldn't check for circuit warnings during Preview: " + PatcherLog.Reason(e, useBaseException: true));
                return Array.Empty<string>();
            }
        }

        void RefuseDraft(string reason) {
            preparedCoverage = null; appliedRoutes = null;
            host.Feedback.Report(FeedbackPlace.Coverage, reason);
            ui.Presentation.RequestRefresh();
        }

        internal static bool SuccessfulReport(string message) =>
            message.StartsWith("Apply ", StringComparison.Ordinal) || message.StartsWith("Preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Detach preview ready.", StringComparison.Ordinal) || message.StartsWith("Clear circuit preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Delete preview ready.", StringComparison.Ordinal);

        void Apply(TargetIdentity identity, PreparedCoverage prepared) {
            var owner = host.Selected.Handle;
            var session = host.Editor.Attachment.Session;
            var draftId = newAddition;
            var key = prepared.Addition == null ? prepared.Circuit : DetectionAddition.Key(session.ScenePatchFileKey, prepared.Addition);
            var name = prepared.Addition == null ? CoverageName(key, ReadCoverage(out _)) : "Detection addition " + prepared.Addition;
            var deleting = prepared.Addition != null && prepared.Value == null;
            host.Edits.Edit(FeedbackPlace.Coverage, prepared.Addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspection) => {
                if (coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(draft.Stamp) || prepared.Stamp != host.Editor.ChangeStamp())
                    throw new EditRefusal("The track, the circuit route or the island span changed. Click Preview again before you apply.");
                if (prepared.Addition == null) return edit.Coverages.Cover(identity, prepared.Circuit, prepared.Value, inspection);
                return deleting ? edit.Coverages.DeleteDetection(identity, prepared.Addition, inspection)
                    : edit.Coverages.AddDetection(identity, prepared.Addition, prepared.Value, inspection);
            }, true, completed: applied => {
                if (!ReferenceEquals(owner, host.Selected?.Handle)) return;
                if (!applied) { preparedCoverage = null; ui.Presentation.RequestRefresh(); return; }
                State.Circuit = deleting ? null : key;
                ReturnToSummary();
                if (!deleting) ShowAppliedRoutes(owner, key);
                host.Feedback.Report(FeedbackPlace.Coverage, prepared.Value?.Kind == CircuitKind.Detached ? "Apply stopped detection on " + name + "."
                    : deleting ? "Apply deleted detection addition " + prepared.Addition + "."
                    : prepared.Value == null ? "Apply removed this mod's coverage setting for " + name + " and restored coverage from the map or other mods." : "Apply updated detection for " + name + ".");
            });
        }
    }
}
