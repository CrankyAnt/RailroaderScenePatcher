// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

sealed class FakeMarker
{
    public required string Id;
    public string? Segment;
    public string? End = "a";
    public double Distance;
    public double[] Position =  { 20, 1, 2 },
        Rotation =  { 0, 0, 0, 1 };
    public bool Active = true;
    public string? Pattern;
    public FakeMarkerShape? Shape;
    public string? CachedGroup;
    public bool Follows,
        Observing,
        Held;
    public string? ObservedGroup;
    public int Subscriptions;
    public int Activations;
}

enum FakeMarkerShape
{
    Generic,
    CrossingPad,
    CrossingType,
}

sealed class FakeOwner
{
    public required string Name;
    public FakeMarker? Colocated;
    public List<ReferenceField> Fields = new List<ReferenceField>();
    public Exception? FieldsFailure;

    public IEnumerable<ReferenceField> ReadFields() => FieldsFailure is null ? Fields : throw FieldsFailure;
}

sealed class BrokenList : System.Collections.ArrayList
{
    public override System.Collections.IEnumerator GetEnumerator() =>
        throw new InvalidOperationException("list enumeration injected");

    public override int Count => throw new InvalidOperationException("list enumeration injected");
}

sealed class GenericOnlyList<T> : IList<T>
{
    readonly List<T> items = new List<T>();
    public bool FailEnumeration;
    public T this[int index]
    {
        get => items[index];
        set => items[index] = value;
    }
    public int Count => items.Count;
    public bool IsReadOnly => false;

    public void Add(T item) => items.Add(item);

    public void Clear() => items.Clear();

    public bool Contains(T item) => items.Contains(item);

    public void CopyTo(T[] array, int index) => items.CopyTo(array, index);

    public IEnumerator<T> GetEnumerator() =>
        FailEnumeration
            ? throw new InvalidOperationException("generic list enumeration injected")
            : items.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public int IndexOf(T item) => items.IndexOf(item);

    public void Insert(int index, T item) => items.Insert(index, item);

    public bool Remove(T item) => items.Remove(item);

    public void RemoveAt(int index) => items.RemoveAt(index);
}

sealed class FakeMarkerInspection : FakeInspectionScene
{
    readonly FakeMarkerWorld world;

    public FakeMarkerInspection(FakeMarkerWorld world)
    {
        this.world = world;
    }

    public override IEnumerable<string> MapIds => world.MapIds;

    public override IEnumerable<SceneObservation> Discover() =>
        world.Objects.SelectMany(o =>
            o.Value.Select(target =>
            {
                var m = (FakeMarker)target;
                return new SceneObservation(
                    m,
                    new TargetIdentity("BushnellWhittier", o.Key, "Track.TrackMarker", TrackMarkerScene.Structure),
                    FamilyId.TrackMarker,
                    m.Active,
                    world.Position(m),
                    world.Rotation(m),
                    BindingLines.Of("Marker segment=" + m.Segment + "; end=" + m.End + "; distance=" + m.Distance),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "binding"
                );
            })
        );
}

sealed class FakeSnapTracks : ISnapScene
{
    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public List<SnapGeometry> Items = new List<SnapGeometry>();

    public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind) =>
        Items.Where(g => g.Candidate.Identity.Kind == kind);

    public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
        DiscoverSnapTargets(kind).Select(g => g.Candidate);

    public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
}

class FakeMarkerWorld : ITrackMarkerWorld
{
    public Refusal? DisableRefused;

