// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    public sealed class ChildObjects : PartTargetHandler {
        public const string Structure = "child-object-v1", ComponentType = SceneObjects.ComponentType, RequiredVersion = "0.5.0";
        public ChildObjects(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked, GroundMasks masks = null)
            : base(world, holds, capability, masks) { }
        public override FamilyId FamilyId => FamilyId.ChildObject;
        protected override string PartNoun => "part";
        protected override string GroupNoun => "group";
        protected override bool VerifyColliders => true;
        protected override bool CanRefreshOnRelease(object group) => World.Refusal(group) == null;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure))
                return Array.Empty<object>();
            var found = World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
            if (identity.Structure != null) return found;
            // Unstructured targets matching top-object or grouped-bridge exclusions stay owned by SceneObjects.
            return found
                .Where(part => World.PartRefusal(part) != SceneObjectRefusals.TopObjectRefusal)
                .Where(part => World.Refusal(part) != SceneObjectRefusals.BridgePartIsGrouped)
                .ToArray();
        }
        // Validates membership, unsupported relationships, and part activity/placement/disable refusals before mutating.
        public override void CheckRelationships(object target, ObjectState state) {
            if (state?.Marker != null) throw new InvalidOperationException("Parts do not support track-marker relationships");
            OwnPlacement.CheckMembership(World, target, state?.Placement);
            if (state?.Coverage != null) throw new InvalidOperationException("Parts do not support crossing-coverage relationships");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            SceneObjects.CheckRefusals(World, target, state, World.ActivityRefusal);
        }
        public override string MinimumPatcherVersion(TargetIdentity target) =>
            VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
    }
}
