// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class CrossingEquipmentFamily : ModFamily
{
    readonly bool bells;

    CrossingEquipmentFamily(bool bells)
    {
        this.bells = bells;
    }

    internal static CrossingEquipmentFamily Mast() => new(false);

    internal static CrossingEquipmentFamily Bell() => new(true);

    public override FamilyId FamilyId => bells ? FamilyId.CrossingBell : FamilyId.CrossingMast;
    protected override string UnavailableLogKey => "existing crossing equipment";
    public override bool MovesGroundMasks => false;
    public override bool UsesCulledActivity => true;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var mastWorld = context.RequireMastWorld();
        if (!bells)
            return ExistingEquipmentScene.Masts(mastWorld, context.CrossingHolds);
        var groups = context.GroupWorld
            ?? throw new InvalidOperationException("the patcher couldn't set up visibility control for moved parts");
        return ExistingEquipmentScene.Bells(
            new CrossingEquipmentWorld(
                groups,
                true,
                context.BellChoiceWorld?.ReconfigureBell,
                context.BellChoiceWorld == null
                    ? "the patcher couldn't prepare crossing equipment"
                    : context.BellChoiceWorld.BellsUnavailable
            ),
            context.CrossingHolds
        );
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var go = target.gameObject;
        Refusal? refusal = new(RefusalCode.State, "You can't edit existing crossing equipment");
        context.Read(() =>
            refusal = bells ? CrossingEquipmentWorld.BellRefusal(go) : CrossingEquipmentWorld.MastRefusal(go)
        );
        if (!bells && refusal == null && target.GetType() != typeof(KeyValueLampMaterialController))
            refusal = new Refusal(
                RefusalCode.Structure,
                "this gate isn't attached to a crossing light, so it isn't part of a mast"
            );
        if (!bells)
            context.Read(() => CrossingEquipmentWorld.DescribeMast(go, details));
        context.Read(() => details.RuntimeNotes.AddRange(CrossingEquipmentWorld.CullingState(go)));
        for (var t = go.transform.parent; t != null; t = t.parent)
            if (context.Incoming.TryGetValue(t.gameObject, out var above))
                details.RuntimeReferences.AddRange(
                    above.Select(line => new HierarchyReference(
                        line.Target,
                        HierarchyReferenceKind.ReferrerAbove,
                        line.Field
                    ))
                );
        details.Refusal = refusal;
        details.Structure = refusal == null ? Structure : null;
        details.Operations =
            refusal == null
                ? (bells ? ObjectOperations.BellOperations : ObjectOperations.MastOperations)
                : ObjectOperations.NotEditable(refusal.Detail);
        if (context.Controller != null)
            context.Read(() =>
                details.DisplayName =
                    go.name
                    + " at "
                    + ExistingEquipmentPattern.CrossingPlace(
                        context.Controller.gameObject.name,
                        Ancestors(context.Controller.transform)
                    )
            );
    }

    static List<string> Ancestors(Transform t)
    {
        var names = new List<string>();
        for (var p = t.parent; p != null; p = p.parent)
            names.Add(p.name);
        return names;
    }
}
