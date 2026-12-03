// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // A temporary checked preview. Only Complete changes the canonical scene patch file and native history.
    public sealed class PlacementGesture {
        readonly PatchEngine engine;
        readonly PatchEditingSession session;
        readonly IScene scene;
        readonly TargetIdentity identity;
        readonly object target;
        readonly string[] maps;
        readonly InspectedTarget original;
        InspectedTarget expected;
        readonly ObjectState before;
        // Where the target stood in map coordinates when the gesture began. The gizmo works in map coordinates; an object
        // with its own placement in a frame reads and takes its recorded placement (IRecordedPlacementScene).
        readonly Placement beforeInMap;
        readonly object snapshot;
        // The map placement of the last preview.
        Placement desired;
        bool active = true, mutated, writingPreview;
        public bool Active => active;
        // The failure of the restoration after a cancelled gesture, which leaves the target guarded; null while every
        // restoration verified. A preview or completion that fails cancels the gesture and can set it too.
        public string CleanupFailure { get; private set; }
        public Placement Initial => Copy(beforeInMap);
        public Placement Current => Copy(desired ?? beforeInMap);
        Placement Recorded(Placement inMap) => scene is SceneTargetHandler recorded ? recorded.Recorded(target, inMap) : inMap;
        public PlacementGesture(PatchEngine engine, PatchEditingSession session, TargetIdentity identity, InspectedTarget inspected) {
            this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            original = expected = inspected ?? throw new ArgumentNullException(nameof(inspected));
            scene = engine.Scene;
            if (scene.Capability == Capability.Incompatible) throw new InvalidOperationException("Placement capability is incompatible");
            if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
            target = engine.ResolveUnique(identity); maps = scene.MapIds.ToArray();
            if (engine.IsUnsafe(target)) throw new InvalidOperationException("Target cleanup is unverified. " + WindowGuidance.RecheckBeforeEditing);
            engine.GuardMutation(identity, target, maps, inspected);
            var own = ScenePatchFile.Load(session.ScenePatchFileText).Items.Where(item => {
                try { return ReferenceEquals(engine.ResolveUnique(PatchEngine.ParseTarget(item["target"] as JObject)), target); }
                catch (InvalidOperationException) { return false; }
            }).ToArray();
            if (own.Length > 1) throw new InvalidOperationException(PatchEditingSession.SeveralModifications);
            foreach (var item in own) PatchEngine.Parse(item);
            before = scene.Read(target);
            beforeInMap = scene is SceneTargetHandler placed ? placed.InMap(target, before.Placement) : before.Placement;
            // A placement the scene refuses, such as the move of a lake surface drawn from a static batch, refuses the
            // gesture before any preview mutates the target.
            engine.CheckRelationships(target, new ObjectState(before.Placement, null));
            snapshot = scene.Capture(target);
            engine.Underlying(target);
            engine.GuardMutation(identity, target, maps, inspected);
        }
        public Outcome Preview(Placement placement) {
            var result = new Outcome { ResolvedTarget = target };
            try {
                if (!active) throw new InvalidOperationException("The gizmo gesture has ended");
                var checkedPlacement = Copy(PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation));
                engine.GuardMutation(identity, target, maps, expected);
                var previewState = new ObjectState(Recorded(checkedPlacement), null).LeavingActivity();
                engine.CheckRelationships(target, previewState);
                mutated = true; writingPreview = true;
                // The preview sets the placement alone: activity stays as it is, including an explicit disable.
                scene.Apply(target, previewState);
                if (!SamePlacement(scene.Read(target).Placement, previewState.Placement)) throw new InvalidOperationException("Gizmo preview did not verify");
                expected = Observed();
                writingPreview = false; desired = checkedPlacement; result.Applied = true;
            } catch (Exception e) {
                var restored = Cancel();
                result.Error = PatcherLog.Reason(e) + (restored.Error == null ? "" : "; " + restored.Error);
            }
            return result;
        }
        // The token for the target as the preview left it: the next preview, the completion and the cancellation refuse
        // when the target is no longer what this gesture made of it. A scene that can observe one object reads the
        // target alone, so a drag reads the scene in proportion to its target and not to the scene. A scene that
        // cannot is discovered and compared in full.
        InspectedTarget Observed() {
            if (scene is IInspectionScene inspection && inspection.CanObserveSingle) {
                var observed = inspection.Observe(target, identity);
                if (observed == null || !ReferenceEquals(observed.Handle, target) || observed.Identity.Scene != identity.Scene || observed.Identity.Path != identity.Path || observed.Identity.Component != identity.Component)
                    throw new InvalidOperationException("The gizmo target is no longer observed");
                return new InspectedTarget(maps, observed);
            }
            var inventory = new SceneInventory((IInspectionScene)scene); inventory.Refresh();
            var observation = inventory.Entries.Single(o => ReferenceEquals(o.Handle, target) && TargetIdentity.SameObject(o.Identity, identity));
            return inventory.Pin(observation);
        }
        public Outcome Complete() {
            if (!active) return new Outcome { Error = "The gizmo gesture has ended" };
            try {
                // Reject changed targets before restoring a preview or committing its final result.
                engine.GuardMutation(identity, target, maps, expected);
                var restored = mutated;
                Restore(); active = false;
                if (desired == null || PlacementMath.SamePlacement(beforeInMap, desired)) { engine.AwaitOutput(target); return new Outcome { Applied = true, Unchanged = true, ResolvedTarget = target }; }
                // The guard above checked the target against what the previews made of it, and the restoration verified
                // the captured placement within the read-back tolerance. A native transform can read that placement back a unit
                // in the last place off, which the inspection compares exactly, so the edit binds to the target as
                // restored rather than to the inspection from before the gesture.
                var result = session.Edit(identity, desired, null, restored ? Observed() : original);
                if (!result.Applied) engine.AwaitOutput(target);
                return result;
            } catch (Exception e) {
                var restored = Cancel();
                return new Outcome { Error = PatcherLog.Reason(e) + (restored.Error == null ? "" : "; " + restored.Error), ResolvedTarget = target };
            }
        }
        public Outcome Cancel() {
            if (!active) return new Outcome { Applied = true, ResolvedTarget = target };
            active = false;
            try { Restore(); engine.AwaitOutput(target); return new Outcome { Applied = true, ResolvedTarget = target }; }
            catch (Exception e) {
                engine.SetUnsafe(target, true);
                CleanupFailure = "Gizmo cleanup is unverified: " + PatcherLog.Reason(e).TrimEnd('.') + ". " + WindowGuidance.RecheckBeforeEditing;
                return new Outcome { Error = CleanupFailure, ResolvedTarget = target };
            }
        }
        void Restore() {
            if (!mutated) return;
            engine.GuardMutation(identity, target, maps, writingPreview ? null : expected);
            if (!scene.Restore(target, snapshot)) throw new InvalidOperationException("Captured dependent state did not restore");
            var state = scene.Read(target);
            if (state.Active != before.Active || !SamePlacement(state.Placement, before.Placement)) throw new InvalidOperationException("Restored state did not verify");
            mutated = false;
        }
        static Placement Copy(Placement placement) => new Placement((double[])placement.Position.Clone(), (double[])placement.Rotation.Clone());
        // Native transforms can read back a rotation slightly off the one written; allow ~0.51° (cos(theta/2) >= 0.99999).
        static readonly double PreviewAngleToleranceDegrees = 2 * Math.Acos(0.99999) * 180 / Math.PI;
        static bool SamePlacement(Placement a, Placement b) =>
            PlacementMath.SamePlacement(a, b, PlacementMath.PositionTolerance, PreviewAngleToleranceDegrees);
    }

    // The placement a gizmo drag asks for, from the drag's totals.
    public static class GizmoDrag {
        public static Placement Moved(Placement start, double[] translation) =>
            new Placement(new[] { start.Position[0] + translation[0], start.Position[1] + translation[1], start.Position[2] + translation[2] }, (double[])start.Rotation.Clone());
        public static Placement Turned(Placement start, double[] rotation, WorldPoint? middle = null) {
            var turn = QuaternionMath.Normalize(rotation);
            var position = (double[])start.Position.Clone();
            if (middle is WorldPoint c) {
                var offset = QuaternionMath.Rotate(turn, new[] { position[0] - c.X, position[1] - c.Y, position[2] - c.Z });
                position = new[] { c.X + offset[0], c.Y + offset[1], c.Z + offset[2] };
            }
            return new Placement(position, QuaternionMath.Normalize(QuaternionMath.Multiply(turn, start.Rotation)));
        }

        public static Placement AtMiddle(Placement root, WorldPoint middle) => Offset(root, middle, 1);
        public static Placement AtRoot(Placement placement, WorldPoint middle) => Offset(placement, middle, -1);
        static Placement Offset(Placement placement, WorldPoint middle, int direction) {
            var offset = QuaternionMath.Rotate(QuaternionMath.Normalize(placement.Rotation), new[] { middle.X, middle.Y, middle.Z });
            return new Placement(new[] { placement.Position[0] + direction * offset[0], placement.Position[1] + direction * offset[1], placement.Position[2] + direction * offset[2] },
                placement.Rotation);
        }
    }

    [Flags]
    public enum GizmoPair { None = 0, Native = 1, Placement = 2, Both = Native | Placement }

    public sealed class GizmoVisibility {
        GizmoPair lastAction = GizmoPair.Placement;

        public void PlacementAction() => lastAction = GizmoPair.Placement;
        public void NativeAction(bool cleared = false) => lastAction = cleared ? GizmoPair.Placement : GizmoPair.Native;
        public GizmoPair Shown(GizmoPair available, bool editing, double distance, double handleLength) {
            if (editing) return available & GizmoPair.Placement;
            return available == GizmoPair.Both && distance <= 3 * handleLength ? lastAction : available;
        }
    }
}
