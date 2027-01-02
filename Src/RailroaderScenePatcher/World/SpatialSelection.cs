// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World.Overlay;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class SpatialCandidate
{
    internal SelectionCandidate Choice { get; }
    internal SceneObservation? Observation { get; }
    internal Vector3[] Points { get; }
    internal Vector3[]? ControlPoints { get; }
    internal (Vector3 Center, float Radius)? Extent { get; }
    internal Vector3[]? Path { get; }
    internal string Details { get; }
    internal Vector3 Position => Points[Points.Length / 2];
    internal IReadOnlyList<GameObject>? Parts { get; }
    internal IReadOnlyList<GameObject>? UncutParts { get; }
    internal bool MarksPosition { get; }

    internal SpatialCandidate(
        SelectionCandidate choice,
        Vector3[] points,
        string details,
        SceneObservation? observation = null,
        Vector3[]? controlPoints = null,
        Vector3[]? path = null,
        IReadOnlyList<GameObject>? parts = null,
        IReadOnlyList<GameObject>? uncutParts = null,
        bool marksPosition = false
    )
    {
        Parts = parts;
        UncutParts = uncutParts;
        MarksPosition = marksPosition;
        Choice = choice;
        Points = points;
        Details = details;
        Observation = observation;
        ControlPoints = controlPoints;
        Extent = controlPoints == null ? null : ExtentOf(controlPoints);
        Path = path;
    }

    static (Vector3 Center, float Radius) ExtentOf(Vector3[] points)
    {
        var center = Vector3.zero;
        foreach (var point in points)
            center += point / points.Length;
        var radius = 0f;
        foreach (var point in points)
            radius = Mathf.Max(radius, (point - center).magnitude);
        return (center, radius);
    }
}

internal sealed class SpatialSelectionScene : ISelectionScene
{
    readonly IInspectionScene inventory;
    readonly Func<IReadOnlyList<SceneObservation>?>? entries;
    readonly Func<SpatialCandidate[]>? otherPlaces;
    readonly Func<SceneObservation, bool>? isHidden;

    internal SpatialSelectionScene(
        IInspectionScene inventory,
        Func<IReadOnlyList<SceneObservation>?>? entries = null,
        Func<SpatialCandidate[]>? otherPlaces = null,
        Func<SceneObservation, bool>? isHidden = null
    )
    {
        this.isHidden = isHidden;
        this.inventory = inventory;
        this.entries = entries;
        this.otherPlaces = otherPlaces;
    }

    internal SpatialCandidate[] OtherPlaces => otherPlaces?.Invoke() ?? Array.Empty<SpatialCandidate>();

