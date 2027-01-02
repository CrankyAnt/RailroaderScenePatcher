// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Mow;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using RollingStock;
using RollingStock.Controls;
using Track;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal static class NativeSceneObjects
{
    const string Marker = SceneObjectRules.Marker,
        Span = "Track.TrackSpan",
        Crossing = CrossingCoverageScene.ComponentType,
        Milepost = MilepostScene.Component,
        ConstructionScenery = ConstructionSceneryScene.ComponentType;

    static Component? Get(GameObject go, string type) => SceneHierarchy.Get(go, type);

    static HierarchyNode Facts(GameObject go) => new HierarchyNode(go.transform, driven);

    internal static IHierarchyNode? ClassificationFacts(GameObject? go) => go == null ? null : Facts(go);

    internal static SceneObjectRules.ScopeRule Scope(GameObject go) => SceneObjectRules.ScopeOf(Facts(go));

    internal static bool InScope(GameObject go, bool starterPlacement = false) =>
        SceneObjectRules.InScope(Facts(go), starterPlacement);

    internal static bool StationIcon(GameObject go) => SceneObjectRules.StationIcon(Facts(go));

    static Dictionary<GameObject, GameObject>? separateConstruction;

    static Dictionary<GameObject, GameObject> SeparateConstruction()
    {
        if (separateConstruction != null)
            return separateConstruction;
        var found = new Dictionary<GameObject, GameObject>();
        foreach (var controller in Resources.FindObjectsOfTypeAll<TrackConstructionScenery>())
        {
            if (controller == null || !SceneHierarchy.Loaded(controller.gameObject))
                continue;
            if (SceneObjectRules.ControlledBridge(Facts(controller.gameObject)) is HierarchyNode root)
                found[controller.gameObject] = root.Transform.gameObject;
        }
        return separateConstruction = found;
    }

    internal static void RefreshSeparateConstruction()
    {
        separateConstruction = null;
    }

    internal static bool ConstructionSceneryForBridge(GameObject go) =>
        go != null && SeparateConstruction().ContainsKey(go);

    internal static bool IsBridge(GameObject go)
    {
        if (go == null || !InScope(go))
            return false;
        return ModObjectWorld.IsBridgeCopy(go)
            || (Get(go, CullerTypes.RendererCuller) != null && SeparateConstruction().ContainsValue(go));
    }

    internal static string? MarkerKind(Component? marker) =>
        marker is TrackMarker tm ? Convert.ToString(tm.type, CultureInfo.InvariantCulture) : null;

    static HashSet<object>? photoRigMarkers;

    static HashSet<object> PhotoRigMarkers() => photoRigMarkers ?? ReadPhotoRigMarkers();

    internal static void RefreshPhotoMarkers() => ReadPhotoRigMarkers();

    static HashSet<object> ReadPhotoRigMarkers()
    {
        var found = new HashSet<object>();
        try
        {
            foreach (var rig in Resources.FindObjectsOfTypeAll<BuilderPhotoController>())
            {
                var held = SceneryAccess.PhotoRigMarker(rig);
                if (held != null)
                    found.Add(held);
            }
        }
        catch { }
        return photoRigMarkers = found;
    }

    static StarterSetups starters = new StarterSetups(null);
    static HashSet<Transform> starterHolders = new HashSet<Transform>();
    internal static StarterSetups Starters => starters;

    internal static void ReadStarters()
    {
        try
        {
            starters = TrackMarkerFamily.StarterSetups();
        }
        catch (Exception e)
        {
            starters = StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true));
        }
        starterHolders = new HashSet<Transform>(
            starters
                .Markers.OfType<Component>()
                .Where(marker => marker != null && marker.transform.parent != null)
                .Select(marker => marker.transform.parent)
        );
    }

    enum Candidate
    {
        None,
        Transform,
        Milepost,
        SpawnPoint,
        Marker,
        Span,
        Crossing,
        Mast,
        Gate,
        Bell,
        RendererCuller,
        ConstructionScenery,
        StationIcon,
    }

    static readonly Dictionary<Type, Candidate> candidateByRuntimeType = new Dictionary<Type, Candidate>();

    static Candidate CandidateOf(Type runtimeType) =>
        typeof(Transform).IsAssignableFrom(runtimeType)
            ? Candidate.Transform
            : runtimeType.FullName switch
            {
                Milepost => Candidate.Milepost,
                SpawnPoints.Component => Candidate.SpawnPoint,
                Marker => Candidate.Marker,
                Span => Candidate.Span,
                Crossing => Candidate.Crossing,
                ExistingEquipmentScene.MastComponent => Candidate.Mast,
                ExistingEquipmentScene.GateComponent => Candidate.Gate,
                ExistingEquipmentScene.BellComponent => Candidate.Bell,
                CullerTypes.RendererCuller => Candidate.RendererCuller,
                ConstructionScenery => Candidate.ConstructionScenery,
                StationMapIconRules.Component => Candidate.StationIcon,
                _ => Candidate.None,
            };

    internal static FamilyId FamilyOf(Component c)
    {
        var runtimeType = c.GetType();
        if (!candidateByRuntimeType.TryGetValue(runtimeType, out var candidate))
            candidateByRuntimeType[runtimeType] = candidate = CandidateOf(runtimeType);
        if (candidate == Candidate.None)
            return FamilyId.None;
        var go = c.gameObject;
        var starter = candidate == Candidate.Marker && starters.Use(c) == StarterUse.Used;
        if (!InScope(go, starter))
            return FamilyId.None;
        return candidate switch
        {
            Candidate.Transform => TransformFamily(go),
            Candidate.Milepost => FamilyId.Milepost,
            Candidate.SpawnPoint => FamilyId.SpawnPoint,
            Candidate.Marker => MarkerFamily(c, go),
            Candidate.Span => SceneObjectRules.SpanListed(
                !Transient(c.transform, null),
                CrossingCoverageWorld.Owns(c),
                CrossingEquipmentWorld.HolderOf(c) != null
            )
                ? FamilyId.TrackSpan
                : FamilyId.None,
            Candidate.Crossing => FamilyId.CrossingController,
            Candidate.Mast or Candidate.Gate or Candidate.Bell => CrossingEquipmentFamily(c, candidate),
            Candidate.RendererCuller => IsBridge(go) ? FamilyId.Bridge
            : SceneObjectRules.LocationSign(Facts(go)) ? FamilyId.LocationSign
            : FamilyId.None,
            Candidate.ConstructionScenery => ConstructionSceneryForBridge(go)
                ? FamilyId.BridgeConstruction
                : FamilyId.None,
            Candidate.StationIcon => StationIcon(go) ? FamilyId.StationMapIcon : FamilyId.None,
            _ => FamilyId.None,
        };
    }

    static FamilyId TransformFamily(GameObject go)
    {
        var group = TransformGroupFamily(go);
        return group == FamilyId.None && IsListedCrossing(go) ? FamilyId.CrossingObject : group;
    }

    static FamilyId MarkerFamily(Component marker, GameObject go)
    {
        var kind = MarkerKind(marker);
        if (!BindingRules.Listed(kind, false, PhotoRigMarkers().Contains(marker)) || Get(go, Milepost) != null)
            return FamilyId.None;
        return starters.Family(
            marker,
            SceneFamilies.OfMarker(kind, Get(go, SceneObjectRules.PadBuilder) != null),
            starterHolders.Contains(marker.transform.parent)
        );
    }

    static FamilyId CrossingEquipmentFamily(Component equipment, Candidate candidate)
    {
        if (NativeInventory.Parent(equipment, Crossing) == null)
            return FamilyId.None;
        if (candidate == Candidate.Bell)
            return FamilyId.CrossingBell;
        return candidate == Candidate.Gate && CrossingEquipmentWorld.OnLightObject(equipment.transform)
            ? FamilyId.None
            : FamilyId.CrossingMast;
    }

    internal static StarterReading StarterReading(Component marker, string kind, bool pad) =>
        starters.Reading(marker, kind, pad);

    internal static bool IsCrossingObject(GameObject go)
    {
        if (go == null || !SceneHierarchy.Loaded(go) || !InScope(go))
            return false;
        if (go.GetComponentInParent<GradeCrossingController>() != null || go.GetComponent<TrackMarker>() != null)
            return false;
        return ModObjectWorld.IsModObject(go) || CrossingObjectWorld.PadMarkers(go).Any();
    }

    static bool IsListedCrossing(GameObject go) =>
        IsCrossingObject(go) && CrossingObjectWorld.PadMarkers(go).Any() && TransformGroupFamily(go) == FamilyId.None;

    internal static bool OfferedOnlyByGroup(SceneObservation? row) => row?.FamilyId == FamilyId.CrossingObject;

    internal sealed class SceneComplex
    {
        internal object Key { get; }
        internal GameObject Anchor { get; }
        internal ComplexKind Kind { get; }
        internal IReadOnlyList<(SceneObservation Row, bool Stands, bool ChoiceRoot)> Members { get; }
        internal SceneObservation? WholeCrossing { get; }

        internal SceneComplex(
            object key,
            GameObject anchor,
            ComplexKind kind,
            IReadOnlyList<(SceneObservation, bool, bool)> members,
            SceneObservation? wholeCrossing
        )
        {
            Key = key;
            Anchor = anchor;
            Kind = kind;
            Members = members;
            WholeCrossing = wholeCrossing;
        }
    }

    static bool OutsideComplexes(IReadOnlyList<SceneObservation> observations, SceneObservation row) =>
        SceneObjectRules.SpanWithoutRow(row) || OutlinerGrouping.IsDissolved(observations, row) || row.SeparatePart;

    static GameObject AnchorObject(object anchor) =>
        anchor switch
        {
            GameObject go => go,
            Tuple<GameObject, string> pad => pad.Item1,
            _ => throw new InvalidOperationException(
                "A scene complex is anchored on " + anchor.GetType().FullName + " instead of a scene object."
            ),
        };

    internal static IEnumerable<SceneComplex> ComplexesOf(IReadOnlyList<SceneObservation> observations)
    {
        var all = new List<SceneObservation>(observations.Count);
        Dictionary<object, List<SceneObservation>>? crossingObjects = null;
        for (var i = 0; i < observations.Count; i++)
        {
            var row = observations[i];
            if (OutsideComplexes(observations, row))
                continue;
            if (OfferedOnlyByGroup(row))
            {
                crossingObjects ??= new Dictionary<object, List<SceneObservation>>();
                if (!crossingObjects.TryGetValue(row.Handle, out var list))
                    crossingObjects[row.Handle] = list = new List<SceneObservation>();
                list.Add(row);
            }
            else
                all.Add(row);
        }
        var currentVerdicts = Verdicts();
        var roots = new bool[all.Count];
        var hasComplexCandidate = false;
        HashSet<Tuple<GameObject, string>>? sharedPads = null;
        for (var i = 0; i < all.Count; i++)
        {
            var row = all[i];
            var isRoot =
                SceneObjectRules.InFamilies(row.FamilyId)
                && row.GroupPath == null
                && row.Handle is GameObject rootGo
                && rootGo != null
                && currentVerdicts.TryGetValue(rootGo, out var verdict)
                && verdict != null
                && (
                    verdict.Disposition == GroupDisposition.Group
                    || (verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Category != null)
                );
            roots[i] = isRoot;
            var crossbuck = SceneObjectRules.IsCrossbuck(row);
            if (
                isRoot
                || row.FamilyId == FamilyId.CrossingController
                || row.FamilyId == FamilyId.BridgeConstruction
                || crossbuck
            )
                hasComplexCandidate = true;
            if (
                crossbuck
                && row.Identity.PadMarkerId is { } padMarkerId
                && row.Handle is GameObject go
                && go != null
                && go.transform.parent != null
            )
            {
                sharedPads ??= new HashSet<Tuple<GameObject, string>>();
                sharedPads.Add(Tuple.Create(go.transform.parent.gameObject, padMarkerId));
            }
        }
        if (!hasComplexCandidate)
            yield break;
        var splitCrossings =
            sharedPads == null
                ? null
                : new HashSet<GameObject>(
                    sharedPads.Select(pad => pad.Item1).Distinct().Where(CrossingObjectWorld.HasSeveralPads)
                );

        object? CrossingOf(SceneObservation row, Transform parent)
        {
            var crossbuck = SceneObjectRules.IsCrossbuck(row);
            if (!crossbuck && row.FamilyId != FamilyId.CrossingPad)
                return null;
            if (parent == null)
                return null;
            var holder = parent.gameObject;
            var id = crossbuck ? row.Identity.PadMarkerId : row.OriginalPadMarkerId ?? row.MarkerId;
            return id != null && sharedPads != null && sharedPads.Contains(Tuple.Create(holder, id))
                ? (object)Tuple.Create(holder, id)
                : holder;
        }

        var ancestorChains = new Dictionary<Transform, object[]>();
        object[] AncestorsOf(Transform parent)
        {
            if (parent == null)
                return Array.Empty<object>();
            if (ancestorChains.TryGetValue(parent, out var cached))
                return cached;
            var chain = new List<object>();
            for (var t = parent; t != null; t = t.parent)
            {
                if (ancestorChains.TryGetValue(t, out var tail))
                {
                    chain.AddRange(tail);
                    break;
                }
                chain.Add(t.gameObject);
            }
            var result = chain.ToArray();
            ancestorChains[parent] = result;
            return result;
        }

        SceneObservation? WholeCrossingAt(GameObject root)
        {
            if (
                root == null
                || (splitCrossings != null && splitCrossings.Contains(root))
                || crossingObjects == null
                || !crossingObjects.TryGetValue(root, out var candidates)
            )
                return null;
            for (var c = 0; c < candidates.Count; c++)
                if (candidates[c].Position.Count == 3)
                    return candidates[c];
            return null;
        }

        var facts = new GroupObject?[all.Count];
        for (var i = 0; i < all.Count; i++)
        {
            var row = all[i];
            if (!(row.Handle is GameObject go) || go == null || row.SeparatePart)
                continue;
            var parent = go.transform.parent;
            var targets = row.FamilyId == FamilyId.BridgeConstruction ? ConstructionTargets(go) : null;
            IEnumerable<IEnumerable<object>>? targetsAbove = null;
            if (targets != null)
            {
                var targetChains = new object[targets.Length][];
                for (var t = 0; t < targets.Length; t++)
                    targetChains[t] = AncestorsOf(targets[t].transform.parent);
                targetsAbove = targetChains;
            }
            facts[i] = new GroupObject(
                go,
                AncestorsOf(parent),
                row.FamilyId == FamilyId.CrossingController,
                row.FamilyId == FamilyId.TrackMarker,
                roots[i],
                row.GroupPath != null,
                targets != null,
                targets,
                targetsAbove,
                CrossingOf(row, parent)
            );
        }
        foreach (var group in Complexes.Of(facts))
        {
            var root = AnchorObject(group.Anchor);
            var members = new (SceneObservation Row, bool Stands, bool ChoiceRoot)[group.Members.Count];
            for (var m = 0; m < group.Members.Count; m++)
            {
                var idx = group.Members[m];
                var row = all[idx];
                members[m] = (row, idx == group.Root, ReferenceEquals(row.Handle, root) && OffersComplex(row.FamilyId));
            }
            yield return new SceneComplex(
                (group.Kind, group.Anchor),
                root,
                group.Kind,
                members,
                group.Kind == ComplexKind.GradeCrossingSetup ? WholeCrossingAt(root) : null
            );
        }
    }

    static bool OffersComplex(FamilyId family) =>
        family == FamilyId.SceneObject
        || family == FamilyId.CrossingController
        || family == FamilyId.BridgeConstruction;

    static GameObject[]? ConstructionTargets(GameObject controller)
    {
        try
        {
            var scenery = controller.GetComponent<TrackConstructionScenery>();
            if (scenery == null)
                return Array.Empty<GameObject>();
            var found = new List<GameObject>();
            if (scenery.entries == null)
                return null;
            foreach (var entry in scenery.entries)
            {
                if (entry.targets == null)
                    return null;
                found.AddRange(entry.targets.Where(target => target != null).Select(SwitchHolderOrSelf));
            }
            return found.Distinct().ToArray();
        }
        catch (Exception e)
        {
            SkipGroup(
                controller,
                "the patcher couldn't read which objects it controls: " + PatcherLog.Reason(e, useBaseException: true)
            );
            return null;
        }
    }

    static GameObject SwitchHolderOrSelf(GameObject target)
    {
        var holder = GroupWorld.HeldThrough(target);
        return holder != null ? holder : target;
    }

    static readonly GroupSkips groupSkips = new GroupSkips(PatcherLog.Debug);

    static string GroupPath(GameObject root) => root.scene.name + "/" + SceneHierarchy.PathOf(root.transform);

    internal static void SkipGroup(GameObject root, string reason) =>
        groupSkips.Skip(root == null ? null : GroupPath(root), reason);

    internal static T? ReadGroup<T>(GameObject root, Func<T?> read)
        where T : class => groupSkips.Read(() => GroupPath(root), read);

    internal static IEnumerable<Component> ListedTransforms() =>
        Verdicts()
            .Where(pair => pair.Key != null && TransformGroupFamily(pair.Key) != FamilyId.None)
            .Select(pair => (Component)pair.Key.transform)
            .Concat(Parts().Select(part => (Component)part.transform))
            .Concat(CrossingObjects())
            .ToArray();

    static Component[] CrossingObjects() =>
        Verdicts()
            .Where(pair => pair.Key != null && pair.Value?.Crossbuck == true && pair.Key.transform.parent != null)
            .Select(pair => pair.Key.transform.parent.gameObject)
            .Distinct()
            .Where(IsListedCrossing)
            .Select(go => (Component)go.transform)
            .ToArray();

    internal static IEnumerable<(Transform, FamilyId)> RelatedTransforms(GameObject target)
    {
        var group = TransformGroupFamily(target);
        if (group == FamilyId.None && IsListedCrossing(target))
        {
            yield return (target.transform, FamilyId.CrossingObject);
            foreach (var below in target.GetComponentsInChildren<Transform>(true))
            {
                if (below == target.transform)
                    continue;
                var held = TransformGroupFamily(below.gameObject);
                if (held != FamilyId.None)
                    yield return (below, held);
                else if (IsPart(below.gameObject))
                    yield return (below, FamilyId.ChildObject);
            }
        }
        if (group != FamilyId.None)
        {
            yield return (target.transform, group);
            foreach (var below in target.GetComponentsInChildren<Transform>(true))
                if (below != target.transform && IsPart(below.gameObject))
                    yield return (below, FamilyId.ChildObject);
        }
    }

    static Dictionary<GameObject, SceneObjectVerdict>? verdicts;
    static Dictionary<GameObject, PartVerdict> partVerdicts = new Dictionary<GameObject, PartVerdict>();
    static Dictionary<GameObject, bool> crossingMembership = new Dictionary<GameObject, bool>();
    static Dictionary<GameObject, GameObject> membershipRoots = new Dictionary<GameObject, GameObject>();
    static ILookup<GameObject, GameObject> rangeParts = Enumerable.Empty<GameObject>().ToLookup(part => part);

    sealed class Membership
    {
        internal Membership(bool separate)
        {
            Separate = separate;
        }

        internal readonly bool Separate;
    }

    static readonly ConditionalWeakTable<GameObject, Membership> membershipOverrides =
        new ConditionalWeakTable<GameObject, Membership>();
    static ulong verdictHash;
    static bool hasVerdictHash;
    static int verdictFrame = -1;
    static ClassificationEvidence? evidence;
    internal static ISceneEvidence? Evidence => evidence;
    static readonly Func<IHierarchyNode, Transform?> evidenceTransform = node =>
        (UnpatchedState.Live(node) as HierarchyNode)?.Transform;

    internal static IEnumerable<object?> PrepareEvidence()
    {
        if (evidence != null && evidence.Current)
            yield break;
        var reading = new ClassificationEvidence(evidenceTransform, UnpatchedMatrix, inSteps: true);
        using (var steps = reading.Steps().GetEnumerator())
        {
            while (true)
            {
                try
                {
                    if (!steps.MoveNext())
                        break;
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    yield break;
                }
                yield return null;
            }
        }
        if (evidence == null || !evidence.Current)
            evidence = reading;
    }

    internal static bool VerdictsRead => verdicts != null;
    static readonly ConditionalWeakTable<Transform, StrongBox<Matrix4x4>> unpatchedMapPoses =
        new ConditionalWeakTable<Transform, StrongBox<Matrix4x4>>();

    internal static void RememberUnpatched(Transform root)
    {
        if (root == null)
            return;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (!unpatchedMapPoses.TryGetValue(t, out _))
                unpatchedMapPoses.Add(t, new StrongBox<Matrix4x4>(MapMatrix(t)));
    }

    internal static Matrix4x4 UnpatchedMatrix(Transform t) =>
        unpatchedMapPoses.TryGetValue(t, out var known) ? known.Value : MapMatrix(t);

    static Matrix4x4 MapMatrix(Transform t)
    {
        var m = t.localToWorldMatrix;
        m.SetColumn(3, (Vector4)SceneCoordinates.MapPosition(t) + new Vector4(0, 0, 0, 1));
        return m;
    }

    static readonly ConditionalWeakTable<Transform, double[]> firstMapPositions =
        new ConditionalWeakTable<Transform, double[]>();

    static IReadOnlyList<double>? MapPosition(IHierarchyNode node)
    {
        var position = firstMapPositions.GetValue(((HierarchyNode)node).Transform, transform =>
        {
            var at = SceneCoordinates.MapPosition(transform);
            return new[] { (double)at.x, at.y, at.z };
        });
        return position.All(value => !Double.IsNaN(value) && !Double.IsInfinity(value)) ? position : null;
    }

    internal static void RememberAsIfUnmoved(Transform added, Transform group)
    {
        var unmoved = UnpatchedMatrix(group);
        foreach (var t in added.GetComponentsInChildren<Transform>(true))
        {
            var at = unmoved.MultiplyPoint3x4(group.InverseTransformPoint(t.position));
            firstMapPositions.Remove(t);
            firstMapPositions.Add(t, new double[] { at.x, at.y, at.z });
        }
    }

    static HashSet<Transform> driven = new HashSet<Transform>();

    internal static void Invalidate()
    {
        verdicts = null;
        hasVerdictHash = false;
        separateConstruction = null;
        excludedCategories.Clear();
        categoryHashes.Clear();
        categoryHashesNow.Clear();
        partVerdicts = new Dictionary<GameObject, PartVerdict>();
        crossingMembership = new Dictionary<GameObject, bool>();
        toggleRoots = new HashSet<GameObject>();
        membershipRoots = new Dictionary<GameObject, GameObject>();
        rangeParts = Enumerable.Empty<GameObject>().ToLookup(part => part);
        driven.RemoveWhere(held => held == null);
        SceneObjectFamily.InvalidateStorage();
        SpawnPointFamily.InvalidateSetups();
        CrossingEquipmentWorld.InvalidateHolders();
    }

    internal static void WorldUnloaded()
    {
        Invalidate();
        driven = new HashSet<Transform>();
        evidence = null;
        photoRigMarkers = null;
        starters = new StarterSetups(null);
        starterHolders = new HashSet<Transform>();
    }

    internal static IReadOnlyDictionary<GameObject, SceneObjectVerdict> Verdicts()
    {
        if (verdicts != null && verdictFrame == Time.frameCount)
            return verdicts;
        verdictFrame = Time.frameCount;
        var worlds = new List<GameObject>();
        ulong hash = 14695981039346656037UL;
        categoryHashesNow.Clear();
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (!scene.IsValid() || !scene.isLoaded)
                continue;
            hash = Mix(hash, (uint)scene.handle);
            foreach (var root in scene.GetRootGameObjects())
                if (root != null && Get(root, SceneObjectRules.WorldTransformer) != null)
                {
                    worlds.Add(root);
                    Signature(root.transform, 0, ref hash);
                }
            hash = Mix(hash, 0x9E3779B9U);
        }
        if (verdicts != null && hasVerdictHash && verdictHash == hash)
            return verdicts;
        if (verdicts != null && hasVerdictHash)
            LogChangedCategories();
        categoryHashes.Clear();
        foreach (var pair in categoryHashesNow)
            categoryHashes[pair.Key] = pair.Value;
        var found = new Dictionary<GameObject, SceneObjectVerdict>();
        var parts = new Dictionary<GameObject, PartVerdict>();
        var crossings = new Dictionary<GameObject, bool>();
        var roots = new Dictionary<GameObject, GameObject>();
        var drivenNow = new HashSet<Transform>();
        var togglesNow = new HashSet<GameObject>();
        var nodeCache = new Dictionary<Transform, HierarchyNode>();
        foreach (var world in worlds)
            SceneryAccess.AddDrivenTransforms(world.transform, drivenNow);
        foreach (var world in worlds)
        {
            var worldNode = HierarchyNode.Get(world.transform, drivenNow, nodeCache);
            if (evidence == null || !evidence.Current)
                evidence = new ClassificationEvidence(evidenceTransform, UnpatchedMatrix);
            var classified = SceneObjectRules.Classify(worldNode, evidence);
            foreach (var verdict in classified)
                found[((HierarchyNode)verdict.Node).Transform.gameObject] = verdict;
            foreach (var group in classified.Where(v => v.Disposition == GroupDisposition.Group))
            {
                var topObject = ((HierarchyNode)group.Node).Transform;
                if (topObject.GetComponentsInChildren<KeyValuePickableToggle>(true).Length != 0)
                    togglesNow.Add(topObject.gameObject);
                groupSkips.ReadParts(
                    () => GroupPath(topObject.gameObject),
                    () =>
                    {
                        foreach (var part in SceneObjectRules.Parts(new[] { group }, MapPosition))
                        {
                            var go = ((HierarchyNode)part.Node).Transform.gameObject;
                            parts[go] = part;
                            if (
                                part.Disposition != PartDisposition.NotListed
                                && !SceneObjectRules.StaysInPlace(part.Node)
                            )
                                roots[go] = topObject.gameObject;
                        }
                    }
                );
            }
            foreach (
                var holder in classified
                    .Where(v => v.Crossbuck)
                    .Select(v => ((HierarchyNode)v.Node).Transform.parent)
                    .Distinct()
            )
                ReadCrossingMembership(
                    holder,
                    holder
                        .Cast<Transform>()
                        .Where(child => found.TryGetValue(child.gameObject, out var verdict) && verdict.Crossbuck),
                    crossings,
                    roots,
                    drivenNow
                );
            foreach (var controller in world.GetComponentsInChildren<GradeCrossingController>(true))
                if (
                    controller != null
                    && SceneObjectRules.InScope(HierarchyNode.Get(controller.transform, drivenNow, nodeCache))
                )
                    ReadCrossingMembership(
                        controller.transform,
                        controller
                            .GetComponentsInChildren<Transform>(true)
                            .Where(child =>
                                child != controller.transform
                                && child.GetComponents<Component>().Any(IsCrossingEquipment)
                            ),
                        crossings,
                        roots,
                        drivenNow
                    );
        }
        verdictHash = hash;
        hasVerdictHash = true;
        partVerdicts = parts;
        crossingMembership = crossings;
        driven = drivenNow;
        toggleRoots = togglesNow;
        membershipRoots = roots;
        rangeParts = roots.ToLookup(pair => pair.Value, pair => pair.Key);
        sharedCrossingNames = SceneObjectRules.SharedCrossingNames(
            found.Values.Where(v => v.Disposition == GroupDisposition.Group && v.Crossbuck).Select(v => v.Path)
        );
        return verdicts = found;
    }

    static bool IsCrossingEquipment(Component component)
    {
        if (component == null || component is Transform)
            return false;
        var family = FamilyOf(component);
        return family is FamilyId.CrossingMast or FamilyId.CrossingBell;
    }

    static void ReadCrossingMembership(
        Transform root,
        IEnumerable<Transform> eligible,
        Dictionary<GameObject, bool> crossings,
        Dictionary<GameObject, GameObject> roots,
        HashSet<Transform> drivenNow
    )
    {
        groupSkips.ReadParts(
            () => GroupPath(root.gameObject),
            () =>
            {
                var parts = eligible
                    .Where(child => !Transient(child, root))
                    .Select(child => new HierarchyNode(child, drivenNow))
                    .ToArray();
                var members = SceneObjectRules.GroupMembers(parts, MapPosition);
                foreach (var part in parts)
                {
                    var go = part.Transform.gameObject;
                    crossings[go] = members.Contains(part);
                    roots[go] = root.gameObject;
                }
            }
        );
    }

    static ISet<string> sharedCrossingNames = new HashSet<string>();

    internal static ISet<string> SharedCrossingNames()
    {
        Verdicts();
        return sharedCrossingNames;
    }

    static HashSet<GameObject> toggleRoots = new HashSet<GameObject>();

    internal static bool HoldsToggles(GameObject? root)
    {
        if (root == null)
            return false;
        Verdicts();
        return toggleRoots.Contains(root);
    }

    internal static PartVerdict? PartVerdictOf(GameObject? go)
    {
        if (go == null)
            return null;
        Verdicts();
        return partVerdicts.TryGetValue(go, out var verdict) ? verdict : null;
    }

    internal static bool IsPart(GameObject go) => PartVerdictOf(go)?.Disposition == PartDisposition.Part;

    static GameObject[] Parts()
    {
        Verdicts();
        return partVerdicts
            .Where(pair => pair.Key != null && pair.Value.Disposition == PartDisposition.Part)
            .Select(pair => pair.Key)
            .ToArray();
    }

    internal static bool ResolvesGroup(GameObject go) => SceneObjectRules.ResolvesGroup(VerdictOf(go));

    internal static bool ResolvesPart(GameObject go) => SceneObjectRules.Resolves(PartVerdictOf(go), VerdictOf(go));

    internal static GameObject? CrossingOfCrossbuck(GameObject? go)
    {
        if (go == null || VerdictOf(go)?.Crossbuck != true || go.transform.parent == null)
            return null;
        var crossing = go.transform.parent.gameObject;
        return IsCrossingObject(crossing) ? crossing : null;
    }

    internal static GameObject? TopObjectOf(GameObject? part)
    {
        GameObject? top = null;
        if (part != null)
        {
            var current = Verdicts();
            for (var t = part.transform.parent; t != null && top == null; t = t.parent)
                if (
                    current.TryGetValue(t.gameObject, out var verdict)
                    && verdict?.Disposition == GroupDisposition.Group
                )
                    top = t.gameObject;
        }
        return top;
    }

    static ulong Mix(ulong hash, uint value) => (hash ^ value) * 1099511628211UL;

    static void Signature(Transform t, int depth, ref ulong hash)
    {
        if (depth == 1)
        {
            var own = 14695981039346656037UL;
            Walk(t, 1, ref own, ExcludedCategory(t));
            categoryHashesNow[t] = own;
            hash = Mix(Mix(hash, (uint)own), (uint)(own >> 32));
            return;
        }
        Walk(t, depth, ref hash, false);
    }

    static void Walk(Transform t, int depth, ref ulong hash, bool leaf)
    {
        hash = Mix(hash, (uint)t.GetInstanceID());
        if (leaf || depth >= 3)
            return;
        var count = t.childCount;
        var saved = 0U;
        for (var i = 0; i < count; i++)
        {
            var child = t.GetChild(i);
            if ((child.gameObject.hideFlags & HideFlags.DontSave) != 0)
                continue;
            saved++;
            if (depth == 0)
                Signature(child, 1, ref hash);
            else
                Walk(child, depth + 1, ref hash, false);
        }
        hash = Mix(hash, saved);
    }

    static readonly Dictionary<Transform, bool> excludedCategories = new Dictionary<Transform, bool>();

    static bool ExcludedCategory(Transform category)
    {
        if (!excludedCategories.TryGetValue(category, out var excluded))
            excludedCategories[category] = excluded =
                SceneObjectRules.CategoryScope(new HierarchyNode(category, driven)) != SceneObjectRules.ScopeRule.None;
        return excluded;
    }

    static readonly Dictionary<Transform, ulong> categoryHashes = new Dictionary<Transform, ulong>(),
        categoryHashesNow = new Dictionary<Transform, ulong>();

    static void LogChangedCategories()
    {
        if (!PatcherLog.DebugEnabled)
            return;
        var changed = categoryHashesNow
            .Where(pair => !categoryHashes.TryGetValue(pair.Key, out var before) || before != pair.Value)
            .Select(pair => pair.Key.name)
            .ToArray();
        var removed = categoryHashes.Keys.Count(key => !categoryHashesNow.ContainsKey(key));
        PatcherLog.Debug(
            "Rechecking which scene objects the outliner lists. Objects were added, removed, or moved under these World children: "
                + (changed.Length == 0 ? "none" : String.Join(", ", changed))
                + "."
                + (removed == 0 ? "" : " World children that no longer exist: " + removed + ".")
        );
    }

    internal static IEnumerable<KeyValuePair<string, string>> Report(Func<string, string, bool> dissolved)
    {
        string Group(GameObject go, SceneObjectVerdict verdict) =>
            verdict.Disposition switch
            {
                GroupDisposition.Group when dissolved(go.scene.name, verdict.Path) =>
                    "The outliner gives this group's parts their own rows because the group has one part in range and no geometry of its own",
                GroupDisposition.Group => "Listed as a group",
                GroupDisposition.InspectionOnly => "Listed for inspection only",
                GroupDisposition.ExistingFamily =>
                    "Listed under its existing object family for inspection and supported edits, not as a group. "
                        + OwnRow
                        + Families(go),
                _ => "No group row in the outliner. The patcher offers no group edits for this object",
            };
        string Part(GameObject go, PartVerdict verdict) =>
            verdict.Disposition switch
            {
                PartDisposition.NotListed => "Not listed as a part",
                PartDisposition.ExistingFamily when InDissolvedGroup(go) =>
                    "This object is listed under its own family because its group has one part in range and no geometry of its own. It still moves with the object above it. "
                        + Families(go),
                PartDisposition.ExistingFamily =>
                    "Moves with its group. Listed under its own object family for inspection and supported edits, not as a part. "
                        + OwnRow
                        + Families(go),
                _ when InDissolvedGroup(go) =>
                    "This part has its own outliner row because its group has one part in range and no geometry of its own. It still moves with the object above it",
                _ => "Listed as a part",
            };
        bool InDissolvedGroup(GameObject part)
        {
            var root = MembershipRoot(part);
            return root != null && dissolved(root.scene.name, SceneHierarchy.PathOf(root.transform));
        }
        string Category(SceneObjectVerdict verdict) =>
            verdict.Category is not { } category
                ? ""
                : ". Category: "
                    + SceneObjectCategories.Name(category)
                    + (verdict.Kind is { } kind ? " / " + SceneObjectKinds.Name(kind) : "");
        KeyValuePair<string, string> Line(GameObject go, string path, string result) =>
            new KeyValuePair<string, string>(go.scene.name + "/" + path, result);
        var groups = Verdicts()
            .Where(p => p.Key != null)
            .Select(p => Line(p.Key, p.Value.Path, Group(p.Key, p.Value) + Reason(p.Value.Reason) + Category(p.Value)));
        var parts = partVerdicts
            .Where(p => p.Key != null)
            .Select(p => Line(p.Key, p.Value.Path, Part(p.Key, p.Value) + Reason(p.Value.Reason)));
        return groups.Concat(parts);
    }

    const string OwnRow = "Gets its own outliner row, except for native track spans, which have no row. ";

    internal static IEnumerable<UnlistedRule?> Checks() =>
        Verdicts()
            .Values.Select(v => v.Unlisted)
            .Concat(partVerdicts.Where(p => p.Key != null).Select(p => p.Value.Unlisted))
            .ToArray();

    static string Families(GameObject go) =>
        "Object family: "
        + String.Join(
            ", ",
            go.GetComponents<Component>()
                .Where(c => c != null && !(c is Transform))
                .Select(c => FamilyOf(c).ToFamilyName())
                .OfType<string>()
                .Distinct()
                .OrderBy(f => f, StringComparer.Ordinal)
        );

    static string Reason(string? reason) => reason == null ? "" : ". Reason: " + reason.TrimEnd('.');

    internal static SceneObjectVerdict? VerdictOf(GameObject? go) =>
        go != null && Verdicts().TryGetValue(go, out var verdict) ? verdict : null;

    static FamilyId TransformGroupFamily(GameObject go)
    {
        var verdict = VerdictOf(go);
        if (verdict == null)
            return IsPart(go) ? FamilyId.ChildObject : FamilyId.None;
        return verdict.Disposition is GroupDisposition.Group or GroupDisposition.InspectionOnly
            ? FamilyId.SceneObject
            : FamilyId.None;
    }

    internal static GameObject? MembershipRoot(GameObject? part)
    {
        if (part == null)
            return null;
        Verdicts();
        return membershipRoots.TryGetValue(part, out var root) ? root : null;
    }

    internal static IEnumerable<GameObject> RangeParts(GameObject root)
    {
        Verdicts();
        return rangeParts[root];
    }

    internal static bool? PartMembership(GameObject? part) =>
        part != null && membershipOverrides.TryGetValue(part, out var recorded) ? recorded.Separate : null;

    internal static void RecordPartMembership(GameObject part, bool? separate)
    {
        membershipOverrides.Remove(part);
        if (separate.HasValue)
            membershipOverrides.Add(part, new Membership(separate.Value));
    }

    static bool? SeparateBranch(GameObject go)
    {
        Verdicts();
        return OwnSeparateBranchNoRefresh(go);
    }

    internal static bool? OwnSeparateBranchNoRefresh(GameObject? go)
    {
        if (go == null)
            return null;
        var recorded = PartMembership(go);
        if (recorded.HasValue)
            return recorded;
        if (partVerdicts.TryGetValue(go, out var verdict) && verdict.Disposition != PartDisposition.NotListed)
            return verdict.Separate;
        return crossingMembership.TryGetValue(go, out var member) ? !member : null;
    }

    internal static bool IsSeparatePart(GameObject? go) =>
        go != null
        && (
            PartMembership(go)
            ?? (PartVerdictOf(go)?.Separate == true || crossingMembership.TryGetValue(go, out var member) && !member)
        );

    internal static bool SeparateFrom(Transform root, Transform part) =>
        GroupChecks.SeparateFromGroup(Chain(root, part));

    static IEnumerable<bool?> Chain(Transform root, Transform part)
    {
        for (var t = part; t != null && t != root; t = t.parent)
            yield return SeparateBranch(t.gameObject);
    }

    internal static IReadOnlyList<KeyValuePair<object, string?>> Crossbucks(string scene, string path)
    {
        var found = new List<KeyValuePair<object, string?>>();
        foreach (var go in SceneHierarchy.LoadedAt(scene, path))
            if (
                SceneHierarchy.Loaded(go)
                && VerdictOf(go) is { Disposition: GroupDisposition.Group, Crossbuck: true } verdict
            )
                found.Add(new KeyValuePair<object, string?>(go, verdict.PadMarkerId));
        return found;
    }

    internal static string? TargetPadMarkerId(GameObject go) =>
        VerdictOf(go) is { Crossbuck: true } verdict
        && Crossbucks(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count >= 2
            ? verdict.PadMarkerId
            : null;

    sealed class HierarchyNode : IHierarchyNode
    {
        internal readonly Transform Transform;
        readonly HashSet<Transform> driven;
        readonly Dictionary<Transform, HierarchyNode>? cache;
        Component[]? raw;
        string[] components = Array.Empty<string>();
        bool physical;
        IHierarchyNode[]? children;
        string? name;
        bool hasParent;
        IHierarchyNode? parent;
        bool? family,
            lod,
            collider,
            directionalLight,
            patcherOwned;

        internal static HierarchyNode Get(
            Transform transform,
            HashSet<Transform> driven,
            Dictionary<Transform, HierarchyNode>? cache
        )
        {
            if (cache == null)
                return new HierarchyNode(transform, driven, null);
            if (!cache.TryGetValue(transform, out var node))
                cache[transform] = node = new HierarchyNode(transform, driven, cache);
            return node;
        }

        public bool LodLevel => lod ?? (lod = IsLodLevel(Transform)).Value;

        static bool IsLodLevel(Transform t)
        {
            LODGroup? holder = null;
            for (var up = t.parent; up != null && holder == null; up = up.parent)
                holder = up.GetComponent<LODGroup>();
            if (holder == null)
                return false;
            var levels = new HashSet<Renderer>(
                holder.GetLODs().SelectMany(level => level.renderers ?? Array.Empty<Renderer>()).Where(r => r != null)
            );
            var own = t.GetComponentsInChildren<Renderer>(true)
                .Where(r => r != null && SceneHierarchy.GivesPresence(r))
                .ToArray();
            return own.Length != 0 && own.All(levels.Contains);
        }

        internal HierarchyNode(
            Transform transform,
            HashSet<Transform> driven,
            Dictionary<Transform, HierarchyNode>? cache = null
        )
        {
            Transform = transform;
            this.driven = driven;
            this.cache = cache;
        }

        public string Name => name ??= Transform.name;
        public IHierarchyNode? Parent
        {
            get
            {
                if (hasParent)
                    return parent;
                hasParent = true;
                var up = Transform.parent;
                return parent = up == null ? null : Get(up, driven, cache);
            }
        }
        public bool DirectionalLight
        {
            get
            {
                if (directionalLight.HasValue)
                    return directionalLight.Value;
                var all = Raw();
                var found = false;
                for (var i = 0; i < all.Length; i++)
                    if (all[i] is Light light && light.type == LightType.Directional)
                    {
                        found = true;
                        break;
                    }
                return (directionalLight = found).Value;
            }
        }
        public bool Collider => collider ?? (collider = First<Collider>() != null).Value;
        public bool PatcherOwned =>
            patcherOwned ?? (patcherOwned = ModObjectWorld.IsModObject(Transform.gameObject)).Value;
        public IHierarchyNode? Source
        {
            get
            {
                var source = PatcherOwned ? ModObjectWorld.SourceOf(Transform.gameObject) : null;
                return source == null ? null : Get(source.transform, driven, cache);
            }
        }

        public override bool Equals(object? obj) => obj is HierarchyNode node && Transform == node.Transform;

        public override int GetHashCode() => Transform.GetHashCode();

        public IReadOnlyList<IHierarchyNode> ConstructionTargets
        {
            get
            {
                var targets = NativeSceneObjects.ConstructionTargets(Transform.gameObject);
                if (targets == null || targets.Length == 0)
                    return Array.Empty<IHierarchyNode>();
                var result = new IHierarchyNode[targets.Length];
                for (var i = 0; i < targets.Length; i++)
                    result[i] = Get(targets[i].transform, driven, cache);
                return result;
            }
        }

        Component[] Raw()
        {
            if (raw != null)
                return raw;
            var all = Transform.GetComponents<Component>();
            var names = new List<string>(all.Length);
            var hasPresence = false;
            for (var i = 0; i < all.Length; i++)
            {
                var c = all[i];
                if (c == null)
                    continue;
                var fullName = c.GetType().FullName;
                names.Add(fullName);
                if (!hasPresence && SceneObjectRules.GivesPresence(fullName, c is Renderer, c is Collider, c is Light))
                    hasPresence = true;
            }
            components = names.ToArray();
            physical = hasPresence;
            return raw = all;
        }

        T? First<T>()
            where T : Component
        {
            var all = Raw();
            for (var i = 0; i < all.Length; i++)
                if (all[i] is T found && found != null)
                    return found;
            return null;
        }

        public IReadOnlyList<string> Components
        {
            get
            {
                Raw();
                return components;
            }
        }
        public bool Physical
        {
            get
            {
                Raw();
                return physical;
            }
        }
        public bool HasFamily
        {
            get
            {
                if (family.HasValue)
                    return family.Value;
                var all = Raw();
                var found = false;
                for (var i = 0; i < all.Length; i++)
                {
                    var c = all[i];
                    if (c != null && !(c is Transform) && FamilyOf(c) != FamilyId.None)
                    {
                        found = true;
                        break;
                    }
                }
                return (family = found).Value;
            }
        }
        public bool Serialized => (Transform.gameObject.hideFlags & HideFlags.DontSave) == 0;
        public bool Animated => driven.Contains(Transform);
        public string? MarkerId
        {
            get
            {
                var marker = First<TrackMarker>();
                try
                {
                    return marker == null ? null : CrossingObjectWorld.OriginalMarkerId(marker);
                }
                catch
                {
                    return null;
                }
            }
        }
        public string? MarkerType => MarkerKind(First<TrackMarker>());
        public string? SynchronizedText
        {
            get
            {
                var text = First<TextSynchronizer>();
                return text == null ? null : text.text;
            }
        }
        public string? ShownText
        {
            get
            {
                var text = First<TMPro.TMP_Text>();
                return text == null ? null : text.text;
            }
        }
        public int? Layer => Transform.gameObject.layer;
        public IReadOnlyList<IHierarchyNode> Children
        {
            get
            {
                if (children != null)
                    return children;
                var found = new IHierarchyNode[Transform.childCount];
                for (var i = 0; i < found.Length; i++)
                    found[i] = Get(Transform.GetChild(i), driven, cache);
                return children = found;
            }
        }
    }

    internal static bool MovesWhileRunning(Transform t) => Animated(t, null);

    internal static bool Animated(Transform part, Transform? root)
    {
        if (driven.Count == 0)
            return false;
        for (var t = part; t != null && t != root; t = t.parent)
            if (driven.Contains(t))
                return true;
        return false;
    }

    internal static bool Transient(Transform child, Transform? root)
    {
        for (var t = child; t != null && t != root; t = t.parent)
            if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0)
                return true;
        return false;
    }
}
