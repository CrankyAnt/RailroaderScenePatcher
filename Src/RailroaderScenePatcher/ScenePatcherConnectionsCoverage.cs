// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher {
    public sealed partial class PatcherBehaviour {
        sealed class CircuitSelection {
            internal string Key;
            internal readonly HashSet<string> Details = new HashSet<string>(StringComparer.Ordinal);
        }
        readonly ConditionalWeakTable<object, CircuitSelection> circuitSelections = new ConditionalWeakTable<object, CircuitSelection>();
        CircuitSelection CrossingCircuitSelection => selected == null ? null : circuitSelections.GetValue(selected.Handle, _ => new CircuitSelection());
        sealed class CoverageSpanDescription {
            internal string Name, Path, Id;
            internal bool? Registered;
        }

        CrossingCoverage CurrentCoverage(out string problem) {
            problem = null;
            if (attachment == null || selected == null) return null;
            try { return attachment.Session.Coverage(selected.Identity); }
            catch (Exception e) { problem = e.GetBaseException().Message; return null; }
        }

        CoverageSpanDescription[] CoverageSpans(string circuit, bool map = true) {
            if (selected == null || crossingCoverageScene == null) return Array.Empty<CoverageSpanDescription>();
            try {
                return crossingCoverageScene.CircuitSpans(selected.Handle, circuit, map).Select(span => {
                    var component = span.Handle as Component;
                    var entry = component == null ? null : inventory?.Entries.FirstOrDefault(e => ReferenceEquals(e.Handle, component.gameObject) && e.Family == SceneFamilies.TrackSpan);
                    return new CoverageSpanDescription {
                        Name = entry == null ? component?.name : InventoryPresentationState.Name(entry),
                        Path = component == null ? null : component.gameObject.scene.name + "/" + BoardScene.PathOf(component.transform),
                        Id = span.Id,
                        Registered = span.Registered
                    };
                }).ToArray();
            } catch (Exception) { return Array.Empty<CoverageSpanDescription>(); }
        }

        string CoverageCircuitName(string circuit, CrossingCoverage current) {
            var id = DetectionAddition.Id(circuit);
            if (id != null) return "Detection addition " + id;
            var island = CoverageSpans(circuit).ElementAtOrDefault(1);
            var native = current?.Circuits.Where(item => item.Value.Kind != CircuitKind.Added).ToArray();
            var index = native == null ? -1 : Array.FindIndex(native, item => item.Key == circuit);
            if (String.IsNullOrWhiteSpace(island?.Name)) return index < 0 ? "Circuit " + circuit : "Circuit " + (index + 1);
            // #185 placeholder: use the outliner name here and the plain map span ID in Details.
            var duplicatePaths = native?.Where(item => item.Key != circuit).Select(item => CoverageSpans(item.Key).ElementAtOrDefault(1))
                .Where(other => other?.Name == island.Name).Select(other => other.Path).ToArray();
            if (duplicatePaths == null || duplicatePaths.Length == 0) return "Circuit at " + island.Name;
            var qualifier = duplicatePaths.Contains(island.Path) ? island.Path + " · " + island.Id : island.Path;
            return "Circuit at " + island.Name + " (" + qualifier + ")";
        }

        static bool IsCircuitObservation(string line) => line.StartsWith("Circuit ", StringComparison.Ordinal) &&
            CircuitCoverage.Roles.Any(role => line.IndexOf(" " + role + "=", StringComparison.Ordinal) >= 0);

        string SelectedCoverageCircuit(CrossingCoverage current) {
            var state = CrossingCircuitSelection;
            if (state == null || current == null) return null;
            if (state.Key != null && current[state.Key] == null) state.Key = null;
            if (current.Circuits.Count == 1) state.Key = current.Circuits[0].Key;
            return state.Key;
        }

        void DrawCoverageSummary(UIPanelBuilder builder) {
            Section(builder, "Crossing coverage", divider: false);
            var current = CurrentCoverage(out var problem);
            if (problem != null) { builder.AddLabel(Tint(Red, "Coverage unavailable: " + problem)); return; }
            if (current == null) return;
            if (current.Circuits.Count == 0) PlainLabel(builder, "No detection yet");
            var chosen = SelectedCoverageCircuit(current);
            var state = CrossingCircuitSelection;
            var mod = attachment.Session.ModId;
            foreach (var circuit in current.Circuits.OrderBy(item => item.Value.Kind == CircuitKind.Added)) {
                var key = circuit.Key;
                var name = CoverageCircuitName(key, current);
                var status = circuit.Value.Kind == CircuitKind.Native ? "Map spans" : circuit.Value.Kind == CircuitKind.Detached ? "Detached" : "Selected tracks";
                var details = state.Details.Contains(key);
                var tip = circuit.Value.Kind == CircuitKind.Detached ? "This circuit is detached. Its map spans are listed in Details." : "Show where this circuit detects trains.";
                var hasOwner = DetectionAddition.TryRead(key, out var owner, out _);
                Button(builder, (chosen == key ? "● " : "○ ") + name, () => { state.Key = key; presentation?.RequestRefresh(); })
                    .Tooltip(name, tip).RectTransform.FlexibleWidth();
                builder.HStack(row => {
                    var ownerText = hasOwner ? (owner.Length == 0 || owner == mod ? " · Added by " + mod : " · Added by " + owner + ". Read only.") : "";
                    Line(row, Literal(status + ownerText), null, null, RowHeight).FlexibleWidth();
                    Button(row, details ? "Details ▾" : "Details ▸", () => {
                        if (details) state.Details.Remove(key); else state.Details.Add(key);
                        presentation?.RequestRefresh();
                    });
                }).Height(RowHeight);
                if (details) DrawCircuitDetails(builder, key, circuit.Value);
            }
            if (current.Residue.Count > 0) builder.AddLabel(Tint(Amber, "Owned spans left by an incomplete cleanup: " + String.Join(", ", current.Residue) + ". Click Recheck."));
        }

        void DrawCircuitDetails(UIPanelBuilder builder, string circuit, CircuitCoverage value) {
            var mapSpans = CoverageSpans(circuit);
            var activeSpans = value.Kind == CircuitKind.Tracks || value.Kind == CircuitKind.Added ? CoverageSpans(circuit, map: false) : Array.Empty<CoverageSpanDescription>();
            for (var index = 0; index < CircuitCoverage.Roles.Length; index++) {
                var role = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[index]);
                var span = mapSpans.ElementAtOrDefault(index);
                var active = activeSpans.ElementAtOrDefault(index);
                var spanName = span?.Name ?? active?.Name;
                Section(builder, spanName == null ? role : role + " · " + spanName, divider: false);
                DrawCoverageSpanReference(builder, span, "Map span");
                DrawCoverageSpanReference(builder, active, "Selected span");
                var ranges = value.CurrentRanges;
                if (ranges != null) PlainLabel(builder, "From " + ranges[index].From + " · To " + ranges[index].To);
                else if (value.SpanRanges != null) PlainLabel(builder, "Map endpoints: From " + value.SpanRanges[index].From + " · To " + value.SpanRanges[index].To);
            }
        }

        void DrawCoverageSpanReference(UIPanelBuilder builder, CoverageSpanDescription span, string label) {
            if (span?.Id != null) PlainLabel(builder, "Track span " + span.Id);
            if (span?.Path != null) PlainLabel(builder, Breakable(span.Path));
            if (span != null) PlainLabel(builder, span.Registered == true ? label + " is registered." : span.Registered == false
                ? label + " is not registered under its ID." : label + " lookup is unavailable.");
        }

        const string EditCircuitTip = "Change where the selected circuit detects trains. The editor opens both approaches and the island.";
        const string SelectCircuitTip = "Select a circuit above to see its track, then click Edit circuit.";
        const string DetectionIdTip = "Enter an ID unique in this mod's scene patch file.";
        string DetectionCaption(CrossingCoverage current) => current?.Circuits.Count == 0 ? "First track" : "Extra tracks";

        void DrawCoverageLaunchers(UIPanelBuilder builder) {
            var current = CurrentCoverage(out var problem);
            var key = SelectedCoverageCircuit(current);
            var currentValue = key == null ? null : current[key];
            var isAddition = DetectionAddition.TryRead(key, out var owner, out _);
            var block = ChoiceBlock ?? EditBlock() ?? problem;
            var editReason = block ?? (key == null ? current?.Circuits.Count > 1 ? SelectCircuitTip : "There is no circuit to edit."
                : isAddition && owner.Length != 0 && owner != attachment.Session.ModId ? "Added by " + owner + ". Read only." : null);
            var editLabel = isAddition ? "Edit detection addition" : "Edit circuit";
            builder.HStack(row => {
                ActButton(row, Slot(editLabel, editReason == SelectCircuitTip ? null : EditCircuitTip, editReason, () => OpenCoverageEditor(key, currentValue, current))).RectTransform.EqualFlexibleWidth(0);
                ActButton(row, Slot("Add detection", current?.Circuits.Count == 0 ? "Set up detection for this crossing's first track."
                    : "Add detection for an extra track. To move existing detection, use Edit circuit.", block, () => OpenCoverageEditor(null, null, current))).RectTransform.EqualFlexibleWidth(0);
            }).Height(RowHeight);
            builder.HStack(row => {
                row.AddLabel("").EqualFlexibleWidth(0);
                row.AddLabel("<style=Footnote>" + DetectionCaption(current) + "</style>").EqualFlexibleWidth(0);
            });
        }

        string coverageEditorName;
        string coverageEditorCaption;
        bool coverageEditorDetached;
        int coverageDraftRevision;

        void OpenCoverageEditor(string circuit, CircuitCoverage value, CrossingCoverage current) {
            CloseEquipmentForm();
            coverageDraftRevision++;
            preparedCoverage = null;
            coverageCircuit = circuit ?? DetectionAddition.Key("", "draft");
            coverageAddition = circuit == null ? "" : DetectionAddition.Id(circuit);
            newAddition = coverageAddition ?? "";
            coverageEditorName = circuit == null ? null : CoverageCircuitName(circuit, current);
            coverageEditorCaption = circuit == null ? DetectionCaption(current) : null;
            coverageEditorDetached = value?.Kind == CircuitKind.Detached;
            ReadCoverage(value);
            OpenConnectionsEditor();
        }

        void DrawCoverageEditor(UIPanelBuilder builder) {
            var creating = coverageAddition == "";
            Section(builder, creating ? "Add detection" : coverageAddition != null ? "Edit detection addition" : "Edit circuit", divider: false);
            PlainLabel(builder, coverageEditorCaption ?? coverageEditorName);
            if (coverageEditorDetached) PlainLabel(builder, "Showing the map endpoints. Apply after Preview uses these as selected tracks. Clear circuit restores the underlying coverage.");
            var block = EditBlock();
            if (coverageAddition != null) {
                FieldLabel(builder, "Detection addition ID");
                if (creating) DrawDraftDetectionId(builder, block);
                else Line(builder, Literal(coverageAddition), "Detection addition ID", DetectionIdTip, RowHeight);
            }
            PlainLabel(builder, "Measure from segment end A or B");
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                row.Spacer(34);
                FieldLabel(row, CoverageFormFields.EndLabels[0]).EqualFlexibleWidth(0);
                FieldLabel(row, CoverageFormFields.EndLabels[1]).Width(76);
                FieldLabel(row, CoverageFormFields.EndLabels[2]).Width(72);
                row.Spacer(75);
            });
            for (var role = 0; role < CircuitCoverage.Roles.Length; role++) {
                var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
                Section(builder, caption, divider: false);
                DrawCoverageEndpoint(builder, role, false, block);
                DrawCoverageEndpoint(builder, role, true, block);
            }
        }

        void DrawDraftDetectionId(UIPanelBuilder builder, string block) {
            var current = CurrentCoverage(out _);
            KeyValuePair<string, CircuitCoverage> Existing() {
                var id = (newAddition ?? "").Trim();
                if (current == null || id.Length == 0) return default;
                return current.Circuits.FirstOrDefault(c => DetectionAddition.TryRead(c.Key, out var owner, out var existing) &&
                    (owner.Length == 0 || owner == attachment.Session.ModId) && existing == id);
            }
            builder.HStack(row => {
                if (block != null) { Line(row, Literal(newAddition), "Detection addition ID", block, RowHeight).FlexibleWidth(); return; }
                var input = row.AddInputField(newAddition, _ => { });
                var field = input.GetComponent<TMP_InputField>();
                FreeText(field);
                input.FlexibleWidth().Tooltip("Detection addition ID", DetectionIdTip);
                field.onValueChanged.AddListener(value => { newAddition = value; CoverageDraftChanged(); });
                var open = Button(row, "Open existing addition", () => {
                    var existing = Existing();
                    if (existing.Key == null) return;
                    ConfirmConnectionsDiscard(() => {
                        var id = DetectionAddition.Id(existing.Key);
                        CrossingCircuitSelection.Key = existing.Key;
                        OpenCoverageEditor(existing.Key, existing.Value, current);
                        SetConnectionsStatus("Opened detection addition " + id + ".");
                    });
                }).Inactive(ChoiceBlock != null);
                void ShowExisting() { if (open.RectTransform != null) open.RectTransform.gameObject.SetActive(Existing().Key != null); }
                ShowExisting();
                typed.Add(ShowExisting);
            });
        }

        const string CoverageDistanceTip = "Measure along the segment from the selected end. Check which end each endpoint uses before changing both distances.";
        void DrawCoverageEndpoint(UIPanelBuilder builder, int role, bool to, string block) {
            var first = CoverageFormFields.First(role, to);
            var caption = CoverageFormFields.EndCaption(to);
            var locationTip = role == 1 ? (to ? "To is the upper end of the island span." : "From is the lower end of the island span.")
                : (to ? "To is the endpoint farther from the island." : "From is the endpoint nearer the island.");
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                FieldLabel(row, caption).Width(34).Tooltip(caption, locationTip);
                for (var column = 0; column < CoverageFormFields.PerEnd; column++) {
                    var index = first + column;
                    var label = CoverageFormFields.EndLabels[column];
                    var tip = column == 2 ? CoverageDistanceTip : column == 1 ? "Measure from segment end A or B." : locationTip;
                    var shown = column == 1 ? coverageFields[index]?.ToUpperInvariant() : coverageFields[index];
                    if (block != null) {
                        var value = Line(row, Literal(shown), label, CommandBand.BlockedValueTip(block), RowHeight);
                        if (column == 0) value.EqualFlexibleWidth(0); else value.Width(column == 1 ? 76 : 72);
                        continue;
                    }
                    var input = row.AddInputField(shown, _ => { });
                    var field = input.GetComponent<TMP_InputField>();
                    FreeText(field);
                    field.onValueChanged.AddListener(value => { coverageFields[index] = value; CoverageDraftChanged(); });
                    if (column == 0) input.EqualFlexibleWidth(0); else input.Width(column == 1 ? 76 : 72);
                    if (column == 2) AlignNumeric(input);
                    input.Tooltip(CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + " " + caption + " · " + label, tip);
                }
                ActButton(row, CoverageRoleAct(role, "Pick track", CoveragePickBlock, to)).Width(75);
            }).Height(RowHeight);
        }

        void CoverageDraftChanged() {
            coverageDraftRevision++;
            preparedCoverage = null;
            feedback.ClearPlace(CoveragePlace);
            SetConnectionsStatus(null);
            FieldsChanged();
        }

        Act[] CoverageEditorActs(string block) {
            if (coverageCircuit == null || attachment == null) return Array.Empty<Act>();
            var identity = selected.Identity;
            var session = attachment.Session;
            var circuit = coverageCircuit;
            var creating = coverageAddition == "";
            var addition = creating ? (newAddition ?? "").Trim() : coverageAddition;
            var current = CurrentCoverage(out var problem);
            var last = CrossingCoverage.LastCovered(current, circuit);
            var preview = Slot("Preview", "Check the segments, endpoint distances and routes.", block ?? problem, () => {
                var id = creating ? (newAddition ?? "").Trim() : coverageAddition;
                if (id == "") { RefuseCoveragePreview("Preview needs a detection addition ID.", Amber); return; }
                var value = coverageForm.Parse(id != null, out var error, editorMessages: true);
                if (value == null) { RefuseCoveragePreview(error, Amber); return; }
                PrepareCoverage(session, identity, circuit, value, id);
            });
            string ApplyBlock() => preparedCoverage?.Circuit == circuit && preparedCoverage.Preview.Error == null && !preparedCoverage.Preview.Unchanged ? null : "Click Preview first.";
            var apply = Slot("Apply", "Apply the prepared change.", block ?? ApplyBlock(), () => {
                var prepared = preparedCoverage;
                if (ApplyBlock() != null || prepared == null) return;
                var changesFields = prepared.Value == null || prepared.Value.Kind == CircuitKind.Detached;
                void Run() => ApplyCoverage(identity, prepared);
                if (changesFields) ConfirmConnectionsDiscard(Run, apply: true); else Run();
            });
            apply.Live = () => block ?? ApplyBlock();
            if (creating) return new[] { preview, apply };
            if (addition != null) {
                return new[] { preview, apply, Slot("Delete", "Preview deleting this detection addition. Apply removes its detection.",
                    block ?? problem ?? (current?[circuit] == null ? "This addition is not in the scene patch file yet." : last ? "This is the crossing's last detection; return a native circuit to its coverage first." : null),
                    () => PrepareCoverage(session, identity, circuit, null, addition)) };
            }
            return new[] { preview, apply,
                Slot("Detach", "Preview stopping detection on this circuit. Apply leaves its map spans in place.",
                    block ?? problem ?? (last ? "This is the crossing's last covered circuit; detaching it would leave the crossing without detection." : null),
                    () => PrepareCoverage(session, identity, circuit, CircuitCoverage.Detached, null)),
                Slot("Clear circuit", "Preview removing this mod's setting for this circuit. Apply restores the coverage it has without this mod.", block ?? problem,
                    () => PrepareCoverage(session, identity, circuit, null, null)) };
        }

        void RefuseCoveragePreview(string reason, string tone = Red) {
            preparedCoverage = null;
            feedback.Refuse(CoveragePlace, "Coverage preview", reason);
            SetConnectionsStatus(reason, tone);
        }

        void PrepareCoverage(PatchEditingSession session, TargetIdentity identity, string circuit, CircuitCoverage value, string addition) {
            var revision = coverageDraftRevision;
            var name = addition == null ? coverageEditorName : "Detection addition " + addition;
            var clearing = addition == null && value == null;
            var deleting = addition != null && value == null;
            var detaching = value?.Kind == CircuitKind.Detached;
            preparedCoverage = null;
            SetConnectionsStatus(null);
            Queue(CoveragePlace, "Coverage preview", pin => {
                if (coverageCircuit != circuit || coverageDraftRevision != revision) return;
                try {
                    var inspected = pin(selected);
                    var preview = addition == null ? session.PreviewCoverage(identity, circuit, value, inspected) : session.PreviewAddition(identity, addition, value, inspected);
                    if (preview.Error != null) { RefuseCoveragePreview(preview.Error); return; }
                    if (!preview.Unchanged && value?.Ranges != null) {
                        var track = CrossingDetectionTrack.Current();
                        for (var role = 0; role < value.Ranges.Count; role++) {
                            var range = value.Ranges[role];
                            if (track.HasRoute(range.From, range.To)) continue;
                            RefuseCoveragePreview("Preview couldn't route " + CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + " between its endpoints. Check both track locations.");
                            return;
                        }
                    }
                    preparedCoverage = new PreparedCoverage { Circuit = circuit, Addition = addition, Value = value, Preview = preview,
                        ChangeKey = ChangeStamp(), TopologyRevision = CrossingDetectionTrack.TopologyRevision };
                    if (preview.Unchanged) {
                        SetConnectionsStatus(clearing ? "Clear circuit found nothing to clear for " + name + " in this mod's scene patch file." : "Preview found no coverage change.");
                        return;
                    }
                    // #188 placeholder: keep existing track markings; Preview details show the proposed changes.
                    SetConnectionsStatus(clearing ? "Clear circuit preview ready. Apply to restore the coverage without this mod."
                        : deleting ? "Delete preview ready. Apply to remove " + name + "."
                        : detaching ? "Detach preview ready. Apply to stop " + name + " detecting trains."
                        : "Preview ready for " + name + ". Check Preview details, then click Apply.", Green);
                } catch (Exception e) { RefuseCoveragePreview(e.GetBaseException().Message); }
            });
        }

        IEnumerable<string> CoveragePreviewDetails {
            get {
                var prepared = preparedCoverage;
                if (prepared == null || prepared.Circuit != coverageCircuit) return Array.Empty<string>();
                var current = CurrentCoverage(out _);
                var names = current?.Circuits.Where(c => c.Value.Kind != CircuitKind.Added)
                    .ToDictionary(c => DetectionAddition.Name(c.Key), c => CoverageCircuitName(c.Key, current), StringComparer.Ordinal)
                    ?? new Dictionary<string, string>(StringComparer.Ordinal);
                return prepared.Preview.Lines.Select(line => {
                    var separator = line.IndexOf(": ", StringComparison.Ordinal);
                    if (separator >= 0 && names.TryGetValue(line.Substring(0, separator), out var name)) return name + line.Substring(separator);
                    const string added = "Added detection ";
                    return line.StartsWith(added, StringComparison.Ordinal) ? "Detection addition " + line.Substring(added.Length) : line;
                }).ToArray();
            }
        }

        void ApplyCoverage(TargetIdentity identity, PreparedCoverage prepared) {
            var deleting = prepared.Addition != null && prepared.Value == null;
            var clearing = prepared.Addition == null && prepared.Value == null;
            var detaching = prepared.Value?.Kind == CircuitKind.Detached;
            var name = prepared.Addition == null ? coverageEditorName : "Detection addition " + prepared.Addition;
            var operation = clearing ? "clear coverage" : deleting ? "delete detection" : detaching ? "stop detection" : "update detection";
            Edit(CoveragePlace, prepared.Addition != null ? RecoveryGuidance.DetectionAddition : "Crossing coverage", (edit, inspected) => {
                if (prepared.ChangeKey != ChangeStamp() || prepared.TopologyRevision != CrossingDetectionTrack.TopologyRevision)
                    throw new InvalidOperationException("The track or Map Editor history changed after the preview.");
                if (prepared.Addition == null) return edit.Cover(identity, prepared.Circuit, prepared.Value, inspected);
                if (deleting) return edit.DeleteDetection(identity, prepared.Addition, inspected);
                return edit.AddDetection(identity, prepared.Addition, prepared.Value, inspected);
            }, true, ok => {
                if (!ok) { preparedCoverage = null; SetConnectionsApplyFailure(operation, name); return; }
                var key = prepared.Addition == null ? prepared.Circuit : DetectionAddition.Key(attachment.Session.ModId, prepared.Addition);
                var state = CrossingCircuitSelection;
                if (!deleting) state.Key = key;
                else if (state.Key == key) state.Key = null;
                LeaveConnectionsEditor();
                SetConnectionsStatus(clearing ? "Apply restored the underlying coverage for " + name + "."
                    : deleting ? "Apply deleted detection addition " + prepared.Addition + "."
                    : detaching ? "Apply stopped detection on " + name + "." : "Apply updated detection for " + name + ".", Green);
            });
        }
    }
}