    public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity)
    {
        if (identity.Kind != SelectionKind.SceneObject || identity.Target is not { } wanted)
            return Discover(identity.Kind);
        if (identity.OtherPlace != null)
            return OtherPlaces.Select(place => place.Choice).Where(choice => choice.Identity.Equals(identity));
        var found = new List<SelectionCandidate>();
        foreach (var target in SceneHierarchy.LoadedAt(wanted.Scene, wanted.Path))
        {
            var observation = inventory.Observe(target, wanted);
            if (observation != null && !SceneObjectRules.SpanWithoutRow(observation))
                found.Add(Observe(observation).Choice);
        }
        return found;
    }

    public IEnumerable<string> MapIds => inventory.MapIds;

    public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => Scan(kind).Select(c => c.Choice);

    internal static SpatialCandidate Observe(SceneObservation entry)
    {
        var starter = entry.FamilyId == FamilyId.StarterPlacement;
        var track = starter ? NativeTrackPoses.MarkerPoint(entry.Handle as GameObject) : null;
        IReadOnlyList<double> point = track ?? entry.Position;
        var position =
            point.Count == 3
                ? new[] { new Vector3((float)point[0], (float)point[1], (float)point[2]) }
                : Array.Empty<Vector3>();
        var details = entry
            .ConnectionReferences.Select(reference => reference.Caption + ": " + reference.Display())
            .ToList();
        if (entry.MarkerId != null)
            details.Insert(0, ReferenceReadout.Id(ReferenceKind.Marker, entry.MarkerId, entry.MarkerIdStatus));
        if (entry.MarkerLocation != null)
            details.Insert(
                0,
                "Track binding: "
                    + (
                        String.IsNullOrWhiteSpace(entry.MarkerLocation.Segment)
                            ? "Detached"
                            : ReferenceReadout.Location(entry.MarkerLocation, entry.MarkerLocationStatus)
                    )
            );
        return new SpatialCandidate(
            new SelectionCandidate(
                entry.Handle,
                SelectionIdentity.SceneObject(entry.Identity),
                InventoryPresentationState.ShownFamily(entry),
                entry.Active
            ),
            position,
            String.Join("\n", details),
            entry,
            marksPosition: starter
        );
    }

    internal IEnumerable<SpatialCandidate> Scan(SelectionKind kind)
    {
        if (kind == SelectionKind.SceneObject)
        {
            var snapshot = entries?.Invoke();
            foreach (var observation in snapshot != null && snapshot.Count != 0 ? snapshot : inventory.Discover())
                if (!SceneObjectRules.SpanWithoutRow(observation) && isHidden?.Invoke(observation) != true)
                    yield return Observe(observation);
            foreach (var place in OtherPlaces)
                yield return place;
            yield break;
        }

        var graph = Graph.Shared;
        IEnumerable? members =
            graph == null ? null
            : kind == SelectionKind.TrackSegment ? (IEnumerable)graph.AllSegments
            : graph.Nodes;
        if (members == null)
            throw new ReportedException(
                "The patcher can't read the track collection for the loaded map.",
                ReportTo.PatcherAuthor
            );
        foreach (var member in members)
        {
            var candidate = Of(kind, member);
            if (candidate != null)
                yield return candidate;
        }
    }

    internal static object? Member(SelectionIdentity identity)
    {
        var graph = Graph.Shared;
        if (graph == null)
            return null;
        if (identity.Kind == SelectionKind.TrackSegment)
        {
            if (graph.AllSegments == null)
                return null;
            foreach (var segment in graph.AllSegments)
                if (segment != null && segment.id == identity.Identifier)
                    return segment;
            return null;
        }
        if (graph.Nodes == null)
            return null;
        foreach (var node in graph.Nodes)
            if (node != null && node.id == identity.Identifier)
                return node;
        return null;
    }

    internal static SpatialCandidate? Of(SelectionKind kind, object? member)
    {
        if (member == null)
            return null;
        if (kind == SelectionKind.TrackNode)
        {
            if (!(member is TrackNode node) || String.IsNullOrWhiteSpace(node.id))
                return null;
            var nodeIdentity = SelectionIdentity.Graph(kind, node.id);
            var point = node.Position;
            return new SpatialCandidate(
                new SelectionCandidate(
                    node,
                    nodeIdentity,
                    ReferenceReadout.Selection(nodeIdentity, ReferenceStatus.Observed),
                    Coordinates(point)
                ),
                Finite(point) ? new[] { point } : Array.Empty<Vector3>(),
                "Map position: " + EnteredEditValues.PositionLine(new double[] { point.x, point.y, point.z })
            );
        }

        if (!(member is TrackSegment segment) || String.IsNullOrWhiteSpace(segment.id))
            return null;
        var identity = SelectionIdentity.Graph(kind, segment.id);
        var a = segment.a;
        var b = segment.b;
        if (a == null || b == null)
        {
            return new SpatialCandidate(
                new SelectionCandidate(
                    segment,
                    identity,
                    ReferenceReadout.Selection(identity, ReferenceStatus.Observed),
                    "Missing endpoints"
                ),
                Array.Empty<Vector3>(),
                "The track segment's endpoints are unavailable"
            );
        }
        var endA = a.id;
        var endB = b.id;
        var curve = segment.Curve;
        var p0 = curve.P0;
        var p1 = curve.P1;
        var p2 = curve.P2;
        var p3 = curve.P3;
        var points = Array.Empty<Vector3>();
        bool active = segment.Available && segment.GroupEnabled;
        if (
            !String.IsNullOrWhiteSpace(endA)
            && !String.IsNullOrWhiteSpace(endB)
            && Finite(p0)
            && Finite(p1)
            && Finite(p2)
            && Finite(p3)
        )
        {
            points = new Vector3[17];
            for (int i = 0; i < points.Length; i++)
            {
                float t = (float)i / (points.Length - 1);
                float s = 1 - t;
                points[i] = s * s * s * p0 + 3 * s * s * t * p1 + 3 * s * t * t * p2 + t * t * t * p3;
            }
        }
        var ends =
            "Endpoints: "
            + ReferenceReadout.Id(ReferenceKind.Node, endA, ReferenceStatus.Observed)
            + " / "
            + ReferenceReadout.Id(ReferenceKind.Node, endB, ReferenceStatus.Observed);
        var evidence = String.Join(
            "|",
            active.ToString(),
            endA,
            endB,
            Coordinates(p0),
            Coordinates(p1),
            Coordinates(p2),
            Coordinates(p3)
        );
        return new SpatialCandidate(
            new SelectionCandidate(segment, identity, null, active, evidence),
            points,
            ends,
            controlPoints: new[] { p0, p1, p2, p3 }
        );
    }

    static bool Finite(Vector3 point) => IsFinite(point.x) && IsFinite(point.y) && IsFinite(point.z);

    static bool IsFinite(float n) => !Single.IsNaN(n) && !Single.IsInfinity(n);

    static string Coordinates(Vector3 point) =>
        String.Format(CultureInfo.InvariantCulture, "{0:R}, {1:R}, {2:R}", point.x, point.y, point.z);
}

