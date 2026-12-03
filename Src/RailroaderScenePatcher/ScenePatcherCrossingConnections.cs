// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace RailroaderScenePatcher {
    public sealed partial class PatcherBehaviour {
        sealed class CrossingConnectionsState {
            internal string Circuit;
            internal bool EquipmentOpen;
            internal readonly HashSet<string> Details = new HashSet<string>(StringComparer.Ordinal);
        }
        readonly ConditionalWeakTable<object, CrossingConnectionsState> crossingConnections = new ConditionalWeakTable<object, CrossingConnectionsState>();
        CrossingConnectionsState ConnectionsState => selected == null ? null : crossingConnections.GetValue(selected.Handle, _ => new CrossingConnectionsState());

        string[] coverageOriginalFields;
        object coverageEditorOwner;
        ConfirmedSelection coveragePick;
        bool coverageDiscardOpen;
        bool coverageEditorDetached;
        bool CoverageDraftDirty => coverageCircuit != null && coverageOriginalFields != null &&
            ((!String.IsNullOrEmpty(newAddition)) || !coverageOriginalFields.SequenceEqual(coverageFields));
        bool DetachPrepared => preparedCoverage?.Circuit == coverageCircuit && preparedCoverage?.Value?.Kind == CircuitKind.Detached &&
            preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged && preparedCoverage.Matches(coverageFields) &&
            preparedCoverage.Stamp == ChangeStamp();

        CrossingCoverage ReadCrossingCoverage(out string reason) {
            reason = null;
            if (attachment == null) return null;
            try { return attachment.Session.Coverage(selected.Identity); }
            catch (Exception e) { reason = ReferenceReadout.WindowReason(e) ?? PatcherLog.Reason(e, useBaseException: true); return null; }
        }

        ReferenceStatus CoverageReferenceStatus(ReferenceKind kind, string id) => selected.CoverageStatus(kind, id, inventory?.IsStale == true);

        (SceneObservation Entry, string Name, string Path, string Id)[] CoverageSpans(string key, bool map = true) {
            if (crossingCoverageScene == null) return Array.Empty<(SceneObservation, string, string, string)>();
            try {
                return crossingCoverageScene.CircuitSpanReferences(selected.Handle, key, map).Select(span => {
                    var component = span.Handle as Component;
                    var entry = component == null ? null : inventory?.Entries.FirstOrDefault(e =>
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
                names[key] = ReferenceReadout.Circuit(key, CoverageReferenceStatus(ReferenceKind.Span, key), island.Name, qualifier, i + 1);
            }
            foreach (var circuit in current.Circuits.Where(c => c.Value.Kind == CircuitKind.Added))
                names[circuit.Key] = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed);
            return names;
        }

        string CoverageName(string key, CrossingCoverage current) => CoverageNames(current).TryGetValue(key, out var name)
            ? name : ReferenceReadout.Circuit(key, CoverageReferenceStatus(ReferenceKind.Span, key));

        void DrawCrossingConnections(UIPanelBuilder builder) {
            var current = ReadCrossingCoverage(out var reason);
            if (coverageCircuit != null) { DrawCircuitEditor(builder, current); return; }

            Section(builder, "At this crossing", false);
            Section(builder, "Crossing coverage", false);
            var state = ConnectionsState;
            if (reason != null) builder.AddLabel(Tint(Red, "Coverage unavailable: " + reason));
            if (current != null) {
                if (current.Circuits.Count == 0) PlainLabel(builder, "No detection yet");
                if (state.Circuit != null && current[state.Circuit] == null) state.Circuit = null;
                if (current.Circuits.Count == 1) state.Circuit = current.Circuits[0].Key;
                var names = CoverageNames(current);
                foreach (var circuit in current.Circuits.OrderBy(c => c.Value.Kind == CircuitKind.Added))
                    DrawCircuitSummary(builder, state, circuit.Key, names[circuit.Key], circuit.Value);
                if (current.Residue.Count > 0)
                    builder.AddLabel(Tint(Amber, "Owned spans left by an incomplete cleanup: " + String.Join(", ", current.Residue) + ". Click Recheck."));
            }
            DrawMapEquipment(builder, state);
            Section(builder, "Change this crossing");
            DrawCoverageLaunchers(builder, current, reason);
            DrawCrossingBell(builder);

            var bindings = selected.Bindings.Where(line => !IsReader(line) && !IsCircuitBinding(line)).ToArray();
            var references = selected.ConnectionReferences.Where(r => !r.Caption.StartsWith("Circuit ", StringComparison.Ordinal)).ToArray();
            if (bindings.Length == 0 && references.Length == 0) return;
            Section(builder, "Observed bindings");
            foreach (var reference in references) ReferenceField(builder, reference);
            foreach (var line in bindings) BindingFields(builder, line);
        }

        static bool IsCircuitBinding(string line) => line.StartsWith("Circuit ", StringComparison.Ordinal) &&
            CircuitCoverage.Roles.Any(role => line.IndexOf(" " + role + "=", StringComparison.Ordinal) >= 0);

        void DrawCircuitSummary(UIPanelBuilder builder, CrossingConnectionsState state, string key, string name, CircuitCoverage value,
            bool detachPrepared = false) {
            var detached = detachPrepared || value.Kind == CircuitKind.Detached;
            var tip = detachPrepared ? "This circuit will be detached after you click Apply."
                : detached ? "This circuit is detached. Its map spans are listed in Details." : "Show where this circuit detects trains.";
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                var button = Button(row, name, () => {
                    state.Circuit = key;
                    appliedCoverageRoutes = null;
                    if (!detached) ShowAppliedCoverageRoutes(selected.Handle, key);
                    presentation.RequestRefresh();
                }).Tooltip(name, tip);
                button.RectTransform.FlexibleWidth();
                var colors = button.RectTransform.GetComponentInChildren<UnityEngine.UI.Button>().colors;
                if (state.Circuit == key) {
                    colors.normalColor = colors.pressedColor;
                    button.RectTransform.GetComponentInChildren<UnityEngine.UI.Button>().colors = colors;
                }
            }).ChildrenKeepHeight().Height(RowHeight);
            var status = detached ? "Detached" : value.Kind == CircuitKind.Native ? "Map spans" : "Selected tracks";
            if (DetectionAddition.TryRead(key, out var owner, out _) && owner.Length != 0)
                status += " · Added by " + owner + (OwnDetection(key) ? "" : ". Read only.");
            var expanded = state.Details.Contains(key);
            DisclosureSection(builder, status + " · Details", expanded, () => {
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
                Section(builder, name == null ? role : role + " · " + name, false);
                DrawSpan(span);
                DrawSpan(current);
                if (ranges == null) continue;
                var range = ranges[i];
                PlainLabel(builder, Breakable(ReferenceReadout.Range(range.From, CoverageReferenceStatus(ReferenceKind.Segment, range.From.Segment),
                    range.To, CoverageReferenceStatus(ReferenceKind.Segment, range.To.Segment))));
            }

            void DrawSpan((SceneObservation Entry, string Name, string Path, string Id) span) {
                if (span.Id == null) return;
                var status = CoverageReferenceStatus(ReferenceKind.Span, span.Id);
                PlainLabel(builder, ReferenceReadout.Id(ReferenceKind.Span, span.Id, status));
                if (span.Entry != null) PlainLabel(builder, Breakable(ReferenceReadout.Target(span.Entry.Identity, status)));
                else if (span.Path != null) PlainLabel(builder, Breakable(ReferenceReadout.TargetPath(span.Path, "Track.TrackSpan", status)));
            }
        }

        void DrawMapEquipment(UIPanelBuilder builder, CrossingConnectionsState state) {
            var equipment = inventory?.Entries.Where(entry => (entry.Family == SceneFamilies.CrossingMast || entry.Family == SceneFamilies.CrossingBell) &&
                entry.Handle is GameObject part && ReferenceEquals(CrossingDeviceWorld.ControllerOf(part), selected.Handle)).ToArray() ?? Array.Empty<SceneObservation>();
            var title = ModObjects.IsPath(selected.Identity.Path) ? "Crossing equipment" : "Map equipment";
            DisclosureSection(builder, title + " (" + equipment.Length + ")", state.EquipmentOpen, () => state.EquipmentOpen = !state.EquipmentOpen);
            if (!state.EquipmentOpen) return;
            foreach (var entry in equipment) {
                var name = InventoryPresentationState.Name(entry);
                var lights = entry.Bindings.Any(line => line.StartsWith("Mast light ", StringComparison.Ordinal));
                var gate = entry.Bindings.Any(line => line.StartsWith("Mast gate ", StringComparison.Ordinal));
                var label = entry.Family == SceneFamilies.CrossingBell ? "Bell" : lights && gate ? "Lights and gate"
                    : lights ? "Lights" : gate ? "Gate" : null;
                Line(builder, Literal(label == null ? name : name + " · " + label), name, "Select this part in the outliner to change its placement or activity.");
            }
        }

        bool OwnDetection(string key) => DetectionAddition.TryRead(key, out var owner, out _) &&
            (owner.Length == 0 || owner == attachment?.Session.ScenePatchFileKey);

        void DrawCoverageLaunchers(UIPanelBuilder builder, CrossingCoverage current, string reason) {
            var key = current == null ? null : ConnectionsState.Circuit;
            var addition = DetectionAddition.Id(key);
            var block = ChoiceBlock ?? EditBlock() ?? reason;
            var editBlock = block ?? (key == null ? (current?.Circuits.Count > 1 ? "Select a circuit above, then click Edit circuit." : "There is no circuit to edit.")
                : addition != null && !OwnDetection(key) ? "Only the mod that added this detection can edit it." : null);
            ActionRow(builder, new[] {
                Slot(addition == null ? "Edit circuit" : "Edit detection addition",
                    "Change where the selected circuit detects trains. The editor opens both approaches and the island.", editBlock,
                    () => OpenCircuitEditor(key, current[key])),
                Slot("Add detection", current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                    : "Add detection for an extra track. To move existing detection, use Edit circuit.", block, () => OpenCircuitEditor(null, null)),
            }, null);
        }

        void OpenCircuitEditor(string key, CircuitCoverage value) {
            ClearCoveragePick();
            coverageEditorOwner = selected.Handle;
            coverageCircuit = key ?? "";
            coverageAddition = key == null ? "" : DetectionAddition.Id(key);
            newAddition = "";
            preparedCoverage = null;
            appliedCoverageRoutes = null;
            ReadCoverage(value);
            feedback.ClearPlace(CoveragePlace);
            presentation.ResetTabScroll();
        }

        void CloseCoverageForm() {
            ClearCoveragePick();
            coverageCircuit = coverageAddition = null;
            coverageEditorOwner = null;
            coverageOriginalFields = null;
            preparedCoverage = null;
            appliedCoverageRoutes = null;
            newAddition = "";
            coverageForm.Clear();
        }

        void ClearCoveragePick() {
            if (coveragePick != null && ReferenceEquals(coveragePick, selection?.Confirmed)) selection.Consume();
            coveragePick = null;
        }

        void CheckCircuitEditorContext() {
            if (coverageCircuit == null || coverageDiscardOpen) return;
            if (!ReferenceEquals(coverageEditorOwner, selected?.Handle)) { CloseCoverageForm(); return; }
            if (inspectorTab.Value == ConnectionsTab || guided.Enabled || FileLocked) return;
            var next = inspectorTab.Value;
            inspectorTab.Value = ConnectionsTab;
            ConfirmCoverageDiscard(() => {
                ReturnToCrossingSummary();
                inspectorTab.Value = next;
            });
        }

        void LeaveCircuitEditor(Action next) => ConfirmCoverageDiscard(() => {
            if (coverageCircuit != null) {
                if (choosingCoverageRole.HasValue && selection?.Pending != null) CancelSelection();
                CloseCoverageForm();
                presentation.ResetTabScroll();
            }
            next();
        });

        void DrawCircuitEditor(UIPanelBuilder builder, CrossingCoverage current) {
            var creating = coverageAddition == "";
            Section(builder, creating ? "Add detection" : coverageAddition == null ? "Edit circuit" : "Edit detection addition", false);
            if (DetachPrepared && current?[coverageCircuit] is CircuitCoverage circuit) {
                DrawCircuitSummary(builder, ConnectionsState, coverageCircuit, CoverageName(coverageCircuit, current), circuit, detachPrepared: true);
                return;
            }
            if (!creating) PlainLabel(builder, CoverageName(coverageCircuit, current));
            if (coverageEditorDetached)
                PlainLabel(builder, "Showing the map endpoints. Preview and apply to use them as selected tracks. Clear circuit restores the underlying coverage.");
            var block = EditBlock();
            if (creating) DrawNewDetectionId(builder, current, ChoiceBlock ?? block);
            PlainLabel(builder, "Measure from segment end A or B.");
            const float directionWidth = 38, segmentMinWidth = 60, endWidth = 74, distanceWidth = 64, pickWidth = 82, spacing = 3;
            const float headerHeight = RowHeight + LineHeight;
            builder.HStack(row => {
                row.ConfigureLayout(spacing);
                row.Spacer(directionWidth);
                row.AddLabel(CoverageFormFields.EndLabels[0], ColumnHeading).EqualFlexibleWidth(segmentMinWidth).Height(headerHeight);
                row.AddLabel(CoverageFormFields.EndLabels[1], ColumnHeading).Width(endWidth).Height(headerHeight);
                row.AddLabel(CoverageFormFields.EndLabels[2], ColumnHeading).Width(distanceWidth).Height(headerHeight);
                row.Spacer(pickWidth);
            }).Height(headerHeight);
            for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
                Section(builder, CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]), false);
                DrawEndpoint(role, false);
                DrawEndpoint(role, true);
            }

            void ColumnHeading(TMP_Text text) {
                text.textWrappingMode = TextWrappingModes.Normal;
                text.alignment = TextAlignmentOptions.TopLeft;
            }

            void DrawEndpoint(int role, bool to) {
                var caption = CoverageFormFields.EndCaption(to);
                var locationTip = role == 1 ? (to ? "To is the upper end of the island span." : "From is the lower end of the island span.")
                    : (to ? "To is the endpoint farther from the island." : "From is the endpoint nearer the island.");
                builder.HStack(row => {
                    row.ConfigureLayout(spacing);
                    row.AddLabel(caption, text => text.textWrappingMode = TextWrappingModes.NoWrap).Width(directionWidth).Tooltip(caption, locationTip);
                    for (var column = 0; column < CoverageFormFields.PerEnd; column++) {
                        var index = CoverageFormFields.First(role, to) + column;
                        var label = CoverageFormFields.EndLabels[column];
                        var shown = column == 1 ? coverageFields[index]?.ToUpperInvariant() : coverageFields[index];
                        var tip = column == 2 ? "Measure along the segment from the selected end. Check which end each endpoint uses before changing both distances."
                            : column == 1 ? "Measure from segment end A or B." : locationTip;
                        var input = block != null ? Line(row, Literal(shown), label, CommandBand.BlockedValueTip(block), RowHeight)
                            : row.AddInputField(shown, _ => { }).Tooltip(label, tip);
                        if (column == 0) input.EqualFlexibleWidth(segmentMinWidth); else input.Width(column == 1 ? endWidth : distanceWidth);
                        if (block != null) continue;
                        var field = input.GetComponent<TMP_InputField>();
                        FreeText(field);
                        field.onValueChanged.AddListener(value => {
                            coverageFields[index] = index % CoverageFormFields.PerEnd == 1 ? value.ToLowerInvariant() : value;
                            CoverageDraftChanged();
                        });
                        if (column == 2) AlignNumeric(input);
                    }
                    var pick = ActButton(row, CoverageRoleAct(role, "Pick track", CoveragePickBlock, to));
                    if (FitButton(pick, "Pick track") > 0) {
                        var layout = pick.RectTransform.GetComponent<UnityEngine.UI.LayoutElement>();
                        layout.minWidth = layout.preferredWidth = pickWidth;
                        var label = pick.RectTransform.GetComponentInChildren<TMP_Text>(true);
                        label.textWrappingMode = TextWrappingModes.NoWrap;
                        label.fontSizeMax = label.fontSize;
                        label.fontSizeMin = label.fontSize * .8f;
                        label.enableAutoSizing = true;
                    }
                }).ChildrenKeepHeight().Height(RowHeight);
            }
        }

        void DrawNewDetectionId(UIPanelBuilder builder, CrossingCoverage current, string block) {
            IdRow(builder, "Detection addition ID", newAddition, value => { newAddition = value; CoverageDraftChanged(); }, block,
                "Use an ID that is unique in this mod's scene patch file.", "Generate detection addition ID",
                "Fill the field with an unused detection addition ID. You can edit the ID.", attachment.Session.NewDetectionId, expand: true);
            string Existing() {
                var id = (newAddition ?? "").Trim();
                return current?.Circuits.Select(c => c.Key).FirstOrDefault(key => OwnDetection(key) && DetectionAddition.Id(key) == id);
            }
            string OpenBlock() => block ?? (Existing() == null ? "Enter the ID of an existing detection addition from this mod." : null);
            var open = Typed(Slot("Open existing addition", "Open the editor for this detection addition.", null, () => {
                var key = Existing();
                if (block != null || key == null) return;
                ConfirmCoverageDiscard(() => {
                    ConnectionsState.Circuit = key;
                    OpenCircuitEditor(key, current[key]);
                    feedback.Report(CoveragePlace, "Opened detection addition " + DetectionAddition.Id(key) + ".");
                });
            }), OpenBlock);
            ActionRow(builder, new[] { open }, null);
        }

        void CoverageDraftChanged() {
            preparedCoverage = null;
            feedback.ClearPlace(CoveragePlace);
            FieldsChanged();
            presentation.RequestRefresh();
        }

        void ConfirmCoverageDiscard(Action action, bool apply = false) {
            if (!CoverageDraftDirty) { action(); return; }
            if (coverageDiscardOpen) return;
            coverageDiscardOpen = true;
            var owner = selected?.Handle;
            var circuit = coverageCircuit;
            void Choose(bool discard, Action dismiss) {
                coverageDiscardOpen = false;
                dismiss();
                if (discard && ReferenceEquals(owner, selected?.Handle) && circuit == coverageCircuit) action();
                presentation.RequestRefresh();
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
                coverageDiscardOpen = false;
                feedback.Refuse(CoveragePlace, "Discard changes", PatcherLog.Reason(e, useBaseException: true));
            }
        }

        void ReturnToCrossingSummary() {
            CloseCoverageForm();
            presentation.ResetTabScroll();
            presentation.RequestRefresh();
        }

        Act[] CircuitEditorActs(string block) {
            if (coverageCircuit == null || attachment == null) return Array.Empty<Act>();
            var circuit = coverageCircuit;
            var identity = selected.Identity;
            var session = attachment.Session;
            var creating = coverageAddition == "";
            var current = ReadCrossingCoverage(out var reason);
            var last = CrossingCoverage.LastCovered(current, circuit);
            var preview = Slot("Preview", "Check the segments, endpoint distances and routes.", block ?? reason ??
                (DetachPrepared ? "The detach preview is ready. Click Close editor to return without applying it." : null), () => {
                var id = creating ? (newAddition ?? "").Trim() : coverageAddition;
                if (id == "") { RefuseCoverageDraft("Preview needs a detection addition ID."); return; }
                if (creating && current?.Circuits.Any(c => OwnDetection(c.Key) && DetectionAddition.Id(c.Key) == id) == true) {
                    RefuseCoverageDraft("This detection addition already exists. Click Open existing addition."); return;
                }
                var value = coverageForm.Parse(id != null, out var problem);
                if (value == null) RefuseCoverageDraft(problem);
                else PrepareCoverage(session, identity, circuit, value, id);
            });
            string ApplyBlock() => block ?? CommandBand.CoverageApplyBlock(preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null
                && preparedCoverage.Matches(coverageFields), preparedCoverage?.Preview.Unchanged == true);
            var apply = Typed(Slot("Apply", "Apply the previewed coverage.", null, () => {
                var prepared = preparedCoverage;
                if (ApplyBlock() != null) return;
                void Run() => ApplyCircuitCoverage(identity, prepared);
                if (prepared.Value == null) ConfirmCoverageDiscard(Run, apply: true);
                else Run();
            }), ApplyBlock);
            var close = Slot(CommandBand.CloseCircuitEditor, "Return to the crossing summary.", ChoiceBlock, () => ConfirmCoverageDiscard(() => {
                feedback.ClearPlace(CoveragePlace);
                ReturnToCrossingSummary();
            }));
            if (creating) return new[] { preview, apply, close };
            if (coverageAddition != null)
                return new[] { preview, apply, Slot("Delete", "Preview deleting this detection addition. Apply removes its detection.",
                    block ?? reason ?? (current?[circuit] == null ? "This addition isn't in the scene patch file yet."
                        : last ? "This is the crossing's last detection. Restore a native circuit's coverage first." : null),
                    () => PrepareCoverage(session, identity, circuit, null, coverageAddition)), close };
            return new[] { preview, apply,
                Slot("Detach", "Preview stopping detection on this circuit. Apply leaves its map spans in place.",
                    block ?? reason ?? (last ? "This is the last covered circuit. Detaching it would leave the crossing without detection."
                        : DetachPrepared ? "The detach preview is ready." : null),
                    () => PrepareCoverage(session, identity, circuit, CircuitCoverage.Detached, null)),
                Slot(CommandBand.ClearCircuit, "Preview removing this mod's setting for this circuit. Apply restores the coverage it has without this mod.", block ?? reason,
                    () => PrepareCoverage(session, identity, circuit, null, null)),
                close };
        }

        void RefuseCoverageDraft(string reason) {
            preparedCoverage = null;
            appliedCoverageRoutes = null;
            feedback.Report(CoveragePlace, reason);
            presentation.RequestRefresh();
        }

        static bool SuccessfulCoverageReport(string message) =>
            message.StartsWith("Apply ", StringComparison.Ordinal) || message.StartsWith("Preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Detach preview ready.", StringComparison.Ordinal) || message.StartsWith("Clear circuit preview ready.", StringComparison.Ordinal) ||
            message.StartsWith("Delete preview ready.", StringComparison.Ordinal);

        void ApplyCircuitCoverage(TargetIdentity identity, PreparedCoverage prepared) {
            var owner = selected.Handle;
            var session = attachment.Session;
            var draftId = newAddition;
            var key = prepared.Addition == null ? prepared.Circuit : DetectionAddition.Key(session.ScenePatchFileKey, prepared.Addition);
            var name = prepared.Addition == null ? CoverageName(key, ReadCrossingCoverage(out _)) : "Detection addition " + prepared.Addition;
            var deleting = prepared.Addition != null && prepared.Value == null;
            Edit(CoveragePlace, prepared.Addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspection) => {
                if (coverageCircuit != prepared.Circuit || newAddition != draftId || !prepared.Matches(coverageFields) || prepared.Stamp != ChangeStamp())
                    throw new EditRefusal("The track or your coverage values changed. Click Preview again before you apply.");
                if (prepared.Addition == null) return edit.Cover(identity, prepared.Circuit, prepared.Value, inspection);
                return deleting ? edit.DeleteDetection(identity, prepared.Addition, inspection)
                    : edit.AddDetection(identity, prepared.Addition, prepared.Value, inspection);
            }, true, completed: applied => {
                if (!ReferenceEquals(owner, selected?.Handle)) return;
                if (!applied) { preparedCoverage = null; presentation.RequestRefresh(); return; }
                ConnectionsState.Circuit = deleting ? null : key;
                ReturnToCrossingSummary();
                if (!deleting) ShowAppliedCoverageRoutes(owner, key);
                feedback.Report(CoveragePlace, prepared.Value?.Kind == CircuitKind.Detached ? "Apply stopped detection on " + name + "."
                    : deleting ? "Apply deleted detection addition " + prepared.Addition + "."
                    : prepared.Value == null ? "Apply removed this mod's coverage setting for " + name + " and restored coverage from the map or other mods." : "Apply updated detection for " + name + ".");
            }, actionReadout: _ => "Coverage for " + name);
        }
    }
}
