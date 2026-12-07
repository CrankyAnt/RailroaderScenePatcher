// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Drops from an edited modification every setting the edit changed to the value the object has without this mod,
    // within the tolerance of its field. Settings the edit didn't touch stay, even when they match that value.
    internal sealed class Normalisation {
        readonly JObject existing;
        readonly JObject value;
        readonly JObject result;
        readonly ObjectState state;
        readonly ObjectState under;

        Normalisation(JObject existing, JObject value, ObjectState state, ObjectState under) {
            this.existing = existing;
            this.value = value;
            this.state = state;
            this.under = under;
            result = (JObject)value.DeepClone();
        }

        // Returns value itself when nothing is dropped, and null when nothing is left.
        internal static JObject Of(JObject existing, JObject value, ObjectState under) {
            if (value == null || under == null) return value;
            ObjectState state;
            try {
                state = ModificationParser.Parse(value).State;
            } catch (InvalidOperationException) {
                return value;
            }
            return new Normalisation(existing, value, state, under).Run();
        }

        JObject Run() {
            DropActivity();
            DropMarkerId();
            DropPlacement();
            DropPadLength();
            DropTrackBinding();
            DropStarterSettings();
            DropConstructionSegments();
            DropNativeCircuits();
            if (PreservingJson.SameModification(result, value)) return value;
            return ModificationJson.IsEmpty(result) ? null : result;
        }

        static bool Changed(JToken was, JToken now) => now != null && !PreservingJson.SameValue(was, now);

        bool ChangedMember(string member) => Changed(existing?[member], value[member]);

        void DropActivity() {
            var matches = state.Active.HasValue && under.Active == state.Active;
            if (ChangedMember("active") && matches) result.Remove("active");
        }

        void DropMarkerId() {
            var matches = state.MarkerId != null && under.MarkerId == state.MarkerId;
            if (ChangedMember(ReplacementMarkerIds.Member) && matches) result.Remove(ReplacementMarkerIds.Member);
        }

        void DropPlacement() {
            // Mod objects have no underlying placement, so they always retain theirs.
            if (value[ModObjects.SourceMember] != null || !ChangedMember("placement")) return;
            var placement = state.Placement;
            var isFixed = placement != null && placement.Following == null;
            if (isFixed && PlacementTolerance.SamePlacement(placement, under.Placement)) result.Remove("placement");
        }

        void DropPadLength() {
            var matches = state.PadLength != null && state.PadLength == under.PadLength;
            if (ChangedMember(CrossingPadScene.LengthMember) && matches) result.Remove(CrossingPadScene.LengthMember);
        }

        void DropTrackBinding() {
            var relationships = result["relationships"] as JObject;
            if (relationships == null) return;
            if (!Changed(existing?["relationships"]?["trackMarker"], relationships["trackMarker"])) return;
            var matches = state.Marker != null && under.Marker != null && MarkerBinding.Same(state.Marker, under.Marker);
            if (matches) DropRelationship(relationships, "trackMarker");
        }

        void DropStarterSettings() {
            var starter = result["starterPlacement"] as JObject;
            if (starter == null) return;
            var was = existing?["starterPlacement"];
            if (Changed(was?["track"], starter["track"]) && SameStarterTrack()) starter.Remove("track");
            if (Changed(was?["wreck"], starter["wreck"]) && SameStarterWreck()) starter.Remove("wreck");
            var setsSomething = starter.Properties().Any(p => p.Name != "setup");
            if (!setsSomething) result.Remove("starterPlacement");
        }

        bool SameStarterTrack() {
            var track = state.Starter?.Track;
            var underlyingTrack = under.Starter?.Track;
            return track != null && underlyingTrack != null && MarkerBinding.Same(track, underlyingTrack);
        }

        bool SameStarterWreck() => state.Starter?.Wreck != null && under.Starter?.Wreck == state.Starter.Wreck;

        void DropConstructionSegments() {
            var relationships = result["relationships"] as JObject;
            if (relationships == null) return;
            if (!Changed(existing?["relationships"]?["constructionSegments"], relationships["constructionSegments"])) return;
            var matches = state.Segments != null && under.Segments != null && ConstructionSegments.Same(state.Segments, under.Segments);
            if (matches) DropRelationship(relationships, "constructionSegments");
        }

        // A native circuit set to its own native spans is dropped. Tracks that replace a detach stay, because only
        // clearing the circuit reverts a detach.
        void DropNativeCircuits() {
            var relationships = result["relationships"] as JObject;
            var coverage = relationships?["crossingCoverage"] as JObject;
            if (!(coverage?["circuits"] is JObject circuits) || state.Coverage == null || under.Coverage == null) return;
            foreach (var circuit in circuits.Properties().ToList()) {
                if (SetToNativeSpans(circuit)) circuit.Remove();
            }
            if (!circuits.HasValues) coverage.Remove("circuits");
            if (!coverage.HasValues) relationships.Remove("crossingCoverage");
            if (!relationships.HasValues) result.Remove("relationships");
        }

        bool SetToNativeSpans(JProperty circuit) {
            var was = existing?["relationships"]?["crossingCoverage"]?["circuits"]?[circuit.Name];
            if (!Changed(was, circuit.Value)) return false;
            var wasDetached = PreservingJson.SameValue((was as JObject)?["detach"], true);
            if (wasDetached) return false;
            return CircuitCoverage.CoversNativeTrack(state.Coverage[circuit.Name], under.Coverage[circuit.Name]);
        }

        void DropRelationship(JObject relationships, string relation) {
            relationships.Remove(relation);
            if (!relationships.HasValues) result.Remove("relationships");
        }
    }
}
