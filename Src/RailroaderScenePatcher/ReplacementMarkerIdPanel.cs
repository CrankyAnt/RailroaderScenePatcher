// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The replacement ID of a track marker, which repairs a duplicate marker ID: the Replacement marker ID section of the
    // Connections tab, the other scene markers that share the ID, and the repair offered with the duplicate explanation
    // on the Object tab.
    public sealed partial class PatcherBehaviour {
        const string MarkerIdPlace = "Marker ID";
        // The replacement ID field of the inspected marker.
        readonly string[] markerIdFields = { "" };
        // A generic track marker, or a milepost that is a mod object: an object that takes a replacement ID.
        bool IsGenericMarker => CommandBand.TakesMarkerId(selected?.Identity);
        // The ID the inspected marker holds now: read from the scene for a generic track marker, otherwise from the
        // inventory's binding line of the marker, so a marker that takes no replacement ID still shows its ID. Empty for
        // any other object.
        string CurrentMarkerId() {
            if (selected == null) return "";
            try { var read = attachment?.Session.MarkerIdOf(selected.Identity); if (read != null) return read; } catch { }
            return InventoryPresentationState.MarkerIdOf(selected) ?? "";
        }
        // The underlying ID of the inspected generic marker and the other scene markers that use it, read once per frame:
        // the users are a scan of every loaded marker and of the track graph, and one panel build asks several times.
        sealed class SharerReading { internal object Handle; internal int Frame; internal string Underlying; internal IReadOnlyList<string> Sharers; }
        SharerReading sharerReading;
        SharerReading ReadSharers() {
            var handle = selected?.Handle;
            if (sharerReading != null && ReferenceEquals(sharerReading.Handle, handle) && sharerReading.Frame == Time.frameCount) return sharerReading;
            var reading = new SharerReading { Handle = handle, Frame = Time.frameCount, Sharers = Array.Empty<string>() };
            if (IsGenericMarker && attachment != null) {
                try {
                    reading.Underlying = attachment.Session.UnderlyingMarkerId(selected.Identity);
                    if (reading.Underlying != null) reading.Sharers = attachment.Session.MarkerIdUsers(selected.Identity, reading.Underlying);
                } catch { }
            }
            return sharerReading = reading;
        }
        // The duplicate marker ID that the inspected generic marker's replacement ID repaired, or null.
        string RepairedMarkerId() {
            if (!IsGenericMarker || attachment == null) return null;
            try { return attachment.Session.RepairedMarkerId(selected.Identity); } catch { return null; }
        }
        bool HasMarkerIdValue(TargetIdentity identity) {
            try { return attachment != null && identity != null && attachment.Session.HasMarkerId(identity); } catch { return false; }
        }
        // Why the replacement ID is unavailable for the inspected object now, or null when it is offered.
        // The object's own reason comes first, as Supported edits names it; an object without a Replacement marker ID section, which
        // only the guided task reaches, takes no replacement ID for its family.
        string MarkerIdBlock() =>
            EditUnavailable(SupportedEdits.MarkerId) ?? (IsStarter ? StarterEditBlock() : EditBlock())
            ?? (IsGenericMarker ? null : CommandBand.MarkerIdUnavailable(selected?.Family, false, null, 0, false));
        // The Replacement marker ID section: the field with Set replacement ID and Clear replacement ID, then the scene markers that hold the underlying ID.
        // The section stays visible for every marker; for a marker that takes no replacement ID it is disabled with the reason.
        void DrawMarkerId(UIPanelBuilder builder) {
            var identity = selected.Identity;
            var reading = ReadSharers();
            var block = MarkerIdBlock();
            var current = CurrentMarkerId();
            Section(builder, "Replacement marker ID");
            ValueRow(builder, "Replacement ID", null, new[] { "ID" }, markerIdFields, 0, block,
                CommandBand.ReplacementIdTip, column => false, GenerateMarkerIdButton(markerIdFields, block, () => identity), freeText: true);
            // The instruction stands below the field while the field can be edited, here and in the guided task.
            if (block == null) PlainLabel(builder, CommandBand.ReplacementIdInstruction);
            builder.HStack(row => {
                var set = Button(row, CommandBand.SetMarkerId, ApplyMarkerId);
                Func<string> setReason = () => CommandBand.MarkerIdSetReason(block, markerIdFields[0], current);
                set.Inactive(setReason() != null);
                var provider = set.RectTransform.GetComponent<UI.Tooltips.UITooltipProvider>() ?? set.RectTransform.gameObject.AddComponent<UI.Tooltips.UITooltipProvider>();
                provider.DynamicTooltipInfo = () => new TooltipInfo("Set replacement marker ID", CommandBand.Tooltip("Give this marker the ID in the field. Its registration moves to the new ID. Every other holder of the old ID keeps its registration.", setReason()));
                typed.Add(() => { if (set.RectTransform != null) set.Inactive(setReason() != null); });
                var clear = CommandBand.ClearMarkerIdReason(IsStarter ? StarterEditBlock() : EditBlock() ?? (attachment?.Session.IsModObject(identity) == true ? ModObjects.KeepsMarkerId : null), HasMarkerIdValue(identity));
                Button(row, CommandBand.ClearMarkerId, () => Edit(MarkerIdPlace, "Clearing the marker ID value", (edit, inspection) => edit.SetMarkerId(identity, null, inspection)))
                    .Inactive(clear != null).Tooltip("Clear replacement marker ID", CommandBand.Tooltip("Clear this mod's replacement ID to return the marker to its underlying ID.", clear));
                row.Spacer();
            }).ChildrenKeepHeight().Height(RowHeight);
            if (reading.Underlying != null && reading.Sharers.Count != 0) {
                FieldLabel(builder, CommandBand.SharersCaption(reading.Underlying, current));
                DrawMarkerIdSharers(builder, reading.Sharers);
            }
        }
        // One line per other scene marker that holds the ID, with Select, which inspects it so that it can receive the
        // replacement ID instead. A registration that no listed object owns has no Select.
        void DrawMarkerIdSharers(UIPanelBuilder builder, IReadOnlyList<string> sharers) {
            foreach (var name in sharers) {
                var entry = SharerEntry(name);
                var shown = entry != null ? ReferenceReadout.Target(entry.Identity, ReferenceStatus.Observed)
                    : name == ReplacementMarkerIds.ForeignOwner ? name
                    : ReferenceReadout.TargetPath(name, TrackMarkerWorld.MarkerType, ReferenceStatus.Unverified);
                builder.HStack(row => {
                    // The name gives way, ending in an ellipsis, so that Select stays clear of the scroll bar.
                    Line(row, Literal(shown), "Scene marker", shown, RowHeight).EqualFlexibleWidth(0);
                    Button(row, "Select", () => SelectSharer(name)).Inactive(entry == null)
                        .Tooltip("Select scene marker", CommandBand.Tooltip("Inspect this scene marker. Its Connections tab can give it the replacement ID instead.",
                            entry != null ? null : name == ReplacementMarkerIds.ForeignOwner ? "This registration belongs to an object that isn't a scene marker." : "This scene marker isn't in the inventory. Click Refresh."));
                }).ChildrenKeepHeight().Height(RowHeight);
            }
        }
        // The object-list entry of a scene marker named by scene and path, or null.
        SceneObservation SharerEntry(string name) =>
            inventory?.Entries.FirstOrDefault(e => e.Identity.Component == TrackMarkerWorld.MarkerType && e.Identity.Scene + "/" + e.Identity.Path == name);
        // Inspects another holder as Select group and Select controller inspect their object: what the inspection was
        // doing ends first.
        void SelectSharer(string name) {
            var entry = SharerEntry(name);
            if (entry == null || !inventoryPresentation.CanSelect(inventory, entry)) return;
            CancelGizmo(); ClearSnap(); coverageCircuit = coverageAddition = null; CloseEquipmentForm();
            selected = inventoryPresentation.CurrentSelection(inventory, entry); ReadPlacement();
            inspectorTab.Value = ConnectionsTab;
        }
        // The random source of Generate.
        readonly System.Random markerIdRandom = new System.Random();
        // Generate at the right end of the Replacement ID caption, as the native Move button stands beside the Position
        // caption: it fills the field with a generated ID that the field keeps editable. Unavailable with the field.
        Action<UIPanelBuilder> GenerateMarkerIdButton(string[] fields, string block, Func<TargetIdentity> target) => row =>
            Button(row, CommandBand.GenerateMarkerId, () => GenerateMarkerId(fields, target())).Inactive(block != null)
                .Tooltip("Generate replacement ID", CommandBand.Tooltip(CommandBand.GenerateMarkerIdTip, block));
        void GenerateMarkerId(string[] fields, TargetIdentity target) {
            string reason = "no object is inspected. " + WindowGuidance.RefreshInventoryAndInspect, id = null;
            if (attachment != null && target != null) id = attachment.Session.GenerateMarkerId(target, markerIdRandom.Next, out reason);
            if (id == null) { feedback.Refuse(MarkerIdPlace, "Generate replacement ID", reason); return; }
            fields[0] = id;
            FieldsChanged();
        }
        void ApplyMarkerId() {
            var identity = selected.Identity;
            var id = markerIdFields[0];
            var reason = CommandBand.MarkerIdSetReason(null, id, CurrentMarkerId());
            if (reason != null) { feedback.Refuse(MarkerIdPlace, "Set marker ID", reason); return; }
            Edit(MarkerIdPlace, "Set marker ID " + id, (edit, inspection) => edit.SetMarkerId(identity, id, inspection), submitted: markerIdFields,
                actionReadout: status => "Set " + ReferenceReadout.Id(ReferenceKind.Marker, id, status));
        }
        // The duplicate explanation of a holder that can receive a replacement ID offers the repair, active or not: for
        // the inspected marker through its guided task and, beside it, through the Replacement marker ID section of its Connections
        // tab, and for each other scene marker that shares the ID through Select. A marker that has its replacement ID
        // keeps both buttons: the repair says it already has one, and the Connections tab changes or clears the ID. Set
        // ID on the Connections tab is available whenever that tab's Replacement marker ID section is, with its reason otherwise.
        void DrawDuplicateIdTasks(UIPanelBuilder builder) {
            var offers = CommandBand.OffersDuplicateRepair(selected?.Identity.Structure, selected?.DuplicateMarkerId == true);
            if (!CommandBand.ShowsDuplicateRepairs(selected?.Identity.Structure, offers, HasMarkerIdValue(selected?.Identity))) return;
            var reason = CommandBand.DuplicateRepairReason(offers, GuidedBlock(GuidedTaskKind.MarkerId), CurrentMarkerId());
            var section = MarkerIdBlock();
            builder.HStack(row => {
                Button(row, CommandBand.RepairDuplicateId, () => StartGuided(GuidedTaskKind.MarkerId)).Inactive(reason != null)
                    .Tooltip("Repair duplicate marker ID", CommandBand.Tooltip("Start a guided task that gives this marker a replacement ID.", reason));
                Button(row, CommandBand.SetIdOnConnections, () => inspectorTab.Value = ConnectionsTab).Inactive(section != null)
                    .Tooltip(CommandBand.SetIdOnConnections, CommandBand.Tooltip(CommandBand.SetIdOnConnectionsTip, section));
                row.Spacer();
            }).ChildrenKeepHeight().Height(RowHeight);
            var sharers = ReadSharers().Sharers;
            if (!offers || sharers.Count == 0) return;
            FieldLabel(builder, "Or give the replacement ID to");
            DrawMarkerIdSharers(builder, sharers);
        }
    }
}
