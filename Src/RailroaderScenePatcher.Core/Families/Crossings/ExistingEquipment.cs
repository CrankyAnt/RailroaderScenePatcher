// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public sealed class MastFacts {
        public List<LampFacts> Lamps = new List<LampFacts>();
        public List<GateFacts> Gates = new List<GateFacts>();
        public int LampsBelow;
        // Gates on a non-controller parent beside the light object would be left behind on move.
        public int GatesBeside;
        public bool MissingScript;
        public int Controllers, KeyValueObjects, Spans, Cullers, Bells, Rigidbodies;
        public bool BelowController = true;
        public bool FollowsTrackGroup;
        public int SharedPath = 1;
    }
    public sealed class ExistingBellFacts {
        public bool ControllersOwn = true;
        public bool ControllerActive = true;
        public bool MissingScript;
        public int SharedPath = 1;
    }
    public sealed class LampFacts {
        public string Name = "lamp", Key;
        public int Targets, MissingTargets, OutsideTargets;
    }

    public sealed class GateFacts {
        public string Name = "gate", Key;
    }

    public static class ExistingEquipmentPattern {
        // Derives display label from "Grade Crossing - " suffix or nearest non-generic ancestor without "Roads " or mod marks.
        public static string CrossingPlace(string crossing, IReadOnlyList<string> ancestors) {
            const string Lead = "Grade Crossing - ";
            crossing = ModObjects.Plain(crossing);
            if (crossing != null && crossing.StartsWith(Lead, StringComparison.Ordinal) && crossing.Length > Lead.Length) return crossing.Substring(Lead.Length);
            foreach (var named in ancestors ?? Array.Empty<string>()) {
                var name = ModObjects.Plain(named);
                if (String.IsNullOrWhiteSpace(name) || name == "World" || name == "Large Scenery" || name == "Roads") continue;
                return name.StartsWith("Roads ", StringComparison.Ordinal) ? name.Substring("Roads ".Length) : name;
            }
            return crossing;
        }

        // Rejects masts with gates beside the light object, nested lights/controllers, or keys not published by the controller.
        public static Refusal MastRefusal(MastFacts m, IReadOnlyList<string> keys) {
            if (m == null) throw new ArgumentNullException(nameof(m));
            if (keys == null || keys.Count == 0) throw new ArgumentException("The controller's keys are required", nameof(keys));
            if (m.SharedPath > 1) return new Refusal(RefusalCode.SharedPath, m.SharedPath + " objects share this hierarchy path, so a scene patch file cannot name this one");
            if (m.MissingScript) return new Refusal(RefusalCode.Structure, "a script in its hierarchy is missing");
            if (!m.BelowController) return new Refusal(RefusalCode.Structure, "its nearest key-value object does not belong to a crossing controller, so no crossing controller drives it");
            if (m.Lamps.Count == 0) return new Refusal(RefusalCode.Structure, "this gate does not stand on a light object, so it is not part of a mast");
            if (m.LampsBelow > 0) return new Refusal(RefusalCode.Structure, "there's another light object below it; the mast pattern covers one light object with its gates");
            if (m.GatesBeside > 0) return new Refusal(RefusalCode.Structure, "a gate stands beside this light object rather than on or below it; moving the light object would leave the gate behind");
            if (m.Controllers > 0) return new Refusal(RefusalCode.Structure, "it contains a crossing controller");
            if (m.KeyValueObjects > 0) return new Refusal(RefusalCode.Structure, "it has its own key-value object, which intercepts the crossing controller's keys");
            if (m.Spans > 0) return new Refusal(RefusalCode.Structure, "it contains a detection span");
            if (m.Cullers > 0) return new Refusal(RefusalCode.Structure, "it has its own culler");
            if (m.Bells > 0) return new Refusal(RefusalCode.Structure, "it contains a bell player");
            if (m.Rigidbodies > 0) return new Refusal(RefusalCode.Structure, "it contains a rigidbody; only static colliders are supported");
            if (m.FollowsTrackGroup) return new Refusal(RefusalCode.Structure, "a track-relative component switches it with a track group, which the mast pattern does not cover");
            foreach (var l in m.Lamps) {
                if (!keys.Contains(l.Key)) return new Refusal(RefusalCode.Structure, "lamp " + l.Name + " observes key '" + l.Key + "', which the crossing controller does not publish");
                if (l.OutsideTargets > 0) return new Refusal(RefusalCode.Structure, "lamp " + l.Name + " targets an object outside the mast, which would not move with it");
            }
            foreach (var g in m.Gates)
                if (!keys.Contains(g.Key)) return new Refusal(RefusalCode.Structure, "gate " + g.Name + " observes key '" + g.Key + "', which the crossing controller does not publish");
            return null;
        }
        public static string MastProblem(MastFacts m, IReadOnlyList<string> keys) => MastRefusal(m, keys)?.Detail;
        public static Refusal BellRefusal(ExistingBellFacts b) {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (b.SharedPath > 1) return new Refusal(RefusalCode.SharedPath, b.SharedPath + " objects share this hierarchy path, so a scene patch file cannot name this one");
            if (b.MissingScript) return new Refusal(RefusalCode.Structure, "a script in its hierarchy is missing");
            if (!b.ControllersOwn) return new Refusal(RefusalCode.Structure, "this bell player is not the one its crossing controller created, so the controller does not drive it");
            if (!b.ControllerActive) return new Refusal(RefusalCode.ControllerDisabled, "its crossing controller is disabled, so its bell cannot work");
            return null;
        }
        public static string BellProblem(ExistingBellFacts b) => BellRefusal(b)?.Detail;
    }

    // Moves/toggles masts and controller-owned bells as parts under the crossing controller's culling group.
    public sealed class ExistingEquipmentScene : PartTargetHandler {
        public const string MastStructure = "existing-crossing-mast-v1", BellStructure = "existing-crossing-bell-v1";
        public const string MastComponent = "Track.KeyValueLampMaterialController", BellComponent = "Audio.IntegerLoopingPlayer", GateComponent = "RollingStock.Controls.KeyValueBoolAnimator";
        public const string MastFamily = "Crossing mast", BellFamily = "Crossing bell";
        public const string RequiredVersion = "0.5.0";
        public const string NoFollowing = "Existing crossing masts and bells use fixed placement. Track-following placement does not apply to them";
        readonly string component, structure, noun;
        ExistingEquipmentScene(IGroupWorld world, PartHolds holds, string component, string structure, string noun, Capability capability)
            : base(world, holds, capability) {
            this.component = component; this.structure = structure; this.noun = noun;
        }
        // Masts and bells share PartHolds so one crossing maintains a single culling plan.
        public static ExistingEquipmentScene Masts(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked) => new ExistingEquipmentScene(world, holds, MastComponent, MastStructure, "mast", capability);
        public static ExistingEquipmentScene Bells(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked) => new ExistingEquipmentScene(world, holds, BellComponent, BellStructure, "bell", capability);
        protected override string PartNoun => noun;
        protected override string GroupNoun => "crossing controller";
        internal override bool HandlesMasts => structure == MastStructure && Capability != Capability.Incompatible;
        // Separately placed masts have no authored offset under the controller and require own culling.
        protected override bool HasAuthoredLocation(object target) => !(HandlesMasts && ReferenceEquals(World.ModObjectOf(target), target));
        internal override Placement RecordForController(object controller, Placement placement) => Holds.Recorded(World, controller, placement);
        internal override Placement MapForController(object controller, Placement placement) => Holds.InMap(World, controller, placement);
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != component || (identity.Structure != null && identity.Structure != structure)) return Array.Empty<object>();
            return World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
        }
        // Rejects relationships and track-following placement; equipment remains driven by its controller.
        public override void CheckRelationships(object target, ObjectState state) {
            OwnPlacement.CheckMembership(World, target, state?.Placement);
            if (state?.Marker != null) throw new InvalidOperationException("An existing crossing " + noun + " does not support a track-marker relationship");
            if (state?.Coverage != null) throw new InvalidOperationException("An existing crossing " + noun + " does not support a crossing-coverage relationship. " + WindowGuidance.SetCoverageOnController);
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state?.Placement?.Following != null) throw new RefusalException(RefusalCode.Fixed, NoFollowing);
            // Refuse disables that progression or map features would override.
            var refusal = (state?.Active == null ? null : World.ActivityRefusal(target)) ?? (state?.Active == false ? World.DisableRefusal(target) : null);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
        public override string MinimumPatcherVersion(TargetIdentity target) => Requires(target) ? RequiredVersion : null;
        // Version requirement applies even when the capability is unavailable in this build.
        public static bool Requires(TargetIdentity target) => target != null && (target.Structure == MastStructure || target.Structure == BellStructure);
    }
}