    public Refusal? DisableRefusal(object target) => DisableRefused;

    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public Dictionary<string, List<double>> Segments = new Dictionary<string, List<double>>
    {
        ["Sjdl"] = new List<double> { 80 },
        ["S9sc"] = new List<double> { 300 },
        ["Nnew"] = new List<double> { 120 },
    };
    public readonly Dictionary<string, Dictionary<string, (string end, double distance, object owner)>> Buckets =
        new Dictionary<string, Dictionary<string, (string, double, object)>>();
    public readonly HashSet<object> Made = new HashSet<object>();
    public double Origin = 1000;
    public int Mutations;
    public bool ThrowAfterLocation,
        SkipRegister,
        StickyRegistration,
        FailRestoreLocation,
        SkipDependentRefresh;
    public Action<FakeMarker>? OnSetPlacement;
    public Action<FakeMarker>? OnSetActive;
    public Dictionary<string, string?> Groups = new Dictionary<string, string?>
    {
        ["Sjdl"] = "alarka",
        ["S9sc"] = "ela",
        ["Nnew"] = "extension",
    };

    string? GroupOf(FakeMarker m) => m.Segment != null && Groups.TryGetValue(m.Segment, out var g) ? g : null;

    public void RefreshDependents(object target)
    {
        Mutations++;
        if (SkipDependentRefresh)
        {
            SkipDependentRefresh = false;
            return;
        }
        var m = (FakeMarker)target;
        m.CachedGroup = GroupOf(m);
    }

    public virtual string? DependentProblem(object target)
    {
        var m = (FakeMarker)target;
        return m.CachedGroup == GroupOf(m) ? null : "the map label caches track group " + m.CachedGroup;
    }

    public virtual void AfterVerifiedState(object target) { }

    public virtual bool StillIdentifies(object target, TargetIdentity identity) => false;

    public virtual string? PlacementProblem(object target) => PatternProblem(target);