internal sealed class SpatialSelection
{
    readonly WorldSelectionOverlay overlay;
    readonly SpatialSelectionScene scene;
    readonly Func<IReadOnlyList<SceneObservation>?>? entries;
    (IReadOnlyList<SceneObservation>? Entries, SpatialCandidate[] Places) selectable;
    (IReadOnlyList<SceneObservation> From, SpatialCandidate[] Places, SpatialCandidate[] Candidates)? listed;
    readonly SelectionSession session;
    readonly UnfoldedComplex unfolded = new();
    IReadOnlyList<PickedComplex> pickedComplexes = Array.Empty<PickedComplex>();
    SelectionKeys clickKeys;
    bool unfolding;
    SpatialCandidate[] candidates = Array.Empty<SpatialCandidate>();
    SpatialCandidate? source;
    SelectionIdentity? followed;
    object? followedFor,
        followedMember;
    SpatialCandidate? followedMark;
    int followedAt;
    bool followedMissing;
    SelectionIdentity[] bound = Array.Empty<SelectionIdentity>();
    object? boundFor;
    object?[]? boundMembers;
    SpatialCandidate[] boundMarks = Array.Empty<SpatialCandidate>();
    int boundAt;

    internal void Binds(object? owner, SelectionIdentity[] identities)
    {
        boundFor = owner;
        bound = identities ?? Array.Empty<SelectionIdentity>();
        boundMembers = null;
        boundMarks = Array.Empty<SpatialCandidate>();
    }

    SpatialCandidate[] Bound(SceneObservation? inspected)
    {
        if (bound.Length == 0 || inspected == null || !ReferenceEquals(boundFor, inspected.Handle))
            return Array.Empty<SpatialCandidate>();
        if (boundMembers != null && Time.frameCount < boundAt + 20)
            return boundMarks;
        try
        {
            var members = boundMembers ??= bound.Select(SpatialSelectionScene.Member).ToArray();
            boundMarks = bound
                .Select(
                    (identity, index) =>
                        members[index] == null ? null : SpatialSelectionScene.Of(identity.Kind, members[index])
                )
                .OfType<SpatialCandidate>()
                .ToArray();
        }
        catch
        {
            boundMarks = Array.Empty<SpatialCandidate>();
            boundMembers = new object?[bound.Length];
        }
        boundAt = Time.frameCount;
        return boundMarks;
    }

