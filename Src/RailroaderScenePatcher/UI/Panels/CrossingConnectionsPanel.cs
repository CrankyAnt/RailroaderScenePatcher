// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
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
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    // What a world click in the circuit editor is for: one end of the circuit route, or the place of the island span.
    internal enum CoveragePick { Start, End, Island }

    // The Connections tab of a crossing: the coverage summary, or the circuit editor with its world picks, its route
    // drawing, and its Preview and Apply.
    internal sealed class CrossingConnectionsPanel {
        sealed class PreparedCoverage {
            internal string Circuit, Addition, Stamp;
            internal CircuitCoverage Value;
            internal CoveragePreview Preview;
            internal CoverageRoutes Routes;
            internal IReadOnlyList<string> Warnings = Array.Empty<string>();
            string draft;
            internal void CaptureDraft(string stamp) => draft = stamp;
            internal bool Matches(string stamp) => draft == stamp && (Routes == null || Routes.Current);
            internal bool Changes => Preview.Error == null && !Preview.Unchanged;
        }

        static readonly string[] SuccessfulStarts =
            { "Apply ", "Preview ready.", "Detach preview ready.", "Clear circuit preview ready.", "Delete preview ready." };

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly CrossingCoverageSummary summary;
        readonly CircuitDraft draft = new CircuitDraft();

        string coverageCircuit, coverageAddition, newAddition = "";
        bool discardOpen, editorDetached;
        object editorOwner;
        ConfirmedSelection coveragePick;
        PreparedCoverage preparedCoverage;
        CoverageRoutes draftRoutes;
        string draftRoutesStamp;
        IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> endMarks;
        int endMarksRevision = -1;

        internal CrossingConnectionsPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
            summary = new CrossingCoverageSummary(host, ui, OpenEditor);
        }

        internal string SelectedCircuit => summary.SelectedCircuit;
        internal string ActiveCircuit => coverageCircuit;
        internal CoveragePick? Choosing { get; set; }
        internal string PreviewSnapshot =>
            draft.Revision + (preparedCoverage == null ? ""
                : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error);

        bool DraftDirty => coverageCircuit != null && (!String.IsNullOrEmpty(newAddition) || draft.Changed);
        bool PickWaiting => Choosing.HasValue && host.Input.Selection?.Pending != null;
        PreparedCoverage PreparedForDraft =>
            preparedCoverage?.Circuit == coverageCircuit && preparedCoverage.Matches(draft.Stamp) ? preparedCoverage : null;
        bool DetachPrepared => preparedCoverage?.Value?.Kind == CircuitKind.Detached && PreparedForDraft != null
            && preparedCoverage.Changes && preparedCoverage.Stamp == host.Editor.ChangeStamp();

        internal void ClearCircuitSelection() => coverageCircuit = coverageAddition = null;

        internal void ResetPreview() {
            Choosing = null;
            ClearPreview();
        }

        void ClearPreview() {
            preparedCoverage = null;
            summary.AppliedRoutes = null;
        }

        internal static bool SuccessfulReport(string message) =>
            SuccessfulStarts.Any(start => message.StartsWith(start, StringComparison.Ordinal));

        internal CoverageRoutes ShownRoutes() {
            if (host.Inspector.ActiveTab != ScenePatcherUi.ConnectionsTab || host.FilePanel.Locked || host.Guided.Enabled
                || host.Scan.Inventory?.IsStale == true) return null;
            // The compact window is where the modder picks in the world, so the picked route shows there too.
            var full = !host.Window.Presentation.Rail.Compact;
            if (full && preparedCoverage?.Matches(draft.Stamp) == true && preparedCoverage.Routes != null) {
                if (coverageCircuit != null) preparedCoverage.Routes.EndMarks = EndMarks();
                return preparedCoverage.Routes;
            }
            if (coverageCircuit != null) return DraftRoutes();
            return full && summary.AppliedRoutes?.Current == true ? summary.AppliedRoutes : null;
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

        // The name the editor's circuit has in both windows: the circuit's name, or the detection addition with its ID.
        internal string ActiveCircuitName() {
            if (coverageCircuit == null) return null;
            if (coverageAddition == "") return "Add detection";
            if (coverageAddition != null) return $"Detection addition {coverageAddition}";
            return summary.Name(coverageCircuit, summary.Read(out _));
        }

        internal void Draw(UIPanelBuilder builder) {
            var current = summary.Read(out var reason);
            if (coverageCircuit != null) DrawCircuitEditor(builder, current);
            else summary.Draw(builder, current, reason);
        }

        void OpenEditor(string key, CircuitCoverage value) {
            ClearPick();
            editorOwner = host.Inspected.Row.Handle;
            coverageCircuit = key ?? "";
            coverageAddition = key == null ? "" : DetectionAddition.Id(key);
            newAddition = "";
            ClearPreview();
            ReadForm(value);
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            ui.Presentation.ResetTabScroll();
        }

        internal void CloseForm() {
            ClearPick();
            if (PickWaiting) host.Input.Selection.Cancel();
            coverageCircuit = coverageAddition = null;
            editorOwner = null;
            ClearPreview();
            draftRoutes = null;
            draftRoutesStamp = null;
            newAddition = "";
            Choosing = null;
            draft.Open(null, null);
        }

        void ClearPick() {
            if (coveragePick != null && ReferenceEquals(coveragePick, host.Input.Selection?.Confirmed)) host.Input.Selection.Consume();
            coveragePick = null;
        }

        internal void CheckEditorContext() {
            if (coverageCircuit == null || discardOpen) return;
            if (!ReferenceEquals(editorOwner, host.Inspected.Row?.Handle)) {
                CloseForm();
                return;
            }
            if (host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab || host.Guided.Enabled || host.FilePanel.Locked) return;
            var next = host.Inspector.ActiveTab;
            host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab;
            ConfirmDiscard(() => {
                ReturnToSummary();
                host.Inspector.ActiveTab = next;
            });
        }

        internal void LeaveCircuitEditor(Action next) => ConfirmDiscard(() => {
            if (coverageCircuit != null) {
                if (PickWaiting) host.Choice.Cancel();
                CloseForm();
                ui.Presentation.ResetTabScroll();
            }
            next();
        });

        void BeginPick(CoveragePick pick) {
            if (host.Input.Selection == null || host.Input.Selection.Pending != null) return;
            ClearPick();
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            host.Choice.Begin(SelectionKind.TrackSegment, host.Inspected.Row, pick);
            ui.Presentation.RequestRefresh();
        }

        // One end of the circuit route is confirmed: the other end stays, and the route between them is searched again.
        void PickEnd(bool start, TrackLocation at) {
            var owner = host.Inspected.Row?.Handle as GameObject;
            IslandSpan Propose(CircuitRoute route) => CircuitRouteWorld.Propose(route, owner, host.World.TrackPoses);
            try {
                draft.Pick(start, at, CrossingDetectionTrack.Routes(), Propose);
            } catch (Exception e) {
                host.Feedback.Refuse(FeedbackPlace.Coverage, "Circuit route", PatcherLog.Reason(e, useBaseException: true));
                return;
            }
            // The Circuit route section already shows a route fault in red, so the status line stays clear.
            if (draft.RouteFault != null) host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            else host.Feedback.Report(FeedbackPlace.Coverage, NextStep());
        }

        internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection picked) {
            if (!(Choosing is CoveragePick pick)) return;
            Choosing = null;
            if (coverageCircuit == null || host.Inspected.Row == null) return;
            if (picked?.Source?.Equals(SelectionIdentity.SceneObject(host.Inspected.Row.Identity)) != true) return;
            coveragePick = picked;
            preparedCoverage = null;
            var at = ClickedLocation(candidate, picked);
            if (at == null) return;
            if (pick != CoveragePick.Island) PickEnd(pick == CoveragePick.Start, at);
            else if (draft.Place(at) is string problem) host.Feedback.Report(FeedbackPlace.Coverage, problem);
        }

        TrackLocation ClickedLocation(SpatialCandidate candidate, ConfirmedSelection picked) {
            const string action = "Track location from the click";
            var segment = picked.Identity.Identifier;
            if (host.World.TrackPoses == null) {
                host.Feedback.Refuse(FeedbackPlace.Coverage, action,
                    "the track graph is unavailable in this game build, so the patcher can't locate the click on the track");
                return null;
            }
            try {
                var point = host.Input.Selection.ClickedPoint(candidate);
                if (point == null)
                    throw new InvalidOperationException("the patcher couldn't find the clicked point on the segment's curve");
                var at = host.World.TrackPoses.Nearest(segment, SceneCoordinates.ToScene(point.Value));
                if (at == null || at.Segment != segment)
                    throw new InvalidOperationException($"the patcher couldn't measure the distance along segment {segment}");
                return at;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                host.Feedback.Refuse(FeedbackPlace.Coverage, action, $"{reason}. Click the track again.");
                return null;
            }
        }

        internal void ReadOpenAfterReplay() {
            if (coverageCircuit == null || coverageAddition == "" || host.Editor.Attachment == null) return;
            if (host.Inspected.Row?.Identity.Structure != CrossingCoverageScene.Structure) return;
            preparedCoverage = null;
            if (DraftDirty) return;
            try {
                var coverage = host.Editor.Attachment.Session.Coverages.Current(host.Inspected.Row.Identity);
                var circuit = coverage.Circuits.FirstOrDefault(c => c.Key == coverageCircuit);
                if (circuit.Key != null) ReadForm(circuit.Value);
            } catch (Exception) { }
        }

        void ReadForm(CircuitCoverage value) {
            draft.Open(value, CrossingCoverageSummary.LiveRoutes());
            draftRoutes = null;
            draftRoutesStamp = null;
            editorDetached = value?.Kind == CircuitKind.Detached;
        }

        string CoveragePickBlock => host.Blocks.ChoiceBlock ?? host.Blocks.EditBlock()
            ?? (host.Input.Selection == null ? "World selection is unavailable." : null);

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
            if (Choosing is CoveragePick pick && host.Input.Selection?.Pending != null) {
                return pick switch {
                    CoveragePick.Start => "Click the track where the circuit starts, then click Confirm.",
                    CoveragePick.End => "Click the track where the circuit ends, then click Confirm.",
                    _ => "Click the circuit route where the road crosses it, then click Confirm.",
                };
            }
            if (draft.RouteFault != null) return draft.RouteFault.Text;
            if (draft.Start == null) return $"Step 1 of 3: {CircuitDraft.PickStart}";
            if (draft.End == null) return $"Step 2 of 3: {CircuitDraft.PickEnd}";
            if (draft.Route == null) return draft.RouteProblem;
            if (draft.Island == null) return CircuitDraft.PlaceIsland;
            if (draft.Changed) return "Step 3 of 3: Check the island span, then click Preview.";
            return "This circuit keeps its spans until you pick a new start or end, or move or resize the island span.";
        }

        static string EndLine(string caption, string mark, TrackLocation at) {
            if (at == null) return $"{caption}: not picked yet";
            return $"{caption} ({mark} bar on the track): {ReferenceReadout.Location(at, ReferenceStatus.Observed)}";
        }

        static string IslandNote(IslandBasis basis) => basis switch {
            IslandBasis.Pad => "Proposed at the crossing pad on the circuit route.",
            IslandBasis.Road => "Proposed where the road crosses the circuit route.",
            IslandBasis.Click => "Placed where you clicked.",
            _ => "Current island span.",
        };

        void DrawCircuitEditor(UIPanelBuilder builder, CrossingCoverage current) {
            var creating = coverageAddition == "";
            var title = coverageAddition switch { "" => "Add detection", null => "Edit circuit", _ => "Edit detection addition" };
            ui.Section(builder, title, false);
            if (DetachPrepared && current?[coverageCircuit] is CircuitCoverage circuit) {
                summary.DrawCircuit(builder, coverageCircuit, summary.Name(coverageCircuit, current), circuit, detachPrepared: true);
                return;
            }
            if (!creating) ui.PlainLabel(builder, summary.Name(coverageCircuit, current));
            if (editorDetached)
                ui.PlainLabel(builder, "These are the map's own spans. Click Preview, then Apply to use them as selected tracks. "
                    + "Click Clear circuit to restore the coverage without this mod's setting.");
            var block = host.Blocks.EditBlock();
            if (creating) DrawNewDetectionId(builder, current, host.Blocks.ChoiceBlock ?? block);

            ui.Section(builder, "Circuit route");
            var step = NextStep();
            if (draft.RouteFault != null && step == draft.RouteFault.Text)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ScenePatcherUi.Literal(step)));
            else ui.PlainLabel(builder, step);
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("Start", "white", draft.Start)));
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(EndLine("End", "pink", draft.End)));
            if (draft.Route != null) {
                var segments = draft.Route.Segments;
                var count = segments.Count == 1 ? "1 track segment" : $"{segments.Count} track segments";
                var length = ReferenceReadout.Metres(Math.Round(draft.Route.Length, 1));
                var found = $"The game's route search finds {count} between them ({String.Join(", ", segments)}), {length} of track.";
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(found));
            }
            ui.ActionRow(builder, PickActs(), null);

            if (draft.Route != null && draft.Island != null) {
                ui.ValueRow(builder, "Island span", "m", CircuitDraft.IslandLabels, draft.IslandFields, 0, block,
                    "Measure Center from the start of the circuit route, in meters. Length is the amount of track the island span "
                        + "covers. Each approach span starts at one end of the island span.", _ => true);
                ui.PlainLabel(builder, IslandNote(draft.Island.Basis));
            }

            ui.Section(builder, "Detection spans");
            // What each detection span does, from GradeCrossingController.UpdateCircuit.
            ui.PlainLabel(builder, "The approach spans start the lights and the bell, and then lower the gates, when a train on them "
                + "is about to reach the crossing. The island span keeps the gates down while any car is on it, moving or standing. "
                + "Approach A and approach B are interchangeable.");
            var prepared = PreparedForDraft;
            var ranges = prepared?.Value?.Ranges ?? (!draft.Changed ? draft.Stored : null);
            var routes = ranges == null ? null : CrossingCoverageSummary.LiveRoutes();
            if (ranges == null) ui.PlainLabel(builder, "Click Preview to see the approach spans and the island span.");
            else {
                for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
                    var range = ranges[role];
                    var line = $"{CrossingCoverageSummary.RoleWithLength(role, range, routes)}: {summary.RangeText(range)}";
                    ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
                }
            }
            if (prepared == null || !prepared.Changes) return;
            foreach (var warning in prepared.Warnings) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, $"Warning: {warning}"));
        }

        void DrawNewDetectionId(UIPanelBuilder builder, CrossingCoverage current, string block) {
            ui.IdRow(builder, "Detection addition ID", newAddition, EnterAddition, block,
                "Use an ID that is unique in this mod's scene patch file.", "Generate detection addition ID",
                "Fill the field with an unused detection addition ID. You can edit the ID.",
                () => host.Editor.Attachment.Session.Coverages.NewDetectionId(), expand: true);
            string Existing() => summary.OwnDetectionKey(current, (newAddition ?? "").Trim());
            string OpenBlock() => block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
            var open = ScenePatcherUi.Slot("Open existing addition", "Open the editor for this detection addition.", null, () => {
                var key = Existing();
                if (block != null || key == null) return;
                ConfirmDiscard(() => {
                    summary.Select(key);
                    OpenEditor(key, current[key]);
                    host.Feedback.Report(FeedbackPlace.Coverage, $"Opened detection addition {DetectionAddition.Id(key)}.");
                });
            });
            ui.ActionRow(builder, new[] { ScenePatcherUi.Typed(open, OpenBlock) }, null);
        }

        void EnterAddition(string value) {
            newAddition = value;
            preparedCoverage = null;
            host.Feedback.ClearPlace(FeedbackPlace.Coverage);
            ui.FieldsChanged();
            ui.Presentation.RequestRefresh();
        }

        internal void ConfirmDiscard(Action action, bool apply = false) {
            if (!DraftDirty) {
                action();
                return;
            }
            if (discardOpen) return;
            discardOpen = true;
            var owner = host.Inspected.Row?.Handle;
            var circuit = coverageCircuit;
            void Choose(bool discard, Action dismiss) {
                discardOpen = false;
                dismiss();
                if (discard && ReferenceEquals(owner, host.Inspected.Row?.Handle) && circuit == coverageCircuit) action();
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
            var identity = host.Inspected.Row.Identity;
            var session = host.Editor.Attachment.Session;
            var creating = coverageAddition == "";
            var current = summary.Read(out var reason);
            var last = CrossingCoverage.LastCovered(current, circuit);
            var blocked = block ?? reason;
            void PrepareCircuit(CircuitCoverage value, string addition) => Prepare(session, identity, circuit, value, addition);

            var detachReady = "The detach preview is ready. Click Close editor to return without applying it.";
            var preview = ScenePatcherUi.Slot("Preview",
                "Check the circuit route and see the spans that Apply would write. Preview changes nothing.",
                blocked ?? (DetachPrepared ? detachReady : null), () => {
                    var id = creating ? (newAddition ?? "").Trim() : coverageAddition;
                    if (id == "") RefuseDraft("Preview needs a detection addition ID.");
                    else if (creating && summary.OwnDetectionKey(current, id) != null)
                        RefuseDraft("This detection addition already exists. Click Open existing addition.");
                    else if (DraftValue(id != null, out var problem) is CircuitCoverage value) PrepareCircuit(value, id);
                    else RefuseDraft(problem);
                });
            string ApplyBlock() => block ?? CommandBand.CoverageApplyBlock(
                preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null && preparedCoverage.Matches(draft.Stamp),
                preparedCoverage?.Preview.Unchanged == true);
            var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the previewed coverage.", null, () => {
                var prepared = preparedCoverage;
                if (ApplyBlock() != null) return;
                if (prepared.Value == null) ConfirmDiscard(() => Apply(identity, prepared), apply: true);
                else Apply(identity, prepared);
            }), ApplyBlock);
            var close = ScenePatcherUi.Slot(CommandBand.CloseCircuitEditor, "Return to the crossing summary.", host.Blocks.ChoiceBlock,
                () => ConfirmDiscard(() => {
                    host.Feedback.ClearPlace(FeedbackPlace.Coverage);
                    ReturnToSummary();
                }));
            if (creating) return new[] { preview, apply, close };
            if (coverageAddition != null) {
                string DeleteBlock() {
                    if (current?[circuit] == null) return "This addition isn't in the scene patch file yet.";
                    return last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null;
                }
                var delete = ScenePatcherUi.Slot("Delete", "Preview the removal. Click Apply to delete this detection addition.",
                    blocked ?? DeleteBlock(), () => PrepareCircuit(null, coverageAddition));
                return new[] { preview, apply, delete, close };
            }
            string DetachBlock() {
                if (last) return "This is the last covered circuit. Detaching it would leave the crossing without detection.";
                return DetachPrepared ? "The detach preview is ready." : null;
            }
            var detach = ScenePatcherUi.Slot("Detach",
                "Preview detaching this circuit. Click Apply to stop detection and keep its map spans.",
                blocked ?? DetachBlock(), () => PrepareCircuit(CircuitCoverage.Detached, null));
            var clear = ScenePatcherUi.Slot(CommandBand.ClearCircuit,
                "Preview removing this mod's setting for this circuit. Click Apply to restore the coverage without that setting.",
                blocked, () => PrepareCircuit(null, null));
            return new[] { preview, apply, detach, clear, close };
        }

        CircuitCoverage DraftValue(bool addition, out string problem) {
            try {
                return draft.Value(addition, CrossingDetectionTrack.Routes(), out problem);
            } catch (Exception e) {
                problem = PatcherLog.Reason(e, useBaseException: true);
                return null;
            }
        }

        void Prepare(PatchEditingSession session, TargetIdentity identity, string circuit, CircuitCoverage value, string addition) {
            ClearPreview();
            var current = addition == null ? summary.Read(out _) : null;
            var name = addition == null ? summary.Name(circuit, current) : $"Detection addition {addition}";
            if (value?.Kind == CircuitKind.Detached && current?[circuit] == null) name = "the selected circuit";
            var stamp = draft.Stamp;
            var draftId = newAddition;
            host.Edits.Queue(FeedbackPlace.Coverage, "Coverage preview", pin => {
                if (coverageCircuit != circuit || newAddition != draftId || stamp != draft.Stamp) return;
                CoveragePreview preview;
                CoverageRoutes routes = null;
                try {
                    preview = addition == null
                        ? session.Coverages.PreviewCoverage(identity, circuit, value, pin(host.Inspected.Row))
                        : session.Coverages.PreviewAddition(identity, addition, value, pin(host.Inspected.Row));
                    if (preview.Ranges != null) routes = CoverageRoutes.Preview(preview.Ranges);
                } catch (Exception e) {
                    host.Feedback.Refuse(FeedbackPlace.Coverage, "Coverage preview", PatcherLog.Reason(e, useBaseException: true));
                    host.Window.Presentation?.RequestRefresh();
                    return;
                }
                // Detach and Clear circuit: the route, the island span fields and the drawing show the circuit as Apply leaves it.
                if (value?.Kind == CircuitKind.Detached && preview.Error == null && !preview.Unchanged) {
                    ClearPick();
                    ReadForm(current?[circuit]);
                    var scene = host.World.CrossingCoverageScene;
                    routes = CoverageRoutes.Read(scene, host.Inspected.Row.Handle, circuit, CommandBand.WorldMark.CandidateSelected);
                }
                if (value == null && addition == null && preview.Error == null) {
                    ClearPick();
                    var ranges = preview.Ranges;
                    var tracks = ranges != null && ranges.Count == 3 ? CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]) : null;
                    ReadForm(preview.Unchanged ? current?[circuit] : tracks);
                }
                var warnings = preview.Error != null || value?.Ranges == null
                    ? Array.Empty<string>() : Warnings(preview.Ranges ?? value.Ranges);
                preparedCoverage = new PreparedCoverage {
                    Circuit = circuit, Addition = addition, Value = value, Preview = preview, Routes = routes, Warnings = warnings,
                    Stamp = host.Editor.ChangeStamp(),
                };
                preparedCoverage.CaptureDraft(draft.Stamp);
                if (preview.Error != null) host.Feedback.Refuse(FeedbackPlace.Coverage, "Coverage preview", preview.Error);
                else host.Feedback.Report(FeedbackPlace.Coverage, CommandBand.DetectionPreviewMessage(name, preview.Unchanged, addition,
                    value?.Kind, routes != null, retainsOtherCircuits: preview.Lines.Count > 1,
                    warnings: preview.Unchanged ? 0 : warnings.Count));
                host.Window.Presentation?.RequestRefresh();
            });
        }

        // Warnings never block Apply, so a failure to read the pads, roads or controller only leaves them out.
        IReadOnlyList<string> Warnings(IReadOnlyList<SpanRange> ranges) {
            try {
                return CircuitRouteWorld.Warnings(draft.Route, ranges, host.Inspected.Row?.Handle as GameObject, host.World.TrackPoses);
            } catch (Exception e) {
                PatcherLog.Debug($"Couldn't check for circuit warnings during Preview: {PatcherLog.Reason(e, useBaseException: true)}");
                return Array.Empty<string>();
            }
        }

        void RefuseDraft(string reason) {
            ClearPreview();
            host.Feedback.Report(FeedbackPlace.Coverage, reason);
            ui.Presentation.RequestRefresh();
        }

        void Apply(TargetIdentity identity, PreparedCoverage prepared) {
            var owner = host.Inspected.Row.Handle;
            var session = host.Editor.Attachment.Session;
            var draftId = newAddition;
            var addition = prepared.Addition;
            var key = addition == null ? prepared.Circuit : DetectionAddition.Key(session.ScenePatchFileKey, addition);
            var name = addition == null ? summary.Name(key, summary.Read(out _)) : $"Detection addition {addition}";
            var deleting = addition != null && prepared.Value == null;
            var action = addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage";
            host.Edits.Edit(FeedbackPlace.Coverage, action, (edit, inspection) => {
                var outdated = coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(draft.Stamp)
                    || prepared.Stamp != host.Editor.ChangeStamp();
                if (outdated)
                    throw new EditRefusal("The track, the circuit route or the island span changed. Click Preview again before you apply.");
                if (addition == null) return edit.Coverages.Cover(identity, prepared.Circuit, prepared.Value, inspection);
                if (deleting) return edit.Coverages.DeleteDetection(identity, addition, inspection);
                return edit.Coverages.AddDetection(identity, addition, prepared.Value, inspection);
            }, true, completed: applied => {
                if (!ReferenceEquals(owner, host.Inspected.Row?.Handle)) return;
                if (!applied) {
                    preparedCoverage = null;
                    ui.Presentation.RequestRefresh();
                    return;
                }
                summary.Select(deleting ? null : key);
                ReturnToSummary();
                if (!deleting) summary.ShowAppliedRoutes(owner, key);
                string message;
                if (prepared.Value?.Kind == CircuitKind.Detached) message = $"Apply stopped detection on {name}.";
                else if (deleting) message = $"Apply deleted detection addition {addition}.";
                else if (prepared.Value == null)
                    message = $"Apply removed this mod's coverage setting for {name} and restored coverage from the map or other mods.";
                else message = $"Apply updated detection for {name}.";
                host.Feedback.Report(FeedbackPlace.Coverage, message);
            });
        }
    }
}
