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
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    // The inspected crossing's coverage as the Connections tab reads and shows it while no circuit editor is open:
    // its circuits with their spans and names, its equipment, and the buttons that open the circuit editor.
    internal sealed class CrossingCoverageSummary {
        sealed class CrossingState {
            internal string Circuit;
            internal bool EquipmentOpen;
            internal readonly HashSet<string> Details = new HashSet<string>(StringComparer.Ordinal);
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly Action<string, CircuitCoverage> openEditor;
        readonly ConditionalWeakTable<object, CrossingState> states = new ConditionalWeakTable<object, CrossingState>();

        internal CrossingCoverageSummary(PatcherBehaviour host, ScenePatcherUi ui, Action<string, CircuitCoverage> openEditor) {
            this.host = host;
            this.ui = ui;
            this.openEditor = openEditor;
        }

        CrossingState State => host.Inspected.Row == null ? null : states.GetValue(host.Inspected.Row.Handle, _ => new CrossingState());
        internal string SelectedCircuit => State?.Circuit;
        internal void Select(string circuit) => State.Circuit = circuit;

        // The applied route of the selected circuit, which the world draws.
        internal CoverageRoutes AppliedRoutes { get; set; }

        internal void ShowAppliedRoutes(object target, string circuit) =>
            AppliedRoutes = CoverageRoutes.Read(host.World.CrossingCoverageScene, target, circuit, CommandBand.WorldMark.Relation);

        internal CrossingCoverage Read(out string reason) {
            reason = null;
            if (host.Editor.Attachment == null) return null;
            try {
                return host.Editor.Attachment.Session.Coverages.Current(host.Inspected.Row.Identity);
            } catch (Exception e) {
                reason = PatcherLog.Reason(e, useBaseException: true);
                return null;
            }
        }

        ReferenceStatus Status(ReferenceKind kind, string id) =>
            host.Inspected.Row.CoverageStatus(kind, id, host.Scan.Inventory?.IsStale == true);

        internal string RangeText(SpanRange range) =>
            ReferenceReadout.Range(range.From, Status(ReferenceKind.Segment, range.From.Segment),
                range.To, Status(ReferenceKind.Segment, range.To.Segment));

        (SceneObservation Entry, string Name, string Path, string Id)[] Spans(string key, bool map = true) {
            if (host.World.CrossingCoverageScene == null) return Array.Empty<(SceneObservation, string, string, string)>();
            try {
                return host.World.CrossingCoverageScene.CircuitSpanReferences(host.Inspected.Row.Handle, key, map)
                    .Select(span => SpanOf(span.Handle as Component, span.Id))
                    .ToArray();
            } catch (Exception) { return Array.Empty<(SceneObservation, string, string, string)>(); }
        }

        (SceneObservation, string, string, string) SpanOf(Component component, string id) {
            var entry = component == null ? null : host.Scan.Inventory?.Entries.FirstOrDefault(e =>
                ReferenceEquals(e.Handle, component.gameObject) && e.Family == SceneFamilies.TrackSpan);
            var path = component == null ? null : $"{component.gameObject.scene.name}/{SceneHierarchy.PathOf(component.transform)}";
            return (entry, entry == null ? component?.name : InventoryPresentationState.Name(entry), path, id);
        }

        // A native circuit is named after its island span, qualified by path, and by span ID where the paths match too.
        Dictionary<string, string> Names(CrossingCoverage current) {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            if (current == null) return names;
            var native = current.Circuits
                .Where(c => c.Value.Kind != CircuitKind.Added)
                .Select(c => (c.Key, Island: Spans(c.Key).ElementAtOrDefault(1)))
                .ToArray();
            for (var i = 0; i < native.Length; i++) {
                var (key, island) = native[i];
                var namesakes = island.Name == null ? Array.Empty<string>() : native
                    .Where(other => other.Key != key && other.Island.Name == island.Name)
                    .Select(other => other.Island.Path)
                    .ToArray();
                string qualifier = null;
                if (namesakes.Length != 0) qualifier = namesakes.Contains(island.Path) ? $"{island.Path} / {island.Id}" : island.Path;
                names[key] = ReferenceReadout.Circuit(key, Status(ReferenceKind.Span, key), island.Name, qualifier, i + 1);
            }
            foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
                names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
            return names;
        }

        internal string Name(string key, CrossingCoverage current) =>
            Names(current).TryGetValue(key, out var name) ? name : ReferenceReadout.Circuit(key, Status(ReferenceKind.Span, key));

        internal bool OwnDetection(string key) => DetectionAddition.TryRead(key, out var owner, out _) &&
            (owner.Length == 0 || owner == host.Editor.Attachment?.Session.ScenePatchFileKey);

        // The key of this mod's detection addition with the given ID, or null.
        internal string OwnDetectionKey(CrossingCoverage current, string id) =>
            current?.Circuits.Select(c => c.Key).FirstOrDefault(key => OwnDetection(key) && DetectionAddition.Id(key) == id);

        internal static ICircuitTrack LiveRoutes() {
            try {
                return CrossingDetectionTrack.Routes();
            } catch (Exception) {
                return null;
            }
        }

        // A span's role with the length of track it covers, such as "Island (8.33 m)"; the role alone where the track gives no length.
        internal static string RoleWithLength(int role, SpanRange range, ICircuitRoutes routes) {
            var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
            var length = range == null ? null : CircuitSpans.Length(range, routes);
            return length == null ? caption : $"{caption} ({ReferenceReadout.Metres(Math.Round(length.Value, 2))})";
        }

        // Which spans a circuit has, for its collapsed Details line, such as "3 spans, island 8.33 m".
        static string SpansSummary(IReadOnlyList<SpanRange> ranges) {
            if (ranges == null || ranges.Count == 0) return null;
            var summary = ranges.Count == 1 ? "1 span" : $"{ranges.Count} spans";
            var island = Array.IndexOf(CircuitCoverage.Roles, "island");
            var length = island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()) : null;
            return length == null ? summary : $"{summary}, island {ReferenceReadout.Metres(Math.Round(length.Value, 2))}";
        }

        internal void Draw(UIPanelBuilder builder, CrossingCoverage current, string reason) {
            ui.Section(builder, "At this crossing", false);
            ui.Section(builder, "Crossing coverage", false);
            var state = State;
            if (reason != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, $"Coverage unavailable: {reason}"));
            if (current != null) {
                if (current.Circuits.Count == 0) ui.PlainLabel(builder, "No detection yet");
                if (state.Circuit != null && current[state.Circuit] == null) state.Circuit = null;
                if (current.Circuits.Count == 1) state.Circuit = current.Circuits[0].Key;
                var names = Names(current);
                foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                    DrawCircuit(builder, circuit.Key, names[circuit.Key], circuit.Value);
                var residue = $"Owned spans left by an incomplete cleanup: {String.Join(", ", current.Residue)}. Click Recheck.";
                if (current.Residue.Count > 0) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, residue));
            }
            DrawEquipment(builder, state);
            ui.Section(builder, "Change this crossing");
            DrawLaunchers(builder, current, reason);
            host.Inspector.Bell.Draw(builder);
            var bindings = host.Inspected.Row.Bindings.Where(line => !StarterReaders.IsReader(line) && !IsCircuitBinding(line));
            var references = host.Inspected.Row.ConnectionReferences
                .Where(r => !r.Caption.StartsWith("Circuit ", StringComparison.Ordinal));
            ui.ObservedBindings(builder, references, bindings);
        }

        static bool IsCircuitBinding(string line) => line.StartsWith("Circuit ", StringComparison.Ordinal) &&
            CircuitCoverage.Roles.Any(role => line.IndexOf($" {role}=", StringComparison.Ordinal) >= 0);

        // With detachPrepared, the circuit editor shows the circuit as the previewed detach leaves it.
        internal void DrawCircuit(UIPanelBuilder builder, string key, string name, CircuitCoverage value, bool detachPrepared = false) {
            var state = State;
            var detached = detachPrepared || value.Kind == CircuitKind.Detached;
            var tip = detached ? "This circuit is detached. Expand Details to see its map spans."
                : "Show where this circuit detects trains.";
            if (detachPrepared) tip = "Click Apply to detach this circuit.";
            ui.HRow(builder, row => {
                var button = ui.Button(row, name, () => {
                    state.Circuit = key;
                    AppliedRoutes = null;
                    if (!detached) ShowAppliedRoutes(host.Inspected.Row.Handle, key);
                    ui.Presentation.RequestRefresh();
                }).Tooltip(name, tip);
                button.RectTransform.FlexibleWidth();
                var nativeButton = button.RectTransform.GetComponentInChildren<Button>();
                var colors = nativeButton.colors;
                colors.normalColor = colors.pressedColor;
                if (state.Circuit == key) nativeButton.colors = colors;
            });
            var status = value.Kind == CircuitKind.Native ? "Map spans" : "Selected tracks";
            if (detached) status = "Detached";
            if (DetectionAddition.TryRead(key, out var owner, out _) && owner.Length != 0)
                status += $" · Added by {owner}{(OwnDetection(key) ? "" : ". Read only.")}";
            var spans = SpansSummary(value.CurrentRanges ?? value.SpanRanges);
            if (spans != null) status += $" · {spans}";
            var expanded = state.Details.Contains(key);
            // The status wraps on its own line, so the Details toggle stays inside the window at the default width.
            ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(status));
            ui.DisclosureSection(builder, "Details", expanded, () => {
                if (expanded) state.Details.Remove(key);
                else state.Details.Add(key);
            }, divider: false);
            if (expanded) DrawCircuitDetails(builder, key, value);
        }

        void DrawCircuitDetails(UIPanelBuilder builder, string key, CircuitCoverage value) {
            var spans = Spans(key);
            var selectedSpans = value.Kind == CircuitKind.Added || value.Kind == CircuitKind.Tracks ? Spans(key, map: false) : null;
            var ranges = value.CurrentRanges ?? value.SpanRanges;
            var routes = ranges == null ? null : LiveRoutes();
            for (var i = 0; i < CircuitCoverage.Roles.Length; i++) {
                var span = spans.ElementAtOrDefault(i);
                var current = selectedSpans == null ? default : selectedSpans.ElementAtOrDefault(i);
                var role = RoleWithLength(i, ranges?.ElementAtOrDefault(i), routes);
                var name = span.Name ?? current.Name;
                ui.Section(builder, name == null ? role : $"{role} · {name}", false);
                DrawSpan(span);
                DrawSpan(current);
                if (ranges != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable(RangeText(ranges[i])));
            }

            void DrawSpan((SceneObservation Entry, string Name, string Path, string Id) span) {
                if (span.Id == null) return;
                var status = Status(ReferenceKind.Span, span.Id);
                ui.PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
                if (span.Entry != null)
                    ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(span.Entry.Identity, status)));
                else if (span.Path != null)
                    ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.TargetPath(span.Path, "Track.TrackSpan", status)));
            }
        }

        void DrawEquipment(UIPanelBuilder builder, CrossingState state) {
            var equipment = host.Scan.Inventory?.Entries
                .Where(entry => entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell)
                .Where(entry => entry.Handle is GameObject part
                    && ReferenceEquals(CrossingDeviceWorld.ControllerOf(part), host.Inspected.Row.Handle))
                .ToArray() ?? Array.Empty<SceneObservation>();
            var title = ModObjects.IsPath(host.Inspected.Row.Identity.Path) ? "Crossing equipment" : "Map equipment";
            ui.DisclosureSection(builder, $"{title} ({equipment.Length})", state.EquipmentOpen,
                () => state.EquipmentOpen = !state.EquipmentOpen);
            if (!state.EquipmentOpen) return;
            foreach (var entry in equipment) {
                var name = InventoryPresentationState.Name(entry);
                var part = EquipmentPart(entry);
                var text = ScenePatcherUi.Literal(part == null ? name : $"{name} · {part}");
                ui.Line(builder, text, name, "Select this part in the outliner to change its placement or activity.");
            }
        }

        static string EquipmentPart(SceneObservation entry) {
            if (entry.Family == SceneFamilies.CrossingBell) return "Bell";
            var lights = entry.Bindings.Any(line => line.StartsWith("Mast light ", StringComparison.Ordinal));
            var gate = entry.Bindings.Any(line => line.StartsWith("Mast gate ", StringComparison.Ordinal));
            if (lights && gate) return "Lights and gate";
            if (lights) return "Lights";
            return gate ? "Gate" : null;
        }

        void DrawLaunchers(UIPanelBuilder builder, CrossingCoverage current, string reason) {
            var key = current == null ? null : State.Circuit;
            var addition = DetectionAddition.Id(key);
            var block = host.Blocks.ChoiceBlock ?? host.Blocks.EditBlock() ?? reason;
            string editBlock = block;
            if (block == null && key == null)
                editBlock = current?.Circuits.Count > 1 ? "Select a circuit above, then click Edit circuit."
                    : "There is no circuit to edit.";
            else if (block == null && addition != null && !OwnDetection(key))
                editBlock = "Only the mod that added this detection can edit it.";
            var addTip = current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                : "Add detection for an extra track. To move existing detection, use Edit circuit.";
            ui.ActionRow(builder, new[] {
                ScenePatcherUi.Slot(addition == null ? "Edit circuit" : "Edit detection addition",
                    "Change where the selected circuit detects trains. The editor opens with its current circuit route and island span.",
                    editBlock, () => openEditor(key, current[key])),
                ScenePatcherUi.Slot("Add detection", addTip, block, () => openEditor(null, null)),
            }, null);
        }
    }
}