    internal void Follows(object? owner, SelectionIdentity? identity)
    {
        followedFor = owner;
        followed = identity;
        followedMember = null;
        followedMark = null;
        followedMissing = false;
    }

    SpatialCandidate? Followed(SceneObservation? inspected)
    {
        var wanted = followed;
        if (wanted == null || inspected == null || !ReferenceEquals(followedFor, inspected.Handle) || followedMissing)
            return null;
        if (followedMark != null && Time.frameCount < followedAt + 20)
            return followedMark;
        try
        {
            var member = followedMember ??= SpatialSelectionScene.Member(wanted);
            followedMark = member == null ? null : SpatialSelectionScene.Of(wanted.Kind, member);
        }
        catch
        {
            followedMark = null;
        }
        if (followedMark == null)
            followedMissing = true;
        followedAt = Time.frameCount;
        return followedMark;
    }

    internal PendingSelection? Choice => session.Choice;
    internal PendingSelection? Pending => session.Pending;
    internal PendingSelection? Selecting => session.Selecting;
    internal WorldPickShield WorldInput => session.WorldInput;

    internal SpatialSelection(
        IInspectionScene inventory,
        Func<IReadOnlyList<SceneObservation>?>? entries = null,
        Func<SceneObservation, ObjectMarkingGroupPiece?>? groupMarkingPiece = null,
        Func<SpatialCandidate[]>? otherPlaces = null,
        Func<SceneObservation, bool>? isHidden = null
    )
    {
        this.entries = entries;
        scene = new SpatialSelectionScene(inventory, entries, otherPlaces, isHidden);
        session = new SelectionSession(scene);
        overlay = new WorldSelectionOverlay(entries, groupMarkingPiece, unfolded);
    }

    SpatialCandidate[] Offered(SelectionKind kind, HashSet<string>? limitedTo = null) =>
        scene
            .Scan(kind)
            .Where(c => c.Points.Length != 0 && limitedTo?.Contains(c.Choice.Identity.Identifier ?? "") != false)
            .ToArray();

    SpatialCandidate[] OfferedObjects()
    {
        if (entries?.Invoke() is not { Count: > 0 } current)
            return Offered(SelectionKind.SceneObject);
        var places = scene.OtherPlaces;
        if (listed is not { } kept || !ReferenceEquals(kept.From, current) || !ReferenceEquals(kept.Places, places))
            listed = kept = (current, places, Offered(SelectionKind.SceneObject));
        return kept.Candidates;
    }

    HashSet<string>? limitedTo;
    Action<PickedTrack>? usePick;

    static SpatialCandidate[] Startable(Func<SpatialCandidate[]> offered)
    {
        if (Camera.main == null)
            throw new ReportedException("The Map Editor camera is unavailable.", ReportTo.PatcherAuthor);
        SceneCoordinates.Offset();
        var current = offered();
        if (current.Length == 0)
            throw new InvalidOperationException(
                "Nothing in the loaded map matches this selection. Check the outliner for scene objects or the Map Editor for tracks."
            );
        return current;
    }

    internal void StartSelecting()
    {
        var current = Startable(OfferedObjects);
        session.StartSelecting();
        overlay.ClearInteraction();
        candidates = current;
        selectable = (entries?.Invoke(), scene.OtherPlaces);
    }

    internal void StopSelecting()
    {
        unfolded.ForgetClicks();
        unfolding = false;
        if (Selecting == null)
            return;
        session.StopSelecting();
        ClearMarks();
    }

