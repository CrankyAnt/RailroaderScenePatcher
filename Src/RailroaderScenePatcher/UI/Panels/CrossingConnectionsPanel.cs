// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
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

internal sealed class CrossingConnectionsPanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    Func<CrossingCoverageScene?> coverageScene,
    EditFeedback feedback,
    (
        EditSubmit Edit,
        Func<string?> ChangeStamp,
        Func<string?> EditBlock,
        Func<bool> FileLocked,
        Func<bool> Busy
    ) session,
    (
        Func<InspectorTab> ActiveTab,
        Action<InspectorTab> ShowTab,
        Func<string?> ChoiceBlock,
        Func<string?> PickBlock,
        Action<UIPanelBuilder> DrawBell,
        Action<UIPanelBuilder, SceneObservation> DrawMilestoneLink
    ) inspector,
    WorldInteraction worldInteraction,
    (Action<TrackPickPurpose, Action<PickedTrack>> BeginPick, Action CancelSelection) world,
    (
        Func<TrackLocation, IReadOnlyList<Vector3>?> EndMark,
        Func<CircuitRoute, GameObject?, CircuitSurfaces> Surfaces,
        Func<ICircuitTrack> Routes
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

    sealed class ShownPreview(
        CircuitPreview circuit,
        CoverageRoutes? routes,
        IReadOnlyList<CircuitWarning> warnings,
        (string Text, StatusTone Tone) status,
        bool drawn
    )
    {
        internal readonly CircuitPreview Circuit = circuit;
        internal readonly CoverageRoutes? Routes = routes;
        internal readonly IReadOnlyList<CircuitWarning> Warnings = warnings;
        internal readonly (string Text, StatusTone Tone) Status = status;
        internal readonly bool Applies = drawn && circuit.Applies;
        internal string? Block =>
            Applies ? null
            : Circuit.Coverage?.Unchanged == true ? EditFeedback.UnchangedResult
            : Status.Text;
    }

    const float SettlingTime = 0.2f;

    readonly ConditionalWeakTable<object, CrossingConnectionsState> states =
        new ConditionalWeakTable<object, CrossingConnectionsState>();
    readonly CircuitForm form = new CircuitForm();
    CircuitDraft Draft => form.Draft;

    bool editorOpen,
        routeDetailsOpen,
        discardOpen,
        editorDetached;
    object? editorOwner;
    ShownPreview? shown;
    (int Revision, CircuitIntent Intent, string Entered, string Surroundings)? followed;
    float previewDue;
    (CircuitRoute Route, string Surroundings, CircuitSurfaces Read)? surfaces;
    CoverageRoutes? appliedRoutes,
        draftRoutes;
    string? draftRoutesStamp;
    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)>? endMarks;
    int endMarksRevision = -1;

    CrossingConnectionsState StateOf(SceneObservation crossing) =>
        states.GetValue(crossing.Handle, _ => new CrossingConnectionsState());

    internal CircuitKey? SelectedCircuit => selected() is { } current ? StateOf(current).Circuit : null;
    internal bool EditorOpen => editorOpen;
    TrackPickPurpose? CircuitPick =>
        worldInteraction.Selection?.Pending?.Purpose
            is TrackPickPurpose.CircuitStart
                or TrackPickPurpose.CircuitEnd
                or TrackPickPurpose.CircuitIsland
            ? worldInteraction.Selection.Pending.Purpose
            : null;
    internal string EditorSnapshot => editorOpen + "|" + Draft.Revision + "|" + DetachPrepared;

    string Surroundings => session.ChangeStamp() + "|" + CrossingDetectionTrack.Revision;
    ShownPreview? CurrentPreview =>
        editorOpen && shown is { } preview && preview.Circuit.Shows(form, Surroundings) ? preview : null;
    bool DetachPrepared => form.Intent == CircuitIntent.Detach && CurrentPreview is { Applies: true };
    bool DraftDirty => editorOpen && form.Changed;

    internal void ResetPreview()
    {
        shown = null;
        appliedRoutes = null;
    }

    internal void FollowForm()
    {
        if (!editorOpen || session.Busy() || CurrentPreview != null || session.EditBlock() != null)
            return;
        var next = (Draft.Revision, form.Intent, Entered: form.AdditionId + "\n" + Draft.Stamp, Surroundings);
        if (followed is not { } last || !last.Equals(next))
        {
            var picked = followed?.Revision != next.Revision || followed?.Intent != next.Intent;
            var typed = !picked && followed?.Entered != next.Entered;
            followed = next;
            previewDue = Time.unscaledTime + (picked ? 0 : SettlingTime);
            form.Choose(form.Intent);
            if (typed)
            {
                feedback.ClearPlace(CoveragePlace);
                ui.FieldsChanged();
            }
        }
        if (Time.unscaledTime < previewDue || selected() is not { } crossing || attachment() is not { } editor)
            return;
        var clock = Stopwatch.StartNew();
        shown = Preview(editor, crossing);
        PatcherLog.Debug(() =>
            "The circuit preview took " + DisplayText.Number(Math.Round(clock.Elapsed.TotalMilliseconds, 1)) + " ms"
        );
        ui.FieldsChanged();
    }

    void ShowAppliedRoutes(object target, CircuitKey circuit) =>
        appliedRoutes = ReadRoutes(target, circuit, WorldSelectionOverlay.WorldMark.Relation);

    CoverageRoutes? ReadRoutes(object target, CircuitKey circuit, WorldSelectionOverlay.WorldMark mark) =>
        coverageScene() is { } scene ? CoverageRoutes.Read(scene, target, circuit, mark) : null;

    internal CoverageRoutes? ShownRoutes()
    {
        if (inspector.ActiveTab() != InspectorTab.Connections || session.FileLocked() || inventory()?.IsStale == true)
            return null;
        if (editorOpen)
        {
            if (CurrentPreview?.Routes is not { Current: true } routes)
                return DraftRoutes();
            routes.EndMarks = EndMarks();
            return routes;
        }
        return !ui.LivePresentation.Compact && appliedRoutes?.Current == true ? appliedRoutes : null;
    }

    CoverageRoutes? DraftRoutes()
    {
        var stamp = Draft.Stamp;
        if (draftRoutesStamp == stamp && draftRoutes?.Current != false)
            return draftRoutes;
        draftRoutesStamp = stamp;
        var route = Draft.Route;
        var islandStretches =
            route != null && Draft.EnteredIsland is { } island
                ? route.Stretches(Math.Max(0, island.From), Math.Min(route.Length, island.To))
                : null;
        var stored = Draft.Changed ? null : Draft.Stored;
        draftRoutes = CoverageRoutes.Draft(
            route?.Stretches(0, route.Length) ?? stored,
            islandStretches ?? stored?.Skip((int)CircuitRole.Island).Take(1).ToArray(),
            EndMarks()
        );
        return draftRoutes;
    }

    IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks()
    {
        if (endMarks != null && endMarksRevision == Draft.Revision)
            return endMarks;
        endMarksRevision = Draft.Revision;
        var marks = new List<(IReadOnlyList<Vector3>, Color)>();
        foreach (
            var (at, color) in new[] { (Draft.Start, CoverageRoutes.StartColor), (Draft.End, CoverageRoutes.EndColor) }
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
            return LiveSceneReads.CoverageSpans(
                scene.CircuitSpanReferences(crossing.Handle, key, map),
                inventory()?.Entries ?? Array.Empty<SceneObservation>()
            );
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
        if (coverageScene()?.MapIslands(crossing.Handle) is { } islands)
            names = LiveSceneReads.CircuitNames(islands);
        foreach (var circuit in current.Circuits.Where(c => !names.ContainsKey(c.Key)))
            names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key);
        return names;
    }

    internal string? ActiveCircuitName(SceneObservation crossing) =>
        !editorOpen ? null
        : form.Circuit is not { } key ? "Add detection"
        : key.IsAddition ? "Detection addition " + key.Id
        : CoverageName(crossing, key, ReadCoverage(crossing, out _));

    string CoverageName(SceneObservation crossing, CircuitKey key, CrossingCoverage? current) =>
        CoverageNames(crossing, current).TryGetValue(key, out var name) ? name : ReferenceReadout.Circuit(key);

    internal void Draw(UIPanelBuilder builder, SceneObservation crossing)
    {
        var current = ReadCoverage(crossing, out var reason);
        if (editorOpen)
        {
            DrawCircuitEditor(builder, crossing, current, reason);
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
                    current,
                    reason,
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
        DrawLaunchers(builder, crossing, current, reason);
        inspector.DrawBell(builder);
        inspector.DrawMilestoneLink(builder, crossing);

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
        CrossingCoverage? current,
        string? reason,
        bool detachPrepared = false,
        bool lostTrack = false
    )
    {
        var detached = detachPrepared || value.Kind == CircuitKind.Detached;
        var tip =
            detachPrepared ? "Click Apply to detach this circuit."
            : detached ? "This circuit is detached, so it doesn't use its spans. Expand Details to see them."
            : lostTrack
                ? "One or more spans of this circuit don't fit the track. Click to edit this circuit, or show where it detects trains if you can't."
            : "Open the editor for this circuit, or show where it detects trains if you can't edit it.";
        ScenePatcherUi.HRow(builder, row =>
        {
            var button = ui.Button(row, name, () =>
                {
                    state.Circuit = key;
                    if (LauncherBlock(reason) == null && (!key.IsAddition || OwnDetection(key)))
                    {
                        OpenEditor(crossing, key, ToEdit(crossing, key, current?[key]));
                        ui.LivePresentation.RequestRefresh();
                        return;
                    }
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
        var shown = ToEdit(crossing, key, value) ?? value;
        var spans = SpansSummary(shown.CurrentRanges ?? shown.SpanRanges);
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
            divider: false,
            toggleTip: expanded ? "Hide the circuit's details." : "Show the circuit's details."
        );
        if (expanded)
            DrawCircuitDetails(builder, crossing, key, shown, mapSpans: ReferenceEquals(shown, value));
    }

    ICircuitRoutes? LiveRoutes()
    {
        try
        {
            return track.Routes();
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

    string? SpansSummary(IReadOnlyList<SpanRange>? ranges)
    {
        if (ranges == null || ranges.Count == 0)
            return null;
        var summary = ranges.Count + (ranges.Count == 1 ? " span" : " spans");
        var island = (int)CircuitRole.Island;
        var length =
            island < ranges.Count && ranges[island] != null ? CircuitSpans.Length(ranges[island], LiveRoutes()) : null;
        return length == null ? summary : summary + ", island " + ReferenceReadout.Metres(Math.Round(length.Value, 2));
    }

    void DrawCircuitDetails(
        UIPanelBuilder builder,
        SceneObservation crossing,
        CircuitKey key,
        CircuitCoverage value,
        bool mapSpans
    )
    {
        var spans = mapSpans
            ? CoverageSpans(crossing, key)
            : Array.Empty<(SceneObservation? Entry, string? Name, string? Path, string? Id)>();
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
                (entry.FamilyId == FamilyId.CrossingMast || entry.FamilyId == FamilyId.CrossingBell)
                && LiveSceneReads.BelongsTo(entry, crossing)
            )
            .ToArray()
            ?? Array.Empty<SceneObservation>();
        var title = ModObjects.IsRootPath(crossing.Identity.Path) ? "Crossing equipment" : "Map equipment";
        ui.DisclosureSection(
            builder,
            title + " (" + equipment.Length + ")",
            state.EquipmentOpen,
            () => state.EquipmentOpen = !state.EquipmentOpen,
            toggleTip: state.EquipmentOpen ? "Hide the crossing's equipment." : "Show the crossing's equipment."
        );
        if (!state.EquipmentOpen)
            return;
        foreach (var entry in equipment)
        {
            var name = InventoryPresentationState.Name(entry);
            var lights = (entry.MastParts & MastParts.Lights) != 0;
            var gate = (entry.MastParts & MastParts.Gate) != 0;
            var label =
                entry.FamilyId == FamilyId.CrossingBell ? "Bell"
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

    bool OwnDetection(CircuitKey key) => attachment()?.Session.OwnsAddition(key) == true;

    string? LauncherBlock(string? reason) => inspector.ChoiceBlock() ?? session.EditBlock() ?? reason;

    void DrawLaunchers(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current, string? reason) =>
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Add detection",
                    current?.Circuits.Count == 0
                        ? "Set up detection for this crossing's first track."
                        : "Add detection for an extra track. To move existing detection, click a circuit under Crossing coverage.",
                    LauncherBlock(reason),
                    () => OpenEditor(crossing, null, null)
                ),
            },
            null
        );

    CircuitCoverage? ToEdit(SceneObservation crossing, CircuitKey key, CircuitCoverage? value) =>
        attachment()?.Session.WithSpansToRestore(crossing.Identity, key, value) ?? value;

    void OpenEditor(SceneObservation crossing, CircuitKey? key, CircuitCoverage? value)
    {
        editorOwner = crossing.Handle;
        editorOpen = true;
        routeDetailsOpen = false;
        ResetPreview();
        ReadForm(key, value);
        feedback.ClearPlace(CoveragePlace);
        ui.LivePresentation.ResetTabScroll();
    }

    internal void CloseForm()
    {
        if (CircuitPick != null)
            worldInteraction.Selection?.Cancel();
        editorOpen = false;
        editorOwner = null;
        ResetPreview();
        surfaces = null;
        followed = null;
        ReadForm(null, null);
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
        if (inspector.ActiveTab() == InspectorTab.Connections || session.FileLocked())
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
                if (CircuitPick != null)
                    world.CancelSelection();
                CloseForm();
                ui.LivePresentation.ResetTabScroll();
            }
            next();
        });

    void BeginPick(TrackPickPurpose pick)
    {
        if (worldInteraction.Selection is not { } selection || selection.Pending != null)
            return;
        feedback.ClearPlace(CoveragePlace);
        world.BeginPick(pick, picked => TakePick(pick, picked));
        ui.LivePresentation.RequestRefresh();
    }

    void PickEnd(bool start, TrackLocation at)
    {
        var owner = selected()?.Handle as GameObject;
        try
        {
            Draft.Pick(start, at, track.Routes(), route => Surfaces(route, owner).Propose());
        }
        catch (Exception e)
        {
            feedback.Refuse(CoveragePlace, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
            return;
        }
        feedback.ClearPlace(CoveragePlace);
    }

    CircuitSurfaces Surfaces(CircuitRoute route, GameObject? owner)
    {
        var surroundings = Surroundings;
        if (surfaces is { } read && ReferenceEquals(read.Route, route) && read.Surroundings == surroundings)
            return read.Read;
        var fresh = track.Surfaces(route, owner);
        surfaces = (route, surroundings, fresh);
        return fresh;
    }

    void TakePick(TrackPickPurpose pick, PickedTrack picked)
    {
        if (!editorOpen)
            return;
        var at = ClickedLocation(picked);
        if (at == null)
            return;
        if (pick != TrackPickPurpose.CircuitIsland)
            PickEnd(pick == TrackPickPurpose.CircuitStart, at);
        else
        {
            var problem = Draft.Place(at);
            if (problem != null)
                feedback.Report(CoveragePlace, problem.Text, problem.Tone);
        }
    }

    TrackLocation? ClickedLocation(PickedTrack picked)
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
            var (at, found) = worldInteraction.Locate(picked, segment);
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
            || form.Circuit is not { } key
            || attachment() is not { } editor
            || selected() is not { } crossing
            || crossing.Identity.Structure != CrossingCoverageScene.Structure
        )
            return;
        if (DraftDirty)
            return;
        try
        {
            if (editor.Session.Coverage(crossing.Identity)[key] is { } circuit)
                ReadForm(key, editor.Session.WithSpansToRestore(crossing.Identity, key, circuit));
        }
        catch (Exception) { }
    }

    void ReadForm(CircuitKey? circuit, CircuitCoverage? value)
    {
        try
        {
            form.Open(circuit, value, value == null ? null : track.Routes());
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The circuit editor couldn't look up the circuit route: " + PatcherLog.Reason(e, useBaseException: true)
            );
            form.Open(circuit, value, null);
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
                "Click the track where the circuit starts, away from the crossing. The end stays where it is.",
                inspector.PickBlock(),
                () => BeginPick(TrackPickPurpose.CircuitStart),
                "Pick the start of the circuit route"
            ),
            ScenePatcherUi.Slot(
                "Pick end",
                "Click the track where the circuit ends, past the crossing. The start stays where it is.",
                inspector.PickBlock(),
                () => BeginPick(TrackPickPurpose.CircuitEnd),
                "Pick the end of the circuit route"
            ),
            ScenePatcherUi.Slot(
                "Place island",
                "Click the circuit route where the road crosses it. Your click sets the center of the island span. Near either end of the circuit route, the span shifts as needed to leave room for both approach spans.",
                inspector.PickBlock() ?? Draft.RouteProblem?.Text,
                () => BeginPick(TrackPickPurpose.CircuitIsland),
                "Place the island span"
            ),
        };

    internal (string Text, StatusTone Tone) NextStep()
    {
        if (CircuitPick is { } pick)
        {
            switch (pick)
            {
                case TrackPickPurpose.CircuitStart:
                    return ("Click the track where the circuit starts.", StatusTone.Plain);
                case TrackPickPurpose.CircuitEnd:
                    return ("Click the track where the circuit ends.", StatusTone.Plain);
                default:
                    return ("Click the circuit route where the road crosses it.", StatusTone.Plain);
            }
        }
        if (form.Intent != CircuitIntent.Cover || CurrentPreview is { Applies: true })
            return shown?.Status ?? (PreviewPending, StatusTone.Plain);
        if (Draft.RouteFault != null)
            return (Draft.RouteFault.Text, StatusTone.Bad);
        if (Draft.Start == null)
            return ("Step 1 of 2: " + CircuitDraft.PickStart, StatusTone.Plain);
        if (Draft.End == null)
            return ("Step 2 of 2: " + CircuitDraft.PickEnd, StatusTone.Plain);
        if (Draft.RouteProblem is { } problem)
            return (problem.Text, StatusTone.Plain);
        if (Draft.IslandProblem is { } unplaced)
            return (unplaced.Text, unplaced.Tone);
        if (shown?.Circuit.Coverage?.Unchanged == true)
            return (
                Draft.Changed
                    ? "The preview matches the current coverage. There's nothing to apply. To change the circuit, pick a new start or end point, move the island span, or change its length."
                    : "The circuit keeps its spans until you pick a new start or end point, move the island span, or change its length.",
                StatusTone.Plain
            );
        return shown?.Status ?? (PreviewPending, StatusTone.Plain);
    }

    const string PreviewPending = "Checking the circuit. The result appears automatically.";

    static string EndLine(string caption, string mark, TrackLocation? at)
    {
        if (at == null)
            return $"{caption}: not picked yet";
        return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
    }

    string IslandNote()
    {
        var unused = Draft.EnteredUnused ? CircuitDraft.EnteredOffRoute : "";
        switch (Draft.FieldsBasis)
        {
            case IslandBasis.Pad:
                return unused + "Proposed at the crossing pad on the circuit route.";
            case IslandBasis.Road:
                return unused
                    + "Proposed where the road crosses the circuit route."
                    + (
                        (Draft.Unread & CrossingSurfaces.Pads) == 0
                            ? ""
                            : " The patcher couldn't read the crossing pads. Check that the island span covers the pad."
                    );
            case IslandBasis.Click:
                return Draft.Island?.Change switch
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
                return "The patcher draws the island span on the track from the numbers you enter.";
            case IslandBasis.Kept:
                return Draft.Island?.Change switch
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
                return "";
        }
    }

    void DrawCircuitEditor(UIPanelBuilder builder, SceneObservation crossing, CrossingCoverage? current, string? reason)
    {
        var circuit = form.Circuit;
        ScenePatcherUi.Section(
            builder,
            circuit is not { } edited ? "Add detection"
                : edited.IsAddition ? "Edit detection addition"
                : "Edit circuit",
            false
        );
        if (DetachPrepared && circuit is { } detached && current?[detached] is { } attached)
        {
            DrawCircuitSummary(
                builder,
                crossing,
                StateOf(crossing),
                detached,
                CoverageName(crossing, detached, current),
                attached,
                current,
                reason,
                detachPrepared: true
            );
            ui.LiveLabel(builder, StatusMarkup);
            return;
        }
        var block = session.EditBlock();
        if (circuit is { } named)
            ScenePatcherUi.PlainLabel(builder, CoverageName(crossing, named, current));
        else
            DrawNewDetectionId(builder, crossing, current, inspector.ChoiceBlock() ?? block);
        ui.ActionRow(builder, PickActs(), null);
        ui.ValueRow(
            builder,
            "Island span",
            "m",
            CircuitDraft.IslandColumns,
            Draft.IslandFields,
            0,
            block ?? Draft.RouteProblem?.Text ?? Draft.IslandProblem?.Text,
            "Center is the distance in meters from the start of the circuit route to the center of the island span. Length is how much track the island span "
                + "covers. Each approach span starts at one end of the island span.",
            _ => true
        );
        ui.LiveLabel(builder, StatusMarkup);
        if (editorDetached)
            ScenePatcherUi.PlainLabel(
                builder,
                "This circuit is detached, so it doesn't use these spans. To use them as selected tracks, click Apply. To see the coverage without this mod's setting, click Clear circuit. Then click Apply to restore that coverage."
            );
        ui.DisclosureSection(
            builder,
            "Details",
            routeDetailsOpen,
            () => routeDetailsOpen = !routeDetailsOpen,
            toggleTip: routeDetailsOpen ? "Hide the circuit's details." : "Show the circuit's details."
        );
        if (routeDetailsOpen)
            DrawRouteDetails(builder, crossing);
    }

    string StatusMarkup()
    {
        var (text, tone) = NextStep();
        var lines = new List<string> { ScenePatcherUi.ToneMarkup(text, tone) };
        if (form.Intent == CircuitIntent.Cover && Draft.Island != null && IslandNote() is { Length: > 0 } note)
            lines.Add(ScenePatcherUi.Literal(note));
        if (CurrentPreview is { } preview)
            lines.AddRange(
                preview.Warnings.Select(warning =>
                    ScenePatcherUi.Tint(ScenePatcherUi.Amber, "Warning: " + warning.Text)
                )
            );
        return String.Join("\n", lines);
    }

    void DrawRouteDetails(UIPanelBuilder builder, SceneObservation crossing)
    {
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("Start", "white", Draft.ShownStart)));
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("End", "pink", Draft.ShownEnd)));
        if (Draft.Route != null)
        {
            var segments = Draft.Route.Segments;
            var count = segments.Count + (segments.Count == 1 ? " track segment" : " track segments");
            var length = ReferenceReadout.Metres(Math.Round(Draft.Route.Length, 1));
            var found =
                $"The game found {count} between Start and End ({String.Join(", ", segments)}). The circuit route is {length} long.";
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(found));
        }
        ScenePatcherUi.Section(builder, "Detection spans", false);
        ScenePatcherUi.PlainLabel(builder, CircuitParts);
        (ShownPreview? Preview, string Markup)? read = null;
        ui.LiveLabel(builder, () =>
        {
            if (read is not { } known || !ReferenceEquals(known.Preview, shown))
                read = known = (shown, SpansMarkup(crossing));
            return known.Markup;
        });
    }

    string SpansMarkup(SceneObservation crossing)
    {
        var ranges = shown?.Circuit.Value?.Ranges ?? (Draft.Changed ? null : Draft.Stored);
        if (ranges == null)
            return "";
        var routes = LiveRoutes();
        return String.Join(
            "\n",
            ranges.Select(
                (range, role) =>
                    ScenePatcherUi.Literal(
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
                    )
            )
        );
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
            form.AdditionId,
            value => form.AdditionId = value,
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
            var id = form.AdditionId.Trim();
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
        var circuit = form.Circuit;
        void Choose(bool discard, Action dismiss)
        {
            discardOpen = false;
            dismiss();
            if (discard && ReferenceEquals(owner, selected()?.Handle) && editorOpen && circuit == form.Circuit)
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
        var circuit = form.Circuit;
        var current = ReadCoverage(crossing, out var reason);
        var last = CrossingCoverage.LastDetecting(current, circuit);
        string? ApplyBlock() =>
            block
            ?? reason
            ?? (
                CurrentPreview is { } preview
                    ? preview.Block
                    : "Checking the circuit after your last change. Apply becomes available automatically if there are no errors."
            );
        var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () =>
            {
                if (ApplyBlock() != null || CurrentPreview is not { } preview)
                    return;
                void Run() => Apply(crossing, preview.Circuit);
                if (preview.Circuit.Value == null)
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
            return new[] { apply, close };
        if (existing.IsAddition)
            return new[]
            {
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
                    () => form.Choose(CircuitIntent.Clear)
                ),
                close,
            };
        return new[]
        {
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
                () =>
                    ConfirmDiscard(() =>
                    {
                        ReadForm(existing, current?[existing]);
                        form.Choose(CircuitIntent.Detach);
                    })
            ),
            ScenePatcherUi.Slot(
                CircuitDraft.ClearCircuit,
                "Preview this circuit's coverage without this mod's setting. Click Apply to remove the setting and restore that coverage.",
                block ?? reason,
                () => ConfirmDiscard(() => ShowCleared(editor, crossing, existing, current?[existing]))
            ),
            close,
        };
    }

    void ShowCleared(MapEditorAttachment editor, SceneObservation crossing, CircuitKey circuit, CircuitCoverage? value)
    {
        form.Choose(CircuitIntent.Clear);
        var preview = editor.Session.PreviewCircuit(crossing.Identity, form, track.Routes, Surroundings);
        if (preview.Coverage is not { Error: null } cleared)
            return;
        ReadForm(
            circuit,
            cleared.Unchanged ? ToEdit(crossing, circuit, value)
                : cleared.Ranges is { Count: 3 } ranges ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2])
                : null
        );
        form.Choose(CircuitIntent.Clear);
    }

    ShownPreview Preview(MapEditorAttachment editor, SceneObservation crossing)
    {
        var preview = editor.Session.PreviewCircuit(crossing.Identity, form, track.Routes, Surroundings);
        if (preview is not { Fault: null, Coverage: { } coverage })
            return Refused(preview.Fault?.Text, preview.Fault?.Tone ?? StatusTone.Bad);
        try
        {
            return Drawn(crossing, preview, coverage);
        }
        catch (Exception e)
        {
            return Refused(PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad);
        }

        ShownPreview Refused(string? text, StatusTone tone) =>
            new(preview, null, Array.Empty<CircuitWarning>(), (EditReasons.Sentence(text), tone), drawn: false);
    }

    ShownPreview Drawn(SceneObservation crossing, CircuitPreview preview, CoveragePreview coverage)
    {
        var (circuit, value) = (preview.Circuit, preview.Value);
        var routes =
            value?.Kind == CircuitKind.Detached
                ? ReadRoutes(crossing.Handle, circuit, WorldSelectionOverlay.WorldMark.CandidateSelected)
            : coverage.Ranges != null ? CoverageRoutes.Preview(coverage.Ranges)
            : null;
        var current = circuit.IsAddition ? null : ReadCoverage(crossing, out _);
        var warnings = value?.Ranges is { } ranges
            ? Warnings(coverage.Ranges ?? ranges)
            : Array.Empty<CircuitWarning>();
        var status = CircuitDraft.PreviewMessage(
            circuit.IsAddition ? "Detection addition " + circuit.Id
                : value?.Kind == CircuitKind.Detached && current?[circuit] == null ? "the selected circuit"
                : CoverageName(crossing, circuit, current),
            coverage.Unchanged,
            circuit.IsAddition ? circuit.Id : null,
            value?.Kind,
            routes != null,
            retainsOtherCircuits: coverage.Lines.Count > 1,
            warnings: warnings.Count,
            lostTrack: LostTrackNote(crossing, circuit)
        );
        return new ShownPreview(preview, routes, warnings, status, drawn: true);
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
        if (Draft.Route is not { } route)
            return new[] { CircuitWarnings.CheckFailed(Draft.RouteProblem?.Text ?? CircuitRoute.Incomplete) };
        try
        {
            return Surfaces(route, selected()?.Handle as GameObject).Warnings(ranges);
        }
        catch (Exception e)
        {
            var reason = PatcherLog.Reason(e, useBaseException: true);
            PatcherLog.Debug("Couldn't check for circuit warnings: " + reason);
            return new[] { CircuitWarnings.CheckFailed(reason) };
        }
    }

    void Apply(SceneObservation crossing, CircuitPreview preview)
    {
        var owner = crossing.Handle;
        var key = preview.Circuit;
        var name = key.IsAddition
            ? "Detection addition " + key.Id
            : CoverageName(crossing, key, ReadCoverage(crossing, out _));
        var deleting = key.IsAddition && preview.Value == null;
        session.Edit(
            CoveragePlace,
            key.IsAddition ? RecoveryGuidance.DetectionAddition : "Crossing coverage",
            (edit, inspection) => edit.ApplyCircuit(preview, form, Surroundings, inspection),
            completed: applied =>
            {
                if (!ReferenceEquals(owner, selected()?.Handle))
                    return;
                if (!applied)
                {
                    ui.LivePresentation.RequestRefresh();
                    return;
                }
                StateOf(crossing).Circuit = deleting ? null : key;
                ReturnToSummary();
                if (!deleting)
                    ShowAppliedRoutes(owner, key);
                var message =
                    preview.Value?.Kind == CircuitKind.Detached ? "Stopped detection on " + name + "."
                    : deleting ? "Deleted detection addition " + key.Id + "."
                    : preview.Value == null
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
