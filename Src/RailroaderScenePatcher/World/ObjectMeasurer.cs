// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The geometry of one object that no camera changes: the boxes its frame is built from. Valid until the object
    // moves, the origin shifts, or its refresh beat comes round.
    internal sealed class ObjectGeometry {
        internal ObjectMarkingPiece Piece;
        // A reading was postponed, so the boxes are not complete.
        internal bool Waits;
        // A part of the object moves while the game runs.
        internal bool Moves;
        // The mesh renderers that are hidden and have no known box.
        internal int Unseen;
        internal int Until;
        internal Vector3 Position;
        internal Vector3 Scale;
        internal Vector3 Origin;
        internal Vector3 Anchor;
        internal Quaternion Rotation;

        internal bool Holds(GameObject go, Vector3 origin, Vector3 anchor) {
            if (Time.frameCount >= Until || origin != Origin || anchor != Anchor) return false;
            var t = go.transform;
            return t.position == Position && t.rotation == Rotation && t.lossyScale == Scale;
        }
    }

    // Measures the geometry of objects and keeps it between passes.
    internal sealed class ObjectMeasurer {
        // Beyond this distance from the camera an object that is not measured yet counts by its position alone.
        internal const float MeasureRange = 500f;
        // Kept by object and not by candidate, because each repaint and click makes new candidates.
        const int KeptObjects = 20000;
        const float EmptyBoxSize = .000001f;
        // The frames of crossing pads are not cut at the ground: pads lie in the ballast.
        static readonly HashSet<string> PadFamilies = new HashSet<string>(StringComparer.Ordinal) { "Crossing pad marker", "Crossing pad" };

        readonly ObjectRenderers renderers;
        readonly ObjectPiles piles;
        readonly RendererKinds kinds;
        readonly GroundSurface ground;
        readonly RendererBoxes fittedBoxes;
        readonly KeptGeometry<ObjectGeometry> kept = new KeptGeometry<ObjectGeometry>(KeptObjects);
        // The box each renderer had, in its own space, when it was last shown. A hidden renderer has no bounds to read.
        readonly Dictionary<Renderer, WorldPoint[]> lastShownBoxes = new Dictionary<Renderer, WorldPoint[]>();

        // What one measurement carries from renderer to renderer.
        sealed class Measurement {
            internal SpatialCandidate Candidate;
            internal GameObject Object;
            // The ground the boxes are cut at; null for an object that keeps its whole shape below the ground.
            internal Func<double, double, double?> Ground;
            internal FrameCheckNotes Notes;
            internal readonly List<ObjectMarkingBox> Boxes = new List<ObjectMarkingBox>();
            internal int Unseen;
        }

        internal ObjectMeasurer(
            ReadPacing pacing, ObjectRenderers renderers, ObjectPiles piles, RendererKinds kinds, GroundSurface ground) {
            this.renderers = renderers;
            this.piles = piles;
            this.kinds = kinds;
            this.ground = ground;
            fittedBoxes = new RendererBoxes(pacing.Budget);
        }

        internal static bool IsPad(SceneObservation observation) => PadFamilies.Contains(observation.Family);

        // The geometry kept for the object, when it still holds.
        internal bool TryKept(SpatialCandidate candidate, GameObject go, Vector3 origin, out ObjectGeometry geometry) =>
            kept.TryGet(KeyOf(candidate, go), out geometry) && geometry.Holds(go, origin, candidate.Position);

        // Measures the object and keeps the result, unless it is incomplete or the object moves.
        internal ObjectGeometry MeasureAndKeep(SpatialCandidate candidate, GameObject go, Vector3 origin, FrameCheckNotes notes = null) {
            var geometry = Measure(candidate, go, origin, notes);
            var key = KeyOf(candidate, go);
            if (geometry.Waits || geometry.Moves) {
                kept.Remove(key);
            } else {
                kept.Keep(key, geometry);
            }
            return geometry;
        }

        internal ObjectGeometry Measure(SpatialCandidate candidate, GameObject go, Vector3 origin, FrameCheckNotes notes = null) {
            var listing = renderers.Of(go);
            if (candidate.Parts != null) listing = listing.Under(candidate.Parts);
            if (notes != null) notes.Renderers = listing.Renderers;
            var observation = candidate.Observation;
            var uncut = IsPad(observation) || NativeSceneObjects.OfferedOnlyByGroup(observation);
            var measurement = new Measurement { Candidate = candidate, Object = go, Notes = notes };
            if (!uncut) measurement.Ground = ground.At;
            var waits = !TryAddRendererBoxes(measurement, listing);
            if (waits) {
                measurement.Boxes.Clear();
            } else {
                AddPileBoxes(measurement);
            }
            var t = go.transform;
            var anchor = WorldSpace.Point(SceneCoordinates.ToScene(candidate.Position, origin));
            var framesWhole = SceneFamilies.FramesWhole(observation.Family);
            return new ObjectGeometry {
                Piece = ObjectMarkingGeometry.PieceOf(anchor, measurement.Boxes, WorldSpace.Basis(t), framesWhole),
                Waits = waits,
                Moves = listing.Moves,
                Unseen = measurement.Unseen,
                Until = ObjectCaches.RefreshFrame(go),
                Position = t.position,
                Rotation = t.rotation,
                Scale = t.lossyScale,
                Origin = origin,
                Anchor = candidate.Position
            };
        }

        internal void Forget() => kept.Clear();

        internal void Release() {
            lastShownBoxes.Clear();
            fittedBoxes.Clear();
        }

        internal void Prune() {
            ObjectCaches.PruneDestroyed(lastShownBoxes);
            kept.RemoveWhere(handle => !(handle is GameObject go) || go == null);
            fittedBoxes.Prune();
        }

        static MarkingKey KeyOf(SpatialCandidate candidate, GameObject go) =>
            new MarkingKey(go, candidate.Parts, candidate.UncutParts, candidate.Observation.Family);

        // False when a reading was postponed.
        bool TryAddRendererBoxes(Measurement measurement, RendererListing listing) {
            for (var index = 0; index < listing.Renderers.Length; index++) {
                var renderer = listing.Renderers[index];
                if (renderer == null) continue;
                if (!listing.Outlines[index]) {
                    measurement.Notes?.Skip(index, "it is switched off");
                    continue;
                }
                if (!TryAddBox(measurement, renderer, index)) return false;
            }
            return true;
        }

        // False when the renderer's box or kind was postponed. A renderer without a usable box adds none.
        bool TryAddBox(Measurement measurement, Renderer renderer, int index) {
            var notes = measurement.Notes;
            var shows = renderer.enabled && renderer.gameObject.activeInHierarchy;
            if (!fittedBoxes.Own(renderer, out var fitted, out var fittedFrom)) return false;
            notes?.Decide(index, $"The box for this drawing component was {RendererBoxes.Describe(fittedFrom)}.");
            var shownBounds = shows ? renderer.bounds : default;
            var shown = shows ? WorldSpace.BoxCorners(shownBounds) : null;
            if (shows && fitted == null) RememberShownBox(renderer, shown);
            lastShownBoxes.TryGetValue(renderer, out var lastShown);
            var toWorld = renderer.transform.localToWorldMatrix;
            WorldPoint InScene(WorldPoint local) => WorldSpace.Point(toWorld.MultiplyPoint3x4(WorldSpace.Vector(local)));
            var box = RendererOutlines.RendererBox(shows, shown, fitted, lastShown, InScene);
            if (box == null) {
                notes?.Skip(index, "it is hidden and its box is unknown");
                if (!kinds.TryRead(renderer, measurement.Object, out var hiddenKind)) return false;
                if (hiddenKind == ObjectMarkingBoxKind.Mesh) measurement.Unseen++;
                return true;
            }
            // Only a mesh renderer has a fitted box that turns with the object.
            var orientedWhileShown = renderer is MeshRenderer ? fitted : null;
            var oriented = shows ? orientedWhileShown : box.ToArray();
            var bounds = shows ? shownBounds : WorldSpace.BoundsOf(oriented);
            if (bounds.size.sqrMagnitude < EmptyBoxSize) {
                notes?.Skip(index, "its box is empty");
                return true;
            }
            if (!kinds.TryRead(renderer, measurement.Object, out var kind)) return false;
            var centre = WorldSpace.Point(bounds.center);
            var extents = WorldSpace.Point(bounds.extents);
            measurement.Boxes.Add(new ObjectMarkingBox($"#{index}", centre, extents, oriented, kind, GroundUnder(measurement, renderer)));
            return true;
        }

        // Null for a part that keeps its whole shape below the ground.
        static Func<double, double, double?> GroundUnder(Measurement measurement, Renderer renderer) {
            var uncutParts = measurement.Candidate.UncutParts;
            var staysWhole = uncutParts != null && ObjectRenderers.IsUnder(renderer, uncutParts);
            return staysWhole ? null : measurement.Ground;
        }

        void RememberShownBox(Renderer renderer, WorldPoint[] shown) {
            var toLocal = renderer.transform.worldToLocalMatrix;
            var local = new WorldPoint[shown.Length];
            for (var i = 0; i < shown.Length; i++) {
                local[i] = WorldSpace.Point(toLocal.MultiplyPoint3x4(WorldSpace.Vector(shown[i])));
            }
            lastShownBoxes[renderer] = local;
        }

        void AddPileBoxes(Measurement measurement) {
            foreach (var pile in piles.Of(measurement.Object)) {
                var oriented = ObjectPiles.Box(pile);
                if (oriented == null) continue;
                var bounds = WorldSpace.BoundsOf(oriented);
                var centre = WorldSpace.Point(bounds.center);
                var extents = WorldSpace.Point(bounds.extents);
                var name = $"pile {pile.name}";
                measurement.Boxes.Add(new ObjectMarkingBox(name, centre, extents, oriented, ObjectMarkingBoxKind.Mesh, measurement.Ground));
            }
        }
    }
}
