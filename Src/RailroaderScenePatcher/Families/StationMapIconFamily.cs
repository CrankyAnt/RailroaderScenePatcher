// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UI.Map;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class StationMapIconFamily : UnityTargetWorld<MapIconObservation>
{
    public override FamilyId FamilyId => FamilyId.StationMapIcon;
    protected override string DependencyText => StationMapIconRules.Dependency;
    protected override string OperationsText => StationMapIconRules.Operations;
    protected override string MissingTargetMessage => "The station map icon no longer exists.";
    protected override bool UsesGroupActivity => true;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        UiAccess.RequireMapIcons();
        if (!SceneCoordinates.Available)
            throw new InvalidOperationException("The floating origin is unavailable.");
        return new StationMapIconScene(this, Capability.Unchecked, context.GroundMasks);
    }

    protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.StationIcon(go);

    protected override Refusal? CheckTarget(GameObject? go)
    {
        if (!Loaded(go))
            return new Refusal(RefusalCode.Scene, "The station map icon's scene isn't loaded.");
        if (!NativeSceneObjects.StationIcon(go))
            return new Refusal(RefusalCode.Structure, "This object isn't a station map icon.");
        var components = go.GetComponentsInChildren<Component>(true);
        var common = CheckStaticComponents(
            components,
            "The station map icon is missing a script.",
            "The station map icon has a rigidbody. Only static colliders are supported."
        );
        if (common != null)
            return common;
        var culler = FindCuller(components);
        if (culler != null)
            return new Refusal(
                RefusalCode.Structure,
                "The station map icon has a culler of type "
                    + culler.GetType().FullName
                    + ". The patcher can't move that culler with it."
            );
        return null;
    }

    protected override MapIconObservation ObserveObject(GameObject go) =>
        new MapIconObservation(
            ReadRootState(go),
            go.activeInHierarchy,
            go.transform.parent == null ? null : go.transform.parent.gameObject,
            Registered(go)
        );

    static bool? Registered(GameObject go)
    {
        var map = MapBuilder.Shared;
        if (map == null)
            return null;
        var held = go.GetComponent<MapIcon>();
        if (held == null)
            return false;
        var icons = UiAccess.MapIcons(map)
            ?? throw new InvalidOperationException("The map's icon registrations are unavailable");
        return icons.Contains(held);
    }
}