    internal (
        SceneObservation Row,
        bool StandsForGroup,
        SelectionKeys Keys,
        IReadOnlyList<ModFeature>? OtherPlace
    )? TakeSelected()
    {
        var candidate = Selecting?.Candidate;
        var part = pickedComplexes.FirstOrDefault(complex => ReferenceEquals(complex.Choice, candidate))?.PartInstead;
        var row = part ?? Find(candidate)?.Observation;
        return session.TakeSelected() == null || row == null
            ? null
            : (row, part != null, clickKeys, candidate?.Identity.OtherPlace);
    }

    internal void KeepUnfolded(IReadOnlyList<SceneObservation> selected, SpatialCandidate? crossingNode)
    {
        if (unfolded.Key != null && !unfolding && !overlay.HoldsUnfolded(selected, crossingNode?.Parts))
            unfolded.Fold();
    }

    internal float MarkerDistance(Vector2 pointer) => overlay.MarkerDistance(pointer);

    internal bool TakesComplexMarkerClick(Vector2 pointer) => Selecting != null && overlay.OnComplexMarker(pointer);

    internal bool UnfoldsSelected(Vector2? pressed, IReadOnlyList<Rect> covered, bool allowed)
    {
        var mouse = Input.mousePosition;
        unfolded.Hold(new ScreenPoint(mouse.x, Screen.height - mouse.y));
        var ended = pressed != null || !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0);
        if (ended && !allowed)
            unfolded.ForgetClicks();
        var unfolds = ended && unfolded.Release();
        if (pressed is { } at)
            unfolded.Press(
                covered.Any(rect => rect.Contains(at)) ? null : overlay.SelectedComplexAt(at),
                Time.unscaledTime,
                new ScreenPoint(at.x, at.y)
            );
        return unfolds;
    }

    internal void Begin(
        SelectionKind kind,
        TrackPickPurpose purpose,
        SceneObservation? origin,
        IEnumerable<SelectionIdentity> current,
        HashSet<string>? limitedTo,
        Action<PickedTrack> use
    )
    {
        var offered = Startable(() => Offered(kind, limitedTo));
        var newSource = origin == null ? null : SpatialSelectionScene.Observe(origin);
        session.Begin(kind, purpose, newSource?.Choice, current);
        overlay.ClearInteraction();
        candidates = offered;
        source = newSource;
        this.limitedTo = limitedTo;
        usePick = use;
    }

    internal bool TakePick()
    {
        if (session.TakePick() is not { } picked)
            return false;
        var use = usePick;
        ClearMarks();
        use?.Invoke(picked);
        return true;
    }

    internal void Pick(Vector2 pointer, IReadOnlyList<Rect> covered)
    {
        var pending = Pending;
        if (pending == null)
            return;
        if (covered.Any(rect => rect.Contains(pointer)))
            return;
        if (pending.ListOpen && overlay.OverChoiceChrome(pointer))
        {
            overlay.PressChoiceChrome(pointer);
            return;
        }
        var camera = Camera.main;
        if (camera == null)
        {
            pending.Offer(Array.Empty<SelectionCandidate>());
            return;
        }
        AcceptPick(pending, camera, pointer, ResolvePick(pending, camera, pointer, covered), SelectionKeys.None);
    }

    internal (bool Hit, Action? Apply) ResolveInspectionClick(
        Vector2 pointer,
        IReadOnlyList<Rect> covered,
        bool onlyUnfolds,
        bool reportsMiss,
        SelectionKeys keys
    )
    {
        var pending = Selecting;
        if (pending == null || onlyUnfolds && pending.ListOpen || covered.Any(rect => rect.Contains(pointer)))
            return default;
        if (pending.ListOpen && overlay.OverChoiceChrome(pointer))
        {
            overlay.PressChoiceChrome(pointer);
            return (true, null);
        }
        var camera = Camera.main;
        if (camera == null)
            return onlyUnfolds ? default : (false, () => pending.Offer(Array.Empty<SelectionCandidate>()));
        var pick = ResolvePick(pending, camera, pointer, covered);
        var complex = pick is { Hits.Length: 1, Complexes.Count: 1 } ? pick.Complexes[0].Key : null;
        if (unfolded.Click(complex, Time.unscaledTime, new ScreenPoint(pointer.x, pointer.y), partsShown: true))
        {
            unfolding = keys.HasFlag(SelectionKeys.Remove);
            return (true, unfolding ? () => AcceptPick(pending, camera, pointer, pick, SelectionKeys.Add) : null);
        }
        if (onlyUnfolds)
            return default;
        if (pick.Hits.Length == 0 && !reportsMiss)
            return (false, pending.ClearOffers);
        return (pick.Hits.Length != 0, () => AcceptPick(pending, camera, pointer, pick, keys));
    }

    readonly struct PickResult
    {
        internal readonly SpatialCandidate[] Candidates;
        internal readonly SelectionCandidate[] Hits;
        internal readonly bool HitChoiceListRow;
        internal readonly IReadOnlyList<PickedComplex> Complexes;

        internal PickResult(
            SpatialCandidate[] candidates,
            SelectionCandidate[] hits,
            bool hitChoiceListRow,
            IReadOnlyList<PickedComplex> complexes
        )
        {
            Candidates = candidates;
            Hits = hits;
            HitChoiceListRow = hitChoiceListRow;
            Complexes = complexes;
        }
    }

    PickResult ResolvePick(PendingSelection pending, Camera camera, Vector2 pointer, IReadOnlyList<Rect> covered)
    {
        var current = Offered(pending.Kind, limitedTo);
        var hits = overlay.Pick(
            current,
            camera,
            SceneCoordinates.Offset(),
            pointer,
            covered,
            out var listRow,
            out var complexes,
            pending.ListOpen
        );
        return new PickResult(current, hits, listRow, complexes);
    }

    void AcceptPick(PendingSelection pending, Camera camera, Vector2 pointer, PickResult pick, SelectionKeys keys)
    {
        unfolding = false;
        if (!ReferenceEquals(Choice, pending))
            return;
        if (pick.HitChoiceListRow && pick.Hits.Length == 1)
        {
            var offered = pending.Offers.FirstOrDefault(offer => offer.Matches(pick.Hits[0]));
            if (offered != null)
            {
                clickKeys |= keys;
                pending.Choose(offered);
                return;
            }
        }
        clickKeys = keys;
        candidates = pick.Candidates;
        pickedComplexes = pick.Complexes;
        overlay.PlaceChoiceListAt(pointer);
        pending.Offer(pick.Hits, hit => ClickedPoint(Find(hit), camera, pointer));
    }

    static double[]? ClickedPoint(SpatialCandidate? candidate, Camera camera, Vector2 pointer)
    {
        if (candidate?.ControlPoints is not { Length: 4 } || camera == null)
            return null;
        var origin = SceneCoordinates.Offset();
        Vector3 p0 = candidate.ControlPoints[0],
            p1 = candidate.ControlPoints[1],
            p2 = candidate.ControlPoints[2],
            p3 = candidate.ControlPoints[3];
        Vector3? best = null;
        var nearest = float.PositiveInfinity;
        for (var i = 0; i <= 400; i++)
        {
            float t = i / 400f,
                s = 1 - t;
            var point = s * s * s * p0 + 3 * s * s * t * p1 + 3 * s * t * t * p2 + t * t * t * p3;
            var screen = camera.WorldToScreenPoint(SceneCoordinates.ToScene(point, origin));
            if (screen.z <= 0)
                continue;
            var gui = new Vector2(screen.x, Screen.height - screen.y);
            var distance = (gui - pointer).sqrMagnitude;
            if (distance < nearest)
            {
                nearest = distance;
                best = point;
            }
        }
        return best is { } at ? new double[] { at.x, at.y, at.z } : null;
    }

    internal SpatialCandidate? Find(SelectionCandidate? candidate) =>
        candidates.FirstOrDefault(c => ReferenceEquals(c.Choice, candidate));

    internal void Cancel()
    {
        if (Pending == null)
            return;
        session.Cancel();
        ClearMarks();
    }

    internal void Clear()
    {
        Cancel();
        Selecting?.ClearOffers();
    }

    internal bool Inspect(SceneObservation? entry)
    {
        if (!session.PicksForAnother(entry?.Handle, IdentityOf(entry)))
            return false;
        Cancel();
        return true;
    }

    static SelectionIdentity? IdentityOf(SceneObservation? entry)
    {
        var target = entry?.Identity;
        return target == null || new[] { target.Scene, target.Path, target.Component }.Any(String.IsNullOrWhiteSpace)
            ? null
            : SelectionIdentity.SceneObject(target);
    }

    internal void ClearSurface()
    {
        listed = null;
        overlay.ClearSurface();
    }

    internal void ForgetGroupPiece(object handle)
    {
        overlay.ForgetGroupPiece(handle);
    }

    internal void Release()
    {
        Cancel();
        StopSelecting();
        listed = null;
        overlay.Release();
    }

    void ClearMarks()
    {
        overlay.ClearInteraction();
        source = null;
        candidates = Array.Empty<SpatialCandidate>();
        pickedComplexes = Array.Empty<PickedComplex>();
        limitedTo = null;
        usePick = null;
        selectable = default;
    }

    internal Vector3? FrameMiddle(SceneObservation entry)
    {
        var middle = overlay.FrameMiddle(SpatialSelectionScene.Observe(entry), SceneCoordinates.Offset());
        return middle.HasValue ? SceneCoordinates.CheckedMap(middle.Value) : (Vector3?)null;
    }

    internal Rect ChoiceListBounds => Choice?.ListOpen == true ? overlay.ChoiceBounds : default;

    internal void ScrollChoiceList(float wheel) => overlay.ScrollChoiceList(wheel);

    internal void HideMarks(OverlayCanvas canvas)
    {
        WorldSelectionOverlay.Hide(canvas);
        overlay.ClearInteraction();
    }

    void ReadSelectable()
    {
        if (Selecting is not { ListOpen: false })
            return;
        var current = (Entries: entries?.Invoke(), Places: scene.OtherPlaces);
        if (ReferenceEquals(current.Entries, selectable.Entries) && ReferenceEquals(current.Places, selectable.Places))
            return;
        selectable = current;
        candidates = OfferedObjects();
    }

    readonly Dictionary<SceneObservation, SpatialCandidate> selectedMarks = new();

    SpatialCandidate[] SelectedMarks(IReadOnlyList<SceneObservation> selected)
    {
        if (selected.Count < 2)
        {
            selectedMarks.Clear();
            return Array.Empty<SpatialCandidate>();
        }
        if (selectedMarks.Count > 2 * selected.Count)
            selectedMarks.Clear();
        return selected
            .Select(entry =>
                selectedMarks.TryGetValue(entry, out var mark)
                    ? mark
                    : selectedMarks[entry] = SpatialSelectionScene.Observe(entry)
            )
            .ToArray();
    }

    (SpatialCandidate[] From, object? Of, SpatialCandidate[] Places) placesOfSelected = (
        Array.Empty<SpatialCandidate>(),
        null,
        Array.Empty<SpatialCandidate>()
    );

    SpatialCandidate[] OtherPlacesOf(SceneObservation? inspected)
    {
        var places = scene.OtherPlaces;
        if (!ReferenceEquals(places, placesOfSelected.From) || !ReferenceEquals(inspected, placesOfSelected.Of))
            placesOfSelected = (
                places,
                inspected,
                places.Where(place => inspected != null && place.Observation?.IsSameObject(inspected) == true).ToArray()
            );
        return placesOfSelected.Places;
    }

    internal void Draw(
        IReadOnlyList<SceneObservation> selected,
        IReadOnlyList<Rect> covered,
        OverlayCanvas canvas,
        double[]? trackPoint = null,
        IReadOnlyList<double[]>? cut = null,
        SpatialCandidate? node = null,
        BindingEnds? ends = null,
        CoverageRoutes? routes = null,
        IReadOnlyList<(string Segment, bool Linked)>? links = null
    )
    {
        if (Choice == null && selected.Count == 0 && node == null && links is not { Count: not 0 })
            return;
        var camera = Camera.main;
        if (camera == null)
            return;
        ReadSelectable();
        var inspected = selected.Count == 1 ? selected[0] : null;
        var original = source ?? (inspected == null ? node : SpatialSelectionScene.Observe(inspected));
        var point =
            inspected != null && trackPoint != null && trackPoint.Length == 3
                ? new SpatialCandidate(
                    new SelectionCandidate(
                        inspected.Handle,
                        SelectionIdentity.SceneObject(inspected.Identity),
                        ReferenceReadout.SceneObject(inspected.Identity, ReferenceStatus.Observed),
                        "track point"
                    ),
                    new[] { new Vector3((float)trackPoint[0], (float)trackPoint[1], (float)trackPoint[2]) },
                    "",
                    path: cut != null && cut.Count >= 2
                        ? cut.Select(p => new Vector3((float)p[0], (float)p[1], (float)p[2])).ToArray()
                        : null
                )
                : null;
        overlay.Draw(
            Choice == null ? OtherPlacesOf(inspected) : candidates,
            Choice,
            original,
            Followed(inspected),
            Bound(inspected),
            camera,
            SceneCoordinates.Offset(),
            covered,
            canvas,
            point,
            entered.Of(inspected == null ? null : ends?.Segment),
            inspected == null ? null : EndMarks(ends),
            routes,
            quietBound: ObjectOperations.EditsCoverage(inspected?.Identity),
            links: links?.Zip(linkMarks, (link, marked) => (Mark: marked.Of(link.Segment), link.Linked)).ToArray(),
            highlightCandidates: limitedTo != null,
            selected: SelectedMarks(selected)
        );
    }

    readonly SegmentMark entered = new();
    readonly SegmentMark[] linkMarks = { new(), new() };

    sealed class SegmentMark
    {
        string? id;
        SpatialCandidate? mark;
        int readAt = -100;

        internal SpatialCandidate? Of(string? segment)
        {
            if (segment == null)
                return null;
            if (segment == id && Time.frameCount < readAt + 20)
                return mark;
            id = segment;
            readAt = Time.frameCount;
            try
            {
                var identity = SelectionIdentity.Graph(SelectionKind.TrackSegment, segment);
                mark = SpatialSelectionScene.Of(identity.Kind, SpatialSelectionScene.Member(identity));
            }
            catch
            {
                mark = null;
            }
            return mark;
        }
    }

    static SpatialCandidate[]? EndMarks(BindingEnds? ends)
    {
        if (ends == null)
            return null;
        var identity = SelectionIdentity.Graph(SelectionKind.TrackSegment, ends.Segment);
        SpatialCandidate Mark(string end, double[] at) =>
            new SpatialCandidate(
                new SelectionCandidate(
                    ends,
                    identity,
                    PadBindingWindow.EndMark(end, ends.Segment),
                    "segment end " + end
                ),
                new[] { new Vector3((float)at[0], (float)at[1], (float)at[2]) },
                ""
            );
        return new[] { Mark("a", ends.A), Mark("b", ends.B) };
    }
}

internal sealed class NativeSnapScene : ISnapScene
{
    readonly SpatialSelectionScene selection;

    internal NativeSnapScene(IInspectionScene inventory)
    {
        selection = new SpatialSelectionScene(inventory);
    }

    public IEnumerable<string> MapIds => selection.MapIds;

    public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => selection.Discover(kind);

    public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => selection.Find(identity);

    public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind)
    {
        foreach (var item in selection.Scan(kind))
        {
            var points = kind == SelectionKind.TrackSegment ? item.ControlPoints : item.Points;
            yield return new SnapGeometry(
                item.Choice,
                (points ?? Array.Empty<Vector3>()).Select(p => new[] { (double)p.x, p.y, p.z })
            );
        }
    }
}
