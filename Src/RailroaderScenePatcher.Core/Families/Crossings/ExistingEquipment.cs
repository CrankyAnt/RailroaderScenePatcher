// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class MastFacts
{
    public List<LampFacts> Lamps { get; set; } = new List<LampFacts>();
    public List<GateFacts> Gates { get; set; } = new List<GateFacts>();
    public int LampsBelow { get; set; }
    public int GatesBeside { get; set; }
    public bool MissingScript { get; set; }
    public int Controllers { get; set; }
    public int KeyValueObjects { get; set; }
    public int Spans { get; set; }
    public int Cullers { get; set; }
    public int Bells { get; set; }
    public int Rigidbodies { get; set; }
    public bool BelowController { get; set; } = true;
    public bool FollowsTrackGroup { get; set; }
    public int SharedPath { get; set; } = 1;
}

public sealed class ExistingBellFacts
{
    public bool ControllersOwn { get; set; } = true;
    public bool ControllerActive { get; set; } = true;
    public bool MissingScript { get; set; }
    public int SharedPath { get; set; } = 1;
}

public sealed class LampFacts
{
    public string Name { get; set; } = "lamp";
    public string Key { get; set; } = "";
    public int OutsideTargets { get; set; }
}

public sealed class GateFacts
{
    public string Name { get; set; } = "gate";
    public string Key { get; set; } = "";
}

public static class ExistingEquipmentPattern
{
    public static string? CrossingPlace(string? crossing, IReadOnlyList<string> ancestors)
    {
        const string Lead = "Grade Crossing - ";
        crossing = crossing == null ? null : ModObjects.Plain(crossing);
        if (crossing != null && crossing.StartsWith(Lead, StringComparison.Ordinal) && crossing.Length > Lead.Length)
            return crossing.Substring(Lead.Length);
        foreach (var named in ancestors ?? Array.Empty<string>())
        {
            var name = ModObjects.Plain(named);
            if (String.IsNullOrWhiteSpace(name) || name == "World" || name == "Large Scenery" || name == "Roads")
                continue;
            return name.StartsWith("Roads ", StringComparison.Ordinal) ? name.Substring("Roads ".Length) : name;
        }
        return crossing;
    }

    public static Refusal? MastRefusal(MastFacts m, IReadOnlyList<string> keys)
    {
        if (m == null)
            throw new ArgumentNullException(nameof(m));
        if (keys == null || keys.Count == 0)
            throw new ArgumentException("The controller's keys are required", nameof(keys));
        if (m.SharedPath > 1)
            return new Refusal(
                RefusalCode.SharedPath,
                m.SharedPath
                    + " objects share this hierarchy path. The scene patch file can't identify this object by its path alone"
            );
        if (m.MissingScript)
            return new Refusal(RefusalCode.Structure, "a script in its hierarchy is missing");
        if (!m.BelowController)
            return new Refusal(RefusalCode.Structure, "no crossing controller drives its nearest key-value object");
        if (m.Lamps.Count == 0)
            return new Refusal(RefusalCode.Structure, "this gate isn't on a light object, so it isn't part of a mast");
        if (m.LampsBelow > 0)
            return new Refusal(
                RefusalCode.Structure,
                "there's another light object below it. The patcher supports only one light object and its gates per mast"
            );
        if (m.GatesBeside > 0)
            return new Refusal(
                RefusalCode.Structure,
                "a gate beside this light would stay in place if the light moved"
            );
        if (m.Controllers > 0)
            return new Refusal(RefusalCode.Structure, "it contains a crossing controller");
        if (m.KeyValueObjects > 0)
            return new Refusal(
                RefusalCode.Structure,
                "it has its own key-value object, which intercepts the crossing controller's keys"
            );
        if (m.Spans > 0)
            return new Refusal(RefusalCode.Structure, "it contains a detection span");
        if (m.Cullers > 0)
            return new Refusal(RefusalCode.Structure, "it has its own culler");
        if (m.Bells > 0)
            return new Refusal(RefusalCode.Structure, "it contains a bell player");
        if (m.Rigidbodies > 0)
            return new Refusal(RefusalCode.Structure, "it contains a rigidbody. Only static colliders are supported");
        if (m.FollowsTrackGroup)
            return new Refusal(
                RefusalCode.Structure,
                "a track group controls this mast's activity, so the patcher can't edit it as a mast"
            );
        foreach (var l in m.Lamps)
        {
            if (!keys.Contains(l.Key))
                return new Refusal(
                    RefusalCode.Structure,
                    "lamp " + l.Name + " observes key '" + l.Key + "', which the crossing controller does not publish"
                );
            if (l.OutsideTargets > 0)
                return new Refusal(
                    RefusalCode.Structure,
                    "lamp " + l.Name + " targets an object outside the mast, which would not move with it"
                );
        }
        foreach (var g in m.Gates)
            if (!keys.Contains(g.Key))
                return new Refusal(
                    RefusalCode.Structure,
                    "gate " + g.Name + " observes key '" + g.Key + "', which the crossing controller does not publish"
                );
        return null;
    }

