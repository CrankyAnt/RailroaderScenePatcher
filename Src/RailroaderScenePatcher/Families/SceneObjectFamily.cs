// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using Helpers.Culling;
using Model.Ops;
using Model.Ops.Definition;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Scenery;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class SceneObjectFamily : ModFamily
{
    const string Pile = SceneObjectRules.StoragePile,
        LogPond = SceneObjectRules.LogPond,
        LakeSurface = SceneObjectRules.LakeSurface;
    readonly bool isTop;

    SceneObjectFamily(bool isTop)
    {
        this.isTop = isTop;
    }

    internal static SceneObjectFamily Top() => new SceneObjectFamily(isTop: true);

    internal static SceneObjectFamily Child() => new SceneObjectFamily(isTop: false);

    public override FamilyId FamilyId => isTop ? FamilyId.SceneObject : FamilyId.ChildObject;
    protected override string UnavailableLogKey => "groups and parts";
    public override bool MovesGroundMasks => true;
    public override bool IsTopSceneObject => isTop;
    public override bool IsChildPart => !isTop;
    public override bool UsesGroupEnabled => true;
    public override bool UsesCulledActivity => true;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        if (!isTop)
        {
            if (context.GroupWorld == null || context.GroupHolds == null)
                throw new InvalidOperationException(
                    context.UnavailableReason(SceneObjects.Structure) ?? "groups are unavailable"
                );
            return new ChildObjects(context.GroupWorld, context.GroupHolds, masks: context.GroundMasks);
        }
        var groupWorld = context.GroupWorld = new GroupWorld(context.TrackPlaced);
        var holds = context.GroupHolds = new PartHolds();
        var handler = context.SceneObjects = new SceneObjects(
            groupWorld,
            Capability.Unchecked,
            holds,
            context.GroundMasks,
            context.TrackPlaced
        );
        context.MarkerScene?.UseGroups(groupWorld, holds);
        return handler;
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var go = target.gameObject;
        ObserveHierarchy(go, context, details);
        if (!isTop)
        {
            Refusal? partRefusal = null;
            context.Read(() => partRefusal = GroupWorld.PartProblemRefusal(go, context.GroupRefusal));
            details.Refusal = partRefusal;
            details.Structure = partRefusal == null ? Structure : null;
            details.Operations =
                partRefusal == null
                    ? ObjectOperations.PartOperations
                    : ObjectOperations.NotEditable(partRefusal.Detail);
            return;
        }
        Refusal? groupRefusal = null;
        SceneObjectVerdict? verdict = null;
        context.Read(() =>
        {
            verdict = NativeSceneObjects.VerdictOf(go);
            groupRefusal = context.GroupRefusal != null ? context.GroupRefusal(go) : GroupWorld.ProblemRefusal(go);
        });
        details.InspectionOnly = ObjectOperations.GroupInspectionOnlyRefusal(verdict, context.Family);
        details.GroupMoveRefusal = ObjectOperations.GroupMoveRefusal(verdict);
        details.Refusal = groupRefusal;
        details.Structure = details.InspectionOnly == null && groupRefusal == null ? Structure : null;
        details.Operations =
            details.InspectionOnly != null ? details.InspectionOnly.LabeledDetail
            : groupRefusal == null
                ? (verdict?.Crossbuck == true ? ObjectOperations.CrossbuckOperations : ObjectOperations.GroupOperations)
            : ObjectOperations.NotEditable(groupRefusal.Detail);
        details.Category = verdict?.Category;
        details.Kind = verdict?.Kind;
        details.Bridge = verdict != null ? verdict.Bridge : BridgeKind.None;
        details.HoldsTrackMarkers = verdict?.HoldsTrackMarkers == true;
        details.Crossbuck = verdict?.Crossbuck == true;
        if (verdict is { Crossbuck: true } crossbuck)
            context.Read(() =>
            {
                details.PadMarkerId = NativeSceneObjects.TargetPadMarkerId(go);
                details.DisplayName = SceneObjectRules.CrossbuckName(
                    crossbuck.Path,
                    details.PadMarkerId,
                    NativeSceneObjects.SharedCrossingNames()
                );
            });
    }

    void ObserveHierarchy(GameObject go, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var components = context.Components;
        details.Dependencies.Add(
            isTop ? "The colliders of this object and its parts move with it." : SceneObjectRules.PartCullingDependency
        );
        if (isTop && (go.GetComponent<SimpleCuller>() != null || go.GetComponent<GameObjectCuller>() != null))
            details.Dependencies.Add(SceneObjectRules.CullingDependency);
        var hasPile = false;
        var pileCount = 0;
        Component? firstPond = null;
        var pondCount = 0;
        var hasLakeSurface = false;
        for (var i = 0; i < components.Length; i++)
        {
            var component = components[i];
            if (component == null)
                continue;
            var type = component.GetType();
            if (type == typeof(Pile))
            {
                pileCount++;
                if (component.gameObject == go)
                    hasPile = true;
            }
            else if (type == typeof(LogPond))
            {
                if (firstPond == null)
                    firstPond = component;
                pondCount++;
            }
            else if (!hasLakeSurface && type.FullName == LakeSurface)
            {
                hasLakeSurface = true;
            }
        }
        StorageLink? link = null;
        var logPond = false;
        var logPondsBelow = 0;
        if (!isTop && hasPile)
            context.Read(() =>
            {
                var storage = PileStorage(go);
                if (storage != null)
                {
                    link = storage.Item1;
                    details.StorageName = storage.Item2;
                    details.Dependencies.Add("Moving the pile rebuilds its logs and collider at the new position.");
                }
            });
        var pond = firstPond;
        if (!hasPile && pondCount != 0 && pond != null)
            context.Read(() =>
            {
                var self = pond.gameObject == go;
                var storage = PileStorage(pond.gameObject);
                details.StorageName = storage?.Item2;
                if (self)
                {
                    logPond = true;
                    link = storage?.Item1;
                }
                else
                    logPondsBelow = pondCount;
                if (self)
                    details.Dependencies.Add("Moving the log pond updates where it lays out its logs.");
            });
        if (hasLakeSurface)
        {
            details.BatchedLake = GroupWorld.BatchedLake(go);
            details.Dependencies.Add(InventoryPresentationState.LakeSurfaceDependency(details.BatchedLake));
        }
        details.IndustryStorage = new IndustryStorage(link, logPond, logPondsBelow, hasPile ? 0 : pileCount);
        details.Bindings.AddRange(details.IndustryStorage.Bindings);
        context.Read(() =>
        {
            var ids = GroupWorld.ConstructionSegmentsOf(go);
            if (ids == null)
                return;
            details.Dependencies.Add(InventoryPresentationState.ConstructionDependency);
            details.ConstructionIds = ids;
        });
        context.Read(() => InteractiveBindings(go, isTop ? go : NativeSceneObjects.TopObjectOf(go), details));
    }

    static void InteractiveBindings(GameObject go, GameObject? root, FamilyObservationDetails details)
    {
        if (!NativeSceneObjects.HoldsToggles(root))
            return;
        var owned = new List<GameObject>();
        void Own(Transform t)
        {
            if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0)
                return;
            owned.Add(t.gameObject);
            foreach (Transform child in t)
                if (!NativeSceneObjects.IsPart(child.gameObject))
                    Own(child);
        }
        Own(go.transform);
        var bindings = new List<InteractiveBinding>();
        int toggles = 0,
            holders = 0;
        foreach (var at in owned)
        {
            var components = at.GetComponents<Component>().Where(c => c != null).ToArray();
            var types = components.Select(c => c.GetType().FullName).ToArray();
            foreach (var toggle in components.OfType<KeyValuePickableToggle>())
            {
                bindings.Add(new ToggleBinding(ToggleBinding.KindOf(types), toggle.key));
                toggles++;
            }
            if (types.Contains(Core.Scene.InteractiveBindings.KeyValueObject))
            {
                var keyValue = components.OfType<GlobalKeyValueObject>().FirstOrDefault();
                bindings.Add(new SavedStatesBinding(keyValue == null ? null : keyValue.globalObjectId));
                holders++;
            }
            foreach (var text in components.OfType<TextMeshPro>())
            {
                if (!String.IsNullOrWhiteSpace(text.text))
                    bindings.Add(
                        new NameTextBinding(
                            String.Join(" ", text.text.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries)).Trim()
                        )
                    );
            }
        }
        if (toggles != 0)
            details.Dependencies.Add(
                "The game uses this toggle's collider to detect clicks. It reads the toggle's setting from the key-value object above it."
            );
        var saved = go.GetComponentsInChildren<Component>(true)
            .Where(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0)
            .Select(c => c.GetType().FullName)
            .ToArray();
        var holdersBelow = saved.Count(type => type == Core.Scene.InteractiveBindings.KeyValueObject) - holders;
        var below = saved.Count(type => type == Core.Scene.InteractiveBindings.PickableToggle) - toggles;
        details.Interactive = new Core.Scene.InteractiveBindings(bindings, holdersBelow, below);
    }

    static readonly char[] LineBreaks = { '\r', '\n' };
    static Dictionary<BulkScenery, Tuple<StorageLink, string>>? storageByScenery;

    internal static void InvalidateStorage()
    {
        storageByScenery = null;
    }

    static Tuple<StorageLink, string>? PileStorage(GameObject pile)
    {
        if (pile == null)
            return null;
        BulkScenery? scenery = pile.GetComponent<Pile>();
        if (scenery == null)
            scenery = pile.GetComponent<LogPond>();
        if (scenery == null)
            return null;
        if (storageByScenery == null)
        {
            var map = new Dictionary<BulkScenery, Tuple<StorageLink, string>>();
            foreach (
                var storage in Resources
                    .FindObjectsOfTypeAll<BulkIndustryStorageSynchronizer>()
                    .Where(c => c != null && SceneHierarchy.Loaded(c))
                    .OrderBy(c => c.GetInstanceID())
            )
            {
                if (
                    !SceneryAccess.TryStorageSync(storage, out var filled, out var componentId, out var loadId)
                    || filled == null
                )
                    continue;
                Tuple<StorageLink, string>? info = null;
                foreach (var item in filled)
                {
                    if (!(item is BulkScenery bulk) || bulk == null || map.ContainsKey(bulk))
                        continue;
                    if (info == null)
                    {
                        string? industry = null,
                            load = null;
                        try
                        {
                            var ops = OpsController.Shared;
                            var dot = componentId?.IndexOf('.') ?? -1;
                            var found =
                                ops == null || componentId == null || dot <= 0
                                    ? null
                                    : ops.IndustryForId(componentId.Substring(0, dot));
                            industry = found == null ? null : found.name;
                        }
                        catch (Exception e)
                        {
                            PatcherLog.Debug(
                                "Couldn't read the industry for storage "
                                    + componentId
                                    + ": "
                                    + PatcherLog.Reason(e, useBaseException: true)
                            );
                        }
                        try
                        {
                            var known = CarLoadLibrary.GetLoad(loadId);
                            load = known?.description;
                        }
                        catch (Exception e)
                        {
                            PatcherLog.Debug(
                                "Couldn't read load "
                                    + loadId
                                    + " for storage "
                                    + componentId
                                    + ": "
                                    + PatcherLog.Reason(e, useBaseException: true)
                            );
                        }
                        info = Tuple.Create(
                            new StorageLink(componentId, loadId),
                            InventoryPresentationState.StorageName(industry, load, componentId, loadId)
                        );
                    }
                    map[bulk] = info;
                }
            }
            storageByScenery = map;
        }
        return storageByScenery.TryGetValue(scenery, out var result) ? result : null;
    }
}
