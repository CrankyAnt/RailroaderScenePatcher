// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Mow;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using Track;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class NativeInventory : IInspectionScene
{
    public IEnumerable<UnlistedRule?> CheckedObjects()
    {
        try
        {
            return NativeSceneObjects.Checks();
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            PatcherLog.Debug(
                "The patcher couldn't read the scene object checks for the inventory: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return Array.Empty<UnlistedRule?>();
        }
    }

    static Discovery? lastDiscovery;
    internal static ReferenceScan? LastReferrers { get; private set; }
    readonly Func<bool>? locationSignAvailable;
    readonly Func<CrossingCoverageScene?>? coverageScene;
    readonly Func<GameObject, StarterCutCheck>? starterCut;
    readonly Func<GameObject, bool>? setsTrackLocation;

    internal NativeInventory(
        Func<bool>? locationSignAvailable = null,
        Func<CrossingCoverageScene?>? coverageScene = null,
        Func<GameObject, StarterCutCheck>? starterCut = null,
        Func<GameObject, bool>? setsTrackLocation = null
    )
    {
        this.starterCut = starterCut;
        this.setsTrackLocation = setsTrackLocation;
        this.locationSignAvailable = locationSignAvailable;
        this.coverageScene = coverageScene;
    }

    internal static void WorldUnloaded()
    {
        lastDiscovery = null;
        LastReferrers = null;
    }

    public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

    public SceneObservation? Observe(object handle, TargetIdentity identity)
    {
        var target = handle as GameObject;
        var discovery = lastDiscovery;
        if (target == null || discovery == null || identity == null)
            return null;
        var component = target
            .GetComponents<Component>()
            .FirstOrDefault(c => c != null && SceneHierarchy.TypeName(c) == identity.Component);
        if (component == null)
            return null;
        var family = NativeSceneObjects.FamilyOf(component);
        return family == FamilyId.None ? null : Observe(component, family, discovery, null);
    }

    internal static bool Moved(SceneObservation entry)
    {
        var target = entry.Handle as GameObject;
        if (target == null)
            return false;
        var position = MapPosition(target.transform);
        var rotation = target.transform.rotation;
        return !entry.StandsAt(
            new double[] { position.x, position.y, position.z },
            new double[] { rotation.x, rotation.y, rotation.z, rotation.w }
        );
    }

    public object? HolderOf(object handle) =>
        handle is GameObject go && go != null && go.transform.parent != null ? go.transform.parent.gameObject : null;

    public IReadOnlyList<FamilyId>? FamiliesBelow(object handle) => FamiliesBelowOf(handle);

    internal static FamilyId[]? FamiliesBelowOf(object? handle)
    {
        if (!(handle is GameObject go) || go == null)
            return null;
        return go.GetComponentsInChildren<Component>(true)
            .Where(c => c != null && !(c is Transform))
            .Select(NativeSceneObjects.FamilyOf)
            .Where(family => family != FamilyId.None)
            .Distinct()
            .ToArray();
    }

    public bool Present(object handle) =>
        handle is GameObject target && target != null && target.scene.IsValid() && target.scene.isLoaded;

    public IEnumerable<SceneObservation>? ObserveRelated(object handle, TargetIdentity identity)
    {
        var target = handle as GameObject;
        var discovery = lastDiscovery;
        if (target == null || discovery == null)
            return null;
        CrossingEquipmentWorld.InvalidateHolders();
        var membershipRoot = NativeSceneObjects.MembershipRoot(target);
        var root = membershipRoot != null ? membershipRoot : target;
        var roots = new List<GameObject> { root };
        var found = new List<SceneObservation>();
        foreach (var (transform, family) in NativeSceneObjects.RelatedTransforms(root))
            found.Add(Observe(transform, family, discovery, null));
        if (target.GetComponent<GradeCrossingController>() != null)
        {
            var coverage = CrossingCoverageWorld.OwnedRoot(target.scene);
            if (coverage != null)
                roots.Add(coverage);
        }
        foreach (var hierarchy in roots)
        foreach (var component in hierarchy.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!SceneHierarchy.Loaded(component))
                continue;
            var family = NativeSceneObjects.FamilyOf(component);
            if (family != FamilyId.None)
                found.Add(Observe(component, family, discovery, null));
        }
        return found;
    }

    internal static bool MovesWithOrigin(Transform transform) => SceneCoordinates.MovesWithOrigin(transform);

    internal static Vector3 MapPosition(Transform transform) => SceneCoordinates.MapPosition(transform);

    internal static Vector3 MapPosition(Vector3 scene, bool movesWithOrigin) =>
        SceneCoordinates.ToMap(scene, movesWithOrigin);

    internal static Vector3 ScenePosition(Vector3 map, bool movesWithOrigin) =>
        SceneCoordinates.ToScene(map, movesWithOrigin);

    internal static Component? Parent(Component c, string type)
    {
        for (var t = c.transform; t != null; t = t.parent)
        {
            var found = SceneHierarchy.Get(t.gameObject, type);
            if (found != null)
                return found;
        }
        return null;
    }

    public IEnumerable<SceneObservation> Discover() => Steps(true).OfType<SceneObservation>();

    public IEnumerable<SceneObservation?> DiscoverInSteps() => Steps(false);

    IEnumerable<SceneObservation?> Steps(bool whole)
    {
        if (whole)
            NativeSceneObjects.Invalidate();
        if (whole)
            CrossingDetectionTrack.Invalidate();
        CrossingEquipmentWorld.InvalidateHolders();
        SceneObjectFamily.InvalidateStorage();
        SpawnPointFamily.InvalidateSetups();
        var discovery = new Discovery(locationSignAvailable, coverageScene, starterCut, setsTrackLocation);
        var walk = TrackMarkerFamily.ReferrerWalk(discovery.Record);
        NativeSceneObjects.RefreshPhotoMarkers();
        NativeSceneObjects.RefreshSeparateConstruction();
        var lookups = new WalkLookups();
        var steps = DiscoveryWalk.Steps<Component>(
            () =>
                Resources
                    .FindObjectsOfTypeAll<MonoBehaviour>()
                    .Cast<Component>()
                    .Concat(NativeSceneObjects.ListedTransforms()),
            SceneHierarchy.Loaded,
            owner =>
            {
                lookups.Note(owner);
                if (!(owner is MonoBehaviour) || OwnedByPatcher(owner))
                    return true;
                try
                {
                    walk.Add(owner);
                    return true;
                }
                catch (Exception e)
                {
                    discovery.AbortFieldWalk(e);
                    return false;
                }
            },
            () =>
            {
                discovery.FinishFieldWalk(walk);
                NativeSceneObjects.ReadStarters();
                LastReferrers = discovery.FieldWalkComplete ? discovery.MarkerReferrers : null;
                discovery.PrepareMarkerReads();
            },
            component =>
                ModObjectWorld.WithinFeatureInstance(component)
                    ? FamilyId.None
                    : NativeSceneObjects.FamilyOf(component),
            () =>
            {
                discovery.ReadSegments();
                if (whole || lastDiscovery == null || (discovery.FieldWalkComplete && discovery.ScanErrors == 0))
                    lastDiscovery = discovery;
            },
            (component, family) => Observe(component, family, discovery, lookups)
        );
        if (!whole)
        {
            foreach (var step in NativeSceneObjects.PrepareEvidence())
                yield return null;
            if (!NativeSceneObjects.VerdictsRead)
            {
                NativeSceneObjects.Verdicts();
                yield return null;
            }
        }
        foreach (var step in steps)
            yield return step;
    }

    static SceneObservation Observe(Component target, FamilyId family, Discovery discovery, WalkLookups? walk) =>
        new ObjectObservation(target, family, discovery, walk).Observe();

    static bool OwnedByPatcher(object owner) => owner.GetType().Assembly == typeof(NativeInventory).Assembly;

    static TargetIdentity IdentityOf(Component c) =>
        new TargetIdentity(c.gameObject.scene.name, SceneHierarchy.PathOf(c.transform), SceneHierarchy.TypeName(c));

    static string Label(Component? c) =>
        c == null ? "missing" : ReferenceReadout.Target(IdentityOf(c), ReferenceStatus.Observed);

    static string Describe(object? value) =>
        value is Component c ? Label(c)
        : value is GameObject go ? Label(go.transform)
        : Text(value);

    static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);

    static IEnumerable<UnityEngine.Object> References(object value)
    {
        if (value is GameObject go)
        {
            if (go != null)
                yield return go;
        }
        else if (value is Component comp)
        {
            if (comp != null)
                yield return comp;
        }
        else if (value is IList list)
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item is GameObject elementGo)
                {
                    if (elementGo != null)
                        yield return elementGo;
                }
                else if (item is Component elementComp)
                {
                    if (elementComp != null)
                        yield return elementComp;
                }
            }
    }

    static string RelativeChildPath(Transform root, string rootPath, Transform child)
    {
        if (child == root)
            return rootPath;
        var stack = new Stack<string>();
        for (var t = child; t != null && t != root; t = t.parent)
            stack.Push(ModObjectWorld.PathName(t));
        if (stack.Count == 0)
            return SceneHierarchy.PathOf(child);
        var sb = new System.Text.StringBuilder(rootPath.Length + stack.Count * 16);
        sb.Append(rootPath);
        while (stack.Count != 0)
            sb.Append('/').Append(stack.Pop());
        return sb.ToString();
    }

    static GradeCrossingController? FindCrossingController(
        Component target,
        Dictionary<Transform, GradeCrossingController>? walkControllers
    )
    {
        if (walkControllers != null && walkControllers.Count == 0)
            return null;
        for (var t = target.transform; t != null; t = t.parent)
        {
            var found =
                walkControllers == null ? t.GetComponent<GradeCrossingController>()
                : walkControllers.TryGetValue(t, out var listed) ? listed
                : null;
            if (found != null)
                return found;
        }
        return null;
    }

    static IEnumerable<ObservedReference> CoverageReferences(
        IEnumerable<DetectionSpan?> spans,
        ISet<string>? segmentIds
    )
    {
        var read = spans.OfType<DetectionSpan>().ToArray();
        foreach (var id in read.Select(span => span.Id).OfType<string>().Distinct(StringComparer.Ordinal))
            yield return ObservedReference.ForId(
                ReferenceRole.SpanId,
                ReferenceKind.Span,
                id,
                ReferenceStatus.Observed
            );
        foreach (
            var id in read.SelectMany(span => new[] { span.Lower?.Segment, span.Upper?.Segment })
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
        )
            yield return ObservedReference.ForId(
                ReferenceRole.TrackSegment,
                ReferenceKind.Segment,
                id,
                ReferenceReadout.Membership(id, segmentIds)
            );
    }

    static IEnumerable<HierarchyReference> OrderedReferences(IEnumerable<HierarchyReference> references)
    {
        if (references is ICollection<HierarchyReference> collection && collection.Count <= 1)
            return references;
        return references
            .GroupBy(line => new
            {
                line.Target.Scene,
                line.Target.Path,
                line.Target.Component,
                line.Kind,
                line.Field,
                line.ConstructionState,
                line.ConstructionCondition,
            })
            .OrderBy(group => group.Key.Path, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Scene, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Component, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Kind)
            .ThenBy(group => group.Key.Field, StringComparer.Ordinal)
            .ThenBy(group => group.Key.ConstructionState)
            .ThenBy(group => group.Key.ConstructionCondition)
            .Select(group => group.First());
    }

    static double? SegmentLength(string id)
    {
        try
        {
            var lookup = TrackGraphAccess.SegmentsLookup();
            var segment = lookup != null && lookup.Contains(id) ? lookup[id] as TrackSegment : null;
            return segment == null ? (double?)null : segment.GetLength();
        }
        catch (Exception e)
        {
            PatcherLog.Debug("The length of track segment " + id + " is unavailable: " + PatcherLog.Reason(e));
            return null;
        }
    }

    static TrackLocation StoredLocation(SerializableLocation location) =>
        new TrackLocation(location.segmentId ?? "", Text(location.end).ToLowerInvariant(), location.distance);

    sealed class Discovery
    {
        Component? lastOwner;
        TargetIdentity? lastOwnerIdentity;

        internal Discovery(
            Func<bool>? locationSignAvailable,
            Func<CrossingCoverageScene?>? coverageScene,
            Func<GameObject, StarterCutCheck>? starterCut,
            Func<GameObject, bool>? setsTrackLocation
        )
        {
            StarterCut = starterCut;
            SetsTrackLocation = setsTrackLocation;
            LocationSignAvailable = locationSignAvailable;
            CoverageScene = coverageScene;
        }

        internal Func<bool>? LocationSignAvailable { get; }
        internal Func<CrossingCoverageScene?>? CoverageScene { get; }
        internal Func<GameObject, StarterCutCheck>? StarterCut { get; }
        internal Func<GameObject, bool>? SetsTrackLocation { get; }
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Incoming { get; } = new();
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> RuntimeHeld { get; } = new();
        internal Dictionary<GameObject, string> Culled { get; } = new();
        internal HashSet<GameObject> Hidden { get; } = new();
        internal int ScanErrors { get; private set; }
        internal int UnreadVisibility { get; private set; }
        internal int UnreadFields => ScanErrors + UnreadVisibility;
        internal string? ReferrerError { get; private set; }
        internal bool FieldWalkComplete { get; private set; } = true;
        internal ReferenceScan? MarkerReferrers { get; private set; }
        internal HolderIndex? Setups { get; private set; }
        internal MarkerIdIndex? MarkerIds { get; private set; }
        internal HashSet<string>? SegmentIds { get; private set; }
        internal string? GraphError { get; private set; }

        internal void Record(object owner, ReferenceField field, object? value, Exception? error)
        {
            if (error != null)
            {
                ScanErrors++;
                return;
            }
            if (OwnedByPatcher(owner))
                return;
            if (field.Name == "gameObjects" && owner is GameObjectCuller switcher && value is IList switched)
            {
                var shows = false;
                try
                {
                    shows = CullingAccess.IsVisible(switcher);
                }
                catch (Exception)
                {
                    UnreadVisibility++;
                }
                foreach (var item in switched)
                    if (item is GameObject listed && listed != null)
                    {
                        Culled[listed] = Label(switcher);
                        if (!shows)
                            Hidden.Add(listed);
                    }
            }
            if (value == null)
                return;
            try
            {
                foreach (var reference in References(value))
                {
                    var standIn = GroupWorld.HeldThrough(reference);
                    UnityEngine.Object referenced = standIn != null ? standIn : reference;
                    var held = field.Serialized ? Incoming : RuntimeHeld;
                    if (!held.TryGetValue(referenced, out var refs))
                        held.Add(referenced, refs = new List<HierarchyReference>());
                    var ownerComponent = (Component)owner;
                    refs.Add(
                        new HierarchyReference(
                            OwnerIdentity(ownerComponent),
                            field.Serialized ? HierarchyReferenceKind.Referrer : HierarchyReferenceKind.RuntimeReferrer,
                            field.Name
                        )
                    );
                }
            }
            catch
            {
                ScanErrors++;
            }
        }

        TargetIdentity OwnerIdentity(Component owner)
        {
            if (!ReferenceEquals(owner, lastOwner) || lastOwnerIdentity == null)
            {
                lastOwner = owner;
                lastOwnerIdentity = IdentityOf(owner);
            }
            return lastOwnerIdentity;
        }

        internal void AbortFieldWalk(Exception e)
        {
            FieldWalkComplete = false;
            ReferrerError = PatcherLog.Reason(e, useBaseException: true);
            ScanErrors++;
        }

        internal void FinishFieldWalk(ReferenceScan.Walk walk)
        {
            if (FieldWalkComplete)
                MarkerReferrers = walk.Finish();
            foreach (var item in GroupWorld.HandedOver())
            {
                Culled[item.Listed] = Label(item.Culler);
                if (!item.Visible)
                    Hidden.Add(item.Listed);
            }
        }

        internal void PrepareMarkerReads()
        {
            Setups = TrackMarkerFamily.SetupHolders();
            MarkerIds = new MarkerIdIndex();
        }

        internal void ReadSegments()
        {
            try
            {
                var lookup = TrackGraphAccess.SegmentsLookup();
                if (lookup == null)
                    throw new InvalidOperationException("Track segment lookup unavailable");
                SegmentIds = new HashSet<string>(lookup.Keys.Cast<object>().Select(Text), StringComparer.Ordinal);
            }
            catch (Exception e)
            {
                GraphError = PatcherLog.Reason(e, useBaseException: true);
            }
        }
    }

    sealed class MarkerIdIndex
    {
        Dictionary<string, List<Component>>? ids;
        InvalidOperationException? failure;
        int readAt = -1;

        internal Dictionary<string, List<Component>> Current()
        {
            if (ids != null && readAt == TrackMarkerFamily.IdWrites)
                return ids;
            if (failure == null)
            {
                try
                {
                    readAt = TrackMarkerFamily.IdWrites;
                    return ids = TrackMarkerFamily.MarkerIds();
                }
                catch (Exception e)
                {
                    failure = new InvalidOperationException(
                        "The patcher couldn't read the scene's marker IDs: "
                            + PatcherLog.Reason(e, useBaseException: true)
                    );
                    PatcherLog.Warning(failure.Message + ".", ReportTo.PatcherAuthor);
                }
            }
            throw failure;
        }
    }

    sealed class WalkLookups
    {
        readonly Dictionary<GameObject, Refusal?> groupRefusals = new();
        internal Dictionary<Transform, GradeCrossingController> CrossingControllers { get; } = new();

        internal void Note(Component owner)
        {
            if (owner is GradeCrossingController controller)
                CrossingControllers[controller.transform] = controller;
        }

        internal Refusal? GroupRefusal(GameObject root)
        {
            if (!groupRefusals.TryGetValue(root, out var refusal))
                groupRefusals[root] = refusal = GroupWorld.ProblemRefusal(root);
            return refusal;
        }
    }

    sealed class DetectionCircuit
    {
        internal DetectionCircuit(int index, CircuitKey? key, string? name, DetectionSpan?[] spans)
        {
            Index = index;
            Key = key;
            Name = name;
            Spans = spans;
        }

        internal int Index { get; }
        internal CircuitKey? Key { get; }
        internal string? Name { get; }
        internal DetectionSpan?[] Spans { get; }
    }

    sealed class HierarchyScan
    {
        internal List<Transform>? Containers { get; private set; }
        internal bool OwnRendererCuller { get; private set; }
        internal bool OwnCircleMask { get; private set; }
        internal bool GroundMask { get; private set; }
        internal TrackMarker? OwnMarker { get; private set; }
        internal TrackRelativePosition? OwnRelative { get; private set; }

        internal static HierarchyScan Of(GameObject go, Component target, Component[] components)
        {
            var scan = new HierarchyScan
            {
                OwnMarker = target as TrackMarker,
                OwnRelative = target as TrackRelativePosition,
            };
            for (var i = 0; i < components.Length; i++)
            {
                var comp = components[i];
                if (comp == null)
                    continue;
                if (comp is TrackCurveMeshBuilder builder)
                    scan.AddMeshContainer(builder);
                if (!scan.GroundMask && comp is Map.Runtime.MaskComponents.MaskComponentBase)
                    scan.GroundMask = true;
                if (comp.gameObject == go)
                {
                    if (scan.OwnMarker == null && comp is TrackMarker marker)
                        scan.OwnMarker = marker;
                    if (scan.OwnRelative == null && comp is TrackRelativePosition relative)
                        scan.OwnRelative = relative;
                    if (!scan.OwnRendererCuller && comp is RendererCuller)
                        scan.OwnRendererCuller = true;
                    if (!scan.OwnCircleMask && comp.GetType().FullName == SceneObjectRules.CircleMask)
                        scan.OwnCircleMask = true;
                }
            }
            return scan;
        }

        void AddMeshContainer(TrackCurveMeshBuilder builder)
        {
            try
            {
                var filled = CrossingAccess.MeshContainer(builder);
                if (filled != null)
                {
                    if (Containers == null)
                        Containers = new List<Transform>();
                    Containers.Add(filled);
                }
            }
            catch { }
        }
    }

    sealed class Editability
    {
        Editability(Refusal? inspectionOnly, string? structure, string? operations, Refusal? refusal)
        {
            InspectionOnly = inspectionOnly;
            Structure = structure;
            Operations = operations;
            Refusal = refusal;
        }

        internal Refusal? InspectionOnly { get; }
        internal string? Structure { get; private set; }
        internal string? Operations { get; private set; }
        internal Refusal? Refusal { get; private set; }
        internal Refusal? SharedPath { get; private set; }
        internal string? EditableStructure => InspectionOnly?.Detail == null ? Structure : null;

        internal static Editability Of(FamilyObservationDetails details)
        {
            var only = details.InspectionOnly;
            return only != null
                ? new Editability(only, null, only.LabeledDetail, only)
                : new Editability(null, details.Structure, details.Operations, details.Refusal);
        }

        internal static Editability WithoutFamily(FamilyId family)
        {
            var only = ObjectOperations.InspectionOnlyRefusal(family, false);
            return new Editability(only, null, only?.LabeledDetail, only);
        }

        internal void RefuseSharedPath(Refusal shared)
        {
            Structure = null;
            Operations = ObjectOperations.NotEditable(shared.Detail);
            Refusal = shared;
            SharedPath = shared;
        }
    }

    sealed class ObjectObservation
    {
        readonly Component target;
        readonly FamilyId family;
        readonly Discovery discovery;
        readonly WalkLookups? walk;
        readonly GameObject go;
        readonly Transform goTransform;
        readonly string goScene,
            goPath;
        readonly ModFamily? modFamily;
        readonly Component[] components;
        readonly List<InspectionProblem> problems = new();
        readonly List<string> notes = new(),
            dependencies = new(),
            runtime = new(),
            information = new();
        readonly List<SetupReader> setupReaders = new();
        readonly List<ObservedBinding> bindings = new(),
            markerBindings = new();
        readonly List<HierarchyReference> hierarchyDependencies = new(),
            runtimeReferences = new();
        readonly List<ObservedReference> connectionReferences = new(),
            dependencyReferences = new();
        readonly List<DetectionCircuit> detection = new();
        readonly List<DetectionFault> detectionFaults = new();
        readonly List<InspectionFact> facts = new();
        bool enabled,
            followsTrackGroup,
            markerOffTrack;
        string[]? constructionIds;
        TrackLocation? markerLocation;
        double? markerSegmentLength;
        string? markerId,
            markerType,
            markerNote,
            markerIdNote;
        IReadOnlyList<MarkerRegistration>? registrations;
        MarkerIdHolders? markerHolders;
        TargetIdentity? keyed;
        double[]? gamePosition;

        internal ObjectObservation(Component target, FamilyId family, Discovery discovery, WalkLookups? walk)
        {
            this.target = target;
            this.family = family;
            this.discovery = discovery;
            this.walk = walk;
            go = target.gameObject;
            goTransform = go.transform;
            goScene = go.scene.name;
            goPath = SceneHierarchy.PathOf(goTransform);
            modFamily = ModFamilyRegistry.TryGet(family, out var registered) ? registered : null;
            enabled = ActivityApartFromCulling.Enabled(
                GroupWorld.OwnActivity(go),
                discovery.Culled.ContainsKey(go),
                !discovery.Hidden.Contains(go)
            );
            components = go.GetComponentsInChildren<Component>(true);
        }

        internal SceneObservation Observe()
        {
            var scan = HierarchyScan.Of(go, target, components);
            ListHierarchy(scan.Containers);
            if (discovery.SegmentIds == null)
                facts.Add(new InspectionFact(InspectionFactKind.TrackGraphUnavailable, discovery.GraphError));
            if (discovery.UnreadFields != 0)
            {
                facts.Add(
                    new InspectionFact(
                        InspectionFactKind.UnreadSceneFields,
                        discovery.UnreadFields.ToString(CultureInfo.InvariantCulture)
                    )
                );
                notes.Add(
                    "The patcher couldn't read "
                        + discovery.UnreadFields
                        + (discovery.UnreadFields == 1 ? " field" : " fields")
                        + " in the scene. Dependencies and Runtime state may not list every object that refers to this one."
                );
            }
            var marker = scan.OwnMarker;
            if (marker != null)
            {
                ReadMarker(marker, scan.OwnRelative);
                ListMarkerReferences();
            }
            if (target is TrackSpan span)
                ReadSpan(span);
            if (scan.OwnRelative != null)
                ReadTrackRelative(scan.OwnRelative);
            if (target is MilePost milepost)
                ReadMilepost(milepost);
            if (target is TrackConstructionScenery construction)
                ReadConstruction(construction);
            var controller = FindCrossingController(target, walk?.CrossingControllers);
            if (controller != null)
                ReadCircuits(controller);
            if (scan.OwnRendererCuller)
                dependencies.Add(SceneObjectRules.CullingDependency);
            if (scan.OwnCircleMask)
                dependencies.Add("The game registers this ground mask and uses it to update terrain and vegetation.");
            var groundMask =
                scan.GroundMask && modFamily != null && modFamily.MovesGroundMasks ? ReadGroundMask(modFamily) : null;
            Read(() => TargetKeyCache.Of(go));
            var details = modFamily == null ? null : ObserveFamily(modFamily, controller);
            var active = ReadActivity();
            var position = ReadPosition();
            var rotation = go.transform.rotation;
            PartVerdict? partVerdict = null;
            Read(() => partVerdict = NativeSceneObjects.PartVerdictOf(go));
            var separatePart = NativeSceneObjects.IsSeparatePart(go);
            var separateFrom = separatePart ? MembershipRootPath() : null;
            string? groupPath = null;
            if (
                !separatePart
                && (modFamily?.IsChildPart == true || partVerdict?.Disposition == PartDisposition.ExistingFamily)
            )
                groupPath = partVerdict?.GroupPath ?? MembershipRootPath();
            var edit = details != null ? Editability.Of(details) : Editability.WithoutFamily(family);
            var displayName = details?.DisplayName;
            var padMarkerId = details?.PadMarkerId;
            if (details?.SkipStandardSharedPathCheck != true)
                CheckSharedPath(edit, padMarkerId);
            if (marker != null)
                CheckMarkerHolders(marker, edit.Structure);
            CheckConstructionSegments(edit.Structure);
            CheckDetection(controller, details, edit);
            if (modFamily != null && details != null && edit.Structure is { } structure)
                modFamily.ObserveAfterSharedPath(go, structure, Read, details);
            return new SceneObservation(
                go,
                keyed
                    ?? new TargetIdentity(
                        go.scene.name,
                        goPath,
                        SceneHierarchy.TypeName(target),
                        edit.Structure,
                        padMarkerId
                    ),
                family,
                active,
                position,
                new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                bindings,
                dependencies.Distinct().OrderBy(x => x, StringComparer.Ordinal),
                Array.Empty<string>(),
                edit.Operations,
                new SceneObservationDetails
                {
                    MarkerBindings = markerBindings,
                    MarkerNote = markerNote,
                    SetupReaders = setupReaders,
                    RuntimeState = runtime.Distinct().OrderBy(x => x, StringComparer.Ordinal),
                    Enabled = followsTrackGroup ? TrackMarkerFamily.FollowerEnabled(go) ?? enabled : enabled,
                    Notes = notes,
                    InspectionOnly = edit.InspectionOnly?.Detail,
                    InspectionOnlyLabel = edit.InspectionOnly?.Label ?? ReasonLabel.None,
                    DetectionFaults = detectionFaults,
                    Facts = facts,
                    BatchedLake = details?.BatchedLake == true,
                    DisplayName = displayName,
                    GroupPath = groupPath,
                    Category = details?.Category,
                    Kind = details?.Kind,
                    Bridge = details?.Bridge ?? BridgeKind.None,
                    HolderPath = details?.HolderPath,
                    Storage = details?.StorageName,
                    Interactive = details?.Interactive,
                    IndustryStorage = details?.IndustryStorage,
                    GroundMask = groundMask,
                    Information = information,
                    GamePosition = gamePosition,
                    MarkerLocation = markerLocation,
                    MarkerId = markerId,
                    MarkerType = markerType,
                    MarkerOffTrack = markerOffTrack,
                    MarkerLocationStatus = ReferenceReadout.Membership(markerLocation?.Segment, discovery.SegmentIds),
                    ConnectionReferences = connectionReferences,
                    DependencyReferences = dependencyReferences,
                    DuplicateMarkerId = markerHolders?.Duplicate == true,
                    HierarchyDependencies = OrderedReferences(hierarchyDependencies),
                    RuntimeReferences = OrderedReferences(runtimeReferences),
                    CoverageReferences = CoverageReferences(
                        detection.SelectMany(circuit => circuit.Spans),
                        discovery.SegmentIds
                    ),
                    MarkerIdNote = markerIdNote,
                    MarkerIdStatus = markerHolders == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                    ProblemDetails = problems,
                    MarkerSegmentLength = markerSegmentLength,
                    PadLength = details?.PadLength,
                    OriginalPadMarkerId = details?.OriginalPadMarkerId,
                    HoldsTrackMarkers = details?.HoldsTrackMarkers == true,
                    PatcherOwnedSpan = details?.PatcherOwnedSpan == true,
                    MastParts = details?.MastParts ?? MastParts.None,
                    Crossbuck = details?.Crossbuck == true,
                    FollowsTrackGroup = followsTrackGroup,
                    SeparatePart = separatePart,
                    SeparateFrom = separateFrom,
                    Refusal = edit.Refusal,
                }
            );
        }

        void Read(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                NoteUnavailable(e);
            }
        }

        void NoteUnavailable(Exception e)
        {
            var reason = PatcherLog.Reason(e, useBaseException: true);
            facts.Add(new InspectionFact(InspectionFactKind.CheckUnavailable, reason));
            notes.Add("The patcher couldn't complete one of the checks for this object: " + reason);
        }

        static string? Flag(bool? value) =>
            value == null ? null
            : value.Value ? "true"
            : "false";

        void ListHierarchy(List<Transform>? containers)
        {
            var lastChildTransform = goTransform;
            var lastChildPath = goPath;
            for (var i = 0; i < components.Length; i++)
            {
                var child = components[i];
                if (child == null)
                {
                    notes.Add("The inspected hierarchy is missing a script");
                    continue;
                }
                if (child is Transform)
                    continue;
                var childTransform = child.transform;
                if (childTransform != lastChildTransform)
                {
                    lastChildTransform = childTransform;
                    lastChildPath = RelativeChildPath(goTransform, goPath, childTransform);
                }
                var below =
                    containers != null
                    && HierarchyDependencies.BelowContainer(childTransform, containers, t => t.parent);
                if (HierarchyDependencies.IsOutput(NativeSceneObjects.Transient(childTransform, goTransform), below))
                {
                    var kind = below ? HierarchyReferenceKind.GeneratedPadObject : HierarchyReferenceKind.RuntimeObject;
                    runtimeReferences.Add(
                        new HierarchyReference(
                            new TargetIdentity(goScene, lastChildPath, SceneHierarchy.TypeName(child)),
                            kind
                        )
                    );
                    continue;
                }
                var childTypeName = SceneHierarchy.TypeName(child);
                if (HierarchyDependencies.IsRuntimeComponent(childTypeName))
                {
                    runtimeReferences.Add(
                        new HierarchyReference(
                            new TargetIdentity(goScene, lastChildPath, childTypeName),
                            HierarchyReferenceKind.RuntimeComponent
                        )
                    );
                    continue;
                }
                var identity = new TargetIdentity(goScene, lastChildPath, childTypeName);
                hierarchyDependencies.Add(new HierarchyReference(identity, HierarchyReferenceKind.Component));
                if (discovery.Incoming.TryGetValue(child, out var refs))
                    hierarchyDependencies.AddRange(refs);
                if (child is Behaviour behaviour)
                    runtimeReferences.Add(
                        new HierarchyReference(
                            identity,
                            behaviour.enabled || HiddenMembers.Holds(behaviour)
                                ? HierarchyReferenceKind.ComponentEnabled
                                : HierarchyReferenceKind.ComponentDisabled
                        )
                    );
                if (discovery.RuntimeHeld.TryGetValue(child, out var held))
                    runtimeReferences.AddRange(held);
            }
            if (discovery.Incoming.TryGetValue(go, out var rootRefs))
                hierarchyDependencies.AddRange(rootRefs);
            if (discovery.RuntimeHeld.TryGetValue(go, out var rootHeld))
                runtimeReferences.AddRange(rootHeld);
        }

        void ReadMarker(TrackMarker marker, TrackRelativePosition? relative) =>
            Read(() =>
            {
                var kind = markerType = Text(marker.type);
                var id = marker.id;
                markerId = id;
                markerBindings.Add(SceneObservation.MarkerIdBinding(id, kind));
                var isPad = modFamily?.IsCrossingPad == true;
                var reading = NativeSceneObjects.StarterReading(marker, kind, isPad);
                var need = reading.Need;
                if (reading.Note != null)
                {
                    facts.Add(new InspectionFact(InspectionFactKind.CheckUnavailable, reading.Note));
                    notes.Add(reading.Note);
                }
                var follows = relative != null && TrackMarkerAccess.FollowsTrackGroup(relative);
                var storedLocation = TrackMarkerAccess.SerializedLocation(marker);
                markerLocation = StoredLocation(storedLocation);
                markerSegmentLength = ReadMarkerLocation(markerLocation, need, follows, isPad);
                setupReaders.AddRange(reading.Readers);
                var registered = TrackMarkerFamily.RegistrationsOf(marker);
                registrations = registered;
                if (discovery.MarkerIds != null)
                {
                    discovery.MarkerIds.Current().TryGetValue(id, out var holders);
                    markerHolders = TrackMarkerFamily
                        .HoldersOf(id, (holders ?? new List<Component>()).Where(SceneHierarchy.Loaded))
                        .With(registered);
                }
            });

        double[]? LengthsOf(TrackLocation at) =>
            discovery.SegmentIds == null ? null
            : !discovery.SegmentIds.Contains(at.Segment) ? Array.Empty<double>()
            : SegmentLength(at.Segment) is { } length ? new[] { length }
            : null;

        double? ReadMarkerLocation(TrackLocation at, BindingNeed need, bool followsGroup, bool pad)
        {
            var segment = at.Segment;
            var lengths = LengthsOf(at);
            var resolves =
                String.IsNullOrWhiteSpace(segment) ? false
                : discovery.SegmentIds == null ? (bool?)null
                : discovery.SegmentIds.Contains(segment);
            var reading = new TrackReading(at, lengths, TrackMargin.Game);
            if (
                reading.OffTrack
                && (pad && ModObjects.Within(goPath) || discovery.SetsTrackLocation?.Invoke(go) == true)
            )
                reading = new TrackReading(at, lengths, TrackMargin.File);
            markerOffTrack = reading.OffTrack;
            var length = pad && lengths is { Length: 1 } ? lengths[0] : (double?)null;
            var values = new List<(string, string, FieldKind)>
            {
                ("segment", segment, FieldKind.Segment),
                ("end", at.End.ToUpperInvariant(), FieldKind.TrackEnd),
                ("distance", Text((float)at.Distance), FieldKind.Distance),
            };
            if (length != null)
                values.Add(("segment length", Text(length.Value), FieldKind.Number));
            markerBindings.Add(ObservedBinding.Of("Marker", values.ToArray()));
            facts.Add(new InspectionFact(InspectionFactKind.MarkerSegment, segment, Flag(resolves)));
            var problem = BindingRules.MarkerProblem(need, enabled, reading);
            if (problem != null)
                problems.Add(problem);
            else if (need == BindingNeed.ReadAnyway && lengths != null)
                CheckStarterCut();
            var graphError = discovery.GraphError ?? "the length of the segment is unavailable";
            var unavailable = BindingRules.Unknown(
                need,
                enabled,
                "Marker",
                segment,
                lengths == null ? null : resolves,
                graphError
            );
            if (unavailable != null)
                notes.Add(unavailable);
            markerNote = BindingRules.Note(need, enabled, reading, followsGroup);
            return length;
        }

        void CheckStarterCut()
        {
            if (discovery.StarterCut?.Invoke(go) is not { } check)
                return;
            if (check.Problem is { } problem)
                problems.Add(new InspectionProblem(problem, InspectionProblemKind.StarterCut, readsWhenDisabled: true));
            if (check.Note is { } note)
                notes.Add(note);
        }

        void ListMarkerReferences()
        {
            var storedRow = ObservedReference.StoredMarkerBinding(markerLocation, discovery.SegmentIds);
            connectionReferences.AddRange(ObservedReference.MarkerRegistrations(registrations, discovery.SegmentIds));
            dependencyReferences.Add(storedRow);
            dependencyReferences.AddRange(connectionReferences);
        }

        void ReadSpan(TrackSpan span) =>
            Read(() =>
            {
                connectionReferences.Add(
                    ObservedReference.ForId(ReferenceRole.SpanId, ReferenceKind.Span, span.id, ReferenceStatus.Observed)
                );
                foreach (
                    var (role, endpoint, location) in new[]
                    {
                        ("Lower", ReferenceRole.LowerEndpoint, TrackMarkerAccess.SpanLower(span)),
                        ("Upper", ReferenceRole.UpperEndpoint, TrackMarkerAccess.SpanUpper(span)),
                    }
                )
                {
                    CheckSpanEnd(location, role);
                    var at = StoredLocation(location);
                    connectionReferences.Add(
                        ObservedReference.ForLocation(
                            endpoint,
                            at,
                            ReferenceReadout.Membership(at.Segment, discovery.SegmentIds),
                            isBinding: true
                        )
                    );
                }
            });

        void CheckSpanEnd(SerializableLocation location, string role)
        {
            var at = StoredLocation(location);
            var segment = at.Segment;
            var lengths = LengthsOf(at);
            var resolves = discovery.SegmentIds == null ? (bool?)null : discovery.SegmentIds.Contains(segment);
            facts.Add(new InspectionFact(InspectionFactKind.SpanEnd, role, segment, Flag(resolves)));
            var problem = BindingRules.Problem(
                BindingNeed.Required,
                true,
                role,
                new TrackReading(
                    at,
                    lengths,
                    target is TrackSpan span && CrossingCoverageWorld.Owns(span) ? TrackMargin.File : TrackMargin.Game
                )
            );
            if (problem != null)
                problems.Add(new InspectionProblem(problem, InspectionProblemKind.SpanBinding));
            var unavailable = BindingRules.Unknown(
                BindingNeed.Required,
                true,
                role,
                segment,
                lengths == null ? null : resolves,
                discovery.GraphError ?? "the length of the segment is unavailable"
            );
            if (unavailable != null)
                notes.Add(unavailable);
        }

        void ReadTrackRelative(TrackRelativePosition relative) =>
            Read(() =>
            {
                void Field(string name, object? value, FieldKind kind = FieldKind.GameField) =>
                    bindings.Add(ObservedBinding.Of("Track-relative", (name, Describe(value), kind)));
                Field("targetTransform", TrackMarkerAccess.TargetTransform(relative));
                var offset = TrackMarkerAccess.TargetOffset(relative);
                Field(
                    "targetOffset",
                    Text(offset.x)
                        + EnteredEditValues.ListSeparator
                        + Text(offset.y)
                        + EnteredEditValues.ListSeparator
                        + Text(offset.z),
                    FieldKind.GameNumber
                );
                Field("targetAngle", TrackMarkerAccess.TargetAngle(relative), FieldKind.GameNumber);
                Field("snapToTerrain", TrackMarkerAccess.SnapToTerrain(relative));
                followsTrackGroup = TrackMarkerAccess.FollowsTrackGroup(relative);
                Field("targetActiveFollowsTrackGroup", followsTrackGroup);
                Field("_observedGroupId", TrackMarkerAccess.ObservedGroupId(relative));
                var switched = TrackMarkerAccess.TargetTransform(relative);
                if (followsTrackGroup && switched != null)
                    dependencies.Add(
                        "The game enables "
                            + (switched == goTransform ? "this object" : switched.name)
                            + " while the track group at the marker's track location is enabled, and disables it while that group is disabled."
                    );
            });

        void ReadMilepost(MilePost milepost) =>
            Read(() =>
            {
                bindings.Add(ObservedBinding.Of("Milepost", ("prefix", Describe(milepost.prefix))));
                bindings.Add(ObservedBinding.Of("Milepost", ("origin", Describe(milepost.origin))));
                bindings.Add(ObservedBinding.Of("Milepost", ("mileage", Describe(milepost.mileage), FieldKind.Number)));
                dependencies.Add("The milepost keeps its displayed mile when you move it or change its track binding.");
            });

        void ReadConstruction(TrackConstructionScenery construction) =>
            Read(() =>
            {
                var ids = construction.segmentIds;
                if (ids == null)
                    throw new InvalidOperationException("Construction segment IDs unavailable");
                constructionIds = ids;
                var entries = construction.entries;
                if (entries == null)
                    throw new InvalidOperationException("Construction scenery entries unavailable");
                foreach (var entry in entries)
                {
                    var targets = entry.targets;
                    if (targets == null)
                        throw new InvalidOperationException("Construction scenery targets unavailable");
                    var state = (int)entry.trackConstructionState;
                    var stateName = Text(entry.trackConstructionState);
                    var condition = SceneryAccess.ConditionOf(entry.condition);
                    foreach (var controlled in targets)
                    {
                        if (controlled != null)
                            hierarchyDependencies.Add(
                                HierarchyReference.ConstructionTarget(
                                    IdentityOf(controlled.transform),
                                    state,
                                    stateName,
                                    condition
                                )
                            );
                        if (controlled == null)
                            problems.Add(new InspectionProblem("Missing object controlled by track construction"));
                    }
                }
                dependencies.Add(
                    "Construction state and track groups control which of these objects appear. Moving the controller doesn't move its objects."
                );
            });

        void ReadCircuits(GradeCrossingController controller) =>
            Read(() =>
            {
                dependencyReferences.Add(
                    ObservedReference.ForTarget(
                        ReferenceRole.Controller,
                        IdentityOf(controller),
                        ReferenceStatus.Observed
                    )
                );
                var sets = controller.circuitSets;
                if (sets == null)
                    throw new InvalidOperationException("Crossing circuit sets unavailable");
                var index = 0;
                var own = ReferenceEquals(controller, target);
                if (own && discovery.SegmentIds == null)
                    notes.Add(CircuitSpanProblems.Unknown(discovery.GraphError));
                if (own && discovery.CoverageScene?.Invoke()?.LacksDetection(go) == true)
                    problems.Add(CircuitSpanProblems.NoDetectionProblem());
                var keys = new CircuitKey?[sets.Count];
                var islands = new List<(CircuitKey Key, object? Island)>();
                for (var i = 0; i < sets.Count; i++)
                {
                    var set = sets[i];
                    try
                    {
                        var island = set == null ? null : set.island;
                        keys[i] =
                            set == null
                                ? null
                                : CircuitKey.Of(
                                    island == null ? null : island.id,
                                    CrossingCoverageWorld.AdditionOf(set)
                                );
                        if (island != null && keys[i] is { IsAddition: false } native)
                            islands.Add((native, island));
                    }
                    catch (Exception e)
                    {
                        NoteUnavailable(e);
                    }
                }
                var names = LiveSceneReads.CircuitNames(
                    discovery.CoverageScene?.Invoke()?.MapIslands(controller.gameObject) ?? islands
                );
                foreach (var set in sets)
                {
                    var key = keys[index];
                    var name = key is { } named && names.TryGetValue(named, out var found) ? found : null;
                    facts.Add(
                        new InspectionFact(
                            InspectionFactKind.Circuit,
                            index.ToString(CultureInfo.InvariantCulture),
                            key?.Owner,
                            key?.Id
                        )
                    );
                    var spans = new DetectionSpan?[CircuitCoverage.Roles.Count];
                    foreach (CircuitRole circuitRole in Enum.GetValues(typeof(CircuitRole)))
                    {
                        var role = (int)circuitRole;
                        var roleName = CircuitCoverage.Key(circuitRole);
                        TrackSpan? span =
                            set == null
                                ? null
                                : circuitRole switch
                                {
                                    CircuitRole.ApproachA => set.approachA,
                                    CircuitRole.Island => set.island,
                                    _ => set.approachB,
                                };
                        connectionReferences.Add(
                            ObservedReference.ForCircuitSpan(index, circuitRole, span == null ? null : IdentityOf(span))
                        );
                        if (!own)
                        {
                            if (span == null)
                                problems.Add(
                                    new InspectionProblem(
                                        CircuitSpanProblems.MissingSpan(key, name, index, roleName),
                                        InspectionProblemKind.CrossingDetection
                                    )
                                );
                            continue;
                        }
                        if (span == null)
                            continue;
                        try
                        {
                            spans[role] = new DetectionSpan(
                                span.id,
                                StoredLocation(TrackMarkerAccess.SpanLower(span)),
                                StoredLocation(TrackMarkerAccess.SpanUpper(span)),
                                CrossingCoverageWorld.Owns(span) ? TrackMargin.File : TrackMargin.Game
                            );
                        }
                        catch (Exception e)
                        {
                            spans[role] = DetectionSpan.Unreadable(
                                span.id,
                                PatcherLog.Reason(e, useBaseException: true)
                            );
                        }
                    }
                    if (own)
                        detection.Add(new DetectionCircuit(index, key, name, spans));
                    index++;
                }
            });

        GroundMaskHolders? ReadGroundMask(ModFamily movesMasks)
        {
            GroundMaskHolders? groundMask = null;
            Read(() =>
            {
                var holders = GroundMaskWorld.Holders(go, out var flattens);
                if (holders.Count == 0)
                    return;
                var read = new GroundMaskHolders(
                    holders.Count == 1 && holders[0] == go,
                    holders.Select(holder => holder.name),
                    flattens,
                    movesMasks.UsesGroupEnabled,
                    movesMasks.IsTopSceneObject
                );
                groundMask = read;
                dependencies.Add(read.Dependency);
            });
            return groundMask;
        }

        FamilyObservationDetails ObserveFamily(ModFamily observed, GradeCrossingController? controller)
        {
            var details = new FamilyObservationDetails();
            observed.Observe(
                target,
                new FamilyObservationContext(Read, components, discovery.Incoming, family)
                {
                    MarkerReferrers = discovery.MarkerReferrers,
                    ReferrerError = discovery.ReferrerError,
                    Setups = discovery.Setups,
                    LocationSignAvailable = discovery.LocationSignAvailable,
                    Controller = controller,
                    GroupRefusal = walk != null ? walk.GroupRefusal : GroupWorld.ProblemRefusal,
                },
                details
            );
            bindings.AddRange(details.Bindings);
            dependencies.AddRange(details.Dependencies);
            runtime.AddRange(details.RuntimeNotes);
            runtimeReferences.AddRange(details.RuntimeReferences);
            if (details.ConstructionIds != null)
                constructionIds = details.ConstructionIds;
            return details;
        }

        bool ReadActivity()
        {
            var active = go.activeInHierarchy;
            if (modFamily?.UsesGroupEnabled == true)
                enabled = GroupWorld.Enabled(go);
            if (modFamily?.UsesCulledActivity != true)
                return active;
            var chain = new List<(bool Enabled, bool Culled)>();
            for (var t = goTransform; t != null; t = t.parent)
            {
                var switched = discovery.Culled.TryGetValue(t.gameObject, out var by);
                if (!switched && GroupWorld.SwitchesItself(t.gameObject))
                {
                    switched = true;
                    by = GroupWorld.SimpleCullerType;
                }
                chain.Add((GroupWorld.OwnActivity(t.gameObject), switched));
                if (switched)
                    runtime.Add(
                        "Culled by " + by + ": " + SceneHierarchy.PathOf(t) + " active=" + t.gameObject.activeSelf
                    );
            }
            return ActivityApartFromCulling.InHierarchy(chain);
        }

        double[] ReadPosition()
        {
            var position = goTransform.position;
            var coordinatesAvailable = false;
            Read(() =>
            {
                var movesWithOrigin = MovesWithOrigin(goTransform);
                position = MapPosition(goTransform.position, movesWithOrigin);
                if (!movesWithOrigin)
                    runtime.Add("Position does not move with the world origin; it is the position in the scene.");
                coordinatesAvailable =
                    !Single.IsNaN(position.x)
                    && !Single.IsNaN(position.y)
                    && !Single.IsNaN(position.z)
                    && !Single.IsInfinity(position.x)
                    && !Single.IsInfinity(position.y)
                    && !Single.IsInfinity(position.z);
                if (!coordinatesAvailable)
                    throw new InvalidOperationException("Map coordinates unavailable");
            });
            return coordinatesAvailable ? new double[] { position.x, position.y, position.z } : Array.Empty<double>();
        }

        string? MembershipRootPath()
        {
            var root = NativeSceneObjects.MembershipRoot(go);
            return root != null ? SceneHierarchy.PathOf(root.transform) : null;
        }

        void CheckSharedPath(Editability edit, string? padMarkerId) =>
            Read(() =>
            {
                if (padMarkerId != null)
                {
                    if (edit.EditableStructure != null)
                    {
                        var crossbucks = NativeSceneObjects
                            .Crossbucks(go.scene.name, goPath)
                            .Count(pair => pair.Value == padMarkerId);
                        var refused = ObjectOperations.SharedPathRefusal(crossbucks);
                        if (refused != null)
                            edit.RefuseSharedPath(refused);
                    }
                    var own = TargetKeyCache.Of(go);
                    if (own?.MapPosition != null)
                        gamePosition = own.MapPosition;
                    return;
                }
                if (SceneHierarchy.HasUniquePath(go.transform))
                    return;
                var typeName = SceneHierarchy.TypeName(target);
                var holders = SceneHierarchy
                    .LoadedAt(go.scene.name, goPath)
                    .Where(held => held != null && SceneHierarchy.Get(held, typeName) != null)
                    .ToArray();
                if (holders.Length < 2)
                    return;
                var key = TargetKeyCache.Of(go);
                if (key?.MapPosition != null)
                    gamePosition = key.MapPosition;
                if (!(edit.EditableStructure is { } structure))
                    return;
                var identity = TargetKeys.For(
                    go.scene.name,
                    goPath,
                    typeName,
                    key?.MarkerId,
                    key?.MapPosition,
                    holders.Length,
                    structure
                );
                keyed = identity;
                var named =
                    key == null
                        ? holders.Length
                        : holders.Count(held => TargetKeys.Matches(identity, TargetKeyCache.Of(held)));
                var shared = ObjectOperations.SharedPathRefusal(named);
                if (shared != null)
                {
                    edit.RefuseSharedPath(shared);
                    keyed = null;
                }
            });

        void CheckMarkerHolders(TrackMarker marker, string? structure)
        {
            if (markerHolders == null)
                return;
            var repairable = ObjectOperations.SupportsMarkerId(structure);
            if (markerHolders.Duplicate)
            {
                markerIdNote = markerHolders.DependencySummary(repairable);
                dependencyReferences.AddRange(
                    markerHolders
                        .Ordered(go)
                        .Select(holder =>
                            ObservedReference.ForTarget(
                                holder.Registers
                                    ? ReferenceRole.ActiveMarkerIdHolder
                                    : ReferenceRole.InactiveMarkerIdHolder,
                                holder.Identity,
                                ReferenceStatus.Observed,
                                ReferenceAbsence.Unknown
                            )
                        )
                );
            }
            if (markerHolders.Problem(go, repairable, enabled: enabled && marker.enabled) is string shared)
                problems.Add(new InspectionProblem(shared, InspectionProblemKind.DuplicateMarkerId));
        }

        void CheckConstructionSegments(string? structure)
        {
            var ids = constructionIds;
            if (ids != null)
                connectionReferences.AddRange(
                    ids.Select(id =>
                        ObservedReference.ForId(
                            ReferenceRole.ConstructionSegment,
                            ReferenceKind.Segment,
                            id,
                            ReferenceReadout.Membership(id, discovery.SegmentIds),
                            isBinding: true
                        )
                    )
                );
            var construction = ConstructionSegmentEditing.RepairableConstructionFindings(
                structure,
                ids,
                discovery.SegmentIds,
                discovery.GraphError
            );
            problems.AddRange(construction.Problems);
            if (construction.Note != null)
                notes.Add(construction.Note);
        }

        void CheckDetection(GradeCrossingController? controller, FamilyObservationDetails? details, Editability edit)
        {
            if (detection.Count == 0)
                return;
            var coverageRefusal =
                details?.Refusal is { HasValue: true } own ? own
                : edit.InspectionOnly is { } only && EditReasons.Short(only) is { } shortText
                    ? new Refusal(only.Code, shortText)
                : null;
            if (
                !CircuitSpanChecks.Judges(
                    ReferenceEquals(controller, target),
                    edit.Structure,
                    coverageRefusal,
                    edit.SharedPath,
                    out var detectionRefusal
                )
            )
                return;
            Read(() =>
            {
                IDetectionTrack? track = null;
                if (discovery.SegmentIds != null)
                    try
                    {
                        track = CrossingDetectionTrack.Current();
                    }
                    catch (Exception e)
                    {
                        NoteUnavailable(e);
                    }
                foreach (var circuit in detection)
                {
                    var findings = CircuitSpanChecks.Findings(
                        circuit.Index,
                        circuit.Key,
                        circuit.Spans,
                        discovery.SegmentIds,
                        track,
                        detectionRefusal,
                        lastDetecting: detection.Count == 1,
                        circuitName: circuit.Name
                    );
                    problems.AddRange(findings.ProblemDetails);
                    notes.AddRange(findings.Notes);
                    information.AddRange(findings.Information);
                    detectionFaults.AddRange(findings.Faults);
                }
            });
        }
    }
}