    public static Refusal? BellRefusal(ExistingBellFacts b)
    {
        if (b == null)
            throw new ArgumentNullException(nameof(b));
        if (b.SharedPath > 1)
            return new Refusal(
                RefusalCode.SharedPath,
                b.SharedPath
                    + " objects share this hierarchy path. The scene patch file can't identify this object by its path alone"
            );
        if (b.MissingScript)
            return new Refusal(RefusalCode.Structure, "a script in its hierarchy is missing");
        if (!b.ControllersOwn)
            return new Refusal(RefusalCode.Structure, "this isn't the bell player the crossing controller uses");
        if (!b.ControllerActive)
            return new Refusal(
                RefusalCode.ControllerDisabled,
                "its crossing controller is disabled, so its bell cannot work"
            );
        return null;
    }
}

public sealed class ExistingEquipmentScene : PartTargetHandler
{
    public const string MastStructure = "existing-crossing-mast-v1",
        BellStructure = "existing-crossing-bell-v1";
    public const string MastComponent = "Track.KeyValueLampMaterialController",
        BellComponent = "Audio.IntegerLoopingPlayer",
        GateComponent = "RollingStock.Controls.KeyValueBoolAnimator";
    public const string MastFamily = "Crossing mast",
        BellFamily = "Crossing bell";
    public const string RequiredVersion = "0.5.0";
    readonly FamilyId familyId;
    readonly string component,
        noun;
    readonly string? structure;

    ExistingEquipmentScene(IGroupWorld world, PartHolds holds, FamilyId familyId, string noun, Capability capability)
        : base(world, holds, capability)
    {
        var descriptor = FamilyDescriptors.Of(familyId);
        this.familyId = familyId;
        component = descriptor.Component;
        structure = descriptor.Structure;
        this.noun = noun;
    }

    public static ExistingEquipmentScene Masts(
        IGroupWorld world,
        PartHolds holds,
        Capability capability = Capability.Unchecked
    ) => new ExistingEquipmentScene(world, holds, FamilyId.CrossingMast, "mast", capability);

    public static ExistingEquipmentScene Bells(
        IGroupWorld world,
        PartHolds holds,
        Capability capability = Capability.Unchecked
    ) => new ExistingEquipmentScene(world, holds, FamilyId.CrossingBell, "bell", capability);

    public override FamilyId FamilyId => familyId;
    protected override string PartNoun => noun;
    protected override string GroupNoun => "crossing controller";
    internal override bool HandlesMasts => structure == MastStructure && Capability != Capability.Incompatible;

    protected override bool HasSerializedLocation(object target) =>
        !(HandlesMasts && ReferenceEquals(World.ModObjectOf(target), target));

    internal override Placement RecordForController(object controller, Placement placement) =>
        Holds.Recorded(World, controller, placement);

    internal override Placement MapForController(object controller, Placement placement) =>
        Holds.InMap(World, controller, placement);

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (identity.Component != component || (identity.Structure != null && identity.Structure != structure))
            return Array.Empty<object>();
        return World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
    }

    public override void CheckRelationships(object target, ObjectState state)
    {
        OwnPlacement.CheckMembership(World, target, state.Placement);
        if (state.Marker != null)
            throw new InvalidOperationException(
                "An existing crossing " + noun + " does not support a track-marker relationship"
            );
        if (state.Coverage != null)
            throw new InvalidOperationException(
                "An existing crossing "
                    + noun
                    + " does not support a crossing-coverage relationship. Set coverage on its crossing controller."
            );
        if (state.Starter != null)
            throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
        var refusal = (state.Active == null ? null : World.ActivityRefusal(target))
            ?? (state.Active == false ? World.DisableRefusal(target) : null);
        if (refusal != null)
            throw new RefusalException(refusal);
    }
}
