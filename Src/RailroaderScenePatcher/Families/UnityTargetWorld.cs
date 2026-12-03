// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Shared Mod-side base for placement-and-activity families implementing ITargetWorld<TObservation> and IModFamily:
    // owns map IDs, loaded-scene checks, resolution, inventory observation wiring, coordinate conversion with
    // round-trip verification, root state reads, activity and disable-refusal delegation, and common component checks.
    internal abstract class UnityTargetWorld<TObservation> : ITargetWorld<TObservation>, IModFamily {
        public abstract FamilyId FamilyId { get; }
        public abstract string Structure { get; }
        public abstract string UnavailableLogPrefix { get; }
        public virtual bool MovesGroundMasks => true;

        protected abstract string DependencyText { get; }
        protected abstract string OperationsText { get; }
        protected virtual bool KeepStructureWhenRefused => false;
        protected virtual string ExpectedComponent => null;
        protected virtual string MissingTargetMessage => "The target object no longer exists.";
        protected virtual bool FloatingOriginOnly => false;
        protected virtual bool UsesGroupActivity => false;
        protected virtual bool SyncPhysics => true;

        public abstract SceneTargetHandler CreateHandler(GroundMasks groundMasks);
        protected abstract bool MatchesTarget(GameObject go);
        protected abstract Refusal CheckTarget(GameObject go);
        protected abstract TObservation ObserveObject(GameObject go);

        protected virtual void AfterPreflight(GameObject go) { }
        protected virtual void AfterSetPlacement(GameObject go) { }

        public void Observe(GameObject target, Action<Action> read, FamilyObservationDetails details) {
            if (DependencyText != null) details.Dependencies.Add(DependencyText);
            Refusal refusal = null;
            read(() => refusal = CheckTarget(target));
            details.Refusal = refusal;
            details.Structure = refusal == null || KeepStructureWhenRefused ? Structure : null;
            details.Operations = refusal == null ? OperationsText : CommandBand.NotEditable(refusal.Detail);
        }

        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

        public IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (ExpectedComponent != null && identity.Component != ExpectedComponent) return Array.Empty<object>();
            return BoardScene.LoadedAt(identity.Scene, identity.Path).Where(g => Loaded(g) && MatchesTarget(g)).Cast<object>().ToArray();
        }

        public void Preflight(object target) {
            var go = target as GameObject;
            var refusal = CheckTarget(go);
            if (refusal != null) throw new RefusalException(refusal);
            AfterPreflight(go);
        }

        public TObservation Observe(object target) => ObserveObject(RequireObject(target));

        public virtual void SetPlacement(object target, Placement placement) {
            var go = RequireObject(target);
            var map = new Vector3(Checked(placement.Position[0]), Checked(placement.Position[1]), Checked(placement.Position[2]));
            var rotation = new Quaternion(Checked(placement.Rotation[0]), Checked(placement.Rotation[1]), Checked(placement.Rotation[2]), Checked(placement.Rotation[3]));
            if (Math.Abs(Quaternion.Dot(rotation, rotation) - 1f) > 0.001f)
                throw new InvalidOperationException("Rotation must be a unit quaternion.");
            var moves = FloatingOriginOnly || NativeInventory.MovesWithOrigin(go.transform);
            var scene = FloatingOriginOnly ? SceneCoordinates.CheckedScene(map) : NativeInventory.ScenePosition(map, moves);
            var roundTrip = FloatingOriginOnly ? SceneCoordinates.CheckedMap(scene) : NativeInventory.MapPosition(scene, moves);
            if ((roundTrip - map).sqrMagnitude > 0.0001f)
                throw new InvalidOperationException("Converting the position to scene coordinates and back changed the map coordinates.");
            go.transform.SetPositionAndRotation(scene, rotation);
            AfterSetPlacement(go);
            if (SyncPhysics) Physics.SyncTransforms();
        }

        public virtual void SetActive(object target, bool active) {
            var go = RequireObject(target);
            if (!UsesGroupActivity || !GroupWorld.SetActivity(go, active, false)) go.SetActive(active);
            if (SyncPhysics) Physics.SyncTransforms();
        }

        public virtual string DisableRefusal(object target) =>
            UsesGroupActivity ? GroupWorld.DisableProblem(target as GameObject) : null;

        protected GameObject RequireObject(object target) =>
            target as GameObject ?? throw new InvalidOperationException(MissingTargetMessage);

        protected ObjectState ReadRootState(GameObject go) {
            var t = go.transform;
            var position = FloatingOriginOnly ? SceneCoordinates.CheckedMap(t.position) : NativeInventory.MapPosition(t);
            var rotation = t.rotation;
            var active = UsesGroupActivity ? GroupWorld.ReadActivity(go, false) : go.activeSelf;
            return new ObjectState(
                new Placement(new double[] { position.x, position.y, position.z }, new double[] { rotation.x, rotation.y, rotation.z, rotation.w }),
                active);
        }

        protected static bool Loaded(GameObject go) => go != null && go.scene.IsValid() && go.scene.isLoaded;

        protected static float Checked(double value) {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || Math.Abs(value) > Single.MaxValue)
                throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");
            return (float)value;
        }

        protected static Component FindCuller(Component[] components) =>
            components.FirstOrDefault(c => {
                var name = c?.GetType().FullName ?? "";
                return name.StartsWith("Helpers.Culling.", StringComparison.Ordinal) || name == GroupWorld.SimpleCullerType;
            });

        protected static Refusal CheckStaticComponents(Component[] components, string missingScriptDetail, string rigidbodyDetail) {
            if (components.Any(c => c == null)) return new Refusal(RefusalCode.Structure, missingScriptDetail);
            if (components.Any(c => c is Rigidbody)) return new Refusal(RefusalCode.Structure, rigidbodyDetail);
            return null;
        }
    }
}
