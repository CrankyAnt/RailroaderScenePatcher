// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal enum CoveragePick
{
    Start,
    End,
    Island,
}

internal sealed class CrossingConnectionsPanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    Func<CrossingCoverageScene?> coverageScene,
    EditFeedback feedback,
    (
        EditSubmit Edit,
        QueueRun Queue,
        Func<string?> ChangeStamp,
        Func<string?> EditBlock,
        Func<bool> FileLocked,
        Func<bool> Guided
    ) session,
    (
        Func<InspectorTab> ActiveTab,
        Action<InspectorTab> ShowTab,
        Func<string?> ChoiceBlock,
        Func<string?> PickBlock,
        Action<UIPanelBuilder> DrawBell
    ) inspector,
    WorldInteraction worldInteraction,
    (Action<CoveragePick> BeginPick, Action CancelSelection) world,
    (
        Func<TrackLocation, IReadOnlyList<Vector3>?> EndMark,
        Func<CircuitRoute, GameObject?, ProposedIsland> Propose,
        Func<CircuitRoute, IReadOnlyList<SpanRange>, GameObject?, IReadOnlyList<CircuitWarning>> Warnings
    ) track
)
{
    static readonly FeedbackPlace CoveragePlace = PatcherBehaviour.CoveragePlace;

    sealed class CrossingConnectionsState
    {
        internal CircuitKey? Circuit;
        internal bool EquipmentOpen;
        internal readonly HashSet<CircuitKey> Details = new HashSet<CircuitKey>();
    }

    sealed class PreparedCoverage(
        CircuitKey? edited,
        CircuitKey target,
        CircuitCoverage? value,
        CoveragePreview preview,
        CoverageRoutes? routes,
        IReadOnlyList<CircuitWarning> warnings,
        string? stamp,
        string draft
    )
    {
        internal readonly CircuitKey? Edited = edited;
        internal readonly CircuitKey Target = target;
        internal readonly string? Stamp = stamp;
        internal readonly CircuitCoverage? Value = value;
        internal readonly CoveragePreview Preview = preview;
        internal readonly CoverageRoutes? Routes = routes;
        internal readonly IReadOnlyList<CircuitWarning> Warnings = warnings;

        internal bool Matches(string draftStamp) => draft == draftStamp && (Routes == null || Routes.Current);
    }

    readonly ConditionalWeakTable<object, CrossingConnectionsState> states =
        new ConditionalWeakTable<object, CrossingConnectionsState>();
    readonly CircuitDraft draft = new CircuitDraft();

    bool editorOpen;
    CircuitKey? coverageCircuit;
    string newAddition = "";
    CoveragePick? choosing;
    bool discardOpen,
        editorDetached;
    object? editorOwner;
    ConfirmedSelection? coveragePick;
    PreparedCoverage? preparedCoverage;
    (EditFeedback.Message Message, string DraftStamp, string? ChangeStamp)? previewResult;
    CoverageRoutes? appliedRoutes,
        draftRoutes;
    string? draftRoutesStamp;
    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)>? endMarks;
    int endMarksRevision = -1;

    CrossingConnectionsState StateOf(SceneObservation crossing) =>
        states.GetValue(crossing.Handle, _ => new CrossingConnectionsState());

    internal CircuitKey? SelectedCircuit => selected() is { } current ? StateOf(current).Circuit : null;
    internal bool EditorOpen => editorOpen;
    internal CoveragePick? Choosing
    {
        get => choosing;
        set => choosing = value;
    }
    internal string PreviewSnapshot =>
        draft.Revision
        + (
            preparedCoverage == null
                ? ""
                : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error
        );

    bool DraftDirty => editorOpen && (!String.IsNullOrEmpty(newAddition) || draft.Changed);
    PreparedCoverage? ReadyPreview =>
        preparedCoverage is { } prepared
        && prepared.Edited == coverageCircuit
        && prepared.Preview.Error == null
        && prepared.Matches(draft.Stamp)
        && prepared.Stamp == session.ChangeStamp()
            ? prepared
            : null;

    void PreviewReported() =>
        previewResult =
            feedback.Messages.Count == 0 ? null : (feedback.Messages[0], draft.Stamp, session.ChangeStamp());

    internal void WithdrawStalePreview()
    {
        if (
            previewResult is not { } result
            || result.DraftStamp == draft.Stamp && result.ChangeStamp == session.ChangeStamp()
        )
            return;
        previewResult = null;
        feedback.Withdraw(result.Message);
    }

    bool DetachPrepared => ReadyPreview is { Value.Kind: CircuitKind.Detached, Preview.Unchanged: false };

    internal void ClearCircuitSelection()
    {
        editorOpen = false;
        coverageCircuit = null;
    }

    internal void ResetPreview()
    {
        choosing = null;
        preparedCoverage = null;
        appliedRoutes = null;
    }

    void ShowAppliedRoutes(object target, CircuitKey circuit) =>
        appliedRoutes = ReadRoutes(target, circuit, WorldSelectionOverlay.WorldMark.Relation);

    CoverageRoutes? ReadRoutes(object target, CircuitKey circuit, WorldSelectionOverlay.WorldMark mark) =>
        coverageScene() is { } scene ? CoverageRoutes.Read(scene, target, circuit, mark) : null;

    internal CoverageRoutes? ShownRoutes()
    {
        if (
            inspector.ActiveTab() != InspectorTab.Connections
            || session.FileLocked()
            || session.Guided()
            || inventory()?.IsStale == true
        )
            return null;
        var full = !ui.LivePresentation.Compact;
        if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null)
        {
            if (editorOpen)
                preparedCoverage.Routes.EndMarks = EndMarks();
            return preparedCoverage.Routes;
        }
        if (editorOpen)
            return DraftRoutes();
        return full && appliedRoutes?.Current == true ? appliedRoutes : null;
    }

    CoverageRoutes? DraftRoutes()
    {
        var stamp = draft.Stamp;
        if (draftRoutesStamp == stamp && draftRoutes?.Current != false)
            return draftRoutes;
        draftRoutesStamp = stamp;
        var route = draft.Route;
        var islandStretches =
            route != null && draft.EnteredIsland is { } island
                ? route.Stretches(Math.Max(0, island.From), Math.Min(route.Length, island.To))
                : null;
        draftRoutes = CoverageRoutes.Draft(route?.Stretches(0, route.Length), islandStretches, EndMarks());
        return draftRoutes;
    }

    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks()
    {
        if (endMarks != null && endMarksRevision == draft.Revision)
            return endMarks;
        endMarksRevision = draft.Revision;
        var marks = new List<(IReadOnlyList<Vector3>, Color)>();
        foreach (
            var (at, color) in new[] { (draft.Start, CoverageRoutes.StartColor), (draft.End, CoverageRoutes.EndColor) }
        )
        {
            var mark = at == null ? null : track.EndMark(at);
            if (mark != null)
                marks.Add((mark, color));
        }
        endMarks = marks;
        return endMarks;
    }

    CrossingCoverage? ReadCoverage(SceneObservation crossing, out string? reason)
    {
        reason = null;
        if (attachment() is not { } editor)
        {
            reason = session.EditBlock();
            return null;
        }
        try
        {
            return editor.Session.Coverage(crossing.Identity);
        }
        catch (Exception e)
        {
            reason = PatcherLog.Reason(e, useBaseException: true);
            return null;
        }
    }

    ReferenceStatus RefStatus(SceneObservation crossing, ReferenceKind kind, string id) =>
        crossing.CoverageStatus(kind, id, inventory()?.IsStale == true);

    (SceneObservation? Entry, string? Name, string? Path, string? Id)[] CoverageSpans(
        SceneObservation crossing,
        CircuitKey key,
        bool map = true
    )
    {
        if (coverageScene() is not { } scene)
            return Array.Empty<(SceneObservation?, string?, string?, string?)>();
        try
        {
            return scene
                .CircuitSpanReferences(crossing.Handle, key, map)
                .Select(span =>
                {
                    var component = span.Handle as Component;
                    var entry =
                        component == null
                            ? null
                            : inventory()
                                ?.Entries.FirstOrDefault(e =>
                                    ReferenceEquals(e.Handle, component.gameObject)
                                    && e.Family == SceneFamilies.TrackSpan
                                );
                    var path =
                        component == null
                            ? null
                            : component.gameObject.scene.name + "/" + SceneHierarchy.PathOf(component.transform);
                    return (
                        entry,
                        entry == null ? component?.name : InventoryPresentationState.Name(entry),
                        path,
                        (string?)span.Id
                    );
                })
                .ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<(SceneObservation?, string?, string?, string?)>();
        }
    }

    Dictionary<CircuitKey, string> CoverageNames(SceneObservation crossing, CrossingCoverage? current)
    {
        var names = new Dictionary<CircuitKey, string>();
        if (current == null)
            return names;
        var native = current
            .Circuits.Where(c => c.Value.Kind != CircuitKind.Added)
            .Select(c => (c.Key, Island: CoverageSpans(crossing, c.Key).ElementAtOrDefault(1)))
            .ToArray();
        for (var i = 0; i < native.Length; i++)
        {
            var (key, island) = native[i];
            var duplicate =
                island.Name == null
                    ? Array.Empty<string?>()
                    : native
                        .Where(other => other.Key != key && other.Island.Name == island.Name)
                        .Select(other => other.Island.Path)
                        .ToArray();
            var qualifier =
                duplicate.Length == 0 ? null
                : duplicate.Contains(island.Path) ? island.Path + " / " + island.Id
                : island.Path;
            names[key] = ReferenceReadout.Circuit(
                key,
                RefStatus(crossing, ReferenceKind.Span, key.Id),
                island.Name,
                qualifier,
                i + 1
            );
        }
        foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
            names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
        return names;
    }

    internal string? ActiveCircuitName(SceneObservation crossing) =>
        !editorOpen ? null
        : coverageCircuit is not { } key ? "Add detection"
        : key.IsAddition ? "Detection addition " + key.Id
        : CoverageName(crossing, key, ReadCoverage(crossing, out _));

    string CoverageName(SceneObservation crossing, CircuitKey key, CrossingCoverage? current) =>
        CoverageNames(crossing, current).TryGetValue(key, out var name)
            ? name
            : ReferenceReadout.Circuit(key, RefStatus(crossing, ReferenceKind.Span, key.Id));

    internal void Draw(UIPanelBuilder builder, SceneObservation crossing)
    {
        var current = ReadCoverage(crossing, out var reason);
        if (editorOpen)
        {
            DrawCircuitEditor(builder, crossing, current);
            return;
        }

        ScenePatcherUi.Section(builder, "At this crossing", false);
        ScenePatcherUi.Section(builder, "Crossing coverage", false);
        var state = StateOf(crossing);
        if (reason != null)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    attachment() == null ? EditReasons.EditingLine(reason) : "Coverage unavailable: " + reason
                )
            );
        if (current != null)
        {
            if (current.Circuits.Count == 0)
                ScenePatcherUi.PlainLabel(builder, "No detection yet");
            if (state.Circuit is { } shown && current[shown] == null)
                state.Circuit = null;
            if (current.Circuits.Count == 1)
                state.Circuit = current.Circuits[0].Key;
            var names = CoverageNames(crossing, current);
            foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                DrawCircuitSummary(
                    builder,
                    crossing,
                    state,
                    circuit.Key,
                    names[circuit.Key],
                    circuit.Value,
                    lostTrack: current.LostTrack.Contains(circuit.Key)
                );
            if (current.Residue.Count > 0)
                builder.AddLabel(
                    ScenePatcherUi.Tint(
                        ScenePatcherUi.Amber,
                        "Cleanup didn't finish. These owned spans remain: "
                            + String.Join(", ", current.Residue)
                            + ". Click Recheck."
                    )
                );
        }
        DrawMapEquipment(builder, crossing, state);
        ScenePatcherUi.Section(builder, "Change this crossing");
        DrawLaunchers(builder, crossing, state, current, reason);
        inspector.DrawBell(builder);

        var bindings = crossing.MarkerBindings.Concat(crossing.OtherBindings);
        var references = crossing.ConnectionReferences.Where(r => r.Circuit == null);
        ui.ObservedBindings(builder, references, bindings);
    }

    void DrawCircuitSummary(
        UIPanelBuilder builder,
        SceneObservation crossing,
        CrossingConnectionsState state,
        CircuitKey key,
        string name,
        CircuitCoverage value,
        bool detachPrepared = false,
        bool lostTrack = false
    )
    {
        var detached = detachPrepared || value.Kind == CircuitKind.Detached;
        var tip =
            detachPrepared ? "Click Apply to detach this circuit."
            : detached ? "This circuit is detached. Expand Details to see its map spans."
            : lostTrack ? "One or more spans of this circuit don't fit the track. Select the circuit to edit it."
            : "Show where this circuit detects trains.";
        ScenePatcherUi.HRow(builder, row =>
        {
            var button = ui.Button(row, name, () =>
                {
                    state.Circuit = key;
                    appliedRoutes = null;
                    if (!detached)
                        ShowAppliedRoutes(crossing.Handle, key);
                    ui.LivePresentation.RequestRefresh();
                })
                .Tooltip(name, tip);
            button.RectTransform.FlexibleWidth();
            var nativeButton = button.RectTransform.GetComponentInChildren<Button>();
            var colors = nativeButton.colors;
            if (state.Circuit == key)
            {
                colors.normalColor = colors.pressedColor;
                nativeButton.colors = colors;
            }
        });
        var status =
            detachPrepared ? "Still attached until you click Apply"
            : detached ? "Detached"
            : value.Kind == CircuitKind.Native ? "Map spans"
            : "Selected tracks";
        if (key.Owner is { Length: > 0 } owner)
            status += " · Added by " + owner + (OwnDetection(key) ? "" : ". Read only.");
        var spans = SpansSummary(value.CurrentRanges ?? value.SpanRanges);
        if (spans != null)
            status += " · " + spans;
        var expanded = state.Details.Contains(key);
        ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(status));
        if (lostTrack)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Amber,
                    "One or more spans of this circuit don't fit the track, so it can't detect trains there."
                )
            );
        ui.DisclosureSection(
            builder,
            "Details",
            expanded,
            () =>
            {
                if (expanded)
                    state.Details.Remove(key);
                else
                    state.Details.Add(key);
            },
            divider: false
        );
        if (expanded)
            DrawCircuitDetails(builder, crossing, key, value);
    }

    static ICircuitRoutes? LiveRoutes()
    {
        try
        {
            return CrossingDetectionTrack.Routes();
        }
        catch (Exception)
        {
            return null;
        }
    }

    static string RoleWithLength(int role, SpanRange? range, ICircuitRoutes? routes)
    {
        var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
        var length = range == null ? null : CircuitSpans.Length(range, routes);
        return length == null ? caption : caption + " (" + ReferenceReadout.Metres(Math.Round(length.Value, 2)) + ")";
    }

    static string? SpansSummary(IReadOnlyList<SpanRange>? ranges)
    {
        if (ranges == null || ranges.Count == 0)
            return null;
        var summary = ranges.Count + (ranges.Count == 1 ? " span" : " spans");
        var island = (int)CircuitRole.Island;
        var length =
            island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()) : null;
        return length == null ? summary : summary + ", island " + ReferenceReadout.Metres(Math.Round(length.Value, 2));
    }

    void DrawCircuitDetails(UIPanelBuilder builder, SceneObservation crossing, CircuitKey key, CircuitCoverage value)
    {
        var spans = CoverageSpans(crossing, key);
        var selectedSpans =
            value.Kind == CircuitKind.Added || value.Kind == CircuitKind.Tracks
                ? CoverageSpans(crossing, key, map: false)
                : null;
        var ranges = value.CurrentRanges ?? value.SpanRanges;
        var routes = ranges == null ? null : LiveRoutes();
        for (var i = 0; i < CircuitCoverage.Roles.Count; i++)
        {
            var span = spans.ElementAtOrDefault(i);
            var current = selectedSpans == null ? default : selectedSpans.ElementAtOrDefault(i);
            var role =
                ranges == null
                    ? CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i])
                    : RoleWithLength(i, ranges.ElementAtOrDefault(i), routes);
            var name = span.Name ?? current.Name;
            ScenePatcherUi.Section(builder, name == null ? role : role + " · " + name, false);
            DrawSpan(span);
            DrawSpan(current);
            if (ranges == null)
                continue;
            var range = ranges[i];
            ScenePatcherUi.PlainLabel(
                builder,
                ScenePatcherUi.Breakable(
                    ReferenceReadout.Range(
                        range.From,
                        RefStatus(crossing, ReferenceKind.Segment, range.From.Segment),
                        range.To,
                        RefStatus(crossing, ReferenceKind.Segment, range.To.Segment)
                    )
                )
            );
        }

        void DrawSpan((SceneObservation? Entry, string? Name, string? Path, string? Id) span)
        {
            if (span.Id == null)
                return;
            var status = RefStatus(crossing, ReferenceKind.Span, span.Id);
            ScenePatcherUi.PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
            if (span.Entry != null)
                ScenePatcherUi.PlainLabel(
                    builder,
                    ScenePatcherUi.Breakable(ReferenceReadout.SceneObject(span.Entry.Identity, status))
                );
            else if (span.Path != null)
                ScenePatcherUi.PlainLabel(
                    builder,
                    ScenePatcherUi.Breakable(ReferenceReadout.SceneObjectPath(span.Path, status))
                );
        }
    }

    void DrawMapEquipment(UIPanelBuilder builder, SceneObservation crossing, CrossingConnectionsState state)
    {
        var equipment = inventory()
            ?.Entries.Where(entry =>
                (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell)
                && entry.Handle is GameObject part
                && ReferenceEquals(CrossingEquipmentWorld.ControllerOf(part), crossing.Handle)
            )
            .ToArray()
            ?? Array.Empty<SceneObservation>();
        var title = ModObjects.IsRootPath(crossing.Identity.Path) ? "Crossing equipment" : "Map equipment";
        ui.DisclosureSection(builder, title + " (" + equipment.Length + ")", state.EquipmentOpen, () =>
            state.EquipmentOpen = !state.EquipmentOpen
        );
        if (!state.EquipmentOpen)
            return;
        foreach (var entry in equipment)
        {
            var name = InventoryPresentationState.Name(entry);
            var lights = (entry.MastParts & MastParts.Lights) != 0;
            var gate = (entry.MastParts & MastParts.Gate) != 0;
            var label =
                entry.Family == SceneFamilies.CrossingBell ? "Bell"
                : lights && gate ? "Lights and gate"
                : lights ? "Lights"
                : gate ? "Gate"
                : null;
            ScenePatcherUi.Line(
                builder,
                ScenePatcherUi.Literal(label == null ? name : name + " · " + label),
                name,
                "Select this part in the outliner to change its placement or activity."
            );
        }
    }

    bool OwnDetection(CircuitKey key) =>
        key.Owner is { } owner && (owner.Length == 0 || owner == attachment()?.Session.ScenePatchFileKey);

    void DrawLaunchers(
        UIPanelBuilder builder,
        SceneObservation crossing,
        CrossingConnectionsState state,
        CrossingCoverage? current,
        string? reason
    )
    {
        var key = current == null ? null : state.Circuit;
        var addition = key?.IsAddition == true;
        var block = inspector.ChoiceBlock() ?? session.EditBlock() ?? reason;
        var editBlock = block
            ?? (
                key is not { } edited
                    ? (
                        current?.Circuits.Count > 1
                            ? "Select a circuit above, then click Edit circuit or Edit detection addition."
                            : "There is no circuit to edit."
                    )
                : addition && !OwnDetection(edited) ? "Only the mod that added this circuit can edit it."
                : null
            );
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    !addition ? "Edit circuit" : "Edit detection addition",
                    "Change where this circuit detects trains. The editor shows the current circuit route and island span. If the spans don't share a circuit route, the editor reports the problem and shows no island span.",
                    editBlock,
                    () =>
                    {
                        if (key is { } opened)
                            OpenEditor(crossing, opened, current?[opened]);
                    }
                ),
                ScenePatcherUi.Slot(
                    "Add detection",
                    current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                        : addition
                            ? "Add detection for an extra track. To change where the selected addition detects trains, click Edit detection addition."
                        : "Add detection for an extra track. To move existing detection, click Edit circuit.",
                    block,
                    () => OpenEditor(crossing, null, null)
                ),
            },
            null
        );
    }

    void OpenEditor(SceneObservation crossing, CircuitKey? key, CircuitCoverage? value)
    {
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

    internal void CloseForm()
    {
        ClearPick();
        if (choosing.HasValue && worldInteraction.Selection is { Pending: not null } selection)
            selection.Cancel();
        editorOpen = false;
        coverageCircuit = null;
        editorOwner = null;
        preparedCoverage = null;
        appliedRoutes = null;
        draftRoutes = null;
        draftRoutesStamp = null;
        newAddition = "";
        choosing = null;
        draft.Open(null, null);
    }

    void ClearPick()
    {
        if (
            coveragePick != null
            && worldInteraction.Selection is { } selection
            && ReferenceEquals(coveragePick, selection.Confirmed)
        )
            selection.Consume();
        coveragePick = null;
    }

    internal void CheckEditorContext()
    {
        if (!editorOpen || discardOpen)
            return;
        if (!ReferenceEquals(editorOwner, selected()?.Handle))
        {
            CloseForm();
            return;
        }
        if (inspector.ActiveTab() == InspectorTab.Connections || session.Guided() || session.FileLocked())
            return;
        var next = inspector.ActiveTab();
        inspector.ShowTab(InspectorTab.Connections);
        ConfirmDiscard(() =>
        {
            ReturnToSummary();
            inspector.ShowTab(next);
        });
    }

    internal void LeaveCircuitEditor(Action next) =>
        ConfirmDiscard(() =>
        {
            if (editorOpen)
            {
                if (choosing.HasValue && worldInteraction.Selection?.Pending != null)
                    world.CancelSelection();
                CloseForm();
                ui.LivePresentation.ResetTabScroll();
            }
            next();
        });

    void BeginPick(CoveragePick pick)
    {
        if (worldInteraction.Selection is not { } selection || selection.Pending != null)
            return;
        ClearPick();
        feedback.ClearPlace(CoveragePlace);
        world.BeginPick(pick);
        ui.LivePresentation.RequestRefresh();
    }

    void PickEnd(bool start, TrackLocation at)
    {
        var owner = selected()?.Handle as GameObject;
        try
        {
            draft.Pick(start, at, CrossingDetectionTrack.Routes(), route => track.Propose(route, owner));
        }
        catch (Exception e)
        {
            feedback.Refuse(CoveragePlace, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
            return;
        }
        if (draft.RouteFault != null)
            feedback.ClearPlace(CoveragePlace);
        else
            feedback.Report(CoveragePlace, NextStep());
    }

    internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection? picked)
    {
        if (!(choosing is CoveragePick pick))
            return;
        choosing = null;
        if (
            !editorOpen
            || selected() is not { } current
            || picked?.Source?.Equals(SelectionIdentity.SceneObject(current.Identity)) != true
        )
            return;
        coveragePick = picked;
        preparedCoverage = null;
        var at = ClickedLocation(candidate, picked);
        if (at == null)
            return;
        if (pick != CoveragePick.Island)
            PickEnd(pick == CoveragePick.Start, at);
        else
        {
            var problem = draft.Place(at);
            if (problem != null)
                feedback.Report(CoveragePlace, problem.Text, problem.Tone);
        }
    }

    TrackLocation? ClickedLocation(SpatialCandidate candidate, ConfirmedSelection picked)
    {
        const string action = "Track location from the click";
        if (!worldInteraction.TrackGraph)
        {
            feedback.Refuse(
                CoveragePlace,
                action,
                "the patcher can't locate your click on the track because it can't access the track graph in this game build"
            );
            return null;
        }
        if (picked.Identity.Identifier is not { } segment)
        {
            feedback.Refuse(CoveragePlace, action, "the clicked track has no segment ID. Click the track again.");
            return null;
        }
        try
        {
            var (at, found) = worldInteraction.Locate(candidate, segment);
            if (!found)
                throw new InvalidOperationException(
                    "the patcher couldn't find the point you clicked on the segment's curve"
                );
            if (at == null || at.Segment != segment)
                throw new InvalidOperationException(
                    "the patcher couldn't measure the distance along segment " + segment
                );
            return at;
        }
        catch (Exception e)
        {
            feedback.Refuse(
                CoveragePlace,
                action,
                PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". Click the track again."
            );
            return null;
        }
    }

    internal void ReadOpenAfterReplay()
    {
        if (
            !editorOpen
            || coverageCircuit is not { } key
            || attachment() is not { } editor
            || selected() is not { } crossing
            || crossing.Identity.Structure != CrossingCoverageScene.Structure
        )
            return;
        preparedCoverage = null;
        if (DraftDirty)
            return;
        try
        {
            if (editor.Session.Coverage(crossing.Identity)[key] is { } circuit)
                ReadForm(circuit);
        }
        catch (Exception) { }
    }

    void ReadForm(CircuitCoverage? value)
    {
        try
        {
            draft.Open(value, CrossingDetectionTrack.Routes());
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The circuit editor couldn't look up the circuit route: " + PatcherLog.Reason(e, useBaseException: true)
            );
            draft.Open(value, null);
        }
        draftRoutes = null;
        draftRoutesStamp = null;
        editorDetached = value?.Kind == CircuitKind.Detached;
    }

    internal UiAct[] PickActs() =>
        new[]
        {
            ScenePatcherUi.Slot(
                "Pick start",
                "Click the track where the circuit starts, away from the crossing, then click Confirm. The end stays where it is.",
                inspector.PickBlock(),
                () => BeginPick(CoveragePick.Start),
                "Pick the start of the circuit route"
            ),
            ScenePatcherUi.Slot(
                "Pick end",
                "Click the track where the circuit ends, past the crossing, then click Confirm. The start stays where it is.",
                inspector.PickBlock(),
                () => BeginPick(CoveragePick.End),
                "Pick the end of the circuit route"
            ),
            ScenePatcherUi.Slot(
                "Place island",
                "Click the circuit route where the road crosses it, then click Confirm. Your click sets the center of the island span. Near either end of the circuit route, the span shifts as needed to leave room for both approach spans.",
                inspector.PickBlock() ?? draft.RouteProblem?.Text,
                () => BeginPick(CoveragePick.Island),
                "Place the island span"
            ),
        };

    internal (string Text, StatusTone Tone) NextStep()
    {
        if (choosing is CoveragePick pick && worldInteraction.Selection?.Pending != null)
        {
            switch (pick)
            {
                case CoveragePick.Start:
                    return ("Click the track where the circuit starts, then click Confirm.", StatusTone.Plain);
                case CoveragePick.End:
                    return ("Click the track where the circuit ends, then click Confirm.", StatusTone.Plain);
                default:
                    return ("Click the circuit route where the road crosses it, then click Confirm.", StatusTone.Plain);
            }
        }
        var ready = ReadyPreview;
        if (ready is { Preview.Unchanged: false })
            return ("The preview is ready. Check it, then click Apply.", StatusTone.Plain);
        if (draft.RouteFault != null)
            return (draft.RouteFault.Text, StatusTone.Bad);
        if (draft.Start == null)
            return ("Step 1 of 3: " + CircuitDraft.PickStart, StatusTone.Plain);
        if (draft.End == null)
            return ("Step 2 of 3: " + CircuitDraft.PickEnd, StatusTone.Plain);
        if (draft.RouteProblem is { } problem)
            return (problem.Text, StatusTone.Plain);
        if (draft.IslandProblem is { } unplaced)
            return (unplaced.Text, unplaced.Tone);
        if (draft.Changed && ready != null)
            return (
                "The preview matches the current coverage. There's nothing to apply. To change the circuit, pick a new start or end point, move the island span, or change its length.",
                StatusTone.Plain
            );
        if (draft.Changed)
            return ("Step 3 of 3: Check the island span, then click Preview.", StatusTone.Plain);
        return (
            "The circuit keeps its spans until you pick a new start or end point, move the island span, or change its length.",
            StatusTone.Plain
        );
    }

    static string EndLine(string caption, string mark, TrackLocation? at)
    {
        if (at == null)
            return $"{caption}: not picked yet";
        return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
    }

    string IslandNote()
    {
        var unused = draft.EnteredUnused ? CircuitDraft.EnteredOffRoute : "";
        switch (draft.FieldsBasis)
        {
            case IslandBasis.Pad:
                return unused + "Proposed at the crossing pad on the circuit route.";
            case IslandBasis.Road:
                return unused
                    + "Proposed where the road crosses the circuit route."
                    + (
                        (draft.Unread & CrossingSurfaces.Pads) == 0
                            ? ""
                            : " The patcher couldn't read the crossing pads. Check that the island span covers the pad."
                    );
            case IslandBasis.Click:
                return draft.Island?.Change switch
                {
                    IslandChange.Moved =>
                        "The patcher moved the island span away from your click to leave room for both approach spans.",
                    IslandChange.Shortened =>
                        "Your click set the center of the island span. The patcher shortened the span to leave room for both approach spans.",
                    IslandChange.Moved | IslandChange.Shortened =>
                        "The patcher shortened the island span and moved it away from your click to leave room for both approach spans.",
                    _ => "Your click set the center of the island span.",
                };
            case IslandBasis.Entered:
                return "The patcher draws the island span on the track from the numbers you enter."
                    + (ReadyPreview == null ? " Click Preview to check them and to see the approach spans." : "");
            case IslandBasis.Kept:
                return draft.Island?.Change switch
                {
                    IslandChange.Moved =>
                        "The previous island span didn't fit the new circuit route, so the patcher moved it.",
                    IslandChange.Shortened =>
                        "The previous island span didn't fit the new circuit route, so the patcher shortened it.",
                    IslandChange.Moved | IslandChange.Shortened =>
                        "The previous island span didn't fit the new circuit route, so the patcher moved and shortened it.",
                    _ => "The patcher kept the previous island span.",
                };
            default:
                return "This is the island span shown under Detection spans.";
        }
    }

    void DrawCircuitEditor(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current)
    {
        var circuitKey = coverageCircuit;
        var creating = circuitKey == null;
        ScenePatcherUi.Section(
            builder,
            circuitKey is not { } edited ? "Add detection"
                : edited.IsAddition ? "Edit detection addition"
                : "Edit circuit",
            false
        );
        if (DetachPrepared && circuitKey is { } detached && current?[detached] is CircuitCoverage circuit)
        {
            DrawCircuitSummary(
                builder,
                crossing,
                StateOf(crossing),
                detached,
                CoverageName(crossing, detached, current),
                circuit,
                detachPrepared: true
            );
            return;
        }
        if (circuitKey is { } shown)
            ScenePatcherUi.PlainLabel(builder, CoverageName(crossing, shown, current));
        if (editorDetached)
            ScenePatcherUi.PlainLabel(
                builder,
                "These are the map's own spans. To use them as selected tracks, click Preview, then click Apply. To see the coverage without this mod's setting, click Clear circuit. Click Apply to restore that coverage."
            );
        var block = session.EditBlock();
        if (creating)
            DrawNewDetectionId(builder, crossing, current, inspector.ChoiceBlock() ?? block);

        ScenePatcherUi.Section(builder, "Circuit route");
        ui.LiveToneLabel(builder, NextStep);
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("Start", "white", draft.Start)));
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("End", "pink", draft.End)));
        if (draft.Route != null)
        {
            var segments = draft.Route.Segments;
            var count = segments.Count + (segments.Count == 1 ? " track segment" : " track segments");
            var length = ReferenceReadout.Metres(Math.Round(draft.Route.Length, 1));
            var found =
                $"The game found {count} between Start and End ({String.Join(", ", segments)}). The circuit route is {length} long.";
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(found));
        }
        ui.ActionRow(builder, PickActs(), null);

        if (draft.Route != null && draft.Island != null)
        {
            ui.ValueRow(
                builder,
                "Island span",
                "m",
                CircuitDraft.IslandColumns,
                draft.IslandFields,
                0,
                block,
                "Center is the distance in meters from the start of the circuit route to the center of the island span. Length is how much track the island span "
                    + "covers. Each approach span starts at one end of the island span.",
                _ => true
            );
            ui.LiveToneLabel(builder, () => (IslandNote(), StatusTone.Plain));
        }

        ScenePatcherUi.Section(builder, "Detection spans");
        ScenePatcherUi.PlainLabel(builder, CircuitParts);
        var prepared =
            preparedCoverage != null && preparedCoverage.Edited == circuitKey && preparedCoverage.Matches(draft.Stamp)
                ? preparedCoverage
                : null;
        var ranges = prepared?.Value?.Ranges ?? (!draft.Changed ? draft.Stored : null);
        var routes = ranges == null ? null : LiveRoutes();
        if (ranges == null)
            ScenePatcherUi.PlainLabel(builder, "Click Preview to see the approach spans and the island span.");
        else
            for (var role = 0; role < CircuitCoverage.Roles.Count; role++)
            {
                var range = ranges[role];
                ScenePatcherUi.PlainLabel(
                    builder,
                    ScenePatcherUi.Breakable(
                        RoleWithLength(role, range, routes)
                            + ": "
                            + ReferenceReadout.Range(
                                range.From,
                                RefStatus(crossing, ReferenceKind.Segment, range.From.Segment),
                                range.To,
                                RefStatus(crossing, ReferenceKind.Segment, range.To.Segment)
                            )
                    )
                );
            }
        if (prepared != null && prepared.Preview.Error == null)
            foreach (var warning in prepared.Warnings)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Warning: " + warning.Text));
    }

    internal const string CircuitParts =
        "When a train on an approach span is about to reach the crossing, the approach span turns on the lights and rings the bell. It then lowers the gates. "
        + "The island span keeps the gates down while any car is on it, whether moving or stopped. Approach A and approach B are interchangeable.";

    void DrawNewDetectionId(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current, string? block)
    {
        const string generate = "Generate detection addition ID";
        ui.IdRow(
            builder,
            "Detection addition ID",
            newAddition,
            value =>
            {
                newAddition = value;
                DraftChanged();
            },
            block,
            "For a new detection addition, enter an ID that's unique in this mod's scene patch file. To open an existing addition from this mod, enter its ID and click Open existing addition.",
            generate,
            "Fill the field with an unused detection addition ID. You can edit the ID.",
            () =>
            {
                if (attachment() is { } editor)
                    return editor.Session.NewDetectionId();
                feedback.Refuse(CoveragePlace, generate, "editing is unavailable");
                return null;
            },
            expand: true
        );
        CircuitKey? Existing()
        {
            var id = (newAddition ?? "").Trim();
            return current
                ?.Circuits.Select(c => (CircuitKey?)c.Key)
                .FirstOrDefault(key => key is { } addition && OwnDetection(addition) && addition.Id == id);
        }
        string? OpenBlock() =>
            block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
        var open = ScenePatcherUi.Typed(
            ScenePatcherUi.Slot("Open existing addition", "Open the editor for this detection addition.", null, () =>
            {
                if (block != null || Existing() is not { } key)
                    return;
                ConfirmDiscard(() =>
                {
                    StateOf(crossing).Circuit = key;
                    OpenEditor(crossing, key, current?[key]);
                    feedback.Report(CoveragePlace, "Opened detection addition " + key.Id + ".", StatusTone.Plain);
                });
            }),
            OpenBlock
        );
        ui.ActionRow(builder, new[] { open }, null);
    }

    void DraftChanged()
    {
        preparedCoverage = null;
        feedback.ClearPlace(CoveragePlace);
        ui.FieldsChanged();
        ui.LivePresentation.RequestRefresh();
    }

    internal void ConfirmDiscard(Action action, bool apply = false)
    {
        if (!DraftDirty)
        {
            action();
            return;
        }
        if (discardOpen)
            return;
        discardOpen = true;
        var owner = selected()?.Handle;
        var circuit = coverageCircuit;
        void Choose(bool discard, Action dismiss)
        {
            discardOpen = false;
            dismiss();
            if (discard && ReferenceEquals(owner, selected()?.Handle) && editorOpen && circuit == coverageCircuit)
                action();
            ui.LivePresentation.RequestRefresh();
        }
        try
        {
            ModalAlertController.Present(
                (builder, dismiss) =>
                {
                    builder.ConfigureLayout(16f);
                    builder.AddLabel("Discard the values you entered?");
                    builder.AlertButtons(buttons =>
                    {
                        buttons.AddButtonMedium("Keep editing", () => Choose(false, dismiss));
                        buttons.AddButtonMedium(apply ? "Discard and apply" : "Discard", () => Choose(true, dismiss));
                    });
                },
                escapeDismisses: true,
                width: 520,
                onCancel: dismiss => Choose(false, dismiss)
            );
        }
        catch (Exception e)
        {
            discardOpen = false;
            feedback.Refuse(CoveragePlace, "Discard changes", PatcherLog.Reason(e, useBaseException: true));
        }
    }

    void ReturnToSummary()
    {
        CloseForm();
        ui.LivePresentation.ResetTabScroll();
        ui.LivePresentation.RequestRefresh();
    }

    internal UiAct[] EditorActs(string? block, SceneObservation crossing)
    {
        if (!editorOpen || attachment() is not { } editor)
            return Array.Empty<UiAct>();
        var circuit = coverageCircuit;
        var creating = circuit == null;
        var current = ReadCoverage(crossing, out var reason);
        var last = CrossingCoverage.LastDetecting(current, circuit);
        var preview = ScenePatcherUi.Slot(
            "Preview",
            "Check the circuit route and see the spans that Apply would write. Preview changes nothing.",
            block
                ?? reason
                ?? (
                    DetachPrepared
                        ? "The detach preview is ready. Click Close editor to return without applying it."
                        : null
                ),
            () =>
            {
                CircuitKey target;
                if (circuit is { IsAddition: false } native)
                    target = native;
                else
                {
                    var id = circuit is { } addition ? addition.Id : (newAddition ?? "").Trim();
                    if (id == "")
                    {
                        RefuseDraft(CircuitDraft.MissingAdditionId);
                        return;
                    }
                    if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && c.Key.Id == id) == true)
                    {
                        RefuseDraft(CircuitDraft.AdditionExists);
                        return;
                    }
                    target = CircuitKey.Addition(editor.Session.ScenePatchFileKey, id);
                }
                CircuitCoverage? value;
                CircuitFault? problem;
                try
                {
                    problem = draft.TryValue(
                        target.IsAddition,
                        CrossingDetectionTrack.Routes(),
                        out value,
                        out var fault
                    )
                        ? null
                        : fault;
                }
                catch (Exception e)
                {
                    value = null;
                    problem = CircuitDraft.PreviewFailed(PatcherLog.Reason(e, useBaseException: true));
                }
                if (problem != null)
                    RefuseDraft(problem);
                else if (value != null)
                    Prepare(editor, crossing, target, value);
            }
        );
        string? ApplyBlock() =>
            block ?? CircuitDraft.ApplyBlock(ReadyPreview != null, ReadyPreview?.Preview.Unchanged == true);
        var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () =>
            {
                if (ReadyPreview is not { } prepared || ApplyBlock() != null)
                    return;
                void Run() => Apply(crossing, prepared);
                if (prepared.Value == null)
                    ConfirmDiscard(Run, apply: true);
                else
                    Run();
            }), ApplyBlock);
        var close = ScenePatcherUi.Slot(
            CircuitDraft.CloseEditor,
            "Return to the crossing summary.",
            inspector.ChoiceBlock(),
            () =>
                ConfirmDiscard(() =>
                {
                    feedback.ClearPlace(CoveragePlace);
                    ReturnToSummary();
                })
        );
        if (circuit is not { } existing)
            return new[] { preview, apply, close };
        if (existing.IsAddition)
            return new[]
            {
                preview,
                apply,
                ScenePatcherUi.Slot(
                    "Delete",
                    "Preview the removal. Click Apply to delete this detection addition.",
                    block
                        ?? reason
                        ?? (
                            current?[existing] == null ? "This addition isn't in the scene patch file yet."
                            : last
                                ? "Deleting this addition would leave the crossing without detection. Set up detection on another circuit first."
                            : null
                        ),
                    () => Prepare(editor, crossing, existing, null)
                ),
                close,
            };
        return new[]
        {
            preview,
            apply,
            ScenePatcherUi.Slot(
                "Detach",
                "Preview what happens if you detach this circuit. Click Apply to stop detection on this circuit and keep its map spans.",
                block
                    ?? reason
                    ?? (
                        last
                            ? "Detaching this circuit would leave the crossing without detection. Set up detection on another circuit first."
                        : DetachPrepared ? "The detach preview is ready."
                        : null
                    ),
                () => ConfirmDiscard(() => Prepare(editor, crossing, existing, CircuitCoverage.Detached))
            ),
            ScenePatcherUi.Slot(
                CircuitDraft.ClearCircuit,
                "Preview this circuit's coverage without this mod's setting. Click Apply to remove the setting and restore that coverage.",
                block ?? reason,
                () => ConfirmDiscard(() => Prepare(editor, crossing, existing, null))
            ),
            close,
        };
    }

    void Prepare(MapEditorAttachment editor, SceneObservation crossing, CircuitKey target, CircuitCoverage? value)
    {
        preparedCoverage = null;
        appliedRoutes = null;
        var identity = crossing.Identity;
        var current = target.IsAddition ? null : ReadCoverage(crossing, out _);
        var name = target.IsAddition ? "Detection addition " + target.Id : CoverageName(crossing, target, current);
        if (value?.Kind == CircuitKind.Detached && current?[target] == null)
            name = "the selected circuit";
        var stamp = draft.Stamp;
        var draftId = newAddition;
        var edited = coverageCircuit;
        session.Queue(CoveragePlace, "Coverage preview", pin =>
        {
            if (!editorOpen || coverageCircuit != edited || newAddition != draftId || stamp != draft.Stamp)
                return;
            if (selected() is not { } inspected)
            {
                feedback.Refuse(CoveragePlace, "Coverage preview", EditReasons.InspectFirst);
                ui.Presentation?.RequestRefresh();
                return;
            }
            CoveragePreview preview;
            CoverageRoutes? routes = null;
            try
            {
                var pinned = pin(inspected);
                preview = target.IsAddition
                    ? editor.Session.PreviewAddition(identity, target.Id, value, pinned)
                    : editor.Session.PreviewCoverage(identity, target.Id, value, pinned);
                if (preview.Ranges != null)
                    routes = CoverageRoutes.Preview(preview.Ranges);
            }
            catch (Exception e)
            {
                feedback.Refuse(CoveragePlace, "Coverage preview", e, useBaseException: true);
                PreviewReported();
                ui.Presentation?.RequestRefresh();
                return;
            }
            if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged)
            {
                ClearPick();
                ReadForm(current?[target]);
                routes = ReadRoutes(inspected.Handle, target, WorldSelectionOverlay.WorldMark.CandidateSelected);
            }
            if (value == null && !target.IsAddition && preview.Error == null)
            {
                ClearPick();
                var ranges = preview.Ranges;
                ReadForm(
                    preview.Unchanged ? current?[target]
                    : ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2])
                    : null
                );
            }
            var warnings =
                preview.Error != null || value?.Ranges == null
                    ? Array.Empty<CircuitWarning>()
                    : Warnings(preview.Ranges ?? value.Ranges);
            preparedCoverage = new PreparedCoverage(
                edited,
                target,
                value,
                preview,
                routes,
                warnings,
                session.ChangeStamp(),
                draft.Stamp
            );
            if (preview.Error != null)
                feedback.Refuse(CoveragePlace, "Coverage preview", preview.Error);
            else
                feedback.Report(
                    CoveragePlace,
                    CircuitDraft.PreviewMessage(
                        name,
                        preview.Unchanged,
                        target.IsAddition ? target.Id : null,
                        value?.Kind,
                        routes != null,
                        retainsOtherCircuits: preview.Lines.Count > 1,
                        warnings: warnings.Count,
                        lostTrack: LostTrackNote(inspected, target)
                    )
                );
            PreviewReported();
            ui.Presentation?.RequestRefresh();
        });
    }

    string? LostTrackNote(SceneObservation crossing, CircuitKey? changing = null)
    {
        var current = ReadCoverage(crossing, out _);
        var lost = current?.LostTrack.Where(key => key != changing).ToArray() ?? Array.Empty<CircuitKey>();
        if (lost.Length == 0)
            return null;
        var names = CoverageNames(crossing, current);
        return "One or more spans of "
            + DisplayText.List(lost.Select(key => names[key]))
            + " don't fit the track, so trains aren't detected on them. Repair "
            + (lost.Length == 1 ? "that circuit." : "those circuits.");
    }

    IReadOnlyList<CircuitWarning> Warnings(IReadOnlyList<SpanRange> ranges)
    {
        if (draft.Route is not { } route)
            return new[] { CircuitWarnings.CheckFailed(draft.RouteProblem?.Text ?? CircuitRoute.Incomplete) };
        try
        {
            return track.Warnings(route, ranges, selected()?.Handle as GameObject);
        }
        catch (Exception e)
        {
            var reason = PatcherLog.Reason(e, useBaseException: true);
            PatcherLog.Debug("Couldn't check for circuit warnings during Preview: " + reason);
            return new[] { CircuitWarnings.CheckFailed(reason) };
        }
    }

    void RefuseDraft(CircuitFault problem)
    {
        preparedCoverage = null;
        appliedRoutes = null;
        feedback.Report(CoveragePlace, problem.Text, problem.Tone);
        PreviewReported();
        ui.LivePresentation.RequestRefresh();
    }

    void Apply(SceneObservation crossing, PreparedCoverage prepared)
    {
        var identity = crossing.Identity;
        var owner = crossing.Handle;
        var draftId = newAddition;
        var key = prepared.Target;
        var name = key.IsAddition
            ? "Detection addition " + key.Id
            : CoverageName(crossing, key, ReadCoverage(crossing, out _));
        var deleting = key.IsAddition && prepared.Value == null;
        session.Edit(
            CoveragePlace,
            key.IsAddition ? RecoveryGuidance.DetectionAddition : "Crossing coverage",
            (edit, inspection) =>
            {
                if (
                    !editorOpen
                    || coverageCircuit != prepared.Edited
                    || newAddition != draftId
                    || !prepared.Matches(draft.Stamp)
                    || prepared.Stamp != session.ChangeStamp()
                )
                    throw new EditRefusalException(
                        "The preview is out of date. The track, circuit route, or island span may have changed. You may also have made another edit or selected another circuit. Click Preview again before you click Apply."
                    );
                if (!key.IsAddition)
                    return edit.Cover(identity, key.Id, prepared.Value, inspection);
                return deleting
                    ? edit.DeleteDetection(identity, key.Id, inspection)
                    : edit.AddDetection(identity, key.Id, prepared.Value, inspection);
            },
            true,
            completed: applied =>
            {
                if (!ReferenceEquals(owner, selected()?.Handle))
                    return;
                if (!applied)
                {
                    preparedCoverage = null;
                    ui.LivePresentation.RequestRefresh();
                    return;
                }
                StateOf(crossing).Circuit = deleting ? null : key;
                ReturnToSummary();
                if (!deleting)
                    ShowAppliedRoutes(owner, key);
                var message =
                    prepared.Value?.Kind == CircuitKind.Detached ? "Stopped detection on " + name + "."
                    : deleting ? "Deleted detection addition " + key.Id + "."
                    : prepared.Value == null
                        ? "Removed this mod's coverage setting for "
                            + name
                            + " and restored coverage from the map or other mods."
                    : "Updated detection for " + name + ".";
                var lostTrack = LostTrackNote(crossing);
                feedback.Report(
                    CoveragePlace,
                    lostTrack == null ? message : message + "\n" + lostTrack,
                    lostTrack == null ? StatusTone.Good : StatusTone.Warning
                );
            }
        );
    }
}