    public virtual bool IsModObject(object target) => Made.Contains(target);

    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (
            identity.Component != "Track.TrackMarker"
            || (identity.Structure != null && identity.Structure != TrackMarkerScene.Structure)
        )
            return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found : new List<object>();
    }

    public List<FakeOwner> Owners = new List<FakeOwner>();

    public void Relative(FakeMarker m)
    {
        Owners.Add(
            new FakeOwner
            {
                Name = "TrackRelativePosition on " + m.Id,
                Colocated = m,
                Fields =
                {
                    new ReferenceField("_marker", true, () => m),
                    new ReferenceField("targetAngle", false, () =>
                        throw new InvalidOperationException("irrelevant value field injected")
                    ),
                },
            }
        );
    }

    public virtual MarkerShape Shape(object target) =>
        ((FakeMarker)target).Shape switch
        {
            FakeMarkerShape.CrossingPad => new MarkerShape(1, false, false, true, true, "Generic"),
            FakeMarkerShape.CrossingType => new MarkerShape(1, false, false, false, false, "Crossing"),
            _ => new MarkerShape(1, false, false, false, true, "Generic"),
        };

    public virtual string? PatternProblem(object target) =>
        ((FakeMarker)target).Pattern
        ?? ReferenceScan
            .Of(Owners, o => ((FakeOwner)o).ReadFields(), i => i is FakeMarker, o => ((FakeOwner)o).Name)
            .Refusal(
                target,
                (o, field) => ((FakeOwner)o).Colocated == target && field == "_marker",
                o => ((FakeOwner)o).Name
            );

    protected static bool Generic(object target) => ((FakeMarker)target).Shape is null or FakeMarkerShape.Generic;

    public TrackLocation? Location(object target)
    {
        var m = (FakeMarker)target;
        return String.IsNullOrEmpty(m.Segment) ? null : new TrackLocation(m.Segment, NotNull(m.End), m.Distance);
    }

    public IReadOnlyList<double> SegmentLengths(string segment) =>
        Segments.TryGetValue(segment, out var lengths) ? lengths : new List<double>();

    public IReadOnlyList<MarkerRegistration> Registrations(object target)
    {
        var m = (FakeMarker)target;
        return Buckets
            .Where(b => b.Value.ContainsKey(m.Id))
            .Select(b => new MarkerRegistration(
                b.Key,
                new ObservedTrackLocation(b.Key, b.Value[m.Id].end, b.Value[m.Id].distance),
                ReferenceEquals(b.Value[m.Id].owner, m),
                b.Value[m.Id].owner is FakeMarker owner && owner.Id == m.Id ? owner : null,
                b.Value[m.Id].owner is FakeMarker named && named.Id == m.Id ? NameOf(named) : null
            ))
            .ToList();
    }

    public Dictionary<FakeMarker, string> Unloaded = new Dictionary<FakeMarker, string>();

    string? NameOf(FakeMarker m)
    {
        var path = Objects.FirstOrDefault(o => o.Value.Contains(m)).Key;
        return path ?? (Unloaded.TryGetValue(m, out var name) ? name : null);
    }

    public MarkerIdHolders IdHolders(object target)
    {
        var id = ((FakeMarker)target).Id;
        return new MarkerIdHolders(
            id,
            Objects.SelectMany(o =>
                o.Value.Cast<FakeMarker>()
                    .Where(m => m.Id == id)
                    .Select(m => new MarkerIdHolder(m, o.Key, Registers(m)))
            )
        );
    }

    public bool Registers(object target) => ((FakeMarker)target).Active;

    public virtual void SetLocation(object target, TrackLocation? location)
    {
        Mutations++;
        var m = (FakeMarker)target;
        if (FailRestoreLocation && location != null && location.Segment == "Sjdl")
            throw new InjectedFailureException("injected restore failure");
        m.Segment = location?.Segment;
        m.End = location?.End ?? "a";
        m.Distance = location?.Distance ?? 0;
        if (ThrowAfterLocation)
        {
            ThrowAfterLocation = false;
            throw new InjectedFailureException("injected after location");
        }
    }

    public void Unregister(object target)
    {
        Mutations++;
        if (StickyRegistration)
            return;
        foreach (var b in Buckets.Values)
            b.Remove(((FakeMarker)target).Id);
    }

    public void Register(object target)
    {
        Mutations++;
        if (SkipRegister)
        {
            SkipRegister = false;
            return;
        }
        var m = (FakeMarker)target;
        if (!Valid(m))
            throw new ArgumentException("Can't add named location " + m.Id + " with invalid location");
        Add(m);
    }

    internal bool OnTrack(FakeMarker m) => Valid(m);

    bool Valid(FakeMarker m) =>
        !String.IsNullOrEmpty(m.Segment)
        && Segments.TryGetValue(m.Segment, out var l)
        && l.Count == 1
        && m.Distance >= 0
        && m.Distance <= l[0];

    void Add(FakeMarker m)
    {
        var segment = NotNull(m.Segment);
        if (!Buckets.TryGetValue(segment, out var bucket))
            Buckets.Add(segment, bucket = new Dictionary<string, (string, double, object)>());
        bucket[m.Id] = (NotNull(m.End), m.Distance, m);
    }

    public void Load(FakeMarker m)
    {
        if (m.Active && Valid(m))
            Add(m);
        m.CachedGroup = GroupOf(m);
    }

    public double[] Position(object target)
    {
        var m = (FakeMarker)target;
        return new[] { m.Position[0] + Origin, m.Position[1], m.Position[2] };
    }

    public double[] Rotation(object target) => (double[])((FakeMarker)target).Rotation.Clone();

    public virtual bool Active(object target) => ((FakeMarker)target).Active;

    public virtual void SetPlacement(object target, double[] position, double[] rotation)
    {
        Mutations++;
        var m = (FakeMarker)target;
        m.Position = new[] { position[0] - Origin, position[1], position[2] };
        m.Rotation = (double[])rotation.Clone();
        OnSetPlacement?.Invoke(m);
    }

    public virtual void SetActive(object target, bool active)
    {
        Mutations++;
        Activate((FakeMarker)target, active);
        OnSetActive?.Invoke((FakeMarker)target);
    }

    void Activate(FakeMarker m, bool active)
    {
        if (m.Active == active)
            return;
        m.Active = active;
        if (active)
            m.Activations++;
        if (!active)
        {
            foreach (var b in Buckets.Values)
                b.Remove(m.Id);
        }
        else if (Valid(m))
            Add(m);
    }

    public HashSet<string> EnabledGroups = new HashSet<string> { "alarka", "ela", "extension" };
    public bool SkipObserve;
    public bool? FailHold;

    public void SetGroupEnabled(string group, bool enabled)
    {
        if (enabled)
            EnabledGroups.Add(group);
        else
            EnabledGroups.Remove(group);
        foreach (var m in Objects.Values.SelectMany(o => o).Cast<FakeMarker>().ToList())
            if (m.Follows && m.Subscriptions > 0 && m.ObservedGroup == group)
                SetTargetActive(m, EnabledGroups.Contains(group));
    }

    void SetTargetActive(FakeMarker m, bool active)
    {
        if (m.Held)
            Activate(m, false);
        else
            Activate(m, active);
    }

    public GroupActivity? GroupActivity(object target)
    {
        var m = (FakeMarker)target;
        if (!m.Follows)
            return null;
        var group = GroupOf(m);
        return new GroupActivity(
            m.Held,
            m.Observing,
            m.ObservedGroup,
            m.Subscriptions,
            Valid(m),
            group,
            group == null || EnabledGroups.Contains(group)
        );
    }

    public void ObserveGroup(object target)
    {
        Mutations++;
        var m = (FakeMarker)target;
        m.Observing = false;
        m.Subscriptions = 0;
        if (SkipObserve)
        {
            SkipObserve = false;
            return;
        }
        if (!Valid(m))
            return;
        var group = GroupOf(m);
        m.ObservedGroup = group;
        m.Observing = true;
        if (group != null)
            m.Subscriptions = 1;
        SetTargetActive(m, group == null || EnabledGroups.Contains(group));
    }

    public virtual void HoldDisabled(object target, bool hold)
    {
        Mutations++;
        if (FailHold == hold)
            throw new InjectedFailureException("hold injected");
        ((FakeMarker)target).Held = hold;
    }

    public void LoadFollower(FakeMarker m)
    {
        m.Follows = true;
        ObserveGroup(m);
        Load(m);
        Mutations = 0;
        m.Activations = 0;
    }

    public List<string>? MapObjects = new List<string>();
    public string? FailMarkerId;
    public IEnumerable<string>? MapObjectIds => MapObjects;

    public string MarkerId(object target) => ((FakeMarker)target).Id;

    public void SetMarkerId(object target, string id)
    {
        Mutations++;
        if (id == FailMarkerId)
            throw new InjectedFailureException("marker ID write injected");
        ((FakeMarker)target).Id = id;
    }

    public void UnregisterOwn(object target)
    {
        Mutations++;
        var m = (FakeMarker)target;
        foreach (var bucket in Buckets.Values)
            if (bucket.TryGetValue(m.Id, out var entry) && ReferenceEquals(entry.owner, m))
                bucket.Remove(m.Id);
    }

    public IReadOnlyList<MarkerIdUser> IdUsers(string id, object except)
    {
        var users = Objects
            .SelectMany(o =>
                o.Value.Cast<FakeMarker>().Where(m => m.Id == id && !ReferenceEquals(m, except)).Select(m => o.Key)
            )
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new MarkerIdUser(n))
            .ToList();
        foreach (var bucket in Buckets.Values)
            if (
                bucket.TryGetValue(id, out var entry)
                && !ReferenceEquals(entry.owner, except)
                && !(entry.owner is FakeMarker owner && Objects.Values.Any(v => v.Contains(owner)))
            )
                users.Add(
                    new MarkerIdUser(
                        entry.owner is FakeMarker named && Unloaded.TryGetValue(named, out var name) ? name : null
                    )
                );
        return users;
    }
}

sealed class PlacementCheckedMarkerWorld : FakeMarkerWorld
{
    public int PlacementChecks;

    public override bool StillIdentifies(object target, TargetIdentity identity) =>
        identity.Component == "Track.TrackMarker"
        && Objects.TryGetValue(identity.Path, out var found)
        && found.Contains(target)
        && Generic(target);

    public override string? PlacementProblem(object target)
    {
        PlacementChecks++;
        return ((FakeMarker)target).Pattern;
    }
}
