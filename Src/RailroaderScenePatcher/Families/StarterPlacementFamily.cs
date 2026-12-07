// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Progression;
using Game.State;
using Helpers;
using Model;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Native operations and inventory registration for the Starter placement marker family.
    internal sealed class StarterPlacementFamily : TrackMarkerWorld, IStarterPlacementWorld {
        const string GroupSwitchesMarker =
            "The track group switches the starter placement marker on and off. The patcher can't edit this marker";
        const string NoTrack = "No track at that location.";

        StarterSetups setups;
        int setupsFrame = -1;

        public override FamilyId FamilyId => FamilyId.StarterPlacement;
        public override bool RegisterEarly => true;
        public override bool MovesGroundMasks => false;
        protected override bool AllowStarterScope => true;

        StarterPlacementFamily(bool checkPrerequisites) : base(checkPrerequisites) { }

        internal new static StarterPlacementFamily Descriptor() => new StarterPlacementFamily(checkPrerequisites: false);

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new StarterPlacementFamily(checkPrerequisites: true) { KnownReferrers = context.KnownReferrers };
            return new StarterPlacementScene(world, Capability.Unchecked);
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            details.Structure = Structure;
            details.Operations = StarterPlacements.Operations;
        }

        // The setups read once per frame; a marker check reads them fresh.
        public StarterSetups Setups() {
            if (MarkerCheckScope.Active) return StarterSetupReader.Read(MarkerCheckScope.Visible);
            if (setupsFrame == Time.frameCount && setups != null) return setups;
            try {
                setups = StarterSetupReader.ReadLoaded();
            } catch (Exception e) {
                setups = StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true));
            }
            setupsFrame = Time.frameCount;
            return setups;
        }

        protected override bool Belongs(GameObject g) {
            if (g.GetComponent<TrackCurveMeshBuilder>() != null) return false;
            var m = g.GetComponent<TrackMarker>();
            return m != null && Setups().Use(m) == StarterUse.Used;
        }

        public object Marker(object target) => MarkerOf(target);

        public void SetWreck(StarterCarPlacement placement, bool value) {
            var handle = placement?.Handle ?? throw new InvalidOperationException("The game's car placement is unavailable");
            if (!(handle is SetupDescriptor.CarPlacement carPlacement)) {
                var expected = typeof(SetupDescriptor.CarPlacement).FullName;
                throw new InvalidOperationException($"The car placement has an unexpected type. Expected {expected}");
            }
            setupsFrame = -1;
            carPlacement.wreck = value;
        }

        public TrackLocation PlacementLocation(object marker) => marker is Component c && c != null ? Location(c.gameObject) : null;

        public override string PatternProblem(object target) {
            var go = target as GameObject;
            if (!MarkerCheckScope.Visible(go)) return "The starter placement marker's scene isn't loaded";
            var shapeRefusal = MarkerRefusals.GenericShape(go, out var m);
            if (shapeRefusal != null) return shapeRefusal.Detail;
            bool OwnReference(object owner, string field) => MarkerRefusals.IsOwnTrackPosition(go, owner, field);
            var refusal = MarkerRefusals.Consumers(go, m, CurrentReferrers(), null, OwnReference,
                groupActivityRefusal: GroupSwitchesMarker,
                setupCheck: SetupRefusal);
            return refusal?.Detail;
        }

        Refusal SetupRefusal(TrackMarker marker) {
            if (Setups().Use(marker) == StarterUse.Used) return null;
            return new Refusal(RefusalCode.Structure, StarterPlacements.NoReader);
        }

        public double CutLength(IReadOnlyList<string> cars) {
            var built = StateManager.DescriptorsForIdentifiers(cars.ToArray());
            return ConsistLength.OfDescriptors(built);
        }

        // Runs one step of the track walk and turns each failure into the reason the placement shows.
        static T Walk<T>(Func<T> step) {
            try {
                return step();
            } catch (StarterTrackException) {
                throw;
            } catch (EndOfTrack) {
                throw new StarterTrackException("Not enough track.");
            } catch (SwitchAgainstMovement) {
                throw new StarterTrackException("Switch lined against.");
            } catch (Exception e) {
                throw new StarterTrackException($"The patcher couldn't trace the track for car placement: {e.Message}");
            }
        }

        static TrackSegment Segment(string id) => Walk(() => Graph().GetSegment(id));

        static Location NativeLocation(TrackLocation at) {
            var segment = Segment(at.Segment) ?? throw new StarterTrackException(NoTrack);
            var end = at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            return Walk(() => new Location(segment, (float)at.Distance, end));
        }

        static TrackLocation Of(Location native) => Walk(() => {
            var segment = native.segment ?? throw new StarterTrackException(NoTrack);
            return new TrackLocation(segment.id, End(native.end), native.distance);
        });

        public TrackLocation Move(TrackLocation from, double distance) {
            var start = NativeLocation(from);
            var moved = Walk(() => Graph().LocationByMoving(start, (float)distance, true, false));
            return Of(moved);
        }

        public string Unplaceable(TrackLocation at) {
            var segment = Segment(at.Segment);
            if (segment == null) return NoTrack;
            return Walk(() => segment.Available) ? null : "Track not available.";
        }

        public double[] Position(TrackLocation at) {
            var native = NativeLocation(at);
            var p = Walk(() => Graph().GetPosition(native));
            var sum = p.x + p.y + p.z;
            if (Single.IsNaN(sum) || Single.IsInfinity(sum))
                throw new StarterTrackException($"The track has no finite position at {at.Display}.");
            return new double[] { p.x, p.y, p.z };
        }
    }
}
