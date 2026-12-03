// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Shared rules for Object tab Supported edits and control tooltips, excluding transient session blocks.
    internal static class SupportedEdits {
        internal const string Move = "Move", Rotate = "Rotate", Follow = "Follow a track", Activity = "Activity", Binding = "Set track binding",
            PadLength = "Set pad length", MarkerId = "Set replacement marker ID", Coverage = "Edit crossing coverage", BellSound = "Set crossing bell sound",
            Segments = "Set construction segments", TrackLocation = "Set track location", Wreck = "Set Start derailed";
        internal sealed class Edit {
            internal Edit(string key, string name, Refusal refusal) {
                Key = key; Name = name;
                Code = refusal?.Code ?? RefusalCode.None;
                Reason = EditReasons.Short(refusal);
            }
            internal Edit(string key, string name, RefusalCode code) : this(key, name, Refusal.Of(code)) { }
            internal string Key { get; }
            internal string Name { get; }
            internal RefusalCode Code { get; }
            internal string Reason { get; }
        }
        internal sealed class Live {
            internal bool? Present { get; set; }
            internal bool? Enabled { get; set; }
            internal Refusal ActivitySwitched { get; set; }
            internal Refusal DisableProblem { get; set; }
            internal Refusal BellSoundReason { get; set; }
            internal Refusal DuplicateReason { get; set; }
            internal Refusal WholeMoveReason { get; set; }
            internal Refusal MarkerIdReason { get; set; }
            internal string StartersError { get; set; }
            internal bool? HoldsConstructionSegments { get; set; }
            internal BridgeKind? Bridge { get; set; }
        }
        internal const string CrossingNoActivity = "Its activity can't be edited";
        static readonly HashSet<string> MarkerStructures = new HashSet<string>(StringComparer.Ordinal) { CrossingPadScene.Structure, TrackMarkerScene.Structure, MilepostScene.Structure };
        internal static bool EditsBinding(string structure) => structure != null && MarkerStructures.Contains(structure);
        internal static bool HoldsBinding(FamilyId family) => family == FamilyId.TrackMarker || family == FamilyId.Milepost || family == FamilyId.CrossingPad;
        internal static bool HoldsBinding(string family) => HoldsBinding(SceneFamilies.Parse(family));
        internal static bool FollowsGroup(SceneObservation entry) => entry != null && entry.Bindings.Any(b => b.IndexOf("follows track group", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("targetActiveFollowsTrackGroup=True", StringComparison.OrdinalIgnoreCase) >= 0);
        internal static bool HoldsSegments(SceneObservation entry, Live live = null) =>
            entry != null && (entry.Identity.Structure == ConstructionSceneryScene.Structure
                || entry.Identity.Structure == SceneObjects.Structure && (live?.HoldsConstructionSegments ?? entry.ConnectionReferences.Any(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)));

        internal static IReadOnlyList<Edit> Of(SceneObservation entry, Live live = null) {
            if (entry == null) return Array.Empty<Edit>();
            var structure = entry.Identity.Structure;
            var starter = structure == StarterPlacementScene.Structure;
            var editable = CommandBand.EditableStructure(structure) && live?.Present != false;
            var coverage = CommandBand.EditsCoverage(entry.Identity);
            var whole = coverage || structure == CrossingObjectScene.Structure;
            var controller = structure == ConstructionSceneryScene.Structure;
            var equipment = structure == ExistingEquipmentScene.MastStructure || structure == ExistingEquipmentScene.BellStructure;
            var bridge = live?.Bridge ?? entry.Bridge;
            var own = live?.Present == false ? new Refusal(RefusalCode.Scene)
                : starter ? new Refusal(RefusalCode.Starter, StarterPlacements.ObjectSettings)
                : !editable ? (entry.Refusal ?? (String.IsNullOrWhiteSpace(entry.Operations) ? new Refusal(RefusalCode.State) : new Refusal(RefusalCode.Structure, entry.Operations)))
                : null;
            var move = own ?? live?.WholeMoveReason
                ?? (structure == CrossingPadScene.Structure ? new Refusal(RefusalCode.PadFollowsTrack)
                    : controller ? new Refusal(RefusalCode.ControllerNoPlacement) : null);
            var edits = new List<Edit> {
                new Edit(Move, Move, move),
                new Edit(Rotate, Rotate, move ?? CommandBand.RotationRefusal(structure)),
                new Edit(Follow, Follow, move ?? (structure == MilepostScene.Structure || equipment || whole || SceneObjectRules.FollowingRefusal(bridge) != null
                    ? new Refusal(RefusalCode.Fixed) : null)),
            };
            var enabled = live?.Enabled ?? entry.Enabled;
            edits.Add(new Edit(Activity, enabled ? "Disable" : "Enable",
                own ?? (controller ? new Refusal(RefusalCode.ControllerNoActivity) : whole ? new Refusal(RefusalCode.CrossingNoActivity) : null)
                ?? live?.ActivitySwitched ?? (enabled ? live?.DisableProblem : null)
                ?? CommandBand.ActivityRefusal(!enabled, FollowsGroup(entry))));
            if (starter) {
                edits.Add(new Edit(TrackLocation, TrackLocation, (Refusal)null));
                edits.Add(new Edit(MarkerId, MarkerId, live?.MarkerIdReason));
                edits.Add(new Edit(Wreck, Wreck, CommandBand.WreckRefusal(live?.StartersError, entry.Bindings.Where(b => b.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal)).ToArray())));
                return InScene(edits, live);
            }
            if (HoldsSegments(entry, live)) { edits.Add(new Edit(Segments, Segments, (Refusal)null)); return InScene(edits, live); }
            if (coverage) {
                edits.Add(new Edit(Coverage, Coverage, (Refusal)null));
                edits.Add(new Edit(BellSound, BellSound, live?.BellSoundReason));
            }
            if (HoldsBinding(entry.FamilyId)) edits.Add(new Edit(Binding, Binding, editable && EditsBinding(structure) ? null : own ?? entry.Refusal ?? new Refusal(RefusalCode.Structure, entry.Operations)));
            if (structure == CrossingPadScene.Structure) edits.Add(new Edit(PadLength, PadLength, own));
            if (EditsBinding(structure))
                edits.Add(new Edit(MarkerId, MarkerId, own ?? (CommandBand.TakesMarkerId(entry.Identity) ? live?.MarkerIdReason : new Refusal(RefusalCode.Replacement))));
            if (ListsDuplicate(entry))
                edits.Add(new Edit(DuplicateState.Label, DuplicateState.Label, live?.DuplicateReason ?? DuplicateState.ReasonRefusal(entry, null)));
            return InScene(edits, live);
        }
        internal static bool ListsDuplicate(SceneObservation entry) =>
            entry.FamilyId == FamilyId.CrossingMast || entry.FamilyId == FamilyId.CrossingController;
        static IReadOnlyList<Edit> InScene(IReadOnlyList<Edit> edits, Live live) => live?.Present == false
            ? edits.Select(edit => new Edit(edit.Key, edit.Name, RefusalCode.Scene)).ToArray() : edits;
        internal static string ReasonOf(IEnumerable<Edit> edits, string key) => edits?.FirstOrDefault(edit => edit.Key == key)?.Reason;
        internal static string ModeReason(IEnumerable<Edit> edits, int mode) => ReasonOf(edits, mode == CommandBand.FollowMode ? Follow : Move);
        // Numeric stays open when keepsNumeric is true so current values remain visible.
        internal static string ModeBlock(IEnumerable<Edit> edits, int mode, bool keepsNumeric) => mode == CommandBand.NumericMode && keepsNumeric ? null : ModeReason(edits, mode);
        static readonly int[] AllModes = { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode };
        internal static string WholeMoveRefusal(SceneObservation entry, string moveReason = null) =>
            CommandBand.NotEditableAsGroup(entry?.InspectionOnly);
        internal static IReadOnlyList<int> PlacementModes(SceneObservation entry, string moveReason = null) =>
            WholeMoveRefusal(entry, moveReason) != null ? Array.Empty<int>() : AllModes;
        internal static IReadOnlyList<string> Lines(IReadOnlyList<Edit> edits) {
            var lines = new List<string>();
            var available = edits.Where(edit => edit.Reason == null).Select(edit => edit.Name).ToArray();
            if (available.Length != 0) lines.Add("Available: " + String.Join(", ", available));
            var unavailable = edits.Where(edit => edit.Reason != null).GroupBy(edit => edit.Reason.TrimEnd('.')).ToArray();
            if (unavailable.Length != 0) lines.Add("Unavailable:");
            foreach (var group in unavailable)
                lines.Add("• " + group.Key + ": " + String.Join(", ", group.Select(edit => edit.Name)));
            return lines;
        }
    }
}
