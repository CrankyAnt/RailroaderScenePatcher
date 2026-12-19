// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Game.Mow;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class BridgeFamily : UnityTargetWorld<BridgeObservation>
{
    const string SceneryType = "Game.Mow.TrackConstructionScenery";
    const float TrestleRadius = 250f;
    const string BridgeDependency =
        "The bridge's colliders move with it. The construction controller that shows or hides parts of the bridge is a separate object and stays in place.";
    const string BridgeOperations = "Move, rotate, enable, or disable the bridge. Track scenery stays in place.";

    readonly Dictionary<GameObject, AutoTrestle.AutoTrestle[]> trestles =
        new Dictionary<GameObject, AutoTrestle.AutoTrestle[]>();

    public override FamilyId FamilyId => FamilyId.Bridge;
    protected override string DependencyText => BridgeDependency;
    protected override string OperationsText => BridgeOperations;
    protected override bool KeepStructureWhenRefused => true;
    protected override string ExpectedComponent => CullerTypes.RendererCuller;
    protected override bool FloatingOriginOnly => true;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        if (!SceneCoordinates.Available)
            throw new InvalidOperationException("Bridge prerequisites unavailable");
        SceneCoordinates.RequireSharedMember();
        SceneryAccess.RequireTrestleMembers();
        return new BridgeScene(new BridgeFamily(), Capability.Unchecked, context.GroundMasks);
    }

    protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.IsBridge(go);

    protected override void AfterPreflight(GameObject go) => SceneCoordinates.CheckedMap(go.transform.position);

    protected override Refusal? CheckTarget(GameObject? bridge)
    {
        if (bridge == null || !Loaded(bridge) || !NativeSceneObjects.IsBridge(bridge))
            return new Refusal(RefusalCode.Structure, "This object isn't a supported bridge in the loaded map");
        if (bridge.transform.parent == null || !bridge.transform.parent.gameObject.activeInHierarchy)
            return new Refusal(RefusalCode.ParentInactive, "The objects above the bridge must be active");
        var rootCuller = bridge.GetComponent<RendererCuller>();
        if (rootCuller == null || !rootCuller.enabled)
            return new Refusal(RefusalCode.Structure, "The bridge root's renderer culler must be enabled");
        var components = bridge.GetComponentsInChildren<Component>(true);
        var common = CheckStaticComponents(
            components,
            "The bridge hierarchy is missing a script",
            "The bridge contains a rigidbody. The patcher only supports static bridge colliders"
        );
        if (common != null)
            return common;
        var owned = components.FirstOrDefault(c =>
        {
            var n = c.GetType().FullName ?? "";
            return n.StartsWith("Track.", StringComparison.Ordinal)
                || n.StartsWith("AutoTrestle.", StringComparison.Ordinal)
                || n == SceneryType;
        });
        if (owned != null)
            return new Refusal(
                RefusalCode.Structure,
                "Unexpected track-owned component " + owned.GetType().FullName + " in the bridge hierarchy"
            );
        if (!components.Any(c => c is Collider))
            return new Refusal(RefusalCode.Structure, "The bridge has no colliders");
        foreach (
            var controller in Resources
                .FindObjectsOfTypeAll<TrackConstructionScenery>()
                .Where(c => c != null && Loaded(c.gameObject))
        )
        {
            if (controller.entries == null)
                return new Refusal(RefusalCode.Members, "Construction scenery entries unavailable");
            foreach (var entry in controller.entries)
            {
                if (entry.targets == null)
                    return new Refusal(RefusalCode.Members, "Construction scenery targets unavailable");
                if (entry.targets.Any(t => t != null && bridge.transform.IsChildOf(t.transform)))
                    return new Refusal(
                        RefusalCode.Structure,
                        "Construction scenery controls the bridge root's activity"
                    );
            }
        }
        return null;
    }

    protected override BridgeObservation ObserveObject(GameObject bridge)
    {
        Physics.SyncTransforms();
        var root = bridge.transform;
        var colliders = new List<ColliderState>();
        foreach (var c in bridge.GetComponentsInChildren<Collider>(true))
        {
            var t = c.transform;
            var chain = true;
            for (var node = t; node != null && node != root; node = node.parent)
                chain &= node.gameObject.activeSelf;
            var local = root.InverseTransformPoint(t.position);
            var turn = Quaternion.Inverse(root.rotation) * t.rotation;
            colliders.Add(
                new ColliderState(
                    Relative(root, t) + "|" + c.GetType().FullName + "|" + c.GetInstanceID(),
                    Shape(c),
                    c.enabled,
                    chain,
                    c.gameObject.activeInHierarchy,
                    new double[] { local.x, local.y, local.z },
                    new double[] { turn.x, turn.y, turn.z, turn.w },
                    BoundsFollow(c)
                )
            );
        }
        return new BridgeObservation(
            ReadRootState(bridge),
            bridge.activeInHierarchy,
            colliders,
            ReadSeparateScenery(bridge)
        );
    }

    protected override void AfterSetPlacement(GameObject bridge)
    {
        foreach (
            var c in bridge
                .GetComponentsInChildren<RendererCuller>(true)
                .Where(c => c != null && c.enabled && c.gameObject.activeInHierarchy)
        )
            c.RequestUpdateCullingPosition();
    }

    static string Relative(Transform root, Transform t) => t == root ? "." : Relative(root, t.parent) + "/" + t.name;

    static string F(float n) => n.ToString("R", CultureInfo.InvariantCulture);

    static double[] V(Vector3 v) => new double[] { v.x, v.y, v.z };

    static double[] Q(Quaternion q) => new double[] { q.x, q.y, q.z, q.w };

    internal static ColliderShape Shape(Collider c)
    {
        var type = c.GetType().FullName;
        var trigger = c.isTrigger;
        var layer = c.gameObject.layer;
        double offset = c.contactOffset;
        if (c is BoxCollider box)
            return new ColliderShape(type, trigger, layer, offset, center: V(box.center), size: V(box.size));
        if (c is SphereCollider sphere)
            return new ColliderShape(type, trigger, layer, offset, center: V(sphere.center), radius: sphere.radius);
        if (c is CapsuleCollider capsule)
            return new ColliderShape(
                type,
                trigger,
                layer,
                offset,
                center: V(capsule.center),
                radius: capsule.radius,
                height: capsule.height,
                direction: capsule.direction
            );
        if (c is MeshCollider mesh)
        {
            var shared = mesh.sharedMesh;
            return new ColliderShape(
                type,
                trigger,
                layer,
                offset,
                mesh: shared == null ? 0 : shared.GetInstanceID(),
                vertices: shared == null ? 0 : shared.vertexCount,
                convex: mesh.convex,
                cooking: (int)mesh.cookingOptions
            );
        }
        return new ColliderShape(type, trigger, layer, offset);
    }

    internal static bool BoundsFollow(Collider c)
    {
        if (!c.enabled || !c.gameObject.activeInHierarchy)
            return true;
        Vector3 center;
        if (c is BoxCollider box)
            center = box.center;
        else if (c is SphereCollider sphere)
            center = sphere.center;
        else if (c is CapsuleCollider capsule)
            center = capsule.center;
        else
            return true;
        return (c.bounds.center - c.transform.TransformPoint(center)).magnitude <= 0.01f;
    }

    SeparateScenery ReadSeparateScenery(GameObject bridge)
    {
        if (!trestles.TryGetValue(bridge, out var selected))
            trestles.Add(bridge, selected = TrestlesNear(bridge.transform.position));
        var construction = new List<ConstructionSceneryState>();
        foreach (
            var controller in Resources
                .FindObjectsOfTypeAll<TrackConstructionScenery>()
                .Where(c => c != null && Loaded(c.gameObject))
                .OrderBy(c => c.GetInstanceID())
        )
        {
            var entries = new List<ConstructionEntryState>();
            var references = false;
            foreach (var entry in controller.entries)
            {
                var targets = entry.targets;
                entries.Add(
                    new ConstructionEntryState(
                        (int)entry.trackConstructionState,
                        SceneryAccess.ConditionOf(entry.condition),
                        targets.Select(g => g == null ? (int?)null : g.GetInstanceID())
                    )
                );
                references |= targets.Any(g => g != null && g.transform.IsChildOf(bridge.transform));
            }
            if (!references)
                continue;
            var t = controller.transform;
            construction.Add(
                new ConstructionSceneryState(
                    controller.GetInstanceID(),
                    SceneHierarchy.PathOf(t),
                    V(t.localPosition),
                    Q(t.localRotation),
                    controller.gameObject.activeSelf,
                    controller.enabled,
                    controller.segmentIds,
                    entries
                )
            );
        }
        return new SeparateScenery(Trestles(selected), construction);
    }

    internal static IReadOnlyList<TrestleState?> Trestles(IEnumerable<AutoTrestle.AutoTrestle> selected)
    {
        var found = new List<TrestleState?>();
        foreach (var c in selected)
        {
            if (c == null)
            {
                found.Add(null);
                continue;
            }
            var t = c.transform;
            var points = c.controlPoints?.Select(point =>
                point == null ? null : (IReadOnlyList<double>)V(point.position).Concat(Q(point.rotation)).ToArray()
            );
            var matrices = new StringBuilder();
            var count = 0;
            var beams = SceneryAccess.BeamMatrices(c);
            if (beams != null)
                foreach (var m in beams)
                {
                    for (var i = 0; i < 16; i++)
                        matrices.Append(F(m[i])).Append(',');
                    matrices.Append(';');
                    count++;
                }
            string hash;
            using (var sha = SHA256.Create())
                hash = BitConverter
                    .ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(matrices.ToString())))
                    .Replace("-", "");
            found.Add(
                new TrestleState(
                    c.GetInstanceID(),
                    SceneHierarchy.PathOf(t),
                    t.parent == null ? 0 : t.parent.GetInstanceID(),
                    V(t.localPosition),
                    Q(t.localRotation),
                    V(t.localScale),
                    c.gameObject.activeSelf,
                    c.gameObject.activeInHierarchy,
                    c.enabled,
                    SceneryAccess.HasGenerated(c),
                    points,
                    count,
                    hash
                )
            );
        }
        return found;
    }

    internal static AutoTrestle.AutoTrestle[] TrestlesNear(Vector3 center) =>
        Resources
            .FindObjectsOfTypeAll<AutoTrestle.AutoTrestle>()
            .Where(c => c != null && Loaded(c.gameObject) && Near(c, center))
            .OrderBy(c => c.GetInstanceID())
            .ToArray();

    static bool Near(AutoTrestle.AutoTrestle c, Vector3 center)
    {
        if ((c.transform.position - center).magnitude <= TrestleRadius)
            return true;
        if (c.controlPoints == null)
            return false;
        foreach (var point in c.controlPoints)
            if (point != null && (c.transform.TransformPoint(point.position) - center).magnitude <= TrestleRadius)
                return true;
        return false;
    }
}
