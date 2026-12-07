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
    // What a world click in the circuit editor is for: the next track segment of the circuit route, or the place of the island span.
    internal enum CoveragePick { Route, Island }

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
        bool continueRoute, discardOpen, editorDetached;
        object editorOwner;
        ConfirmedSelection coveragePick;
        PreparedCoverage preparedCoverage;
        CoverageRoutes appliedRoutes, draftRoutes;
        string draftRoutesStamp;

        internal CrossingConnectionsPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        CrossingConnectionsState State => host.Selected == null ? null : states.GetValue(host.Selected.Handle, _ => new CrossingConnectionsState());
        internal string SelectedCircuit => State?.Circuit;
        internal string ActiveCircuit => coverageCircuit;
        // Whether the circuit route being picked already has a confirmed track segment, so the world choice asks for the next one.
        internal bool RouteStarted => draft.Picking && draft.PickedStretches.Count != 0;
        internal string ActiveAddition => coverageAddition;
        internal CoveragePick? Choosing { get => choosing; set => choosing = value; }
        internal string PreviewSnapshot => draft.Revision + (preparedCoverage == null ? "" : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error);

        bool DraftDirty => coverageCircuit != null && (!String.IsNullOrEmpty(newAddition) || draft.Changed || draft.Picking);
        bool DetachPrepared => preparedCoverage?.Circuit == coverageCircuit && preparedCoverage?.Value?.Kind == CircuitKind.Detached &&
            preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged && preparedCoverage.Matches(draft.Stamp) &&
            preparedCoverage.Stamp == host.ChangeStamp();

        internal void ClearCircuitSelection() { coverageCircuit = coverageAddition = null; }
        internal void ResetPreview() { choosing = null; preparedCoverage = null; appliedRoutes = null; }

        internal void ShowAppliedRoutes(object target, string circuit) =>
            appliedRoutes = CoverageRoutes.Read(host.CrossingCoverageScene, target, circuit, CommandBand.WorldMark.Relation);

        internal CoverageRoutes ShownRoutes() {
            if (host.Inspector.ActiveTab != ScenePatcherUi.ConnectionsTab || host.FilePanel.Locked || host.Guided.Enabled || host.Inventory?.IsStale == true) return null;
            // The compact window is where the modder picks in the world, so the picked route shows there too.
            var full = !host.Presentation.Compact;
            if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null) return preparedCoverage.Routes;
            if (coverageCircuit != null) return DraftRoutes();
            return full && appliedRoutes?.Current == true ? appliedRoutes : null;
        }

        // The thin line on the track before Preview: the segments picked so far, then the circuit route with its island span.
        CoverageRoutes DraftRoutes() {
            var stamp = draft.Stamp;
            if (draftRoutesStamp == stamp && draftRoutes?.Current != false) return draftRoutes;
            draftRoutesStamp = stamp;
            var island = draft.Picking || draft.Route == null ? null : draft.EnteredIsland;
            return draftRoutes = draft.Picking ? CoverageRoutes.Draft(draft.PickedStretches, null)
                : draft.Route == null ? null
                : CoverageRoutes.Draft(draft.Route.Stretches(0, draft.Route.Length), island == null ? null : draft.Route.Stretches(Math.Max(0, island.From), Math.Min(draft.Route.Length, island.To)));
        }

        CrossingCoverage ReadCoverage(out string reason) {
            reason = null;
            if (host.Attachment == null) return null;
            try { return host.Attachment.Session.Coverage(host.Selected.Identity); }
            catch (Exception e) { reason = PatcherLog.Reason(e, useBaseException: true); return null; }
        }

        ReferenceStatus RefStatus(ReferenceKind kind, string id) => host.Selected.CoverageStatus(kind, id, host.Inventory?.IsStale == true);

        (SceneObservation Entry, string Name, string Path, string Id)[] CoverageSpans(string key, bool map = true) {
            if (host.CrossingCoverageScene == null) return Array.Empty<(SceneObservation, string, string, string)>();
            try {
                return host.CrossingCoverageScene.CircuitSpanReferences(host.Selected.Handle, key, map).Select(span => {
                    var component = span.Handle as Component;
                    var entry = component == null ? null : host.Inventory?.Entries.FirstOrDefault(e =>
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

        // Route picking is on: the world choice that is open picks the next track segment of the circuit route.
        internal bool PickingRoute => coverageCircuit != null && draft.Picking;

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
            host.Inspector.DrawCrossingBell(builder);

            var bindings = host.Selected.Bindings.Where(line => !InspectorLayout.IsReader(line) && !IsCircuitBinding(line));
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
            var equipment = host.Inventory?.Entries.Where(entry => (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell) &&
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
            (owner.Length == 0 || owner == host.Attachment?.Session.ScenePatchFileKey);

        void DrawLaunchers(UIPanelBuilder builder, CrossingCoverage current, string reason) {
            var key = current == null ? null : State.Circuit;
            var addition = DetectionAddition.Id(key);
            var block = host.Inspector.ChoiceBlock ?? host.EditBlock() ?? reason;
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
            host.Feedback.ClearPlace(PatcherBehaviour.CoveragePlace);
            ui.Presentation.ResetTabScroll();
        }

        internal void CloseForm() {
            ClearPick();
            if (draft.Picking && choosing == CoveragePick.Route && host.Selection?.Pending != null) host.Selection.Cancel();
            coverageCircuit = coverageAddition = null;
            editorOwner = null;
            preparedCoverage = null; appliedRoutes = null; draftRoutes = null; draftRoutesStamp = null;
            newAddition = "";
            continueRoute = false; choosing = null;
            draft.Open(null, null);
        }

        void ClearPick() {
            if (coveragePick != null && ReferenceEquals(coveragePick, host.Selection?.Confirmed)) host.Selection.Consume();
            coveragePick = null;
        }

        internal void CheckEditorContext() {
            if (coverageCircuit == null || discardOpen) return;
            if (!ReferenceEquals(editorOwner, host.Selected?.Handle)) { CloseForm(); return; }
            ContinueRoute();
            if (host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab || host.Guided.Enabled || host.FilePanel.Locked) return;
            var next = host.Inspector.ActiveTab;
            host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab;
            ConfirmDiscard(() => { ReturnToSummary(); host.Inspector.ActiveTab = next; });
        }

        internal void LeaveCircuitEditor(Action next) => ConfirmDiscard(() => {
            if (coverageCircuit != null) {
                if (choosing.HasValue && host.Selection?.Pending != null) host.CancelSelection();
                CloseForm();
                ui.Presentation.ResetTabScroll();
            }
            next();
        });

        // Route picking stays on: after each confirmed segment the next world choice opens, until the modder finishes or cancels.
        void ContinueRoute() {
            if (!draft.Picking) { continueRoute = false; return; }
            if (host.Selection?.Pending != null) return;
            if (!continueRoute) { FinishRoute(); return; }
            continueRoute = false;
            ClearPick();
            host.BeginSelection(SelectionKind.TrackSegment, host.Selected, CoveragePick.Route);
            if (host.Selection?.Pending == null) FinishRoute();
        }

        void BeginRoute() {
            if (host.Selection == null || host.Selection.Pending != null) return;
            ClearPick();
            preparedCoverage = null;
            host.Feedback.ClearPlace(PatcherBehaviour.CoveragePlace);
            draft.BeginRoute();
            host.BeginSelection(SelectionKind.TrackSegment, host.Selected, CoveragePick.Route);
            if (host.Selection.Pending == null) draft.AbandonRoute();
            ui.Presentation.RequestRefresh();
        }

        void FinishRoute() {
            continueRoute = false;
            if (!draft.Picking) return;
            if (choosing == CoveragePick.Route && host.Selection?.Pending != null) host.CancelSelection();
            preparedCoverage = null;
            var owner = host.Selected?.Handle as GameObject;
            try { draft.EndRoute(CrossingDetectionTrack.Routes(), route => CircuitRouteWorld.Propose(route, owner, host.TrackPoses)); }
            catch (Exception e) {
                draft.AbandonRoute();
                host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
                ui.Presentation.RequestRefresh();
                return;
            }
            // The Circuit route section already shows a route fault in red, so the status line stays clear.
            if (draft.RouteFault != null) host.Feedback.ClearPlace(PatcherBehaviour.CoveragePlace);
            else if (draft.Route != null && draft.Changed)
                host.Feedback.Report(PatcherBehaviour.CoveragePlace, draft.Island == null ? CircuitDraft.PlaceIsland : "Circuit route picked. Check the island span, then click Preview.");
            ui.Presentation.RequestRefresh();
        }

        internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection picked) {
            if (!(choosing is CoveragePick pick)) return;
            choosing = null;
            if (coverageCircuit == null || host.Selected == null || picked?.Source?.Equals(SelectionIdentity.SceneObject(host.Selected.Identity)) != true) return;
            coveragePick = picked;
            preparedCoverage = null;
            var at = ClickedLocation(candidate, picked);
            if (pick == CoveragePick.Route) {
                draft.Click(at);
                continueRoute = draft.Picking;
            } else if (at != null) {
                var problem = draft.Place(at);
                if (problem != null) host.Feedback.Report(PatcherBehaviour.CoveragePlace, problem);
            }
        }

        TrackLocation ClickedLocation(SpatialCandidate candidate, ConfirmedSelection picked) {
            const string action = "Track location from the click";
            var segment = picked.Identity.Identifier;
            if (host.TrackPoses == null) { host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, action, "the track graph is unavailable in this game build, so the patcher can't locate the click on the track"); return null; }
            try {
                var point = host.Selection.ClickedPoint(candidate);
                if (point == null) throw new InvalidOperationException("the patcher couldn't find the clicked point on the segment's curve");
                var at = host.TrackPoses.Nearest(segment, SceneCoordinates.ToScene(point.Value));
                if (at == null || at.Segment != segment) throw new InvalidOperationException("the patcher couldn't measure the distance along segment " + segment);
                return at;
            } catch (Exception e) {
                host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, action, PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". Click the track again.");
                return null;
            }
        }

        internal void ReadOpenAfterReplay() {
            if (coverageCircuit == null || coverageAddition == "" || host.Attachment == null || host.Selected?.Identity.Structure != CrossingCoverageScene.Structure) return;
            preparedCoverage = null;
            if (DraftDirty) return;
            try {
                var circuit = host.Attachment.Session.Coverage(host.Selected.Identity).Circuits.FirstOrDefault(c => c.Key == coverageCircuit);
                if (circuit.Key != null) ReadForm(circuit.Value);
            } catch (Exception) { }
        }

        void ReadForm(CircuitCoverage value) {
            ICircuitRoutes routes = null;
            try { routes = CrossingDetectionTrack.Routes(); } catch (Exception) { }
            draft.Open(value, routes);
            draftRoutes = null; draftRoutesStamp = null;
            editorDetached = value?.Kind == CircuitKind.Detached;
        }

        internal UiAct RouteAct() {
            if (draft.Picking) return ScenePatcherUi.Slot("Finish route", "Build the circuit route from the track segments you confirmed.", null, FinishRoute);
            return ScenePatcherUi.Slot("Pick circuit route",
                "Click the first track segment and click Confirm. Select and confirm each segment in order to the other end, then click Finish route.",
                host.Inspector.CoveragePickBlock, BeginRoute, "Pick the circuit route");
        }

        internal UiAct IslandAct() => ScenePatcherUi.Slot("Place island",
            "Click the circuit route where the road crosses it, then click Confirm. The island span centers on that point.",
            draft.Picking ? CircuitDraft.StillPicking : host.Inspector.CoveragePickBlock ?? (draft.Route == null ? "Pick the circuit route first." : null), () => {
                ClearPick();
                host.BeginSelection(SelectionKind.TrackSegment, host.Selected, CoveragePick.Island);
            }, "Place the island span");

        // One line on what the editor holds as circuit route.
        internal string RouteSummary() {
            if (draft.Picking) {
                var picked = draft.PickedStretches.Select(range => range.From.Segment).ToArray();
                return picked.Length == 0 ? "Click the track at one end of the circuit route, then click Confirm."
                    : picked.Length + (picked.Length == 1 ? " track segment" : " track segments") + " picked: " + String.Join(", ", picked) + ". Confirm the next track segment in order, or click Finish route.";
            }
            if (draft.Route == null) return draft.RouteFault?.Text ?? "No circuit route yet. Click Pick circuit route, then click the track from one end of the route to the other.";
            var segments = draft.Route.Segments;
            return (draft.LengthMeasure != CircuitDraft.CurrentMeasure ? "Picked circuit route: " : "Current circuit route: ") + segments.Count + (segments.Count == 1 ? " track segment" : " track segments")
                + " from " + segments[0] + " to " + segments[segments.Count - 1] + ", " + ReferenceReadout.Metres(Math.Round(draft.Route.Length, 1)) + " " + draft.LengthMeasure + ".";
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
            var block = host.EditBlock();
            if (creating) DrawNewDetectionId(builder, current, host.Inspector.ChoiceBlock ?? block);

            ui.Section(builder, "Circuit route");
            var summary = RouteSummary();
            if (draft.Route == null && draft.RouteFault != null && !draft.Picking) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ScenePatcherUi.Literal(summary)));
            else ui.PlainLabel(builder, ScenePatcherUi.Breakable(summary));
            ui.ActionRow(builder, new[] { RouteAct(), IslandAct() }, null);

            if (draft.Route != null && !draft.Picking) {
                if (draft.Island == null) ui.PlainLabel(builder, CircuitDraft.PlaceIsland);
                else {
                    ui.ValueRow(builder, "Island span", "m", CircuitDraft.IslandLabels, draft.IslandFields, 0, block,
                        "Measure Center from the start of the circuit route, in meters. Length is the amount of track the island span covers. Each approach span starts at one end of the island span.", _ => true);
                    ui.PlainLabel(builder, IslandNote());
                }
            }

            ui.Section(builder, "Detection spans");
            ui.PlainLabel(builder, CircuitParts);
            var prepared = preparedCoverage?.Circuit == coverageCircuit && preparedCoverage.Matches(draft.Stamp) ? preparedCoverage : null;
            var ranges = prepared?.Value?.Ranges ?? (!draft.Changed && !draft.Picking ? draft.Stored : null);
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
                "Fill the field with an unused detection addition ID. You can edit the ID.", () => host.Attachment.Session.NewDetectionId(), expand: true);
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
                    host.Feedback.Report(PatcherBehaviour.CoveragePlace, "Opened detection addition " + DetectionAddition.Id(key) + ".");
                });
            }), OpenBlock);
            ui.ActionRow(builder, new[] { open }, null);
        }

        void DraftChanged() {
            preparedCoverage = null;
            host.Feedback.ClearPlace(PatcherBehaviour.CoveragePlace);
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
                host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, "Discard changes", PatcherLog.Reason(e, useBaseException: true));
            }
        }

        void ReturnToSummary() {
            CloseForm();
            ui.Presentation.ResetTabScroll();
            ui.Presentation.RequestRefresh();
        }

        internal UiAct[] EditorActs(string block) {
            if (coverageCircuit == null || host.Attachment == null) return Array.Empty<UiAct>();
            var circuit = coverageCircuit;
            var identity = host.Selected.Identity;
            var session = host.Attachment.Session;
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
                host.Feedback.ClearPlace(PatcherBehaviour.CoveragePlace);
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
            host.Queue(PatcherBehaviour.CoveragePlace, "Coverage preview", pin => {
                if (coverageCircuit != circuit || newAddition != draftId || stamp != draft.Stamp) return;
                CoveragePreview preview;
                CoverageRoutes routes = null;
                try {
                    preview = addition == null ? session.PreviewCoverage(identity, circuit, value, pin(host.Selected)) : session.PreviewAddition(identity, addition, value, pin(host.Selected));
                    if (preview.Ranges != null) routes = CoverageRoutes.Preview(preview.Ranges);
                } catch (Exception e) {
                    host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, "Coverage preview", PatcherLog.Reason(e, useBaseException: true));
                    host.Presentation?.RequestRefresh();
                    return;
                }
                if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged) {
                    ClearPick();
                    ReadForm(current?[circuit]);
                    routes = CoverageRoutes.Read(host.CrossingCoverageScene, host.Selected.Handle, circuit, CommandBand.WorldMark.CandidateSelected);
                }
                // Clear circuit: the route, the island span fields and the drawing show the circuit as Clear leaves it.
                if (value == null && addition == null && preview.Error == null) {
                    ClearPick();
                    var ranges = preview.Ranges;
                    ReadForm(preview.Unchanged ? current?[circuit] : ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]) : null);
                }
                var warnings = preview.Error != null || value?.Ranges == null ? Array.Empty<string>() : Warnings(preview.Ranges ?? value.Ranges);
                preparedCoverage = new PreparedCoverage { Circuit = circuit, Addition = addition, Value = value, Preview = preview, Routes = routes, Warnings = warnings, Stamp = host.ChangeStamp() };
                preparedCoverage.CaptureDraft(draft.Stamp);
                if (preview.Error != null) host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, "Coverage preview", preview.Error);
                else host.Feedback.Report(PatcherBehaviour.CoveragePlace, CommandBand.DetectionPreviewMessage(name, preview.Unchanged, addition, value?.Kind, routes != null,
                    retainsOtherCircuits: preview.Lines.Count > 1, warnings: preview.Unchanged ? 0 : warnings.Count));
                host.Presentation?.RequestRefresh();
            });
        }

        // Warnings never block Apply, so a failure to read the pads, roads or controller only leaves them out.
        IReadOnlyList<string> Warnings(IReadOnlyList<SpanRange> ranges) {
            try { return CircuitRouteWorld.Warnings(draft.Route, ranges, host.Selected?.Handle as GameObject, host.TrackPoses); }
            catch (Exception e) {
                PatcherLog.Debug("Couldn't check for circuit warnings during Preview: " + PatcherLog.Reason(e, useBaseException: true));
                return Array.Empty<string>();
            }
        }

        void RefuseDraft(string reason) {
            preparedCoverage = null; appliedRoutes = null;
            host.Feedback.Report(PatcherBehaviour.CoveragePlace, reason);
            ui.Presentation.RequestRefresh();
        }

        internal static bool SuccessfulReport(string message) =>
            message.StartsWith("Apply ", StringComparison.Ordinal) || message.StartsWith("Preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Detach preview ready.", StringComparison.Ordinal) || message.StartsWith("Clear circuit preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Delete preview ready.", StringComparison.Ordinal);

        void Apply(TargetIdentity identity, PreparedCoverage prepared) {
            var owner = host.Selected.Handle;
            var session = host.Attachment.Session;
            var draftId = newAddition;
            var key = prepared.Addition == null ? prepared.Circuit : DetectionAddition.Key(session.ScenePatchFileKey, prepared.Addition);
            var name = prepared.Addition == null ? CoverageName(key, ReadCoverage(out _)) : "Detection addition " + prepared.Addition;
            var deleting = prepared.Addition != null && prepared.Value == null;
            host.Edit(PatcherBehaviour.CoveragePlace, prepared.Addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspection) => {
                if (coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(draft.Stamp) || prepared.Stamp != host.ChangeStamp())
                    throw new EditRefusal("The track, the circuit route or the island span changed. Click Preview again before you apply.");
                if (prepared.Addition == null) return edit.Cover(identity, prepared.Circuit, prepared.Value, inspection);
                return deleting ? edit.DeleteDetection(identity, prepared.Addition, inspection)
                    : edit.AddDetection(identity, prepared.Addition, prepared.Value, inspection);
            }, true, completed: applied => {
                if (!ReferenceEquals(owner, host.Selected?.Handle)) return;
                if (!applied) { preparedCoverage = null; ui.Presentation.RequestRefresh(); return; }
                State.Circuit = deleting ? null : key;
                ReturnToSummary();
                if (!deleting) ShowAppliedRoutes(owner, key);
                host.Feedback.Report(PatcherBehaviour.CoveragePlace, prepared.Value?.Kind == CircuitKind.Detached ? "Apply stopped detection on " + name + "."
                    : deleting ? "Apply deleted detection addition " + prepared.Addition + "."
                    : prepared.Value == null ? "Apply removed this mod's coverage setting for " + name + " and restored coverage from the map or other mods." : "Apply updated detection for " + name + ".");
            });
        }
    }
}
