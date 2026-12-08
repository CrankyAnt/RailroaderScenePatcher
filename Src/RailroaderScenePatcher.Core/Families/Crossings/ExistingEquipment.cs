// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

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
        public int OutsideTargets;
    }

    public sealed class GateFacts {
        public string Name = "gate", Key;
    }

    public static class ExistingEquipmentPattern {
        // Derives display label from "Grade Crossing - " suffix or nearest non-generic ancestor without "Roads " or mod marks.
        public static string CrossingPlace(string crossing, IReadOnlyList<string> ancestors) {
            const string Lead = "Grade Crossing - ";
            crossing = ModObjects.Plain(crossing);
            var namedAfterPlace = crossing != null && crossing.StartsWith(Lead, StringComparison.Ordinal) && crossing.Length > Lead.Length;
            if (namedAfterPlace) return crossing.Substring(Lead.Length);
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
            if (m.SharedPath > 1) return SharedPath(m.SharedPath);
            if (m.MissingScript) return Structure(MissingScript);
            if (!m.BelowController) return Structure("no crossing controller drives its nearest key-value object");
            if (m.Lamps.Count == 0) return Structure("this gate does not stand on a light object, so it is not part of a mast");
            if (m.LampsBelow > 0)
                return Structure("there's another light object below it; the mast pattern covers one light object with its gates");
            if (m.GatesBeside > 0) return Structure("a gate beside this light would stay in place if the light moved");
            if (m.Controllers > 0) return Structure("it contains a crossing controller");
            if (m.KeyValueObjects > 0) return Structure("it has its own key-value object, which intercepts the crossing controller's keys");
            if (m.Spans > 0) return Structure("it contains a detection span");
            if (m.Cullers > 0) return Structure("it has its own culler");
            if (m.Bells > 0) return Structure("it contains a bell player");
            if (m.Rigidbodies > 0) return Structure("it contains a rigidbody; only static colliders are supported");
            if (m.FollowsTrackGroup)
                return Structure("a track group controls this mast's activity, so the patcher can't edit it as a mast");
            foreach (var l in m.Lamps) {
                if (!keys.Contains(l.Key)) return Unpublished("lamp", l.Name, l.Key);
                if (l.OutsideTargets > 0)
                    return Structure($"lamp {l.Name} targets an object outside the mast, which would not move with it");
            }
            var gate = m.Gates.FirstOrDefault(g => !keys.Contains(g.Key));
            return gate == null ? null : Unpublished("gate", gate.Name, gate.Key);
        }
        public static string MastProblem(MastFacts m, IReadOnlyList<string> keys) => MastRefusal(m, keys)?.Detail;
        public static Refusal BellRefusal(ExistingBellFacts b) {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (b.SharedPath > 1) return SharedPath(b.SharedPath);
            if (b.MissingScript) return Structure(MissingScript);
            if (!b.ControllersOwn)
                return Structure("this bell player is not the one its crossing controller created, so the controller does not drive it");
            if (!b.ControllerActive)
                return new Refusal(RefusalCode.ControllerDisabled, "its crossing controller is disabled, so its bell cannot work");
            return null;
        }
        const string MissingScript = "a script in its hierarchy is missing";
        static Refusal SharedPath(int count) =>
            new Refusal(RefusalCode.SharedPath, $"{count} objects share this hierarchy path, so a scene patch file cannot name this one");
        static Refusal Unpublished(string part, string name, string key) =>
            Structure($"{part} {name} observes key '{key}', which the crossing controller does not publish");
        static Refusal Structure(string detail) => new Refusal(RefusalCode.Structure, detail);
    }

    // Moves/toggles masts and controller-owned bells as parts under the crossing controller's culling group.
    public sealed class ExistingEquipmentScene : PartTargetHandler {
        public const string MastStructure = "existing-crossing-mast-v1", BellStructure = "existing-crossing-bell-v1";
        public const string MastComponent = "Track.KeyValueLampMaterialController", BellComponent = "Audio.IntegerLoopingPlayer";
        public const string GateComponent = "RollingStock.Controls.KeyValueBoolAnimator";
        public const string MastFamily = "Crossing mast", BellFamily = "Crossing bell";
        public const string RequiredVersion = "0.5.0";
        readonly FamilyId familyId;
        readonly string component, structure, noun;
        ExistingEquipmentScene(IGroupWorld world, PartHolds holds, FamilyId familyId, string noun, Capability capability)
            : base(world, holds, capability) {
            var descriptor = FamilyDescriptors.ById(familyId);
            this.familyId = familyId;
            component = descriptor.Component;
            structure = descriptor.Structure;
            this.noun = noun;
        }
        // Masts and bells share PartHolds so one crossing maintains a single culling plan.
        public static ExistingEquipmentScene Masts(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked) =>
            new ExistingEquipmentScene(world, holds, FamilyId.CrossingMast, "mast", capability);
        public static ExistingEquipmentScene Bells(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked) =>
            new ExistingEquipmentScene(world, holds, FamilyId.CrossingBell, "bell", capability);
        public override FamilyId FamilyId => familyId;
        protected override string PartNoun => noun;
        protected override string GroupNoun => "crossing controller";
        internal override bool HandlesMasts => structure == MastStructure && Capability != Capability.Incompatible;
        // Separately placed masts have no serialized offset under the controller and require own culling.
        protected override bool HasSerializedLocation(object target) =>
            !(HandlesMasts && ReferenceEquals(World.ModObjectOf(target), target));
        internal override Placement RecordForController(object controller, Placement placement) =>
            Holds.Recorded(World, controller, placement);
        internal override Placement MapForController(object controller, Placement placement) => Holds.InMap(World, controller, placement);
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            var otherStructure = identity.Structure != null && identity.Structure != structure;
            if (identity.Component != component || otherStructure) return Array.Empty<object>();
            return World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
        }
        // Rejects relationships; equipment remains driven by its controller.
        public override void CheckRelationships(object target, ObjectState state) {
            OwnPlacement.CheckMembership(World, target, state?.Placement);
            if (state?.Marker != null)
                throw new InvalidOperationException($"An existing crossing {noun} does not support a track-marker relationship");
            if (state?.Coverage != null) {
                throw new InvalidOperationException($"An existing crossing {noun} does not support a crossing-coverage relationship. "
                    + "Set coverage on its crossing controller.");
            }
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            // Refuse disables that progression or map features would override.
            var refusal = (state?.Active == null ? null : World.ActivityRefusal(target))
                ?? (state?.Active == false ? World.DisableRefusal(target) : null);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
    }
}
