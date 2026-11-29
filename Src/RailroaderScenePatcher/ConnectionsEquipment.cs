// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using TMPro;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher {
    public sealed partial class PatcherBehaviour {
        const string AddLightOrGate = "Add a light or gate", AddBell = "Add a bell";
        const string ReplacementEquipmentSource = "Choose replacement source";
        const string MapEquipmentTip = "Select this part in the outliner to change its placement or activity.";
        enum EquipmentSourceList { Closed, LightsAndGates, Bells, Replacement }
        EquipmentSourceList equipmentSourceList;
        bool EquipmentSourcesOpen => equipmentSourceList != EquipmentSourceList.Closed;
        TargetIdentity equipmentSummaryTarget;
        bool mapEquipmentOpen, equipmentAdditionsOpen;

        bool EquipmentDraftDirty => equipmentSource != null && (
            !SameEquipmentSource(equipmentSource, equipmentDraftSource) || !equipmentFields.SequenceEqual(equipmentDraftBaseline));
        EquipmentSource equipmentDraftSource;
        readonly string[] equipmentDraftBaseline = new string[7];
        int equipmentDraftRevision;
        SourceCandidate equipmentPlacementSource;
        string equipmentSourceLabel, equipmentRefusal;

        static bool SameEquipmentSource(EquipmentSource left, EquipmentSource right) =>
            left?.Scene == right?.Scene && left?.Path == right?.Path && left?.Definition == right?.Definition;

        void RememberEquipmentDraft() {
            equipmentDraftSource = equipmentSource;
            Array.Copy(equipmentFields, equipmentDraftBaseline, equipmentFields.Length);
        }

        void EquipmentFieldChanged(int index, string value) {
            equipmentFields[index] = value;
            equipmentDraftRevision++;
            if (preparedEquipment != null) {
                preparedEquipment = null;
                SetConnectionsStatus(null);
            }
        }

        void DrawEquipment(UIPanelBuilder builder) {
            Section(builder, "Lights, gates, and bells", divider: false);
            var identity = selected.Identity;
            if (equipmentSummaryTarget == null || !TargetIdentity.SameObject(equipmentSummaryTarget, identity)) {
                equipmentSummaryTarget = identity;
                mapEquipmentOpen = equipmentAdditionsOpen = false;
            }
            var map = MapEquipment();
            var mapLabel = ModObjects.IsPath(identity.Path) ? "Crossing equipment" : "Map equipment";
            EquipmentDisclosure(builder, mapLabel, map.Length, mapEquipmentOpen, () => mapEquipmentOpen = !mapEquipmentOpen);
            if (mapEquipmentOpen) {
                foreach (var part in map) {
                    var name = OutlinerGrouping.CrossingMemberLabel(part, InventoryPresentationState.Name(part));
                    var type = part.Family == ExistingEquipmentScene.BellFamily ? "Crossing bell" : EquipmentCapability(part.Handle as GameObject, null);
                    var text = type == null ? name : name + " · " + type;
                    Line(builder, Literal(text), name, MapEquipmentTip);
                }
            }

            var session = attachment?.Session;
            if (session == null) {
                EquipmentDisclosure(builder, "Equipment additions", 0, equipmentAdditionsOpen, () => equipmentAdditionsOpen = !equipmentAdditionsOpen);
                return;
            }
            IReadOnlyList<EquipmentEntry> mine = Array.Empty<EquipmentEntry>();
            IReadOnlyList<EquipmentAddition> others = Array.Empty<EquipmentAddition>();
            string problem = null;
            try {
                mine = session.EquipmentEntries(identity);
                others = session.Equipment(identity).Additions.Where(a => a.Scope != session.ScenePatchFileKey).ToArray();
            } catch (Exception e) { problem = e.GetBaseException().Message; }
            EquipmentDisclosure(builder, "Equipment additions", mine.Count + others.Count, equipmentAdditionsOpen, () => equipmentAdditionsOpen = !equipmentAdditionsOpen);
            if (problem != null) builder.AddLabel(Tint(Red, "Equipment additions unavailable. " + CommandBand.Sentence(problem)));
            if (!equipmentAdditionsOpen) return;

            var copies = EquipmentCopies();
            IReadOnlyList<SourceCandidate> candidates = null;
            if (mine.Any(e => e.Built == null) || others.Any(a => AddedWrapper(a, copies) == null))
                try { candidates = session.EquipmentSourceDetails(identity); } catch { }
            var wait = ChoiceBlock ?? EditBlock();
            foreach (var entry in mine) {
                var item = entry.Built ?? entry.Addition;
                var name = EquipmentEntryName(entry, copies, candidates);
                if (entry.Problem != null) {
                    FieldLabel(builder, name);
                    builder.AddLabel(Tint(Red, "Not built: " + CommandBand.Sentence(entry.Problem)));
                } else {
                    FieldLabel(builder, name);
                    PlainLabel(builder, EquipmentActivity(session, identity, item));
                }
                var source = EquipmentSourceName(item, copies, candidates);
                Button(builder, "Edit addition", () => ReadEquipment(entry.Addition, name, source, entry.Problem)).Inactive(wait != null)
                    .Tooltip("Edit addition", CommandBand.Tooltip("Change this addition's placement or remove it.", wait));
            }
            foreach (var item in others) {
                FieldLabel(builder, EquipmentDisplayName(item, copies, candidates));
                PlainLabel(builder, EquipmentActivity(session, identity, item));
                PlainLabel(builder, "Added by " + (String.IsNullOrEmpty(item.Scope) ? "another mod" : item.Scope) + ". Read only.");
            }
        }

        void EquipmentDisclosure(UIPanelBuilder builder, string title, int count, bool expanded, Action toggle) {
            // This method uses the same native triangle as the outliner without adding a section divider to each summary row.
            builder.HStack(row => {
                var caption = title + " (" + count + ")";
                var heading = row.AddLabel(Literal(caption));
                var layout = heading.GetComponent<UnityEngine.UI.LayoutElement>() ?? heading.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                layout.flexibleWidth = 0;
                var headingText = heading.GetComponentInChildren<TMP_Text>(true);
                if (headingText != null) headingText.textWrappingMode = TextWrappingModes.NoWrap;
                presentation.DisclosureTriangle(heading.parent, expanded, headingText != null ? headingText.color : Color.white, toggle,
                    heading, new TooltipInfo(caption, expanded ? "Hide " + title.ToLowerInvariant() + "." : "Show " + title.ToLowerInvariant() + "."));
                row.Spacer();
            }).Height(NativePresentation.DisclosureHitSize);
        }

        SceneObservation[] MapEquipment() {
            if (!(selected?.Handle is GameObject crossing) || crossing == null || inventory == null) return Array.Empty<SceneObservation>();
            return inventory.Entries.Where(part => (part.Family == ExistingEquipmentScene.MastFamily || part.Family == ExistingEquipmentScene.BellFamily)
                    && part.Handle is GameObject device && device != null && CrossingDeviceWorld.ControllerOf(device) == crossing
                    && OwnedEquipment.Of(device) == null)
                .GroupBy(part => part.Handle).Select(group => group.First())
                .OrderBy(part => part.Family == ExistingEquipmentScene.BellFamily)
                .ThenBy(part => InventoryPresentationState.Name(part), StringComparer.OrdinalIgnoreCase).ToArray();
        }

        string EquipmentActivity(PatchEditingSession session, TargetIdentity identity, EquipmentAddition item) {
            try { return CommandBand.Sentence(session.EquipmentStatus(identity, item.Scope, item.Id) ?? "Built"); }
            catch (Exception e) {
                equipmentStatusFailures.Debug(item.Scope + "/" + item.Id + "/" + e.GetBaseException().Message, () => "Equipment status check failed for " + item.Id + ": " + e.GetBaseException());
                return "The equipment status could not be checked.";
            }
        }

        static string EquipmentCapability(GameObject device, string fallback) {
            if (device == null) return fallback;
            var lamp = Native.Type(ExistingEquipmentScene.MastComponent);
            var gate = Native.Type(ExistingEquipmentScene.GateComponent);
            var lights = lamp != null && device.GetComponentInChildren(lamp, true) != null;
            var gates = gate != null && device.GetComponentInChildren(gate, true) != null;
            return lights ? (gates ? "Lights and gate" : "Lights") : gates ? "Gate" : fallback;
        }

        void DrawEquipmentLaunchers(UIPanelBuilder builder) {
            var wait = ChoiceBlock ?? EditBlock();
            ActionRow(builder, new[] {
                Slot(AddLightOrGate, "Choose a light or gate source for an addition.", wait, () => OpenEquipmentSources(EquipmentSourceList.LightsAndGates)),
                Slot(AddBell, "Choose a bell source for an addition.", wait, () => OpenEquipmentSources(EquipmentSourceList.Bells))
            }, null);
        }

        void OpenEquipmentSources(EquipmentSourceList list) {
            equipmentDraftRevision++;
            preparedEquipment = null;
            equipmentSourceList = list;
            OpenConnectionsEditor();
        }

        void DrawEquipmentSources(UIPanelBuilder builder) {
            var replacement = equipmentSourceList == EquipmentSourceList.Replacement;
            var bells = equipmentSourceList == EquipmentSourceList.Bells;
            var title = replacement ? ReplacementEquipmentSource : bells ? AddBell : AddLightOrGate;
            Section(builder, title, divider: false);
            var wait = ChoiceBlock ?? EditBlock();
            var session = attachment?.Session;
            if (session != null) {
                try {
                    var choices = session.EquipmentSources(selected.Identity, out var details);
                    if (replacement || !bells) DrawEquipmentSourceKind(builder, session, choices.Where(c => !c.Source.IsDefinition), false, replacement, wait);
                    if (replacement || bells) {
                        var bellReadProblem = details.FirstOrDefault(c => c.Source.Definition == "bell definitions")?.Problem;
                        if (bellReadProblem != null) builder.AddLabel(Tint(Red, "Bell sources unavailable. " + CommandBand.Sentence(bellReadProblem)));
                        DrawEquipmentSourceKind(builder, session, choices.Where(c => c.Source.IsDefinition), true, replacement, wait);
                    }
                } catch (Exception e) { builder.AddLabel(Tint(Red, "Equipment sources unavailable. " + CommandBand.Sentence(e.GetBaseException().Message))); }
            }
            Button(builder, "Back", () => {
                if (replacement) {
                    equipmentSourceList = EquipmentSourceList.Closed;
                    OpenConnectionsEditor();
                } else LeaveConnectionsEditor();
            });
        }

        void DrawEquipmentSourceKind(UIPanelBuilder builder, PatchEditingSession session, IEnumerable<SourceCandidate> choices, bool bells, bool replacement, string wait) {
            var sources = choices.ToArray();
            if (sources.Length == 0) PlainLabel(builder, bells ? "No eligible crossing bells" : "No eligible lights or gates");
            foreach (var source in sources) {
                var name = InventoryPresentationState.EquipmentSourceName(source);
                var device = source.Source.IsDefinition ? null : BoardScene.LoadedAt(source.Source.Scene, source.Source.Path).FirstOrDefault();
                var capability = bells ? "Crossing bell" : EquipmentCapability(device, "Light or gate");
                var action = replacement ? "Use this source for " + equipmentEdited : "Set up addition";
                var tip = replacement ? "Keep this addition's ID and placement. Preview, then click Apply."
                    : "Open the form for this equipment. Preview, then click Apply to add it to this crossing.";
                void DrawSource(UIPanelBuilder sourceBuilder) {
                    FieldLabel(sourceBuilder, Breakable(name)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
                    PlainLabel(sourceBuilder, capability);
                }
                IConfigurableElement Setup(UIPanelBuilder actionBuilder) =>
                    Button(actionBuilder, action, () => UseSource(session, source, replacement)).Inactive(wait != null)
                        .Tooltip(action, CommandBand.Tooltip(tip, wait));
                if (replacement) {
                    DrawSource(builder);
                    Setup(builder).RectTransform.TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.NoWrap);
                } else builder.HStack(row => {
                    var description = row.VStack(DrawSource);
                    var layout = description.GetComponent<UnityEngine.UI.LayoutElement>() ?? description.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                    layout.minWidth = layout.preferredWidth = 0;
                    layout.flexibleWidth = 1;
                    layout.layoutPriority = 2;
                    FitButton(Setup(row), action);
                });
            }
        }

        string EquipmentKind => equipmentSource?.IsDefinition == true ? "bell" : "light or gate";
        void DrawEquipmentForm(UIPanelBuilder builder) {
            var block = EditBlock();
            var bell = equipmentSource.IsDefinition;
            Section(builder, equipmentEdited != null ? "Edit addition" : bell ? AddBell : AddLightOrGate, divider: false);
            PlainLabel(builder, Breakable(equipmentSourceLabel ?? equipmentLabel));
            if (equipmentRefusal != null) {
                builder.AddLabel(Tint(Red, "Not built: " + CommandBand.Sentence(equipmentRefusal)));
                Button(builder, ReplacementEquipmentSource, () => OpenEquipmentSources(EquipmentSourceList.Replacement)).Inactive(block != null)
                    .Tooltip(ReplacementEquipmentSource, CommandBand.Tooltip("Choose another source for this addition.", block));
            }
            FieldLabel(builder, "Equipment ID");
            if (block != null) Line(builder, Literal(equipmentFields[0] ?? ""), "Equipment ID", block, 30);
            else {
                var idInput = builder.AddInputField(equipmentFields[0] ?? "", value => EquipmentFieldChanged(0, value));
                var field = idInput.GetComponent<TMP_InputField>();
                FreeText(field);
                field.onValueChanged.AddListener(value => { EquipmentFieldChanged(0, value); FieldsChanged(); });
                idInput.Tooltip("Equipment ID", "Enter an ID unique in this mod's scene patch file. Use letters, digits, '.', '_', or '-'.");
            }
            ValueRow(builder, "Position", "m", new[] { "X", "Y", "Z" }, equipmentFields, 1, block,
                bell ? "The bell's position in map coordinates. Its sound comes from this position." : "The copy's position in map coordinates.",
                column => true, freeText: true, changed: EquipmentFieldChanged);
            ValueRow(builder, "Rotation", "°", new[] { "X", "Y", "Z" }, equipmentFields, 4, block,
                bell ? "The bell's sound has no direction." : "The copy's rotation in degrees.", column => true, freeText: true, changed: EquipmentFieldChanged);
        }

        Act[] EquipmentEditorActs(string block) {
            var identity = selected.Identity;
            var session = attachment.Session;
            IReadOnlyList<EquipmentEntry> entries;
            try { entries = session.EquipmentEntries(identity); }
            catch { entries = Array.Empty<EquipmentEntry>(); }
            string RemovalId() => (equipmentFields[0] ?? "").Trim();
            string RemoveBlock() => block ?? (entries.Any(e => e.Addition.Id == RemovalId()) ? null : "This addition is not in this mod's scene patch file.");

            var preview = Slot("Preview", "Preview this addition.", block, () => {
                var value = ParseEquipment(out var problem);
                if (value == null) {
                    RefuseEquipmentPreview(CommandBand.Sentence(problem), RemovalId().Length == 0 ? null : Amber);
                } else PrepareEquipment(session, identity, value, null);
            });
            var apply = Typed(Slot("Apply", "Apply the previewed change.", block, () => {
                var ready = preparedEquipment;
                if (ready == null) return;
                var id = ready.Addition?.Id ?? ready.RemoveId;
                var target = ready.SourceName + " (" + id + ")";
                var removal = ready.RemoveId != null;
                void ApplyEquipment() => Edit(EquipmentPlace, EquipmentPlace, (edit, inspection) => {
                    if (ready.DraftRevision != equipmentDraftRevision || ready.ChangeKey != ChangeStamp())
                        throw new InvalidOperationException("The equipment draft or Map Editor history changed after the preview.");
                    return removal ? edit.RemoveEquipment(identity, id, inspection) : edit.AddEquipment(identity, ready.Addition, inspection);
                }, consumes: true, completed: ok => {
                    if (!ok) {
                        preparedEquipment = null;
                        SetConnectionsApplyFailure(ready.Operation, target);
                        return;
                    }
                    var result = removal ? "removed" : ready.Operation == "add" ? "added" : "updated";
                    LeaveConnectionsEditor();
                    equipmentAdditionsOpen = true;
                    SetConnectionsStatus("Apply " + result + " " + target + ".", Green);
                });
                if (removal) ConfirmConnectionsDiscard(ApplyEquipment, apply: true); else ApplyEquipment();
            }), () => block ?? (preparedEquipment == null ? "Click Preview first." : null));
            if (equipmentEdited == null && !entries.Any(e => e.Addition.Id == RemovalId())) return new[] { preview, apply };
            var remove = Typed(Slot("Remove", "Preview removing this addition. Apply removes it from the crossing.", null,
                () => PrepareEquipment(session, identity, null, RemovalId())), RemoveBlock);
            return new[] { preview, apply, remove };
        }

        IEnumerable<string> EquipmentPreviewDetails => preparedEquipment?.Details;
        void RefuseEquipmentPreview(string reason, string tone) {
            preparedEquipment = null;
            feedback.Refuse(EquipmentPlace, "Equipment preview", reason);
            SetConnectionsStatus(reason, tone);
        }
        OwnedEquipment[] EquipmentCopies() => selected?.Handle is GameObject crossing && crossing != null
            ? OwnedEquipment.At(crossing).ToArray() : Array.Empty<OwnedEquipment>();

        static OwnedEquipment AddedWrapper(EquipmentAddition item, IEnumerable<OwnedEquipment> copies) =>
            copies.FirstOrDefault(copy => copy.Scope == item.Scope && copy.Id == item.Id && SameEquipmentSource(copy.Source, item.Source));
        static string EquipmentSourceName(EquipmentAddition item, IEnumerable<OwnedEquipment> copies, IEnumerable<SourceCandidate> candidates) =>
            AddedWrapper(item, copies)?.SourceName ?? InventoryPresentationState.EquipmentSourceName(item.Source, candidates);
        static string EquipmentDisplayName(EquipmentAddition item, IEnumerable<OwnedEquipment> copies, IEnumerable<SourceCandidate> candidates) =>
            AddedWrapper(item, copies)?.DisplayName ?? InventoryPresentationState.EquipmentSourceName(item.Source, candidates);
        static string EquipmentEntryName(EquipmentEntry entry, IEnumerable<OwnedEquipment> copies, IEnumerable<SourceCandidate> candidates) {
            var item = entry.Built ?? entry.Addition;
            return AddedWrapper(item, copies)?.DisplayName
                ?? (entry.Built == null ? InventoryPresentationState.UnbuiltEquipmentName(item, candidates) : InventoryPresentationState.EquipmentSourceName(item.Source, candidates));
        }
    }
}
