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
using UI.Common;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels;

internal enum CoveragePick { Start, End, Island }

internal sealed class CrossingConnectionsPanel(ScenePatcherUi ui, Func<SceneObservation?> selected, Func<SceneInventory?> inventory, Func<MapEditorAttachment?> attachment,
    Func<CrossingCoverageScene?> coverageScene, EditFeedback feedback,
    (EditSubmit Edit, QueueRun Queue, Func<string?> ChangeStamp, Func<string?> EditBlock, Func<bool> FileLocked, Func<bool> Guided) session,
    (Func<string> ActiveTab, Action<string> ShowTab, Func<string?> ChoiceBlock, Func<string?> PickBlock, Action<UIPanelBuilder> DrawBell) inspector,
    WorldChoice worldChoice, (Action<CoveragePick> BeginPick, Action CancelSelection) world,
    (Func<TrackLocation, IReadOnlyList<Vector3>?> EndMark, Func<CircuitRoute, GameObject?, IslandSpan?> Propose,
        Func<CircuitRoute?, IReadOnlyList<SpanRange>, GameObject?, IReadOnlyList<string>> Warnings) track) {
    static readonly FeedbackPlace CoveragePlace = PatcherBehaviour.CoveragePlace;

    sealed class CrossingConnectionsState {
        internal CircuitKey? Circuit;
        internal bool EquipmentOpen;
        internal readonly HashSet<CircuitKey> Details = new HashSet<CircuitKey>();
    }

    sealed class PreparedCoverage(CircuitKey? edited, CircuitKey target, CircuitCoverage? value, CoveragePreview preview, CoverageRoutes? routes,
        IReadOnlyList<string> warnings, string? stamp, string draft) {
        internal readonly CircuitKey? Edited = edited;
        internal readonly CircuitKey Target = target;
        internal readonly string? Stamp = stamp;
        internal readonly CircuitCoverage? Value = value;
        internal readonly CoveragePreview Preview = preview;
        internal readonly CoverageRoutes? Routes = routes;
        internal readonly IReadOnlyList<string> Warnings = warnings;
        internal bool Matches(string draftStamp) => draft == draftStamp && (Routes == null || Routes.Current);
    }

    readonly ConditionalWeakTable<object, CrossingConnectionsState> states = new ConditionalWeakTable<object, CrossingConnectionsState>();
    readonly CircuitDraft draft = new CircuitDraft();

    bool editorOpen;
    CircuitKey? coverageCircuit;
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

    CrossingConnectionsState StateOf(SceneObservation crossing) => states.GetValue(crossing.Handle, _ => new CrossingConnectionsState());
    internal CircuitKey? SelectedCircuit => selected() is { } current ? StateOf(current).Circuit : null;
    internal bool EditorOpen => editorOpen;
    internal CircuitKey? EditedCircuit => editorOpen ? coverageCircuit : null;
    internal CoveragePick? Choosing { get => choosing; set => choosing = value; }
    internal string PreviewSnapshot => draft.Revision + (preparedCoverage == null ? "" : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error);

    bool DraftDirty => editorOpen && (!String.IsNullOrEmpty(newAddition) || draft.Changed);
    bool DetachPrepared => preparedCoverage is { } prepared && prepared.Edited == coverageCircuit && prepared.Value?.Kind == CircuitKind.Detached &&
        prepared.Preview.Error == null && !prepared.Preview.Unchanged && prepared.Matches(draft.Stamp) &&
        prepared.Stamp == session.ChangeStamp();

    internal void ClearCircuitSelection() { editorOpen = false; coverageCircuit = null; }
    internal void ResetPreview() { choosing = null; preparedCoverage = null; appliedRoutes = null; }

    void ShowAppliedRoutes(object target, CircuitKey circuit) => appliedRoutes = ReadRoutes(target, circuit, WorldSelectionOverlay.WorldMark.Relation);

    CoverageRoutes? ReadRoutes(object target, CircuitKey circuit, WorldSelectionOverlay.WorldMark mark) =>
        coverageScene() is { } scene ? CoverageRoutes.Read(scene, target, circuit, mark) : null;

    internal CoverageRoutes? ShownRoutes() {
        if (inspector.ActiveTab() != ScenePatcherUi.ConnectionsTab || session.FileLocked() || session.Guided() || inventory()?.IsStale == true) return null;
        var full = !ui.LivePresentation.Compact;
        if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null) {
            if (editorOpen) preparedCoverage.Routes.EndMarks = EndMarks();
            return preparedCoverage.Routes;
        }
        if (editorOpen) return DraftRoutes();
        return full && appliedRoutes?.Current == true ? appliedRoutes : null;
    }

    CoverageRoutes? DraftRoutes() {
        var stamp = draft.Stamp;
        if (draftRoutesStamp == stamp && draftRoutes?.Current != false) return draftRoutes;
        draftRoutesStamp = stamp;
        var route = draft.Route;
        var islandStretches = route != null && draft.EnteredIsland is { } island
            ? route.Stretches(Math.Max(0, island.From), Math.Min(route.Length, island.To)) : null;
        draftRoutes = CoverageRoutes.Draft(route?.Stretches(0, route.Length), islandStretches, EndMarks());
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

    CrossingCoverage? ReadCoverage(SceneObservation crossing, out string? reason) {
        reason = null;
        if (attachment() is not { } editor) return null;
        try { return editor.Session.Coverage(crossing.Identity); }
        catch (Exception e) { reason = PatcherLog.Reason(e, useBaseException: true); return null; }
    }

    ReferenceStatus RefStatus(SceneObservation crossing, ReferenceKind kind, string id) => crossing.CoverageStatus(kind, id, inventory()?.IsStale == true);

    (SceneObservation? Entry, string? Name, string? Path, string? Id)[] CoverageSpans(SceneObservation crossing, CircuitKey key, bool map = true) {
        if (coverageScene() is not { } scene) return Array.Empty<(SceneObservation?, string?, string?, string?)>();
        try {
            return scene.CircuitSpanReferences(crossing.Handle, key, map).Select(span => {
                var component = span.Handle as Component;
                var entry = component == null ? null : inventory()?.Entries.FirstOrDefault(e =>
                    ReferenceEquals(e.Handle, component.gameObject) && e.Family == SceneFamilies.TrackSpan);
                var path = component == null ? null : component.gameObject.scene.name + "/" + SceneHierarchy.PathOf(component.transform);
                return (entry, entry == null ? component?.name : InventoryPresentationState.Name(entry), path, (string?)span.Id);
            }).ToArray();
        } catch (Exception) { return Array.Empty<(SceneObservation?, string?, string?, string?)>(); }
    }

    Dictionary<CircuitKey, string> CoverageNames(SceneObservation crossing, CrossingCoverage? current) {
        var names = new Dictionary<CircuitKey, string>();
        if (current == null) return names;
        var native = current.Circuits.Where(c => c.Value.Kind != CircuitKind.Added)
            .Select(c => (c.Key, Island: CoverageSpans(crossing, c.Key).ElementAtOrDefault(1))).ToArray();
        for (var i = 0; i < native.Length; i++) {
            var (key, island) = native[i];
            var duplicate = island.Name == null ? Array.Empty<string?>() : native.Where(other => other.Key != key &&
                other.Island.Name == island.Name).Select(other => other.Island.Path).ToArray();
            var qualifier = duplicate.Length == 0 ? null : duplicate.Contains(island.Path) ? island.Path + " / " + island.Id : island.Path;
            names[key] = ReferenceReadout.Circuit(key, RefStatus(crossing, ReferenceKind.Span, key.Id), island.Name, qualifier, i + 1);
        }
        foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
            names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
        return names;
    }

    internal string? ActiveCircuitName(SceneObservation crossing) => !editorOpen ? null : coverageCircuit is not { } key ? "Add detection"
        : key.IsAddition ? "Detection addition " + key.Id : CoverageName(crossing, key, ReadCoverage(crossing, out _));

    string CoverageName(SceneObservation crossing, CircuitKey key, CrossingCoverage? current) => CoverageNames(crossing, current).TryGetValue(key, out var name)
        ? name : ReferenceReadout.Circuit(key, RefStatus(crossing, ReferenceKind.Span, key.Id));

    internal void Draw(UIPanelBuilder builder, SceneObservation crossing) {
        var current = ReadCoverage(crossing, out var reason);
        if (editorOpen) { DrawCircuitEditor(builder, crossing, current); return; }

        ScenePatcherUi.Section(builder, "At this crossing", false);
        ScenePatcherUi.Section(builder, "Crossing coverage", false);
        var state = StateOf(crossing);
        if (reason != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, "Coverage unavailable: " + reason));
        if (current != null) {
            if (current.Circuits.Count == 0) ScenePatcherUi.PlainLabel(builder, "No detection yet");
            if (state.Circuit is { } shown && current[shown] == null) state.Circuit = null;
            if (current.Circuits.Count == 1) state.Circuit = current.Circuits[0].Key;
            var names = CoverageNames(crossing, current);
            foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                DrawCircuitSummary(builder, crossing, state, circuit.Key, names[circuit.Key], circuit.Value);
            if (current.Residue.Count > 0)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Owned spans left by an incomplete cleanup: " + String.Join(", ", current.Residue) + ". Click Recheck."));
        }
        DrawMapEquipment(builder, crossing, state);
        ScenePatcherUi.Section(builder, "Change this crossing");
        DrawLaunchers(builder, crossing, state, current, reason);
        inspector.DrawBell(builder);

        var bindings = crossing.MarkerBindings.Concat(crossing.OtherBindings);
        var references = crossing.ConnectionReferences.Where(r => r.Circuit == null);
        ui.ObservedBindings(builder, references, bindings);
    }

    void DrawCircuitSummary(UIPanelBuilder builder, SceneObservation crossing, CrossingConnectionsState state, CircuitKey key, string name, CircuitCoverage value,
        bool detachPrepared = false) {
        var detached = detachPrepared || value.Kind == CircuitKind.Detached;
        var tip = detachPrepared ? "Click Apply to detach this circuit."
            : detached ? "This circuit is detached. Expand Details to see its map spans." : "Show where this circuit detects trains.";
        ScenePatcherUi.HRow(builder, row => {
            var button = ui.Button(row, name, () => {
                state.Circuit = key;
                appliedRoutes = null;
                if (!detached) ShowAppliedRoutes(crossing.Handle, key);
                ui.LivePresentation.RequestRefresh();
            }).Tooltip(name, tip);
            button.RectTransform.FlexibleWidth();
            var nativeButton = button.RectTransform.GetComponentInChildren<Button>();
            var colors = nativeButton.colors;
            if (state.Circuit == key) { colors.normalColor = colors.pressedColor; nativeButton.colors = colors; }
        });
        var status = detached ? "Detached" : value.Kind == CircuitKind.Native ? "Map spans" : "Selected tracks";
        if (key.Owner is { Length: > 0 } owner)
            status += " · Added by " + owner + (OwnDetection(key) ? "" : ". Read only.");
        var spans = SpansSummary(value.CurrentRanges ?? value.SpanRanges);
        if (spans != null) status += " · " + spans;
        var expanded = state.Details.Contains(key);
        ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(status));
        ui.DisclosureSection(builder, "Details", expanded, () => {
            if (expanded) state.Details.Remove(key); else state.Details.Add(key);
        }, divider: false);
        if (expanded) DrawCircuitDetails(builder, crossing, key, value);
    }

    static ICircuitRoutes? LiveRoutes() {
        try { return CrossingDetectionTrack.Routes(); } catch (Exception) { return null; }
    }

    static string RoleWithLength(int role, SpanRange? range, ICircuitRoutes? routes) {
        var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
        var length = range == null ? null : CircuitSpans.Length(range, routes);
        return length == null ? caption : caption + " (" + ReferenceReadout.Metres(Math.Round(length.Value, 2)) + ")";
    }

    static string? SpansSummary(IReadOnlyList<SpanRange>? ranges) {
        if (ranges == null || ranges.Count == 0) return null;
        var summary = ranges.Count + (ranges.Count == 1 ? " span" : " spans");
        var island = (int)CircuitRole.Island;
        var length = island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()) : null;
        return length == null ? summary : summary + ", island " + ReferenceReadout.Metres(Math.Round(length.Value, 2));
    }

    void DrawCircuitDetails(UIPanelBuilder builder, SceneObservation crossing, CircuitKey key, CircuitCoverage value) {
        var spans = CoverageSpans(crossing, key);
        var selectedSpans = value.Kind == CircuitKind.Added || value.Kind == CircuitKind.Tracks ? CoverageSpans(crossing, key, map: false) : null;
        var ranges = value.CurrentRanges ?? value.SpanRanges;
        var routes = ranges == null ? null : LiveRoutes();
        for (var i = 0; i < CircuitCoverage.Roles.Count; i++) {
            var span = spans.ElementAtOrDefault(i);
            var current = selectedSpans == null ? default : selectedSpans.ElementAtOrDefault(i);
            var role = ranges == null ? CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]) : RoleWithLength(i, ranges.ElementAtOrDefault(i), routes);
            var name = span.Name ?? current.Name;
            ScenePatcherUi.Section(builder, name == null ? role : role + " · " + name, false);
            DrawSpan(span);
            DrawSpan(current);
            if (ranges == null) continue;
            var range = ranges[i];
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Range(range.From, RefStatus(crossing, ReferenceKind.Segment, range.From.Segment),
                range.To, RefStatus(crossing, ReferenceKind.Segment, range.To.Segment))));
        }

        void DrawSpan((SceneObservation? Entry, string? Name, string? Path, string? Id) span) {
            if (span.Id == null) return;
            var status = RefStatus(crossing, ReferenceKind.Span, span.Id);
            ScenePatcherUi.PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
            if (span.Entry != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(span.Entry.Identity, status)));
            else if (span.Path != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.TargetPath(span.Path, "Track.TrackSpan", status)));
        }
    }

    void DrawMapEquipment(UIPanelBuilder builder, SceneObservation crossing, CrossingConnectionsState state) {
        var equipment = inventory()?.Entries.Where(entry => (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell) &&
            entry.Handle is GameObject part && ReferenceEquals(CrossingDeviceWorld.ControllerOf(part), crossing.Handle)).ToArray() ?? Array.Empty<SceneObservation>();
        var title = ModObjects.IsPath(crossing.Identity.Path) ? "Crossing equipment" : "Map equipment";
        ui.DisclosureSection(builder, title + " (" + equipment.Length + ")", state.EquipmentOpen, () => state.EquipmentOpen = !state.EquipmentOpen);
        if (!state.EquipmentOpen) return;
        foreach (var entry in equipment) {
            var name = InventoryPresentationState.Name(entry);
            var lights = (entry.MastParts & MastParts.Lights) != 0;
            var gate = (entry.MastParts & MastParts.Gate) != 0;
            var label = entry.Family == SceneFamilies.CrossingBell ? "Bell" : lights && gate ? "Lights and gate"
                : lights ? "Lights" : gate ? "Gate" : null;
            ScenePatcherUi.Line(builder, ScenePatcherUi.Literal(label == null ? name : name + " · " + label), name, "Select this part in the outliner to change its placement or activity.");
        }
    }

    bool OwnDetection(CircuitKey key) => key.Owner is { } owner && (owner.Length == 0 || owner == attachment()?.Session.ScenePatchFileKey);

    void DrawLaunchers(UIPanelBuilder builder, SceneObservation crossing, CrossingConnectionsState state, CrossingCoverage? current, string? reason) {
        var key = current == null ? null : state.Circuit;
        var addition = key?.IsAddition == true;
        var block = inspector.ChoiceBlock() ?? session.EditBlock() ?? reason;
        var editBlock = block ?? (key is not { } edited ? (current?.Circuits.Count > 1 ? "Select a circuit above, then click Edit circuit." : "There is no circuit to edit.")
            : addition && !OwnDetection(edited) ? "Only the mod that added this detection can edit it." : null);
        ui.ActionRow(builder, new[] {
            ScenePatcherUi.Slot(!addition ? "Edit circuit" : "Edit detection addition",
                "Change where the selected circuit detects trains. The editor opens with its current circuit route and island span.", editBlock,
                () => { if (key is { } opened) OpenEditor(crossing, opened, current?[opened]); }),
            ScenePatcherUi.Slot("Add detection", current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                : "Add detection for an extra track. To move existing detection, use Edit circuit.", block, () => OpenEditor(crossing, null, null)),
        }, null);
    }

    void OpenEditor(SceneObservation crossing, CircuitKey? key, CircuitCoverage? value) {
        ClearPick();
        editorOwner = crossing.Handle;
        editorOpen = true;
        coverageCircuit = key;
        newAddition = "";
        preparedCoverage = null;
        appliedRoutes = null;
        ReadForm(value);
        feedback.ClearPlace(CoveragePlace);
        ui.LivePresentation.ResetTabScroll();
    }

    internal void CloseForm() {
        ClearPick();
        if (choosing.HasValue && worldChoice.Selection is { Pending: not null } selection) selection.Cancel();
        editorOpen = false;
        coverageCircuit = null;
        editorOwner = null;
        preparedCoverage = null; appliedRoutes = null; draftRoutes = null; draftRoutesStamp = null;
        newAddition = "";
        choosing = null;
        draft.Open(null, null);
    }

    void ClearPick() {
        if (coveragePick != null && worldChoice.Selection is { } selection && ReferenceEquals(coveragePick, selection.Confirmed)) selection.Consume();
        coveragePick = null;
    }

    internal void CheckEditorContext() {
        if (!editorOpen || discardOpen) return;
        if (!ReferenceEquals(editorOwner, selected()?.Handle)) { CloseForm(); return; }
        if (inspector.ActiveTab() == ScenePatcherUi.ConnectionsTab || session.Guided() || session.FileLocked()) return;
        var next = inspector.ActiveTab();
        inspector.ShowTab(ScenePatcherUi.ConnectionsTab);
        ConfirmDiscard(() => { ReturnToSummary(); inspector.ShowTab(next); });
    }

    internal void LeaveCircuitEditor(Action next) => ConfirmDiscard(() => {
        if (editorOpen) {
            if (choosing.HasValue && worldChoice.Selection?.Pending != null) world.CancelSelection();
            CloseForm();
            ui.LivePresentation.ResetTabScroll();
        }
        next();
    });

    void BeginPick(CoveragePick pick) {
        if (worldChoice.Selection is not { } selection || selection.Pending != null) return;
        ClearPick();
        feedback.ClearPlace(CoveragePlace);
        world.BeginPick(pick);
        ui.LivePresentation.RequestRefresh();
    }

    void PickEnd(bool start, TrackLocation at) {
        var owner = selected()?.Handle as GameObject;
        try { draft.Pick(start, at, CrossingDetectionTrack.Routes(), route => track.Propose(route, owner)); }
        catch (Exception e) {
            feedback.Refuse(CoveragePlace, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
            return;
        }
        if (draft.RouteFault != null) feedback.ClearPlace(CoveragePlace);
        else feedback.Report(CoveragePlace, NextStep());
    }

    internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection? picked) {
        if (!(choosing is CoveragePick pick)) return;
        choosing = null;
        if (!editorOpen || selected() is not { } current || picked?.Source?.Equals(SelectionIdentity.SceneObject(current.Identity)) != true) return;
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
        if (!worldChoice.TrackGraph) { feedback.Refuse(CoveragePlace, action, "the track graph is unavailable in this game build, so the patcher can't locate the click on the track"); return null; }
        if (picked.Identity.Identifier is not { } segment) { feedback.Refuse(CoveragePlace, action, "the clicked track has no segment ID. Click the track again."); return null; }
        try {
            var (at, found) = worldChoice.Locate(candidate, segment);
            if (!found) throw new InvalidOperationException("the patcher couldn't find the clicked point on the segment's curve");
            if (at == null || at.Segment != segment) throw new InvalidOperationException("the patcher couldn't measure the distance along segment " + segment);
            return at;
        } catch (Exception e) {
            feedback.Refuse(CoveragePlace, action, PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". Click the track again.");
            return null;
        }
    }

    internal void ReadOpenAfterReplay() {
        if (!editorOpen || coverageCircuit is not { } key || attachment() is not { } editor || selected() is not { } crossing
            || crossing.Identity.Structure != CrossingCoverageScene.Structure) return;
        preparedCoverage = null;
        if (DraftDirty) return;
        try {
            if (editor.Session.Coverage(crossing.Identity)[key] is { } circuit) ReadForm(circuit);
        } catch (Exception) { }
    }

    void ReadForm(CircuitCoverage? value) {
        ICircuitTrack? routes = null;
        try { routes = CrossingDetectionTrack.Routes(); } catch (Exception) { }
        draft.Open(value, routes);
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
        if (choosing is CoveragePick pick && worldChoice.Selection?.Pending != null) {
            switch (pick) {
                case CoveragePick.Start: return ("Click the track where the circuit starts, then click Confirm.", StatusTone.Plain);
                case CoveragePick.End: return ("Click the track where the circuit ends, then click Confirm.", StatusTone.Plain);
                default: return ("Click the circuit route where the road crosses it, then click Confirm.", StatusTone.Plain);
            }
        }
        if (draft.RouteFault != null) return (draft.RouteFault.Text, StatusTone.Bad);
        if (draft.Start == null) return ("Step 1 of 3: " + CircuitDraft.PickStart, StatusTone.Plain);
        if (draft.End == null) return ("Step 2 of 3: " + CircuitDraft.PickEnd, StatusTone.Plain);
        if (draft.RouteProblem is { } problem) return (problem.Text, StatusTone.Plain);
        if (draft.Island == null) return (CircuitDraft.PlaceIsland, StatusTone.Plain);
        if (draft.Changed) return ("Step 3 of 3: Check the island span, then click Preview.", StatusTone.Plain);
        return ("This circuit keeps its spans until you pick a new start or end, or move or resize the island span.", StatusTone.Plain);
    }

    static string EndLine(string caption, string mark, TrackLocation? at) {
        if (at == null) return $"{caption}: not picked yet";
        return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
    }

    static string IslandNote(IslandBasis basis) {
        switch (basis) {
            case IslandBasis.Pad: return "Proposed at the crossing pad on the circuit route.";
            case IslandBasis.Road: return "Proposed where the road crosses the circuit route.";
            case IslandBasis.Click: return "Placed where you clicked.";
            default: return "Current island span.";
        }
    }

    void DrawCircuitEditor(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current) {
        var circuitKey = coverageCircuit;
        var creating = circuitKey == null;
        ScenePatcherUi.Section(builder, circuitKey is not { } edited ? "Add detection" : edited.IsAddition ? "Edit detection addition" : "Edit circuit", false);
        if (DetachPrepared && circuitKey is { } detached && current?[detached] is CircuitCoverage circuit) {
            DrawCircuitSummary(builder, crossing, StateOf(crossing), detached, CoverageName(crossing, detached, current), circuit, detachPrepared: true);
            return;
        }
        if (circuitKey is { } shown) ScenePatcherUi.PlainLabel(builder, CoverageName(crossing, shown, current));
        if (editorDetached)
            ScenePatcherUi.PlainLabel(builder, "These are the map's own spans. Click Preview, then Apply to use them as selected tracks. Click Clear circuit to restore the coverage without this mod's setting.");
        var block = session.EditBlock();
        if (creating) DrawNewDetectionId(builder, crossing, current, inspector.ChoiceBlock() ?? block);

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

        if (draft.Route != null && draft.Island is { } island) {
            ui.ValueRow(builder, "Island span", "m", CircuitDraft.IslandColumns, draft.IslandFields, 0, block,
                "Measure Center from the start of the circuit route, in meters. Length is the amount of track the island span "
                    + "covers. Each approach span starts at one end of the island span.", _ => true);
            ScenePatcherUi.PlainLabel(builder, IslandNote(island.Basis));
        }

        ScenePatcherUi.Section(builder, "Detection spans");
        ScenePatcherUi.PlainLabel(builder, CircuitParts);
        var prepared = preparedCoverage != null && preparedCoverage.Edited == circuitKey && preparedCoverage.Matches(draft.Stamp) ? preparedCoverage : null;
        var ranges = prepared?.Value?.Ranges ?? (!draft.Changed ? draft.Stored : null);
        var routes = ranges == null ? null : LiveRoutes();
        if (ranges == null) ScenePatcherUi.PlainLabel(builder, "Click Preview to see the approach spans and the island span.");
        else for (var role = 0; role < CircuitCoverage.Roles.Count; role++) {
            var range = ranges[role];
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(RoleWithLength(role, range, routes) + ": " + ReferenceReadout.Range(range.From,
                RefStatus(crossing, ReferenceKind.Segment, range.From.Segment), range.To, RefStatus(crossing, ReferenceKind.Segment, range.To.Segment))));
        }
        if (prepared != null && prepared.Preview.Error == null && !prepared.Preview.Unchanged)
            foreach (var warning in prepared.Warnings) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Warning: " + warning));
    }

    internal const string CircuitParts = "The approach spans start the lights and the bell, and then lower the gates, when a train on them is about to reach the crossing. "
        + "The island span keeps the gates down while any car is on it, moving or standing. Approach A and approach B are interchangeable.";

    void DrawNewDetectionId(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current, string? block) {
        const string generate = "Generate detection addition ID";
        ui.IdRow(builder, "Detection addition ID", newAddition, value => { newAddition = value; DraftChanged(); }, block,
            "Use an ID that is unique in this mod's scene patch file.", generate,
            "Fill the field with an unused detection addition ID. You can edit the ID.", () => {
                if (attachment() is { } editor) return editor.Session.NewDetectionId();
                feedback.Refuse(CoveragePlace, generate, "editing is unavailable");
                return null;
            }, expand: true);
        CircuitKey? Existing() {
            var id = (newAddition ?? "").Trim();
            return current?.Circuits.Select(c => (CircuitKey?)c.Key).FirstOrDefault(key => key is { } addition && OwnDetection(addition) && addition.Id == id);
        }
        string? OpenBlock() => block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
        var open = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Open existing addition", "Open the editor for this detection addition.", null, () => {
            if (block != null || Existing() is not { } key) return;
            ConfirmDiscard(() => {
                StateOf(crossing).Circuit = key;
                OpenEditor(crossing, key, current?[key]);
                feedback.Report(CoveragePlace, "Opened detection addition " + key.Id + ".", StatusTone.Plain);
            });
        }), OpenBlock);
        ui.ActionRow(builder, new[] { open }, null);
    }

    void DraftChanged() {
        preparedCoverage = null;
        feedback.ClearPlace(CoveragePlace);
        ui.FieldsChanged();
        ui.LivePresentation.RequestRefresh();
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
            if (discard && ReferenceEquals(owner, selected()?.Handle) && editorOpen && circuit == coverageCircuit) action();
            ui.LivePresentation.RequestRefresh();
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
            feedback.Refuse(CoveragePlace, "Discard changes", PatcherLog.Reason(e, useBaseException: true));
        }
    }

    void ReturnToSummary() {
        CloseForm();
        ui.LivePresentation.ResetTabScroll();
        ui.LivePresentation.RequestRefresh();
    }

    internal UiAct[] EditorActs(string? block, SceneObservation crossing) {
        if (!editorOpen || attachment() is not { } editor) return Array.Empty<UiAct>();
        var circuit = coverageCircuit;
        var identity = crossing.Identity;
        var creating = circuit == null;
        var current = ReadCoverage(crossing, out var reason);
        var last = CrossingCoverage.LastCovered(current, circuit);
        var preview = ScenePatcherUi.Slot("Preview", "Check the circuit route and see the spans that Apply would write. Preview changes nothing.", block ?? reason ??
            (DetachPrepared ? "The detach preview is ready. Click Close editor to return without applying it." : null), () => {
            CircuitKey target;
            if (circuit is { IsAddition: false } native) target = native;
            else {
                var id = circuit is { } addition ? addition.Id : (newAddition ?? "").Trim();
                if (id == "") { RefuseDraft(CircuitDraft.MissingAdditionId); return; }
                if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && c.Key.Id == id) == true) {
                    RefuseDraft(CircuitDraft.AdditionExists); return;
                }
                target = CircuitKey.Addition(editor.Session.ScenePatchFileKey, id);
            }
            CircuitCoverage? value; CircuitFault? problem;
            try { value = draft.Value(target.IsAddition, CrossingDetectionTrack.Routes(), out problem); }
            catch (Exception e) { value = null; problem = CircuitDraft.PreviewFailed(PatcherLog.Reason(e, useBaseException: true)); }
            if (problem != null) RefuseDraft(problem);
            else if (value != null) Prepare(editor, crossing, target, value);
        });
        string? ApplyBlock() => block ?? CircuitDraft.ApplyBlock(preparedCoverage is { } prepared && prepared.Edited == circuit && prepared.Preview.Error == null
            && prepared.Matches(draft.Stamp), preparedCoverage?.Preview.Unchanged == true);
        var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () => {
            if (preparedCoverage is not { } prepared || ApplyBlock() != null) return;
            void Run() => Apply(crossing, prepared);
            if (prepared.Value == null) ConfirmDiscard(Run, apply: true);
            else Run();
        }), ApplyBlock);
        var close = ScenePatcherUi.Slot(CircuitDraft.CloseEditor, "Return to the crossing summary.", inspector.ChoiceBlock(), () => ConfirmDiscard(() => {
            feedback.ClearPlace(CoveragePlace);
            ReturnToSummary();
        }));
        if (circuit is not { } existing) return new[] { preview, apply, close };
        if (existing.IsAddition)
            return new[] { preview, apply, ScenePatcherUi.Slot("Delete", "Preview the removal. Click Apply to delete this detection addition.",
                block ?? reason ?? (current?[existing] == null ? "This addition isn't in the scene patch file yet."
                    : last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null),
                () => Prepare(editor, crossing, existing, null)), close };
        return new[] { preview, apply,
            ScenePatcherUi.Slot("Detach", "Preview detaching this circuit. Click Apply to stop detection and keep its map spans.",
                block ?? reason ?? (last ? "This is the last covered circuit. Detaching it would leave the crossing without detection."
                    : DetachPrepared ? "The detach preview is ready." : null),
                () => Prepare(editor, crossing, existing, CircuitCoverage.Detached)),
            ScenePatcherUi.Slot(CircuitDraft.ClearCircuit, "Preview removing this mod's setting for this circuit. Click Apply to restore the coverage without that setting.", block ?? reason,
                () => Prepare(editor, crossing, existing, null)),
            close };
    }

    void Prepare(MapEditorAttachment editor, SceneObservation crossing, CircuitKey target, CircuitCoverage? value) {
        preparedCoverage = null; appliedRoutes = null;
        var identity = crossing.Identity;
        var current = target.IsAddition ? null : ReadCoverage(crossing, out _);
        var name = target.IsAddition ? "Detection addition " + target.Id : CoverageName(crossing, target, current);
        if (value?.Kind == CircuitKind.Detached && current?[target] == null) name = "the selected circuit";
        var stamp = draft.Stamp;
        var draftId = newAddition;
        var edited = coverageCircuit;
        session.Queue(CoveragePlace, "Coverage preview", pin => {
            if (!editorOpen || coverageCircuit != edited || newAddition != draftId || stamp != draft.Stamp) return;
            if (selected() is not { } inspected) {
                feedback.Refuse(CoveragePlace, "Coverage preview", EditReasons.InspectFirst);
                ui.Presentation?.RequestRefresh();
                return;
            }
            CoveragePreview preview;
            CoverageRoutes? routes = null;
            try {
                var pinned = pin(inspected);
                preview = target.IsAddition ? editor.Session.PreviewAddition(identity, target.Id, value, pinned) : editor.Session.PreviewCoverage(identity, target.Id, value, pinned);
                if (preview.Ranges != null) routes = CoverageRoutes.Preview(preview.Ranges);
            } catch (Exception e) {
                feedback.Refuse(CoveragePlace, "Coverage preview", e, useBaseException: true);
                ui.Presentation?.RequestRefresh();
                return;
            }
            if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged) {
                ClearPick();
                ReadForm(current?[target]);
                routes = ReadRoutes(inspected.Handle, target, WorldSelectionOverlay.WorldMark.CandidateSelected);
            }
            if (value == null && !target.IsAddition && preview.Error == null) {
                ClearPick();
                var ranges = preview.Ranges;
                ReadForm(preview.Unchanged ? current?[target] : ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]) : null);
            }
            var warnings = preview.Error != null || value?.Ranges == null ? Array.Empty<string>() : Warnings(preview.Ranges ?? value.Ranges);
            preparedCoverage = new PreparedCoverage(edited, target, value, preview, routes, warnings, session.ChangeStamp(), draft.Stamp);
            if (preview.Error != null) feedback.Refuse(CoveragePlace, "Coverage preview", preview.Error);
            else feedback.Report(CoveragePlace, CircuitDraft.PreviewMessage(name, preview.Unchanged, target.IsAddition ? target.Id : null, value?.Kind, routes != null,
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
        ui.LivePresentation.RequestRefresh();
    }

    void Apply(SceneObservation crossing, PreparedCoverage prepared) {
        var identity = crossing.Identity;
        var owner = crossing.Handle;
        var draftId = newAddition;
        var key = prepared.Target;
        var name = key.IsAddition ? "Detection addition " + key.Id : CoverageName(crossing, key, ReadCoverage(crossing, out _));
        var deleting = key.IsAddition && prepared.Value == null;
        session.Edit(CoveragePlace, key.IsAddition ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspection) => {
            if (!editorOpen || coverageCircuit != prepared.Edited || newAddition != draftId || !prepared.Matches(draft.Stamp) || prepared.Stamp != session.ChangeStamp())
                throw new EditRefusalException("The track, the circuit route or the island span changed. Click Preview again before you apply.");
            if (!key.IsAddition) return edit.Cover(identity, key.Id, prepared.Value, inspection);
            return deleting ? edit.DeleteDetection(identity, key.Id, inspection)
                : edit.AddDetection(identity, key.Id, prepared.Value, inspection);
        }, true, completed: applied => {
            if (!ReferenceEquals(owner, selected()?.Handle)) return;
            if (!applied) { preparedCoverage = null; ui.LivePresentation.RequestRefresh(); return; }
            StateOf(crossing).Circuit = deleting ? null : key;
            ReturnToSummary();
            if (!deleting) ShowAppliedRoutes(owner, key);
            feedback.Report(CoveragePlace, prepared.Value?.Kind == CircuitKind.Detached ? "Apply stopped detection on " + name + "."
                : deleting ? "Apply deleted detection addition " + key.Id + "."
                : prepared.Value == null ? "Apply removed this mod's coverage setting for " + name + " and restored coverage from the map or other mods." : "Apply updated detection for " + name + ".", StatusTone.Good);
        });
    }
}
