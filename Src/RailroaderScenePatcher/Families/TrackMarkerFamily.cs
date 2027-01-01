// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Game;
using Game.Diagnostics;
using Game.Progression;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track;
using UI.Map;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal class TrackMarkerFamily : ModFamily, ITrackMarkerWorld
{
    readonly NativeMarkerWarnings warningHistory = new NativeMarkerWarnings();
    readonly NativeCurrentWarnings currentWarnings = new NativeCurrentWarnings();
    internal const string MarkerType = "Track.TrackMarker",
        Milepost = "Helpers.MilePost";
    readonly ConditionalWeakTable<TrackRelativePosition, Action<bool>> holds =
        new ConditionalWeakTable<TrackRelativePosition, Action<bool>>();
    ReferenceScan? referrers;
    int referrersFrame = -1;
    static GameObject? enablingTarget;
    static int markerCheck;
    int referrersCheck = -1;

    protected static bool InMarkerCheck => enablingTarget != null;
    protected virtual bool AllowStarterScope => false;

    public override FamilyId FamilyId => FamilyId.TrackMarker;
    public override bool RegisterEarly => true;
    public override bool MovesGroundMasks => true;

    internal TrackMarkerFamily()
        : this(checkPrerequisites: true) { }

    protected TrackMarkerFamily(bool checkPrerequisites)
    {
        if (!checkPrerequisites)
            return;
        if (!SceneCoordinates.Available)
            throw new InvalidOperationException("The patcher couldn't prepare track marker editing");
        TrackMarkerAccess.RequireTrackMarkerMembers();
        TrackGraphAccess.RequireTrackMarkerMembers();
        SceneCoordinates.RequireSharedMember();
        CullingAccess.RequireRendererCuller();
        UiAccess.RequireMapLabels();
    }

    internal static TrackMarkerFamily Descriptor() => new TrackMarkerFamily(checkPrerequisites: false);

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var world = new TrackMarkerFamily { KnownReferrers = context.KnownReferrers };
        var handler = new TrackMarkerScene(world, Capability.Unchecked, context.GroundMasks, context.TrackPlaced);
        context.MarkerScene = handler;
        return handler;
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var go = target.gameObject;
        Refusal? onlyRefusal = null;
        var marker = target is TrackMarker own && own != null ? own : go.GetComponent<TrackMarker>();
        context.Read(() =>
        {
            if (marker == null)
                onlyRefusal = ObjectOperations.NotYetSupported("track markers of an unknown type");
            else if (marker.type != TrackMarkerType.Generic)
                onlyRefusal = ObjectOperations.NotYetSupported("track markers of type " + marker.type);
        });
        if (onlyRefusal != null)
        {
            details.InspectionOnly = onlyRefusal;
            return;
        }
        ObserveMarkerRefusal(
            go,
            context,
            details,
            "You can't edit generic track markers",
            ObjectOperations.MarkerOperations,
            (g, refs, setups) => ProblemRefusal(g, refs, setups)
        );
    }

    protected void ObserveMarkerRefusal(
        GameObject go,
        FamilyObservationContext context,
        FamilyObservationDetails details,
        string unavailableDetail,
        string operationsText,
        Func<GameObject, ReferenceScan?, HolderIndex?, Refusal?> check
    )
    {
        Refusal? refusal = new Refusal(RefusalCode.State, unavailableDetail);
        context.Read(() =>
            refusal =
                context.ReferrerError != null
                    ? new Refusal(
                        RefusalCode.References,
                        "the patcher couldn't check which objects use this marker: " + context.ReferrerError
                    )
                    : check(go, context.MarkerReferrers, context.Setups)
        );
        details.Refusal = refusal;
        details.Structure = refusal == null ? Structure : null;
        details.Operations = refusal == null ? operationsText : ObjectOperations.NotEditable(refusal.Detail);
    }

    internal static T DuringEnable<T>(GameObject target, Func<T> action)
    {
        var previous = enablingTarget;
        enablingTarget = target;
        markerCheck++;
        try
        {
            return action();
        }
        finally
        {
            enablingTarget = previous;
        }
    }

    protected static bool VisibleForCheck([NotNullWhen(true)] GameObject? target) =>
        Loaded(target) || enablingTarget != null && target != null && target.scene.IsValid();

    protected static string? MarkerCheckReadiness(GameObject? target)
    {
        if (enablingTarget == null || target == null)
            return null;
        if (GroundMaskWorld.Holds(target))
            return "The marker's ground masks must be handled when the world loads.";
        var relative = target.GetComponent<TrackRelativePosition>();
        if (
            relative != null
            && TrackMarkerAccess.FollowsTrackGroup(relative)
            && TrackMarkerAccess.RelativeMarker(relative) == null
        )
            return "The marker isn't ready to follow its track group's activity.";
        return null;
    }

    public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

    protected static bool Loaded([NotNullWhen(true)] GameObject? g) => g != null && SceneHierarchy.Loaded(g);

    protected static Graph Graph() =>
        Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");

    public bool IsModObject(object target) => target is GameObject go && ModObjectWorld.Within(go);

    internal static TrackMarker MarkerOf(object target)
    {
        var marker = ((GameObject)target).GetComponent<TrackMarker>();
        if (marker == null)
            throw new InvalidOperationException("The object no longer has a track marker");
        return marker;
    }

    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs);

    protected virtual bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() == null;

    public virtual bool StillIdentifies(object target, TargetIdentity identity)
    {
        var g = target as GameObject;
        return g != null
            && identity.Component == MarkerType
            && Loaded(g)
            && g.scene.name == identity.Scene
            && g.GetComponent<TrackMarker>() != null
            && Belongs(g)
            && SceneHierarchy.PathOf(g.transform) == identity.Path;
    }

    protected IReadOnlyList<object> Markers(
        TargetIdentity identity,
        Func<GameObject, bool> belongs,
        string component = MarkerType
    )
    {
        if (identity.Component != component)
            return Array.Empty<object>();
        bool InScope(GameObject go) => NativeSceneObjects.InScope(go, AllowStarterScope);
        if (enablingTarget == null)
            return SceneHierarchy
                .LoadedAt(identity.Scene, identity.Path)
                .Where(g => Loaded(g) && g.GetComponent<TrackMarker>() != null && InScope(g) && belongs(g))
                .Cast<object>()
                .ToArray();
        return Resources
            .FindObjectsOfTypeAll<TrackMarker>()
            .Where(c => c != null)
            .Select(c => c.gameObject)
            .Distinct()
            .Where(g =>
                VisibleForCheck(g)
                && g.scene.name == identity.Scene
                && SceneHierarchy.PathOf(g.transform) == identity.Path
                && InScope(g)
                && belongs(g)
            )
            .Cast<object>()
            .ToArray();
    }

    internal Func<ReferenceScan?>? KnownReferrers;

    public virtual string? PatternProblem(object target) =>
        MarkerCheckReadiness(target as GameObject)
        ?? ProblemRefusal(
            target as GameObject,
            CurrentReferrers(),
            HolderIndex.Lazy(() => SetupPlacementMarkers(VisibleForCheck)),
            VisibleForCheck(target as GameObject),
            shapeChecked: true
        )?.Detail;

    protected ReferenceScan CurrentReferrers()
    {
        var known = InMarkerCheck ? null : KnownReferrers?.Invoke();
        if (known != null)
            return known;
        var check = InMarkerCheck ? markerCheck : -1;
        if (referrers == null || referrersFrame != Time.frameCount || referrersCheck != check)
        {
            referrers = Referrers(
                Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(c => c != null && VisibleForCheck(c.gameObject))
            );
            referrersFrame = Time.frameCount;
            referrersCheck = check;
        }
        return referrers;
    }

    internal static ReferenceScan Referrers(
        IEnumerable<MonoBehaviour> owners,
        Action<object, ReferenceField, object?, Exception?>? observe = null
    )
    {
        var walk = ReferrerWalk(observe);
        foreach (var owner in owners)
            walk.Add(owner);
        return walk.Finish();
    }

    internal static ReferenceScan.Walk ReferrerWalk(
        Action<object, ReferenceField, object?, Exception?>? observe = null
    ) =>
        ReferenceScan.Begin(
            TrackMarkerAccess.ReferenceFields,
            item => item is TrackMarker m && m != null,
            Describe,
            observe
        );

    internal static HolderIndex SetupHolders() => HolderIndex.Lazy(() => SetupPlacementMarkers(Loaded));

    static IEnumerable<object> SetupPlacementMarkers(Func<GameObject, bool> include)
    {
        foreach (
            var setup in Resources
                .FindObjectsOfTypeAll<SetupDescriptor>()
                .Where(c => c != null && include(c.gameObject))
        )
            if (setup.placements != null)
                foreach (var placement in setup.placements)
                    if (placement != null)
                        yield return placement.marker;
    }

    internal static StarterSetups StarterSetups() => ReadStarterSetups(Loaded);

    protected static StarterSetups ReadStarterSetups(Func<GameObject, bool> include)
    {
        var found = new List<StarterCarPlacement>();
        foreach (
            var setup in Resources
                .FindObjectsOfTypeAll<SetupDescriptor>()
                .Where(c => c != null && include(c.gameObject))
        )
        {
            var name = setup.identifier;
            var active = setup.gameObject.activeInHierarchy;
            var placements = setup.placements ?? Array.Empty<SetupDescriptor.CarPlacement>();
            for (var i = 0; i < placements.Length; i++)
            {
                var placement = placements[i];
                if (placement == null)
                    continue;
                found.Add(
                    new StarterCarPlacement(
                        String.IsNullOrEmpty(name) ? setup.gameObject.name : name,
                        active,
                        i,
                        placements.Length,
                        placement.marker,
                        placement.carIdentifier,
                        placement.wreck,
                        placement,
                        () => placement.wreck
                    )
                );
            }
        }
        return new StarterSetups(found);
    }

    protected static string Describe(object owner) =>
        owner is Component c && c != null
            ? c.GetType().FullName + " on " + SceneHierarchy.PathOf(c.transform)
            : Convert.ToString(owner, CultureInfo.CurrentCulture);

    public virtual string? PlacementProblem(object target) =>
        ProblemRefusal(
            target as GameObject,
            null,
            null,
            ReferenceEquals(target, enablingTarget),
            true,
            shapeChecked: true
        )?.Detail;

    public MarkerShape Shape(object target) => ShapeOf((GameObject)target);

    static MarkerShape ShapeOf(GameObject go)
    {
        var markers = go.GetComponents<TrackMarker>();
        var single = markers.Length == 1 && markers[0] != null ? markers[0] : null;
        return new MarkerShape(
            markers.Length,
            SceneHierarchy.MissingScript(go),
            go.GetComponent<MilePost>() != null,
            go.GetComponent<TrackCurveMeshBuilder>() != null,
            single != null && single.type == TrackMarkerType.Generic,
            single != null ? single.type.ToString() : null
        );
    }

    protected static TrackMarker? SingleMarker(GameObject go)
    {
        var markers = go.GetComponents<TrackMarker>();
        return markers.Length == 1 ? markers[0] : null;
    }

    internal static Refusal? ProblemRefusal(
        GameObject? go,
        ReferenceScan? references,
        HolderIndex? setups,
        bool enabling = false,
        bool placementOnly = false,
        bool shapeChecked = false
    )
    {
        if (go == null || !Loaded(go) && !(enabling && go.scene.IsValid()))
            return new Refusal(RefusalCode.Scene, "The track marker's scene isn't loaded");
        if (!shapeChecked && MarkerPattern.RefusalDetail(ShapeOf(go)) is { } shape)
            return shape;
        return ConsumersRefusal(
            go,
            SingleMarker(go),
            references,
            setups,
            (owner, field) => owner is TrackRelativePosition c && c.gameObject == go && field == "_marker",
            placementOnly
        );
    }

    internal static Refusal? ConsumersRefusal(
        GameObject go,
        Component? markerComponent,
        ReferenceScan? references,
        HolderIndex? setups,
        Func<object, string, bool> allowed,
        bool placementOnly = false,
        Func<Delegate, bool>? allowedListener = null,
        string? groupActivityRefusal = null,
        Func<TrackMarker, Refusal?>? setupCheck = null
    )
    {
        var m = Marker(markerComponent);
        if (String.IsNullOrWhiteSpace(m.id))
            return new Refusal(
                RefusalCode.Structure,
                "The marker has no ID, so the patcher cannot find its track location"
            );
        if (
            TrackMarkerAccess.LocationChangedHandlers(m) is Delegate listeners
            && listeners.GetInvocationList().Any(l => allowedListener == null || !allowedListener(l))
        )
            return new Refusal(
                RefusalCode.Structure,
                "Another object switches this object on and off with the track group. The patcher can't update the marker safely"
            );
        var relative = go.GetComponent<TrackRelativePosition>();
        if (relative != null && TrackMarkerAccess.FollowsTrackGroup(relative))
        {
            if (groupActivityRefusal != null)
                return new Refusal(RefusalCode.TrackGroupActivity, groupActivityRefusal);
            if (!ReferenceEquals(TrackMarkerAccess.TargetTransform(relative), go.transform))
                return new Refusal(
                    RefusalCode.TrackGroupActivity,
                    "Another component took over switching this object on and off with the track group. The patcher can't update the marker safely"
                );
            if (
                TrackMarkerAccess.SetTargetActiveCallback(relative) is Delegate callback
                && !(callback.Target is HoldTarget)
            )
                return new Refusal(
                    RefusalCode.Structure,
                    "Another component took over switching this object on and off with the track group. The patcher can't edit activity through that component"
                );
        }
        if (placementOnly)
            return null;
        if (setupCheck != null)
        {
            var setupRefusal = setupCheck(m);
            if (setupRefusal != null)
                return setupRefusal;
        }
        else if ((setups ?? SetupHolders()).Holds(m))
            return new Refusal(RefusalCode.Structure, StarterPlacements.MarkerCapabilityRefusal);
        if (references == null)
            return new Refusal(
                RefusalCode.References,
                "The patcher couldn't determine which other objects use this marker"
            );
        return references.RefusalDetail(m, allowed, Describe);
    }

    static TrackMarker Marker(Component? markerComponent)
    {
        if (!(markerComponent is TrackMarker m) || m == null)
            throw new InvalidOperationException("The object has no track marker");
        return m;
    }

    protected static Location? ResolvedLocation(object target) => MarkerOf(target).Location;

    public TrackLocation? Location(object target)
    {
        var serialized = TrackMarkerAccess.SerializedLocation(MarkerOf(target));
        if (!(serialized.segmentId is { Length: > 0 } id))
            return null;
        return new TrackLocation(id, End(serialized.end), serialized.distance);
    }

    static string End(TrackSegment.End value) => value == TrackSegment.End.A ? "a" : "b";

    static TrackSegment? Segment(string id) => Graph().GetSegment(id);

    public IReadOnlyList<double> SegmentLengths(string id) => NativeTrackPoses.LengthsIn(Graph(), id);

    public IReadOnlyList<MarkerRegistration> Registrations(object target) => RegistrationsOf(MarkerOf(target));

    internal static IReadOnlyList<MarkerRegistration> RegistrationsOf(Component markerComponent)
    {
        var m = Marker(markerComponent);
        var id = m.id;
        var result = new List<MarkerRegistration>();
        foreach (var bucket in TrackGraphAccess.NamedLocationsBySegmentId(Graph()))
        {
            var entries = bucket.Value;
            if (!entries.TryGetValue(id, out var named))
                continue;
            var at = named.Location;
            var owner = named.ObjectValue;
            var seg = at.segment;
            var holder = owner as TrackMarker;
            var ownerObject = holder != null && holder.id == id ? holder.gameObject : null;
            result.Add(
                new MarkerRegistration(
                    bucket.Key,
                    new ObservedTrackLocation(seg == null ? null : seg.id, End(at.end), at.distance),
                    ReferenceEquals(owner, m),
                    ownerObject,
                    ownerObject == null ? null : Name(ownerObject),
                    ownerObject == null
                        ? null
                        : new TargetIdentity(
                            ownerObject.scene.name,
                            SceneHierarchy.PathOf(ownerObject.transform),
                            MarkerType
                        )
                )
            );
        }
        return result;
    }

    public MarkerIdHolders IdHolders(object target) =>
        HoldersOf(
            MarkerOf(target).id,
            Resources.FindObjectsOfTypeAll<TrackMarker>().Where(c => c != null && VisibleForCheck(c.gameObject))
        );

    static string Name(GameObject g) => SceneHierarchy.Label(g);

    internal static MarkerIdHolders HoldersOf(string id, IEnumerable<Component> markers) =>
        new MarkerIdHolders(
            id,
            markers
                .OfType<TrackMarker>()
                .Where(c => c != null && c.id == id)
                .GroupBy(c => c.gameObject)
                .Select(g => new MarkerIdHolder(
                    g.Key,
                    Name(g.Key),
                    g.Any(c => c.isActiveAndEnabled),
                    new TargetIdentity(g.Key.scene.name, SceneHierarchy.PathOf(g.Key.transform), MarkerType)
                ))
        );

    internal static Dictionary<string, List<Component>> MarkerIds()
    {
        var ids = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
        foreach (var c in Resources.FindObjectsOfTypeAll<TrackMarker>())
        {
            if (c == null || !Loaded(c.gameObject) || String.IsNullOrEmpty(c.id))
                continue;
            if (!ids.TryGetValue(c.id, out var holders))
                ids.Add(c.id, holders = new List<Component>());
            holders.Add(c);
        }
        return ids;
    }

    public bool Registers(object target)
    {
        var m = MarkerOf(target);
        return m.isActiveAndEnabled
            && (
                enablingTarget == null
                || TrackMarkerRepairHooks.HasChecked(m)
                || Registrations(target).Any(entry => entry.HoldsMarker)
            );
    }

    public void SetLocation(object target, TrackLocation? value) =>
        NativeMarkerLocation.Write(MarkerOf(target), value, value == null ? null : Segment(value.Segment));

    public void AfterVerifiedState(object target)
    {
        if (enablingTarget != null)
            return;
        string? markerId = null;
        try
        {
            var m = MarkerOf(target);
            var id = markerId = m.id;
            if (
                String.IsNullOrEmpty(id)
                || Resources
                    .FindObjectsOfTypeAll<TrackMarker>()
                    .Count(c => c != null && c.gameObject.scene.IsValid() && c.id == id) != 1
            )
                return;
            var resolved = m.Location;
            var valid = resolved.HasValue && resolved.Value.IsValid;
            var serializedReference = Location(target);
            warningHistory.Verified(
                target,
                valid,
                Registers(target) && serializedReference != null,
                currentWarnings,
                () =>
                {
                    var collector = MessageCollector.Shared;
                    if (collector == null)
                        return null;
                    var serialized = TrackMarkerAccess.SerializedLocation(m);
                    var description =
                        "Track marker "
                        + m.id
                        + " is not on the track at "
                        + serialized.segmentId
                        + " + "
                        + serialized.distance.ToString("F1", CultureInfo.CurrentCulture)
                        + "m and will have no effect.";
                    var emitted = new List<CurrentWarning>();
                    Action<DiagnosticMessage> observe = message =>
                    {
                        if (
                            message.Severity == MessageSeverity.Warning
                            && message.Source == "System"
                            && message.DeduplicationKey == m.id
                            && message.Originator == m.name
                            && message.Description == description
                        )
                            emitted.Add(NativeCurrentWarnings.Snapshot(message));
                    };
                    collector.OnMessageAdded += observe;
                    collector.OnMessageUpdated += observe;
                    try
                    {
                        TrackMarkerRepairHooks.CheckRestoredBinding(m, () => TrackMarkerAccess.InvokeOnEnable(m));
                    }
                    finally
                    {
                        collector.OnMessageAdded -= observe;
                        collector.OnMessageUpdated -= observe;
                    }
                    return emitted.Count == 1 ? emitted[0] : null;
                }
            );
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "Couldn't update the Log window row for the restored marker "
                    + (markerId ?? "with an unreadable ID")
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    static IEnumerable<MapLabel> Labels(object target)
    {
        var builder = MapBuilder.Shared;
        if (builder == null)
            return Enumerable.Empty<MapLabel>();
        var registered = RegisteredLabels(builder);
        return ((GameObject)target)
            .GetComponentsInChildren<MapLabel>(true)
            .Where(l => l != null && registered.ContainsKey(l));
    }

    static Dictionary<MapLabel, string?> RegisteredLabels(MapBuilder builder) =>
        UiAccess.MapLabels(builder)
        ?? throw new InvalidOperationException("The map's label registrations are unavailable");

    public void RefreshDependents(object target)
    {
        var builder = MapBuilder.Shared;
        foreach (var label in Labels(target).ToArray())
        {
            builder.Remove(label);
            builder.Add(label);
        }
    }

    public string? DependentProblem(object target)
    {
        var builder = MapBuilder.Shared;
        if (builder == null)
            return null;
        var registered = RegisteredLabels(builder);
        foreach (var label in Labels(target))
        {
            registered.TryGetValue(label, out var cached);
            var current = UiAccess.TrackGroupIdFor(label);
            if (cached != current)
                return "the map label "
                    + SceneHierarchy.PathOf(label.transform)
                    + " is dimmed by track group "
                    + (cached ?? "none")
                    + " instead of "
                    + (current ?? "none");
        }
        return null;
    }

    public void Unregister(object target) =>
        TrackGraphAccess.RemoveAllNamedLocationsForId(Graph(), MarkerOf(target).id);

    public void Register(object target)
    {
        var m = MarkerOf(target);
        var current = m.Location
            ?? throw new InvalidOperationException("The patcher can't find the marker's location on the track");
        Graph().AddNamedLocation(m.id, current, (int)m.type, m);
    }

    sealed class HoldTarget
    {
        readonly GameObject target;

        internal HoldTarget(GameObject target)
        {
            this.target = target;
        }

        internal void Keep(bool requested)
        {
            if (target != null && target.activeSelf)
                target.SetActive(false);
        }
    }

    static TrackRelativePosition? Follower(object target)
    {
        var relative = ((GameObject)target).GetComponent<TrackRelativePosition>();
        return relative != null && TrackMarkerAccess.FollowsTrackGroup(relative) ? relative : null;
    }

    static bool Held(TrackRelativePosition relative) =>
        TrackMarkerAccess.SetTargetActiveCallback(relative) is Delegate callback && callback.Target is HoldTarget;

    internal static bool? FollowerEnabled(GameObject go)
    {
        var relative = Follower(go);
        return relative != null && ReferenceEquals(TrackMarkerAccess.TargetTransform(relative), go.transform)
            ? !Held(relative)
            : null;
    }

    public GroupActivity? GroupActivity(object target)
    {
        var relative = Follower(target);
        if (relative == null)
            return null;
        var held = Held(relative);
        var handlers = TrackGraphAccess.GroupEnabledHandlers(Graph());
        var subscriptions =
            handlers == null
                ? 0
                : handlers
                    .GetInvocationList()
                    .Count(d => ReferenceEquals(d.Target, relative) && d.Method.Name == "OnGraphGroupEnabledDidChange");
        var current = MarkerOf(target).Location;
        var seg = current?.segment;
        var group = seg?.groupId;
        var enabled = String.IsNullOrEmpty(group) || Graph().enabledGroupIds.Contains(group);
        return new GroupActivity(
            held,
            TrackMarkerAccess.Observing(relative),
            TrackMarkerAccess.ObservedGroupId(relative),
            subscriptions,
            seg != null,
            group,
            enabled
        );
    }

    static TrackRelativePosition RequireFollower(object target)
    {
        var relative = Follower(target);
        if (relative == null)
            throw new InvalidOperationException("The object's activity does not follow a track group");
        return relative;
    }

    public void ObserveGroup(object target)
    {
        var relative = RequireFollower(target);
        if (MarkerOf(target).Location?.segment == null)
            TrackMarkerAccess.StopObservingGroup(relative);
        else
            TrackMarkerAccess.ObserveGroup(relative);
    }

    public void HoldDisabled(object target, bool hold)
    {
        var relative = RequireFollower(target);
        if (!hold)
        {
            TrackMarkerAccess.SetTargetActiveCallback(relative, null);
            holds.Remove(relative);
            GroupWorld.HoldFollower((GameObject)target, false);
            return;
        }
        if (!holds.TryGetValue(relative, out var callback))
        {
            callback = new HoldTarget((GameObject)target).Keep;
            holds.Add(relative, callback);
        }
        TrackMarkerAccess.SetTargetActiveCallback(relative, callback);
        GroupWorld.HoldFollower((GameObject)target, true);
    }

    public Refusal? DisableRefusal(object target) => GroupWorld.DisableProblemRefusal(target as GameObject);

    public double[] Position(object target)
    {
        var transform = ((GameObject)target).transform;
        return SceneHierarchy.Coordinates(
            SceneCoordinates.Finite(SceneCoordinates.ToMap(transform.position, MovesWithOrigin(transform)))
        );
    }

    public double[] Rotation(object target) => SceneHierarchy.Coordinates(((GameObject)target).transform.rotation);

    public bool Active(object target) => GroupWorld.ReadActivity((GameObject)target, Follower(target) != null);

    public void SetPlacement(object target, double[] position, double[] rotation)
    {
        var go = (GameObject)target;
        SceneHierarchy.WritePlacement(
            go.transform,
            position,
            rotation,
            floatingOriginOnly: false,
            requireSharedWhenMoving: true
        );
        foreach (
            var c in go.GetComponentsInChildren<RendererCuller>(true).Where(c => c != null && c.isActiveAndEnabled)
        )
            CullingAccess.RefreshRenderer(c);
        Physics.SyncTransforms();
    }

    public void SetActive(object target, bool active)
    {
        var go = (GameObject)target;
        if (GroupWorld.SetActivity(go, active, Follower(target) != null))
            return;
        go.SetActive(active);
    }

    static bool MovesWithOrigin(Transform transform)
    {
        var moves = SceneCoordinates.MovesWithOrigin(transform);
        if (moves)
            SceneCoordinates.RequireShared();
        return moves;
    }

    public string MarkerId(object target) => MarkerOf(target).id;

    internal static int IdWrites { get; private set; }

    public void SetMarkerId(object target, string id)
    {
        MarkerOf(target).id = id;
        IdWrites++;
    }

    public void UnregisterOwn(object target)
    {
        var marker = MarkerOf(target);
        TrackGraphAccess.RemoveOwnNamedLocation(Graph(), marker);
    }

    public IReadOnlyList<MarkerIdUser> IdUsers(string id, object except)
    {
        var excluded =
            except is GameObject exceptObject && exceptObject != null ? exceptObject.GetComponent<TrackMarker>() : null;
        var users = Resources
            .FindObjectsOfTypeAll<TrackMarker>()
            .Where(c => c != null && VisibleForCheck(c.gameObject) && !ReferenceEquals(c, excluded) && c.id == id)
            .Select(c => c.gameObject)
            .Distinct()
            .Select(Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList<string?>();
        foreach (var bucket in TrackGraphAccess.NamedLocationsBySegmentId(Graph()))
        {
            var entries = bucket.Value;
            if (!entries.TryGetValue(id, out var named))
                continue;
            var holder = named.ObjectValue as Component;
            if (holder != null && ReferenceEquals(holder, excluded))
                continue;
            var name = holder is TrackMarker ? Name(holder.gameObject) : null;
            if (!users.Contains(name))
                users.Add(name);
        }
        return users.Select(name => new MarkerIdUser(name)).ToList();
    }

    public IEnumerable<string>? MapObjectIds
    {
        get
        {
            if (InMarkerCheck)
            {
                if (!TrackMarkerAccess.HasMapLoaderGraph)
                    return null;
                var currentGraph = Graph();
                var owners = Resources
                    .FindObjectsOfTypeAll<MapLoader>()
                    .Where(c =>
                        c != null
                        && VisibleForCheck(c.gameObject)
                        && ReferenceEquals(TrackMarkerAccess.MapLoaderGraph(c), currentGraph)
                    )
                    .ToArray();
                return owners.Length == 1 && owners[0].MapObjects != null ? owners[0].MapObjects.Keys.ToArray() : null;
            }
            var manager = MapObjectManager.Shared;
            return manager?.Objects?.Keys.ToArray();
        }
    }
}
