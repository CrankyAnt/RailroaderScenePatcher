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
        internal const string Move = "Move", Rotate = "Rotate", Follow = "Follow a track", Activity = "Activity",
            Binding = "Set track binding", PadLength = "Set pad length", MarkerId = "Set replacement marker ID",
            Coverage = "Edit crossing coverage", BellSound = "Set crossing bell sound",
            Segments = "Set construction segments", TrackLocation = "Set track location", Wreck = "Set whether the cars start derailed";
        internal sealed class Edit {
            internal Edit(string key, string name, Refusal refusal) {
                Key = key;
                Name = name;
                Code = refusal?.Code ?? RefusalCode.None;
                Reason = EditReasons.Shown(refusal);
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
            // Set when the inspected identity now matches more than one loaded object: no edit can single it out.
            internal Refusal SharedTarget { get; set; }
            internal string StartersError { get; set; }
            internal bool? HoldsConstructionSegments { get; set; }
        }
        // A crossing controller switched off mid-cycle can leave its gates down; pads and grouped markers leave the track when
        // disabled and join it when enabled (Track/TrackMarker.cs OnDisable and OnEnable). The reason names the direction the
        // Activity action offers.
        internal const string CrossingNoActivity = "Disabling it can leave its gates down",
            CrossingObjectActivity = "Disabling it would take its crossing pads off the track",
            MarkerActivity = "Disabling it would take its track markers off the track",
            CrossingObjectEnable = "Enabling it would put its crossing pads on the track",
            MarkerEnable = "Enabling it would put its track markers on the track";
        internal static bool EditsBinding(string structure) => FamilyDescriptors.ByStructure(structure)?.HoldsBinding == true;
        internal static bool HoldsBinding(FamilyId family) => FamilyDescriptors.ById(family)?.HoldsBinding == true;
        internal static bool HoldsBinding(string family) => FamilyDescriptors.ByName(family)?.HoldsBinding == true;
        internal static bool FollowsGroup(SceneObservation entry) => entry != null && entry.Bindings.Any(b =>
            b.IndexOf("follows track group", StringComparison.OrdinalIgnoreCase) >= 0
            || b.IndexOf("targetActiveFollowsTrackGroup=True", StringComparison.OrdinalIgnoreCase) >= 0);
        internal static bool HoldsSegments(SceneObservation entry, Live live = null) =>
            entry != null && (entry.Identity.Structure == ConstructionSceneryScene.Structure
                || entry.Identity.Structure == SceneObjects.Structure && (live?.HoldsConstructionSegments
                    ?? entry.ConnectionReferences.Any(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)));

        internal static IReadOnlyList<Edit> Of(SceneObservation entry, Live live = null) {
            if (entry == null) return Array.Empty<Edit>();
            var structure = entry.Identity.Structure;
            var starter = structure == StarterPlacementScene.Structure;
            var editable = CommandBand.EditableStructure(structure) && live?.Present != false;
            var coverage = CommandBand.EditsCoverage(entry.Identity);
            var whole = coverage || structure == CrossingObjectScene.Structure;
            var controller = structure == ConstructionSceneryScene.Structure;
            var own = live?.Present == false ? new Refusal(RefusalCode.Scene)
                : !editable ? entry.Refusal ?? (String.IsNullOrWhiteSpace(entry.Operations)
                    ? new Refusal(RefusalCode.State) : new Refusal(RefusalCode.Structure, entry.Operations))
                : live?.SharedTarget;
            var move = own ?? live?.WholeMoveReason
                ?? (structure == CrossingPadScene.Structure ? new Refusal(RefusalCode.PadFollowsTrack) : null);
            var edits = new List<Edit> {
                new Edit(Move, Move, move),
                new Edit(Rotate, Rotate, move),
                new Edit(Follow, Follow, move),
            };
            var enabled = live?.Enabled ?? entry.Enabled;
            edits.Add(new Edit(Activity, enabled ? "Disable" : "Enable",
                own ?? (controller ? new Refusal(RefusalCode.ControllerNoActivity) : coverage ? new Refusal(RefusalCode.CrossingNoActivity)
                    : whole ? new Refusal(enabled ? RefusalCode.CrossingObjectActivity : RefusalCode.CrossingObjectEnable) : null)
                ?? ForEnable(live?.ActivitySwitched, enabled) ?? (enabled ? live?.DisableProblem : null)
                ?? CommandBand.ActivityRefusal(!enabled, FollowsGroup(entry))));
            if (starter) {
                edits.Add(new Edit(TrackLocation, TrackLocation, (Refusal)null));
                edits.Add(new Edit(MarkerId, MarkerId, live?.MarkerIdReason));
                var readers = entry.Bindings.Where(b => b.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal)).ToArray();
                edits.Add(new Edit(Wreck, Wreck, CommandBand.WreckRefusal(live?.StartersError, readers)));
                return InScene(WithDuplicate(edits, entry, live), live);
            }
            if (HoldsSegments(entry, live)) {
                edits.Add(new Edit(Segments, Segments, (Refusal)null));
                return InScene(WithDuplicate(edits, entry, live), live);
            }
            if (coverage) {
                edits.Add(new Edit(Coverage, Coverage, (Refusal)null));
                edits.Add(new Edit(BellSound, BellSound, live?.BellSoundReason));
            }
            if (HoldsBinding(entry.FamilyId)) {
                var binding = editable && EditsBinding(structure) ? null
                    : own ?? entry.Refusal ?? new Refusal(RefusalCode.Structure, entry.Operations);
                edits.Add(new Edit(Binding, Binding, binding));
            }
            if (structure == CrossingPadScene.Structure) edits.Add(new Edit(PadLength, PadLength, own));
            if (EditsBinding(structure))
                edits.Add(new Edit(MarkerId, MarkerId,
                    own ?? (CommandBand.TakesMarkerId(entry.Identity) ? live?.MarkerIdReason : new Refusal(RefusalCode.Replacement))));
            return InScene(WithDuplicate(edits, entry, live), live);
        }
        // An object holding track markers can't be enabled either; its refusal then gives the reason for Enable.
        static Refusal ForEnable(Refusal refusal, bool enabled) =>
            !enabled && refusal?.Code == RefusalCode.MarkerActivity ? new Refusal(RefusalCode.MarkerEnable, refusal.Detail) : refusal;
        // Duplicate is decided for every family by DuplicateState, which holds the rule and cites the risk of each refusal;
        // live carries the reason that also weighs the families the object holds.
        static List<Edit> WithDuplicate(List<Edit> edits, SceneObservation entry, Live live) {
            var reason = live?.DuplicateReason ?? DuplicateState.ReasonRefusal(entry, null);
            edits.Add(new Edit(DuplicateState.Label, DuplicateState.Label, reason));
            return edits;
        }
        static IReadOnlyList<Edit> InScene(IReadOnlyList<Edit> edits, Live live) => live?.Present == false
            ? edits.Select(edit => new Edit(edit.Key, edit.Name, RefusalCode.Scene)).ToArray() : edits;
        internal static string ReasonOf(IEnumerable<Edit> edits, string key) => edits?.FirstOrDefault(edit => edit.Key == key)?.Reason;
        internal static string ModeReason(IEnumerable<Edit> edits, int mode) =>
            ReasonOf(edits, mode == CommandBand.FollowMode ? Follow : Move);
        // Numeric stays open when keepsNumeric is true so current values remain visible.
        internal static string ModeBlock(IEnumerable<Edit> edits, int mode, bool keepsNumeric) =>
            mode == CommandBand.NumericMode && keepsNumeric ? null : ModeReason(edits, mode);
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
