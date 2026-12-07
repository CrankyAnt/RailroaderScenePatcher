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
            string[] draft;
            internal void CaptureDraft(string[] fields) => draft = (string[])fields.Clone();
            internal bool Matches(string[] fields) => draft.SequenceEqual(fields) && (Routes == null || Routes.Current);
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly ConditionalWeakTable<object, CrossingConnectionsState> states = new ConditionalWeakTable<object, CrossingConnectionsState>();
        readonly CoverageFormFields coverageForm = new CoverageFormFields();

        string coverageCircuit, coverageAddition, newAddition = "";
        int? choosingRole;
        bool choosingTo, discardOpen, editorDetached;
        string[] originalFields;
        object editorOwner;
        ConfirmedSelection coveragePick;
        PreparedCoverage preparedCoverage;
        CoverageRoutes appliedRoutes;

        internal CrossingConnectionsPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        CrossingConnectionsState State => host.Selected == null ? null : states.GetValue(host.Selected.Handle, _ => new CrossingConnectionsState());
        internal string SelectedCircuit => State?.Circuit;
        internal string ActiveCircuit => coverageCircuit;
        internal string ActiveAddition => coverageAddition;
        internal string[] FormValues => coverageForm.Values;
        internal int? ChoosingRole { get => choosingRole; set => choosingRole = value; }
        internal bool ChoosingTo { get => choosingTo; set => choosingTo = value; }
        internal string PreviewSnapshot => preparedCoverage == null ? "" : String.Join("\n", preparedCoverage.Preview.Lines) + preparedCoverage.Preview.Error;

        bool DraftDirty => coverageCircuit != null && originalFields != null &&
            ((!String.IsNullOrEmpty(newAddition)) || !originalFields.SequenceEqual(FormValues));
        bool DetachPrepared => preparedCoverage?.Circuit == coverageCircuit && preparedCoverage?.Value?.Kind == CircuitKind.Detached &&
            preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged && preparedCoverage.Matches(FormValues) &&
            preparedCoverage.Stamp == host.ChangeStamp();

        internal void ClearCircuitSelection() { coverageCircuit = coverageAddition = null; }
        internal void ResetPreview() { choosingRole = null; preparedCoverage = null; appliedRoutes = null; }

        internal void ShowAppliedRoutes(object target, string circuit) =>
            appliedRoutes = CoverageRoutes.Read(host.CrossingCoverageScene, target, circuit, CommandBand.WorldMark.Relation);

        internal CoverageRoutes ShownRoutes() {
            if (host.Inspector.ActiveTab != ScenePatcherUi.ConnectionsTab || host.Presentation.Compact || host.FilePanel.Locked || host.Guided.Enabled || host.Inventory?.IsStale == true) return null;
            if (preparedCoverage?.Matches(FormValues) == true) return preparedCoverage.Routes;
            return appliedRoutes?.Current == true ? appliedRoutes : null;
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
            var tip = detachPrepared ? "This circuit will be detached after you click Apply."
                : detached ? "This circuit is detached. Its map spans are listed in Details." : "Show where this circuit detects trains.";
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
            var expanded = state.Details.Contains(key);
            ui.DisclosureSection(builder, status + " · Details", expanded, () => {
                if (expanded) state.Details.Remove(key); else state.Details.Add(key);
            }, divider: false);
            if (expanded) DrawCircuitDetails(builder, key, value);
        }

        void DrawCircuitDetails(UIPanelBuilder builder, string key, CircuitCoverage value) {
            var spans = CoverageSpans(key);
            var selectedSpans = value.Kind == CircuitKind.Added || value.Kind == CircuitKind.Tracks ? CoverageSpans(key, map: false) : null;
            var ranges = value.CurrentRanges ?? value.SpanRanges;
            for (var i = 0; i < CircuitCoverage.Roles.Length; i++) {
                var span = spans.ElementAtOrDefault(i);
                var current = selectedSpans == null ? default : selectedSpans.ElementAtOrDefault(i);
                var role = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]);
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
                    "Change where the selected circuit detects trains. The editor opens both approaches and the island.", editBlock,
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
            coverageCircuit = coverageAddition = null;
            editorOwner = null; originalFields = null;
            preparedCoverage = null; appliedRoutes = null;
            newAddition = "";
            coverageForm.Clear();
        }

        void ClearPick() {
            if (coveragePick != null && ReferenceEquals(coveragePick, host.Selection?.Confirmed)) host.Selection.Consume();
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
                if (choosingRole.HasValue && host.Selection?.Pending != null) host.CancelSelection();
                CloseForm();
                ui.Presentation.ResetTabScroll();
            }
            next();
        });

        internal void HandleConfirmedPick(SpatialCandidate candidate, ConfirmedSelection picked) {
            if (!(choosingRole is int role)) return;
            if (coverageCircuit != null && host.Selected != null && picked?.Source?.Equals(SelectionIdentity.SceneObject(host.Selected.Identity)) == true) {
                PickEnd(candidate, picked, role, choosingTo);
                coveragePick = picked;
                preparedCoverage = null;
            }
            choosingRole = null;
        }

        void PickEnd(SpatialCandidate candidate, ConfirmedSelection picked, int role, bool to) {
            const string action = "Track location from the click";
            var segment = picked.Identity.Identifier;
            if (host.TrackPoses == null) { coverageForm.PickSegment(role, to, segment); host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, action, "the track graph is unavailable in this game build, so the click cannot give a distance. " + WindowGuidance.EnterByHand); return; }
            try {
                var point = host.Selection.ClickedPoint(candidate);
                if (point == null) throw new InvalidOperationException("the click on the track could not be found on the segment's curve");
                var at = host.TrackPoses.Nearest(segment, SceneCoordinates.ToScene(point.Value));
                if (at == null || at.Segment != segment) throw new InvalidOperationException("the click gave no distance on segment " + segment);
                coverageForm.Pick(role, to, at);
            } catch (Exception e) {
                coverageForm.PickSegment(role, to, segment);
                host.RefuseClickLocation(PatcherBehaviour.CoveragePlace, action, e);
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
            coverageForm.Read(value);
            originalFields = (string[])FormValues.Clone();
            editorDetached = value?.Kind == CircuitKind.Detached;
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
                ui.PlainLabel(builder, "Showing the map endpoints. Preview and apply to use them as selected tracks. Clear circuit restores the underlying coverage.");
            var block = host.EditBlock();
            if (creating) DrawNewDetectionId(builder, current, host.Inspector.ChoiceBlock ?? block);
            ui.PlainLabel(builder, "Measure from segment end A or B.");
            const float directionWidth = 38, segmentMinWidth = 60, endWidth = 74, distanceWidth = 64, pickWidth = 82, spacing = 3;
            const float headerHeight = ScenePatcherUi.RowHeight + ScenePatcherUi.LineHeight;
            builder.HStack(row => {
                row.ConfigureLayout(spacing);
                row.Spacer(directionWidth);
                row.AddLabel(CoverageFormFields.EndLabels[0], ColumnHeading).EqualFlexibleWidth(segmentMinWidth).Height(headerHeight);
                row.AddLabel(CoverageFormFields.EndLabels[1].Replace(' ', '\n'), ColumnHeading).Width(endWidth).Height(headerHeight);
                row.AddLabel(CoverageFormFields.EndLabels[2].Replace(' ', '\n'), ColumnHeading).Width(distanceWidth).Height(headerHeight);
                row.Spacer(pickWidth);
            }).Height(headerHeight);
            for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
                ui.Section(builder, CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]), false);
                DrawEndpoint(role, false);
                DrawEndpoint(role, true);
            }

            void ColumnHeading(TMP_Text text) {
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.alignment = TextAlignmentOptions.TopLeft;
            }

            void DrawEndpoint(int role, bool to) {
                var caption = CoverageFormFields.EndCaption(to);
                var locationTip = role == 1 ? (to ? "To is the upper end of the island span." : "From is the lower end of the island span.")
                    : (to ? "To is the endpoint farther from the island." : "From is the endpoint nearer the island.");
                ui.HRow(builder, row => {
                    row.AddLabel(caption, text => text.textWrappingMode = TextWrappingModes.NoWrap).Width(directionWidth).Tooltip(caption, locationTip);
                    for (var column = 0; column < CoverageFormFields.PerEnd; column++) {
                        var index = CoverageFormFields.First(role, to) + column;
                        var label = CoverageFormFields.EndLabels[column];
                        var shown = column == 1 ? FormValues[index]?.ToUpperInvariant() : FormValues[index];
                        var tip = column == 2 ? "Measure along the segment from the selected end. Check which end each endpoint uses before changing both distances."
                            : column == 1 ? "Measure from segment end A or B." : locationTip;
                        var input = block != null ? ui.Line(row, ScenePatcherUi.Literal(shown), label, CommandBand.BlockedValueTip(block), ScenePatcherUi.RowHeight)
                            : row.AddInputField(shown, _ => { }).Tooltip(label, tip);
                        if (column == 0) input.EqualFlexibleWidth(segmentMinWidth); else input.Width(column == 1 ? endWidth : distanceWidth);
                        if (block != null) continue;
                        var field = input.GetComponent<TMP_InputField>();
                        ScenePatcherUi.FreeText(field);
                        field.onValueChanged.AddListener(value => {
                            FormValues[index] = index % CoverageFormFields.PerEnd == 1 ? value.ToLowerInvariant() : value;
                            DraftChanged();
                        });
                        if (column == 2) ScenePatcherUi.AlignNumeric(input);
                    }
                    var pick = ui.ActButton(row, host.Inspector.CoverageRoleAct(role, "Pick track", host.Inspector.CoveragePickBlock, to));
                    if (ui.FitButton(pick, "Pick track") > 0) {
                        var layout = pick.RectTransform.GetComponent<LayoutElement>();
                        layout.minWidth = layout.preferredWidth = pickWidth;
                        var label = pick.RectTransform.GetComponentInChildren<TMP_Text>(true);
                        label.textWrappingMode = TextWrappingModes.NoWrap;
                        label.fontSizeMax = label.fontSize; label.fontSizeMin = label.fontSize * .8f;
                        label.enableAutoSizing = true;
                    }
                }, spacing: spacing);
            }
        }

        void DrawNewDetectionId(UIPanelBuilder builder, CrossingCoverage current, string block) {
            ui.IdRow(builder, "Detection addition ID", newAddition, value => { newAddition = value; DraftChanged(); }, block,
                "Use an ID that is unique in this mod's scene patch file.", "Generate detection addition ID",
                "Fill the field with an unused detection addition ID. You can edit the ID.", host.Attachment.Session.NewDetectionId, expand: true);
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
            var preview = ScenePatcherUi.Slot("Preview", "Check the segments, endpoint distances and routes.", block ?? reason ??
                (DetachPrepared ? "The detach preview is ready. Click Close editor to return without applying it." : null), () => {
                var id = creating ? (newAddition ?? "").Trim() : coverageAddition;
                if (id == "") { RefuseDraft("Preview needs a detection addition ID."); return; }
                if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && DetectionAddition.Id(c.Key) == id) == true) {
                    RefuseDraft("This detection addition already exists. Click Open existing addition."); return;
                }
                var value = coverageForm.Parse(id != null, out var problem);
                if (value == null) RefuseDraft(problem);
                else Prepare(session, identity, circuit, value, id);
            });
            string ApplyBlock() => block ?? CommandBand.CoverageApplyBlock(preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null
                && preparedCoverage.Matches(FormValues), preparedCoverage?.Preview.Unchanged == true);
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
                return new[] { preview, apply, ScenePatcherUi.Slot("Delete", "Preview deleting this detection addition. Apply removes its detection.",
                    block ?? reason ?? (current?[circuit] == null ? "This addition isn't in the scene patch file yet."
                        : last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null),
                    () => Prepare(session, identity, circuit, null, coverageAddition)), close };
            return new[] { preview, apply,
                ScenePatcherUi.Slot("Detach", "Preview stopping detection on this circuit. Apply leaves its map spans in place.",
                    block ?? reason ?? (last ? "This is the last covered circuit. Detaching it would leave the crossing without detection."
                        : DetachPrepared ? "The detach preview is ready." : null),
                    () => Prepare(session, identity, circuit, CircuitCoverage.Detached, null)),
                ScenePatcherUi.Slot(CommandBand.ClearCircuit, "Preview removing this mod's setting for this circuit. Apply restores the coverage it has without this mod.", block ?? reason,
                    () => Prepare(session, identity, circuit, null, null)),
                close };
        }

        void Prepare(PatchEditingSession session, TargetIdentity identity, string circuit, CircuitCoverage value, string addition) {
            preparedCoverage = null; appliedRoutes = null;
            var current = addition == null ? ReadCoverage(out _) : null;
            var name = addition == null ? CoverageName(circuit, current) : "Detection addition " + addition;
            if (value?.Kind == CircuitKind.Detached && current?[circuit] == null) name = "the selected circuit";
            var draft = (string[])FormValues.Clone();
            var draftId = newAddition;
            host.Queue(PatcherBehaviour.CoveragePlace, "Coverage preview", pin => {
                if (coverageCircuit != circuit || newAddition != draftId || !draft.SequenceEqual(FormValues)) return;
                CoveragePreview preview;
                CoverageRoutes routes = null;
                try {
                    if (value?.Ranges != null) {
                        value = InwardSpans.Orient(value, coverageForm.Stored, CrossingDetectionTrack.Routes());
                        coverageForm.Show(value);
                    }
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
                preparedCoverage = new PreparedCoverage { Circuit = circuit, Addition = addition, Value = value, Preview = preview, Routes = routes, Stamp = host.ChangeStamp() };
                preparedCoverage.CaptureDraft(FormValues);
                if (preview.Error != null) host.Feedback.Refuse(PatcherBehaviour.CoveragePlace, "Coverage preview", preview.Error);
                else host.Feedback.Report(PatcherBehaviour.CoveragePlace, CommandBand.DetectionPreviewMessage(name, preview.Unchanged, addition, value?.Kind, routes != null, retainsOtherCircuits: preview.Lines.Count > 1));
                host.Presentation?.RequestRefresh();
            });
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
                if (coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(FormValues) || prepared.Stamp != host.ChangeStamp())
                    throw new EditRefusal("The track or your coverage values changed. Click Preview again before you apply.");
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
