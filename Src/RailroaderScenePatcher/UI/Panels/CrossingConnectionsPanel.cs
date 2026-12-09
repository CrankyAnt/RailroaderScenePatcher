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
using RailroaderScenePatcher.World.Overlay;
using RailroaderScenePatcher.World;
using UI.Builder;
using UI.Common;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels;

internal enum CoveragePick { Start, End, Island }

internal enum CircuitEditing { Native, Addition, NewAddition }

internal sealed class CrossingConnectionsPanel(ScenePatcherUi ui, Func<SceneObservation?> selected, Func<SceneInventory?> inventory, Func<MapEditorAttachment?> attachment,
    Func<CrossingCoverageScene?> coverageScene, EditFeedback feedback,
    (EditSubmit Edit, QueueRun Queue, Func<string?> ChangeStamp, Func<string?> EditBlock, Func<bool> FileLocked, Func<bool> Guided) session,
    (Func<string> ActiveTab, Action<string> ShowTab, Func<string?> ChoiceBlock, Func<string?> PickBlock, Action<UIPanelBuilder> DrawBell) inspector,
    (Func<SpatialSelection?> Selection, Action<CoveragePick> BeginPick, Action CancelSelection, Func<SpatialCandidate, string, (TrackLocation? At, TrackClick Problem)> Locate) world,
    (Func<TrackLocation, IReadOnlyList<Vector3>?> EndMark, Func<CircuitRoute, GameObject?, IslandSpan?> Propose,
        Func<CircuitRoute?, IReadOnlyList<SpanRange>, GameObject?, IReadOnlyList<string>> Warnings) track) {
    const string CoveragePlace = PatcherBehaviour.CoveragePlace;

    sealed class CrossingConnectionsState {
        internal string? Circuit;
        internal bool EquipmentOpen;
        internal readonly HashSet<string> Details = new HashSet<string>(StringComparer.Ordinal);
    }

    sealed class PreparedCoverage(string circuit, string? addition, CircuitCoverage? value, CoveragePreview preview, CoverageRoutes? routes,
        IReadOnlyList<string> warnings, string? stamp, string draft) {
        internal readonly string Circuit = circuit;
        internal readonly string? Addition = addition, Stamp = stamp;
        internal readonly CircuitCoverage? Value = value;
        internal readonly CoveragePreview Preview = preview;
        internal readonly CoverageRoutes? Routes = routes;
        internal readonly IReadOnlyList<string> Warnings = warnings;
        internal bool Matches(string draftStamp) => draft == draftStamp && (Routes == null || Routes.Current);
    }

    readonly ConditionalWeakTable<object, CrossingConnectionsState> states = new ConditionalWeakTable<object, CrossingConnectionsState>();
    readonly CircuitDraft draft = new CircuitDraft();

    string? coverageCircuit, additionId;
    CircuitEditing editing;
    string newAddition = "";
    CoveragePick? choosing;
    bool discardOpen, editorDetached;
    object? editorOwner;
    ConfirmedSelection? coveragePick;
    PreparedCoverage? preparedCoverage;
    CoverageRoutes? appliedRoutes, draftRoutes;
    string? draftRoutesStamp;
    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)>? endMarks;
    int endMarksRevision = -1;

    CrossingConnectionsState? State => selected() is { } current ? states.GetValue(current.Handle, _ => new CrossingConnectionsState()) : null;
    internal string? SelectedCircuit => State?.Circuit;
    internal string? ActiveCircuit => coverageCircuit;
    internal CoveragePick? Choosing { get => choosing; set => choosing = value; }
    internal string PreviewSnapshot => draft.Revision + (preparedCoverage == null ? "" : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error);

    bool DraftDirty => coverageCircuit != null && (!String.IsNullOrEmpty(newAddition) || draft.Changed);
    bool DetachPrepared => preparedCoverage?.Circuit == coverageCircuit && preparedCoverage?.Value?.Kind == CircuitKind.Detached &&
        preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged && preparedCoverage.Matches(draft.Stamp) &&
        preparedCoverage.Stamp == session.ChangeStamp();
    SceneObservation Selected => selected()!;

    internal void ClearCircuitSelection() { coverageCircuit = additionId = null; editing = CircuitEditing.Native; }
    internal void ResetPreview() { choosing = null; preparedCoverage = null; appliedRoutes = null; }

    void ShowAppliedRoutes(object target, string circuit) =>
        appliedRoutes = CoverageRoutes.Read(coverageScene()!, target, circuit, WorldMarks.WorldMark.Relation);

    internal CoverageRoutes? ShownRoutes() {
        if (inspector.ActiveTab() != ScenePatcherUi.ConnectionsTab || session.FileLocked() || session.Guided() || inventory()?.IsStale == true) return null;
        var full = !ui.Presentation!.Compact;
        if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null) {
            if (coverageCircuit != null) preparedCoverage.Routes.EndMarks = EndMarks();
            return preparedCoverage.Routes;
        }
        if (coverageCircuit != null) return DraftRoutes();
        return full && appliedRoutes?.Current == true ? appliedRoutes : null;
    }

    CoverageRoutes DraftRoutes() {
        var stamp = draft.Stamp;
        if (draftRoutesStamp == stamp && draftRoutes?.Current != false) return draftRoutes!;
        draftRoutesStamp = stamp;
        var route = draft.Route;
        var island = route == null ? null : draft.EnteredIsland;
        var islandStretches = island == null ? null : route!.Stretches(Math.Max(0, island.From), Math.Min(route.Length, island.To));
        draftRoutes = CoverageRoutes.Draft(route?.Stretches(0, route.Length)!, islandStretches!, EndMarks());
        return draftRoutes;
    }

    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks() {
        if (endMarks != null && endMarksRevision == draft.Revision) return endMarks;
        endMarksRevision = draft.Revision;
        var marks = new List<(IReadOnlyList<Vector3>, Color)>();
        foreach (var (at, color) in new[] { (draft.Start, CoverageRoutes.StartColor), (draft.End, CoverageRoutes.EndColor) }) {
            var mark = at == null ? null : track.EndMark(at);
            if (mark != null) marks.Add((mark, color));
        }
        endMarks = marks;
        return endMarks;
    }

    CrossingCoverage? ReadCoverage(out string? reason) {
        reason = null;
        if (attachment() is not { } editor) return null;
        try { return editor.Session.Coverage(Selected.Identity); }
        catch (Exception e) { reason = PatcherLog.Reason(e, useBaseException: true); return null; }
    }

    ReferenceStatus RefStatus(ReferenceKind kind, string id) => Selected.CoverageStatus(kind, id, inventory()?.IsStale == true);

    (SceneObservation? Entry, string? Name, string? Path, string? Id)[] CoverageSpans(string key, bool map = true) {
        if (coverageScene() is not { } scene) return Array.Empty<(SceneObservation?, string?, string?, string?)>();
        try {
            return scene.CircuitSpanReferences(Selected.Handle, key, map).Select(span => {
                var component = span.Handle as Component;
                var entry = component == null ? null : inventory()?.Entries.FirstOrDefault(e =>
                    ReferenceEquals(e.Handle, component.gameObject) && e.Family == SceneFamilies.TrackSpan);
                var path = component == null ? null : component.gameObject.scene.name + "/" + SceneHierarchy.PathOf(component.transform);
                return (entry, entry == null ? component?.name : InventoryPresentationState.Name(entry), path, (string?)span.Id);
            }).ToArray();
        } catch (Exception) { return Array.Empty<(SceneObservation?, string?, string?, string?)>(); }
    }

    Dictionary<string, string> CoverageNames(CrossingCoverage? current) {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (current == null) return names;
        var native = current.Circuits.Where(c => c.Value.Kind != CircuitKind.Added)
            .Select(c => (c.Key, Island: CoverageSpans(c.Key).ElementAtOrDefault(1))).ToArray();
        for (var i = 0; i < native.Length; i++) {
            var (key, island) = native[i];
            var duplicate = island.Name == null ? Array.Empty<string?>() : native.Where(other => other.Key != key &&
                other.Island.Name == island.Name).Select(other => other.Island.Path).ToArray();
            var qualifier = duplicate.Length == 0 ? null : duplicate.Contains(island.Path) ? island.Path + " / " + island.Id : island.Path;
            names[key] = ReferenceReadout.Circuit(key, RefStatus(ReferenceKind.Span, key), island.Name!, qualifier!, i + 1);
        }
        foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
            names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
        return names;
    }

    internal string? ActiveCircuitName() => coverageCircuit == null ? null : editing == CircuitEditing.NewAddition ? "Add detection"
        : editing == CircuitEditing.Addition ? "Detection addition " + additionId : CoverageName(coverageCircuit, ReadCoverage(out _));

    string CoverageName(string key, CrossingCoverage? current) => CoverageNames(current).TryGetValue(key, out var name)
        ? name : ReferenceReadout.Circuit(key, RefStatus(ReferenceKind.Span, key));

    internal void Draw(UIPanelBuilder builder) {
        var current = ReadCoverage(out var reason);
        if (coverageCircuit != null) { DrawCircuitEditor(builder, current); return; }

        ScenePatcherUi.Section(builder, "At this crossing", false);
        ScenePatcherUi.Section(builder, "Crossing coverage", false);
        var state = State!;
        if (reason != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, "Coverage unavailable: " + reason));
        if (current != null) {
            if (current.Circuits.Count == 0) ScenePatcherUi.PlainLabel(builder, "No detection yet");
            if (state.Circuit != null && current[state.Circuit] == null) state.Circuit = null;
            if (current.Circuits.Count == 1) state.Circuit = current.Circuits[0].Key;
            var names = CoverageNames(current);
            foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                DrawCircuitSummary(builder, state, circuit.Key, names[circuit.Key], circuit.Value);
            if (current.Residue.Count > 0)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Owned spans left by an incomplete cleanup: " + String.Join(", ", current.Residue) + ". Click Recheck."));
        }
        DrawMapEquipment(builder, state);
        ScenePatcherUi.Section(builder, "Change this crossing");
        DrawLaunchers(builder, current, reason);
        inspector.DrawBell(builder);

        var bindings = Selected.MarkerBindings.Concat(Selected.OtherBindings);
        var references = Selected.ConnectionReferences.Where(r => !r.Caption.StartsWith("Circuit ", StringComparison.Ordinal));
        ui.ObservedBindings(builder, references, bindings);
    }

    void DrawCircuitSummary(UIPanelBuilder builder, CrossingConnectionsState state, string key, string name, CircuitCoverage value, bool detachPrepared = false) {
        var detached = detachPrepared || value.Kind == CircuitKind.Detached;
        var tip = detachPrepared ? "Click Apply to detach this circuit."
            : detached ? "This circuit is detached. Expand Details to see its map spans." : "Show where this circuit detects trains.";
        ScenePatcherUi.HRow(builder, row => {
            var button = ui.Button(row, name, () => {
                state.Circuit = key;
                appliedRoutes = null;
                if (!detached) ShowAppliedRoutes(Selected.Handle, key);
                ui.Presentation!.RequestRefresh();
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
        ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(status));
        ui.DisclosureSection(builder, "Details", expanded, () => {
            if (expanded) state.Details.Remove(key); else state.Details.Add(key);
        }, divider: false);
        if (expanded) DrawCircuitDetails(builder, key, value);
    }

    static ICircuitRoutes? LiveRoutes() {
        try { return CrossingDetectionTrack.Routes(); } catch (Exception) { return null; }
    }

    static string RoleWithLength(int role, SpanRange? range, ICircuitRoutes? routes) {
        var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
        var length = range == null ? null : CircuitSpans.Length(range, routes!);
        return length == null ? caption : caption + " (" + ReferenceReadout.Metres(Math.Round(length.Value, 2)) + ")";
    }

    static string? SpansSummary(IReadOnlyList<SpanRange>? ranges) {
        if (ranges == null || ranges.Count == 0) return null;
        var summary = ranges.Count + (ranges.Count == 1 ? " span" : " spans");
        var island = Array.IndexOf(CircuitCoverage.Roles, "island");
        var length = island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()!) : null;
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
            ScenePatcherUi.Section(builder, name == null ? role : role + " · " + name, false);
            DrawSpan(span);
            DrawSpan(current);
            if (ranges == null) continue;
            var range = ranges[i];
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Range(range.From, RefStatus(ReferenceKind.Segment, range.From.Segment),
                range.To, RefStatus(ReferenceKind.Segment, range.To.Segment))));
        }

        void DrawSpan((SceneObservation? Entry, string? Name, string? Path, string? Id) span) {
            if (span.Id == null) return;
            var status = RefStatus(ReferenceKind.Span, span.Id);
            ScenePatcherUi.PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
            if (span.Entry != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(span.Entry.Identity, status)));
            else if (span.Path != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.TargetPath(span.Path, "Track.TrackSpan", status)));
        }
    }

    void DrawMapEquipment(UIPanelBuilder builder, CrossingConnectionsState state) {
        var equipment = inventory()?.Entries.Where(entry => (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell) &&
            entry.Handle is GameObject part && ReferenceEquals(CrossingDeviceWorld.ControllerOf(part), Selected.Handle)).ToArray() ?? Array.Empty<SceneObservation>();
        var title = ModObjects.IsPath(Selected.Identity.Path) ? "Crossing equipment" : "Map equipment";
        ui.DisclosureSection(builder, title + " (" + equipment.Length + ")", state.EquipmentOpen, () => state.EquipmentOpen = !state.EquipmentOpen);
        if (!state.EquipmentOpen) return;
        foreach (var entry in equipment) {
            var name = InventoryPresentationState.Name(entry);
            var lights = entry.Bindings.Any(line => line.StartsWith("Mast light ", StringComparison.Ordinal));
            var gate = entry.Bindings.Any(line => line.StartsWith("Mast gate ", StringComparison.Ordinal));
            var label = entry.Family == SceneFamilies.CrossingBell ? "Bell" : lights && gate ? "Lights and gate"
                : lights ? "Lights" : gate ? "Gate" : null;
            ScenePatcherUi.Line(builder, ScenePatcherUi.Literal(label == null ? name : name + " · " + label), name, "Select this part in the outliner to change its placement or activity.");
        }
    }

    bool OwnDetection(string key) => DetectionAddition.TryRead(key, out var owner, out _) &&
        (owner.Length == 0 || owner == attachment()?.Session.ScenePatchFileKey);

    void DrawLaunchers(UIPanelBuilder builder, CrossingCoverage? current, string? reason) {
        var key = current == null ? null : State!.Circuit;
        var addition = DetectionAddition.Id(key!);
        var block = inspector.ChoiceBlock() ?? session.EditBlock() ?? reason;
        var editBlock = block ?? (key == null ? (current?.Circuits.Count > 1 ? "Select a circuit above, then click Edit circuit." : "There is no circuit to edit.")
            : addition != null && !OwnDetection(key) ? "Only the mod that added this detection can edit it." : null);
        ui.ActionRow(builder, new[] {
            ScenePatcherUi.Slot(addition == null ? "Edit circuit" : "Edit detection addition",
                "Change where the selected circuit detects trains. The editor opens with its current circuit route and island span.", editBlock,
                () => OpenEditor(key, current![key!])),
            ScenePatcherUi.Slot("Add detection", current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                : "Add detection for an extra track. To move existing detection, use Edit circuit.", block, () => OpenEditor(null, null)),
        }, null);
    }

    void OpenEditor(string? key, CircuitCoverage? value) {
        ClearPick();
        editorOwner = Selected.Handle;
        coverageCircuit = key ?? "";
        var id = key == null ? "" : DetectionAddition.Id(key);
        editing = id == "" ? CircuitEditing.NewAddition : id == null ? CircuitEditing.Native : CircuitEditing.Addition;
        additionId = editing == CircuitEditing.Addition ? id : null;
        newAddition = "";
        preparedCoverage = null;
        appliedRoutes = null;
        ReadForm(value);
        feedback.ClearPlace(CoveragePlace);
        ui.Presentation!.ResetTabScroll();
    }

    internal void CloseForm() {
        ClearPick();
        if (choosing.HasValue && world.Selection()?.Pending != null) world.Selection()!.Cancel();
        coverageCircuit = additionId = null;
        editing = CircuitEditing.Native;
        editorOwner = null;
        preparedCoverage = null; appliedRoutes = null; draftRoutes = null; draftRoutesStamp = null;
        newAddition = "";
        choosing = null;
        draft.Open(null, null!);
    }

    void ClearPick() {
        if (coveragePick != null && ReferenceEquals(coveragePick, world.Selection()?.Confirmed)) world.Selection()!.Consume();
        coveragePick = null;
    }

    internal void CheckEditorContext() {
        if (coverageCircuit == null || discardOpen) return;
        if (!ReferenceEquals(editorOwner, selected()?.Handle)) { CloseForm(); return; }
        if (inspector.ActiveTab() == ScenePatcherUi.ConnectionsTab || session.Guided() || session.FileLocked()) return;
        var next = inspector.ActiveTab();
        inspector.ShowTab(ScenePatcherUi.ConnectionsTab);
        ConfirmDiscard(() => { ReturnToSummary(); inspector.ShowTab(next); });
    }

    internal void LeaveCircuitEditor(Action next) => ConfirmDiscard(() => {
        if (coverageCircuit != null) {
            if (choosing.HasValue && world.Selection()?.Pending != null) world.CancelSelection();
            CloseForm();
            ui.Presentation!.ResetTabScroll();
        }
        next();
    });

    void BeginPick(CoveragePick pick) {
        if (world.Selection() is not { } selection || selection.Pending != null) return;
        ClearPick();
        feedback.ClearPlace(CoveragePlace);
        world.BeginPick(pick);
        ui.Presentation!.RequestRefresh();
    }

    void PickEnd(bool start, TrackLocation at) {
        var owner = selected()?.Handle as GameObject;
        try { draft.Pick(start, at, CrossingDetectionTrack.Routes(), route => track.Propose(route, owner)); }
        catch (Exception e) {
            feedback.Refuse(CoveragePlace, "Circuit route", PatcherLog.Reason(e, useBaseException: true)!);
            return;
        }
        if (draft.RouteFault != null) feedback.ClearPlace(CoveragePlace);
        else feedback.Report(CoveragePlace, NextStep());
    }

    internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection? picked) {
        if (!(choosing is CoveragePick pick)) return;
        choosing = null;
        if (coverageCircuit == null || selected() is not { } current || picked?.Source?.Equals(SelectionIdentity.SceneObject(current.Identity)) != true) return;
        coveragePick = picked;
        preparedCoverage = null;
        var at = ClickedLocation(candidate, picked);
        if (at == null) return;
        if (pick != CoveragePick.Island) PickEnd(pick == CoveragePick.Start, at);
        else {
            var problem = draft.Place(at);
            if (problem != null) feedback.Report(CoveragePlace, problem.Text, problem.Tone);
        }
    }

    TrackLocation? ClickedLocation(SpatialCandidate candidate, ConfirmedSelection picked) {
        const string action = "Track location from the click";
        var segment = picked.Identity.Identifier!;
        try {
            var (at, problem) = world.Locate(candidate, segment);
            if (problem == TrackClick.NoTrackGraph) { feedback.Refuse(CoveragePlace, action, "the track graph is unavailable in this game build, so the patcher can't locate the click on the track"); return null; }
            if (problem == TrackClick.NoPoint) throw new InvalidOperationException("the patcher couldn't find the clicked point on the segment's curve");
            if (at == null || at.Segment != segment) throw new InvalidOperationException("the patcher couldn't measure the distance along segment " + segment);
            return at;
        } catch (Exception e) {
            feedback.Refuse(CoveragePlace, action, PatcherLog.Reason(e, useBaseException: true)!.TrimEnd('.') + ". Click the track again.");
            return null;
        }
    }

    internal void ReadOpenAfterReplay() {
        if (coverageCircuit == null || editing == CircuitEditing.NewAddition || attachment() is not { } editor || selected()?.Identity.Structure != CrossingCoverageScene.Structure) return;
        preparedCoverage = null;
        if (DraftDirty) return;
        try {
            var circuit = editor.Session.Coverage(Selected.Identity).Circuits.FirstOrDefault(c => c.Key == coverageCircuit);
            if (circuit.Key != null) ReadForm(circuit.Value);
        } catch (Exception) { }
    }

    void ReadForm(CircuitCoverage? value) {
        ICircuitTrack? routes = null;
        try { routes = CrossingDetectionTrack.Routes(); } catch (Exception) { }
        draft.Open(value, routes!);
        draftRoutes = null; draftRoutesStamp = null;
        editorDetached = value?.Kind == CircuitKind.Detached;
    }

    internal UiAct[] PickActs() => new[] {
        ScenePatcherUi.Slot("Pick start",
            "Click the track where the circuit starts, away from the crossing, then click Confirm. The end stays where it is.",
            inspector.PickBlock(), () => BeginPick(CoveragePick.Start), "Pick the start of the circuit route"),
        ScenePatcherUi.Slot("Pick end",
            "Click the track where the circuit ends, past the crossing, then click Confirm. The start stays where it is.",
            inspector.PickBlock(), () => BeginPick(CoveragePick.End), "Pick the end of the circuit route"),
        ScenePatcherUi.Slot("Place island",
            "Click the circuit route where the road crosses it, then click Confirm. The island span centers on that point.",
            inspector.PickBlock() ?? draft.RouteProblem?.Text, () => BeginPick(CoveragePick.Island), "Place the island span"),
    };

    internal (string Text, StatusTone Tone) NextStep() {
        if (choosing is CoveragePick pick && world.Selection()?.Pending != null) {
            switch (pick) {
                case CoveragePick.Start: return ("Click the track where the circuit starts, then click Confirm.", StatusTone.Plain);
                case CoveragePick.End: return ("Click the track where the circuit ends, then click Confirm.", StatusTone.Plain);
                default: return ("Click the circuit route where the road crosses it, then click Confirm.", StatusTone.Plain);
            }
        }
        if (draft.RouteFault != null) return (draft.RouteFault.Text, StatusTone.Bad);
        if (draft.Start == null) return ("Step 1 of 3: " + CircuitDraft.PickStart, StatusTone.Plain);
        if (draft.End == null) return ("Step 2 of 3: " + CircuitDraft.PickEnd, StatusTone.Plain);
        if (draft.Route == null) return (draft.RouteProblem!.Text, StatusTone.Plain);
        if (draft.Island == null) return (CircuitDraft.PlaceIsland, StatusTone.Plain);
        if (draft.Changed) return ("Step 3 of 3: Check the island span, then click Preview.", StatusTone.Plain);
        return ("This circuit keeps its spans until you pick a new start or end, or move or resize the island span.", StatusTone.Plain);
    }

    static string EndLine(string caption, string mark, TrackLocation? at) {
        if (at == null) return $"{caption}: not picked yet";
        return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
    }

    string IslandNote() {
        switch (draft.Island!.Basis) {
            case IslandBasis.Pad: return "Proposed at the crossing pad on the circuit route.";
            case IslandBasis.Road: return "Proposed where the road crosses the circuit route.";
            case IslandBasis.Click: return "Placed where you clicked.";
            default: return "Current island span.";
        }
    }

    void DrawCircuitEditor(UIPanelBuilder builder, CrossingCoverage? current) {
        var circuitKey = coverageCircuit!;
        var creating = editing == CircuitEditing.NewAddition;
        ScenePatcherUi.Section(builder, creating ? "Add detection" : editing == CircuitEditing.Native ? "Edit circuit" : "Edit detection addition", false);
        if (DetachPrepared && current?[circuitKey] is CircuitCoverage circuit) {
            DrawCircuitSummary(builder, State!, circuitKey, CoverageName(circuitKey, current), circuit, detachPrepared: true);
            return;
        }
        if (!creating) ScenePatcherUi.PlainLabel(builder, CoverageName(circuitKey, current));
        if (editorDetached)
            ScenePatcherUi.PlainLabel(builder, "These are the map's own spans. Click Preview, then Apply to use them as selected tracks. Click Clear circuit to restore the coverage without this mod's setting.");
        var block = session.EditBlock();
        if (creating) DrawNewDetectionId(builder, current, inspector.ChoiceBlock() ?? block);

        ScenePatcherUi.Section(builder, "Circuit route");
        var step = NextStep();
        ScenePatcherUi.ToneLabel(builder, step.Text, step.Tone);
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("Start", "white", draft.Start)));
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("End", "pink", draft.End)));
        if (draft.Route != null) {
            var segments = draft.Route.Segments;
            var count = segments.Count + (segments.Count == 1 ? " track segment" : " track segments");
            var length = ReferenceReadout.Metres(Math.Round(draft.Route.Length, 1));
            var found = $"The game's route search finds {count} between them ({String.Join(", ", segments)}), {length} of track.";
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(found));
        }
        ui.ActionRow(builder, PickActs(), null);

        if (draft.Route != null && draft.Island != null) {
            ui.ValueRow(builder, "Island span", "m", CircuitDraft.IslandLabels, draft.IslandFields, 0, block,
                "Measure Center from the start of the circuit route, in meters. Length is the amount of track the island span "
                    + "covers. Each approach span starts at one end of the island span.", _ => true);
            ScenePatcherUi.PlainLabel(builder, IslandNote());
        }

        ScenePatcherUi.Section(builder, "Detection spans");
        ScenePatcherUi.PlainLabel(builder, CircuitParts);
        var prepared = preparedCoverage != null && preparedCoverage.Circuit == circuitKey && preparedCoverage.Matches(draft.Stamp) ? preparedCoverage : null;
        var ranges = prepared?.Value?.Ranges ?? (!draft.Changed ? draft.Stored : null);
        var routes = ranges == null ? null : LiveRoutes();
        if (ranges == null) ScenePatcherUi.PlainLabel(builder, "Click Preview to see the approach spans and the island span.");
        else for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
            var range = ranges[role];
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(RoleWithLength(role, range, routes) + ": " + ReferenceReadout.Range(range.From, RefStatus(ReferenceKind.Segment, range.From.Segment),
                range.To, RefStatus(ReferenceKind.Segment, range.To.Segment))));
        }
        if (prepared != null && prepared.Preview.Error == null && !prepared.Preview.Unchanged)
            foreach (var warning in prepared.Warnings) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Warning: " + warning));
    }

    internal const string CircuitParts = "The approach spans start the lights and the bell, and then lower the gates, when a train on them is about to reach the crossing. "
        + "The island span keeps the gates down while any car is on it, moving or standing. Approach A and approach B are interchangeable.";

    void DrawNewDetectionId(UIPanelBuilder builder, CrossingCoverage? current, string? block) {
        ui.IdRow(builder, "Detection addition ID", newAddition, value => { newAddition = value; DraftChanged(); }, block,
            "Use an ID that is unique in this mod's scene patch file.", "Generate detection addition ID",
            "Fill the field with an unused detection addition ID. You can edit the ID.", () => attachment()!.Session.NewDetectionId(), expand: true);
        string? Existing() {
            var id = (newAddition ?? "").Trim();
            return current?.Circuits.Select(c => c.Key).FirstOrDefault(key => OwnDetection(key) && DetectionAddition.Id(key) == id);
        }
        string? OpenBlock() => block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
        var open = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Open existing addition", "Open the editor for this detection addition.", null, () => {
            var key = Existing();
            if (block != null || key == null) return;
            ConfirmDiscard(() => {
                State!.Circuit = key;
                OpenEditor(key, current![key]);
                feedback.Report(CoveragePlace, "Opened detection addition " + DetectionAddition.Id(key) + ".", StatusTone.Plain);
            });
        }), OpenBlock);
        ui.ActionRow(builder, new[] { open }, null);
    }

    void DraftChanged() {
        preparedCoverage = null;
        feedback.ClearPlace(CoveragePlace);
        ui.FieldsChanged();
        ui.Presentation!.RequestRefresh();
    }

    internal void ConfirmDiscard(Action action, bool apply = false) {
        if (!DraftDirty) { action(); return; }
        if (discardOpen) return;
        discardOpen = true;
        var owner = selected()?.Handle;
        var circuit = coverageCircuit;
        void Choose(bool discard, Action dismiss) {
            discardOpen = false;
            dismiss();
            if (discard && ReferenceEquals(owner, selected()?.Handle) && circuit == coverageCircuit) action();
            ui.Presentation!.RequestRefresh();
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
            feedback.Refuse(CoveragePlace, "Discard changes", PatcherLog.Reason(e, useBaseException: true)!);
        }
    }

    void ReturnToSummary() {
        CloseForm();
        ui.Presentation!.ResetTabScroll();
        ui.Presentation!.RequestRefresh();
    }

    internal UiAct[] EditorActs(string? block) {
        if (coverageCircuit == null || attachment() is not { } editor) return Array.Empty<UiAct>();
        var circuit = coverageCircuit;
        var identity = Selected.Identity;
        var creating = editing == CircuitEditing.NewAddition;
        var current = ReadCoverage(out var reason);
        var last = CrossingCoverage.LastCovered(current!, circuit);
        var preview = ScenePatcherUi.Slot("Preview", "Check the circuit route and see the spans that Apply would write. Preview changes nothing.", block ?? reason ??
            (DetachPrepared ? "The detach preview is ready. Click Close editor to return without applying it." : null), () => {
            var id = creating ? (newAddition ?? "").Trim() : additionId;
            if (id == "") { RefuseDraft(CircuitDraft.MissingAdditionId); return; }
            if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && DetectionAddition.Id(c.Key) == id) == true) {
                RefuseDraft(CircuitDraft.AdditionExists); return;
            }
            CircuitCoverage? value; CircuitFault? problem;
            try { value = draft.Value(id != null, CrossingDetectionTrack.Routes(), out problem); }
            catch (Exception e) { value = null; problem = CircuitDraft.PreviewFailed(PatcherLog.Reason(e, useBaseException: true)!); }
            if (value == null) RefuseDraft(problem!);
            else Prepare(editor, identity, circuit, value, id);
        });
        string? ApplyBlock() => block ?? CircuitDraft.ApplyBlock(preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null
            && preparedCoverage.Matches(draft.Stamp), preparedCoverage?.Preview.Unchanged == true);
        var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () => {
            var prepared = preparedCoverage;
            if (ApplyBlock() != null) return;
            void Run() => Apply(identity, prepared!);
            if (prepared!.Value == null) ConfirmDiscard(Run, apply: true);
            else Run();
        }), ApplyBlock);
        var close = ScenePatcherUi.Slot(CircuitDraft.CloseEditor, "Return to the crossing summary.", inspector.ChoiceBlock(), () => ConfirmDiscard(() => {
            feedback.ClearPlace(CoveragePlace);
            ReturnToSummary();
        }));
        if (creating) return new[] { preview, apply, close };
        if (editing == CircuitEditing.Addition)
            return new[] { preview, apply, ScenePatcherUi.Slot("Delete", "Preview the removal. Click Apply to delete this detection addition.",
                block ?? reason ?? (current?[circuit] == null ? "This addition isn't in the scene patch file yet."
                    : last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null),
                () => Prepare(editor, identity, circuit, null, additionId)), close };
        return new[] { preview, apply,
            ScenePatcherUi.Slot("Detach", "Preview detaching this circuit. Click Apply to stop detection and keep its map spans.",
                block ?? reason ?? (last ? "This is the last covered circuit. Detaching it would leave the crossing without detection."
                    : DetachPrepared ? "The detach preview is ready." : null),
                () => Prepare(editor, identity, circuit, CircuitCoverage.Detached, null)),
            ScenePatcherUi.Slot(CircuitDraft.ClearCircuit, "Preview removing this mod's setting for this circuit. Click Apply to restore the coverage without that setting.", block ?? reason,
                () => Prepare(editor, identity, circuit, null, null)),
            close };
    }

    void Prepare(MapEditorAttachment editor, TargetIdentity identity, string circuit, CircuitCoverage? value, string? addition) {
        preparedCoverage = null; appliedRoutes = null;
        var current = addition == null ? ReadCoverage(out _) : null;
        var name = addition == null ? CoverageName(circuit, current) : "Detection addition " + addition;
        if (value?.Kind == CircuitKind.Detached && current?[circuit] == null) name = "the selected circuit";
        var stamp = draft.Stamp;
        var draftId = newAddition;
        session.Queue(CoveragePlace, "Coverage preview", pin => {
            if (coverageCircuit != circuit || newAddition != draftId || stamp != draft.Stamp) return;
            CoveragePreview preview;
            CoverageRoutes? routes = null;
            try {
                preview = addition == null ? editor.Session.PreviewCoverage(identity, circuit, value, pin(selected()!)) : editor.Session.PreviewAddition(identity, addition, value, pin(selected()!));
                if (preview.Ranges != null) routes = CoverageRoutes.Preview(preview.Ranges);
            } catch (Exception e) {
                feedback.Refuse(CoveragePlace, "Coverage preview", e, useBaseException: true);
                ui.Presentation?.RequestRefresh();
                return;
            }
            if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged) {
                ClearPick();
                ReadForm(current?[circuit]);
                routes = CoverageRoutes.Read(coverageScene()!, Selected.Handle, circuit, WorldMarks.WorldMark.CandidateSelected);
            }
            if (value == null && addition == null && preview.Error == null) {
                ClearPick();
                var ranges = preview.Ranges;
                ReadForm(preview.Unchanged ? current?[circuit] : ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]) : null);
            }
            var warnings = preview.Error != null || value?.Ranges == null ? Array.Empty<string>() : Warnings(preview.Ranges ?? value.Ranges);
            preparedCoverage = new PreparedCoverage(circuit, addition, value, preview, routes, warnings, session.ChangeStamp(), draft.Stamp);
            if (preview.Error != null) feedback.Refuse(CoveragePlace, "Coverage preview", preview.Error);
            else feedback.Report(CoveragePlace, CircuitDraft.PreviewMessage(name, preview.Unchanged, addition, value?.Kind, routes != null,
                retainsOtherCircuits: preview.Lines.Count > 1, warnings: preview.Unchanged ? 0 : warnings.Count));
            ui.Presentation?.RequestRefresh();
        });
    }

    IReadOnlyList<string> Warnings(IReadOnlyList<SpanRange> ranges) {
        try { return track.Warnings(draft.Route, ranges, selected()?.Handle as GameObject); }
        catch (Exception e) {
            PatcherLog.Debug("Couldn't check for circuit warnings during Preview: " + PatcherLog.Reason(e, useBaseException: true));
            return Array.Empty<string>();
        }
    }

    void RefuseDraft(CircuitFault problem) {
        preparedCoverage = null; appliedRoutes = null;
        feedback.Report(CoveragePlace, problem.Text, problem.Tone);
        ui.Presentation!.RequestRefresh();
    }

    void Apply(TargetIdentity identity, PreparedCoverage prepared) {
        var owner = Selected.Handle;
        var fileKey = attachment()!.Session.ScenePatchFileKey;
        var draftId = newAddition;
        var key = prepared.Addition == null ? prepared.Circuit : DetectionAddition.Key(fileKey, prepared.Addition);
        var name = prepared.Addition == null ? CoverageName(key, ReadCoverage(out _)) : "Detection addition " + prepared.Addition;
        var deleting = prepared.Addition != null && prepared.Value == null;
        session.Edit(CoveragePlace, prepared.Addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspection) => {
            if (coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(draft.Stamp) || prepared.Stamp != session.ChangeStamp())
                throw new EditRefusal("The track, the circuit route or the island span changed. Click Preview again before you apply.");
            if (prepared.Addition == null) return edit.Cover(identity, prepared.Circuit, prepared.Value, inspection);
            return deleting ? edit.DeleteDetection(identity, prepared.Addition, inspection)
                : edit.AddDetection(identity, prepared.Addition, prepared.Value!, inspection);
        }, true, completed: applied => {
            if (!ReferenceEquals(owner, selected()?.Handle)) return;
            if (!applied) { preparedCoverage = null; ui.Presentation!.RequestRefresh(); return; }
            State!.Circuit = deleting ? null : key;
            ReturnToSummary();
            if (!deleting) ShowAppliedRoutes(owner, key);
            feedback.Report(CoveragePlace, prepared.Value?.Kind == CircuitKind.Detached ? "Apply stopped detection on " + name + "."
                : deleting ? "Apply deleted detection addition " + prepared.Addition + "."
                : prepared.Value == null ? "Apply removed this mod's coverage setting for " + name + " and restored coverage from the map or other mods." : "Apply updated detection for " + name + ".", StatusTone.Good);
        });
    }
}
