// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum CullerKind
{
    Simple,
    Renderer,
    GameObject,
}

public static class CullingActivity
{
    public static bool Active(
        bool desired,
        bool always,
        IEnumerable<bool> need,
        bool gate = true,
        IEnumerable<bool>? below = null
    ) =>
        desired
        && (
            (gate && (always || (need != null && need.Any(visible => visible))))
            || (below != null && below.Any(visible => visible))
        );

    public static bool Desired(bool activeSelf, bool? controlled) => controlled ?? activeSelf;

    public static bool OffThroughCuller(
        bool? ownDesired,
        bool simpleSwitches,
        bool simpleShows,
        IEnumerable<(bool Listed, bool Visible)> listing
    ) =>
        ownDesired
        ?? (
            (simpleSwitches && !simpleShows)
            || (listing != null && listing.Any(culler => culler.Listed && !culler.Visible))
        );

    public static bool Shows(CullerKind kind, bool distanceBandMode, bool visible, int band, int visibleBand) =>
        kind == CullerKind.Simple ? visible
        : kind == CullerKind.GameObject && distanceBandMode ? band <= visibleBand
        : visible && band <= visibleBand;
}

public static class ListedObjects
{
    public static IReadOnlyList<object> Union(IEnumerable<object?>? listed, IEnumerable<object>? handedOver)
    {
        var all = new List<object>();
        foreach (var item in (listed ?? Enumerable.Empty<object>()).Concat(handedOver ?? Enumerable.Empty<object>()))
            if (item != null && !all.Any(other => ReferenceEquals(other, item)))
                all.Add(item);
        return all;
    }
}

sealed class ByIdentity : IEqualityComparer<object>
{
    internal static readonly ByIdentity Instance = new ByIdentity();

    public new bool Equals(object a, object b) => ReferenceEquals(a, b);

    public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
}

internal sealed class PlanCuller
{
    PlanCuller(GroupCuller source, object handle, object culler, double radius)
    {
        Id = source.Id;
        Handle = handle;
        Culler = culler;
        Kind = source.Kind;
        Expected = source.Expected;
        Radius = radius;
        Listed = source.Listed;
    }

    internal static PlanCuller? Of(GroupCuller source) =>
        source.Handle is { } handle
        && source.Culler is { } culler
        && (source.Serialized ?? source.Radius) is double radius
            ? new PlanCuller(source, handle, culler, radius)
            : null;

    internal string Id { get; }
    internal object Handle { get; }
    internal object Culler { get; }
    internal CullerKind Kind { get; }
    internal IReadOnlyList<double> Expected { get; }
    internal double Radius { get; }
    internal IReadOnlyList<object> Listed { get; }
}

public sealed class PlannedRegion
{
    internal PlannedRegion(string id, PlanCuller culler, CullerKind kind, object owner, double[] centre, double radius)
    {
        Id = id;
        CullerId = culler.Id;
        Culler = culler.Culler;
        Kind = kind;
        Owner = owner;
        Centre = centre;
        Radius = radius;
    }

    public string Id { get; }
    public string CullerId { get; }
    public object Culler { get; }
    public CullerKind Kind { get; }
    public object Owner { get; }
    public IReadOnlyList<double> Centre { get; }
    public double Radius { get; }
}

public sealed class PlannedNode
{
    internal PlannedNode(
        object handle,
        bool desired,
        bool always,
        IEnumerable<string> need,
        string? gate,
        IEnumerable<string> below
    )
    {
        Handle = handle;
        Desired = desired;
        Always = always;
        Need = need.ToArray();
        Gate = gate;
        Below = below.ToArray();
    }

    public IReadOnlyList<string> Below { get; }
    public object Handle { get; }
    public bool Desired { get; }
    public bool Always { get; }
    public IReadOnlyList<string> Need { get; }
    public string? Gate { get; }
}

public sealed class PlannedHook
{
    internal PlannedHook(PlanCuller culler, bool replace)
    {
        CullerId = culler.Id;
        Culler = culler.Culler;
        Node = culler.Handle;
        Replace = replace;
    }

    public string CullerId { get; }
    public object Culler { get; }
    public object Node { get; }
    public bool Replace { get; }
}

public sealed class PlannedHandOver
{
    internal PlannedHandOver(PlanCuller culler, List<KeyValuePair<object, string?>> follows)
    {
        CullerId = culler.Id;
        Culler = culler.Culler;
        Kind = culler.Kind;
        Follows = follows;
    }

    public string CullerId { get; }
    public object Culler { get; }
    public CullerKind Kind { get; }
    public IReadOnlyList<KeyValuePair<object, string?>> Follows { get; }
}

public sealed class CullingPlan
{
    public const double Tolerance = 0.01;
    readonly List<PlannedRegion> regions = new List<PlannedRegion>();
    readonly List<PlannedNode> nodes = new List<PlannedNode>();
    readonly List<PlannedHook> hooks = new List<PlannedHook>();
    readonly List<PlannedHandOver> handOvers = new List<PlannedHandOver>();
    public IReadOnlyList<PlannedRegion> Regions => regions;
    public IReadOnlyList<PlannedNode> Nodes => nodes;
    public IReadOnlyList<PlannedHook> Hooks => hooks;
    public IReadOnlyList<PlannedHandOver> HandOvers => handOvers;
    public bool IsEmpty => regions.Count == 0 && nodes.Count == 0 && hooks.Count == 0 && handOvers.Count == 0;
    public static CullingPlan Empty => new CullingPlan();

    sealed class Sphere
    {
        internal Sphere(
            string id,
            IReadOnlyList<double> centre,
            double radius,
            object node,
            PlanCuller culler,
            bool game = false
        )
        {
            Id = id;
            Centre = centre;
            Radius = radius;
            Node = node;
            Culler = culler;
            Game = game;
        }

        internal string Id { get; }
        internal IReadOnlyList<double> Centre { get; }
        internal double Radius { get; }
        internal object Node { get; }
        internal PlanCuller Culler { get; }
        internal bool Game { get; }
    }

    static bool Encloses(Sphere sphere, IReadOnlyList<IReadOnlyList<double>> corners)
    {
        foreach (var corner in corners)
        {
            double sum = 0;
            for (var i = 0; i < 3; i++)
                sum += (corner[i] - sphere.Centre[i]) * (corner[i] - sphere.Centre[i]);
            if (Math.Sqrt(sum) > sphere.Radius + Tolerance)
                return false;
        }
        return true;
    }

    public static CullingPlan Compute(
        object group,
        GroupObservation observed,
        IEnumerable<object> moved,
        Func<object, IReadOnlyList<object>, IReadOnlyList<IReadOnlyList<double>>> presence,
        Func<object, IReadOnlyList<double>?>? anchor = null
    )
    {
        if (observed == null)
            throw new ArgumentNullException(nameof(observed));
        var plan = new CullingPlan();
        if (observed.Root.Active == false && !observed.SelectiveActivity)
            return plan;
        var parts = new Dictionary<object, GroupPart>(ByIdentity.Instance);
        foreach (var part in observed.Parts)
            if (part.Handle != null)
                parts[part.Handle] = part;
        object? Up(object node) =>
            ReferenceEquals(node, group) ? null
            : parts[node].Parent is { } parent && parts.ContainsKey(parent) ? parent
            : group;
        bool Self(object node) => ReferenceEquals(node, group) || parts[node].ActiveSelf;
        bool On(object? node)
        {
            for (; node != null; node = Up(node))
                if (!Self(node))
                    return false;
            return true;
        }
        int Depth(object node)
        {
            var depth = 0;
            for (object? at = node; at != null && !ReferenceEquals(at, group); at = Up(at))
                depth++;
            return depth;
        }
        bool AtOrBelow(object? node, object above)
        {
            for (; node != null; node = Up(node))
                if (ReferenceEquals(node, above))
                    return true;
            return false;
        }
        var edited = (moved ?? Enumerable.Empty<object>())
            .Where(part => part != null && parts.ContainsKey(part))
            .Distinct(ByIdentity.Instance)
            .OrderBy(Depth)
            .ToList();
        if (edited.Count == 0)
            return plan;
        var held = edited.Where(On).ToList();
        var cache = new Dictionary<object, IReadOnlyList<IReadOnlyList<double>>>(ByIdentity.Instance);
        IReadOnlyList<IReadOnlyList<double>> Own(object node)
        {
            if (!cache.TryGetValue(node, out var corners))
                cache[node] = corners = presence?.Invoke(
                    node,
                    edited.Where(part => !ReferenceEquals(part, node) && AtOrBelow(part, node)).ToArray()
                )
                    ?? Array.Empty<IReadOnlyList<double>>();
            return corners;
        }
        IReadOnlyList<IReadOnlyList<double>> Corners(object node)
        {
            var corners = Own(node);
            if (corners.Count != 0 || anchor == null)
                return corners;
            var at = anchor(node);
            return at == null ? corners : new[] { at };
        }
        var cullers = observed
            .Cullers.Select(PlanCuller.Of)
            .OfType<PlanCuller>()
            .Where(c => ReferenceEquals(c.Handle, group) || parts.ContainsKey(c.Handle))
            .ToList();
        Sphere Game(PlanCuller culler) =>
            new Sphere(
                culler.Id,
                culler.Expected,
                culler.Radius,
                culler.Handle,
                culler,
                culler.Kind == CullerKind.Simple
            );
        Sphere Region(PlanCuller culler, CullerKind kind, object owner)
        {
            var corners = Corners(owner);
            var centre = new double[3];
            for (var i = 0; i < 3; i++)
                centre[i] = (corners.Min(c => c[i]) + corners.Max(c => c[i])) / 2;
            var radius = corners.Max(c =>
                Math.Sqrt(
                    (c[0] - centre[0]) * (c[0] - centre[0])
                        + (c[1] - centre[1]) * (c[1] - centre[1])
                        + (c[2] - centre[2]) * (c[2] - centre[2])
                )
            );
            var region = new PlannedRegion(culler.Id + "→" + parts[owner].Id, culler, kind, owner, centre, radius);
            plan.regions.Add(region);
            return new Sphere(region.Id, centre, radius, owner, culler);
        }

        Sphere Fixed(PlanCuller culler, object owner)
        {
            var region = new PlannedRegion(
                culler.Id + "→" + parts[owner].Id,
                culler,
                CullerKind.GameObject,
                owner,
                culler.Expected.ToArray(),
                culler.Radius
            );
            plan.regions.Add(region);
            return new Sphere(region.Id, region.Centre, region.Radius, owner, culler);
        }
        var escaped = new HashSet<object>(ByIdentity.Instance);
        var handed = new Dictionary<PlanCuller, List<KeyValuePair<object, string?>>>();
        List<KeyValuePair<object, string?>> Follows(PlanCuller culler)
        {
            if (!handed.TryGetValue(culler, out var list))
                handed[culler] = list = new List<KeyValuePair<object, string?>>();
            return list;
        }

        var gates = new Dictionary<object, string>(ByIdentity.Instance);
        var gateSpheres = new Dictionary<object, Sphere>(ByIdentity.Instance);
        var listedBy = new Dictionary<object, PlanCuller>(ByIdentity.Instance);
        bool Moved(object node) => edited.Any(part => AtOrBelow(node, part));
        foreach (var culler in cullers.Where(c => c.Kind == CullerKind.GameObject))
        {
            foreach (var listed in culler.Listed)
            {
                if (listed == null || !parts.ContainsKey(listed) || listedBy.ContainsKey(listed))
                    continue;
                listedBy[listed] = culler;
                if (!On(listed))
                    continue;
                if (!Moved(listed) && (ReferenceEquals(culler.Handle, group) || !Moved(culler.Handle)))
                    continue;
                var corners = Corners(listed);
                if (corners.Count == 0 || Encloses(Game(culler), corners))
                    continue;
                var region = Region(culler, CullerKind.GameObject, listed);
                gates[listed] = region.Id;
                gateSpheres[listed] = region;
                escaped.Add(listed);
                Follows(culler).Add(new KeyValuePair<object, string?>(listed, region.Id));
            }
        }
        Sphere StandIn(object listed)
        {
            var culler = listedBy[listed];
            return new Sphere(culler.Id + "→" + parts[listed].Id, culler.Expected, culler.Radius, listed, culler);
        }

        var simpleAt = new Dictionary<object, PlanCuller>(ByIdentity.Instance);
        foreach (var culler in cullers.Where(c => c.Kind == CullerKind.Simple))
            if (!simpleAt.ContainsKey(culler.Handle))
                simpleAt[culler.Handle] = culler;
        var ownSimple = new Dictionary<object, Sphere>(ByIdentity.Instance);
        var driver = new Dictionary<object, string>(ByIdentity.Instance);
        var extra = new Dictionary<object, List<string>>(ByIdentity.Instance);
        foreach (var part in held)
        {
            var corners = Corners(part);
            if (corners.Count == 0)
                continue;
            var chain = new List<Sphere>();
            for (var above = Up(part); above != null; above = Up(above))
            {
                if (ownSimple.TryGetValue(above, out var region))
                    chain.Add(region);
                if (gateSpheres.TryGetValue(above, out var gate))
                    chain.Add(gate);
                else if (listedBy.ContainsKey(above))
                    chain.Add(StandIn(above));
                if (simpleAt.TryGetValue(above, out var culler))
                    chain.Add(Game(culler));
            }
            if (chain.Count == 0)
                continue;
            var follows = chain.FindIndex(sphere => Encloses(sphere, corners));
            int first = -1,
                outer = -1;
            for (
                var later = follows + 1;
                follows >= 0 && !ownSimple.ContainsKey(chain[follows].Node) && later < chain.Count;
                later++
            )
                if (chain[later].Game && !Encloses(chain[later], corners))
                {
                    if (first < 0)
                        first = later;
                    outer = later;
                }
            if (follows == 0 && first < 0)
                continue;
            escaped.Add(part);
            string id;
            if (simpleAt.TryGetValue(part, out var own))
                id = own.Id;
            else if (follows < 0 || first >= 0)
            {
                var left = chain[follows < 0 ? 0 : first].Culler;
                var region = Region(
                    left,
                    left.Kind == CullerKind.GameObject ? CullerKind.GameObject : CullerKind.Simple,
                    part
                );
                ownSimple[part] = region;
                id = region.Id;
            }
            else
                id = chain[follows].Id;
            driver[part] = id;
            var home = follows < 0 || first >= 0 ? null : chain[follows].Node;
            var last = first >= 0 ? chain[outer].Node : null;
            for (var above = Up(part); above != null && !ReferenceEquals(above, home); above = Up(above))
            {
                if (!extra.TryGetValue(above, out var list))
                    extra[above] = list = new List<string>();
                if (!list.Contains(id))
                    list.Add(id);
                if (ReferenceEquals(above, last))
                    break;
            }
        }

        var owned = new HashSet<string>(plan.regions.Select(r => r.Id), StringComparer.Ordinal);
        var containers = new HashSet<object>(ByIdentity.Instance);
        foreach (
            var listed in listedBy
                .Keys.Where(l => !gates.ContainsKey(l) && (extra.ContainsKey(l) || driver.ContainsKey(l)))
                .ToList()
        )
        {
            if (!driver.ContainsKey(listed) && Own(listed).Count == 0 && extra[listed].All(owned.Contains))
            {
                gates[listed] = extra[listed][0];
                Follows(listedBy[listed]).Add(new KeyValuePair<object, string?>(listed, gates[listed]));
                continue;
            }
            var standIn = Fixed(listedBy[listed], listed);
            Follows(listedBy[listed]).Add(new KeyValuePair<object, string?>(listed, standIn.Id));
            if (driver.ContainsKey(listed))
                gates[listed] = standIn.Id;
            else
                containers.Add(listed);
        }

        foreach (var culler in cullers.Where(c => c.Kind == CullerKind.Renderer))
        {
            var regions = new Dictionary<object, Sphere>(ByIdentity.Instance);
            foreach (var part in held.Where(p => !ReferenceEquals(p, culler.Handle) && AtOrBelow(p, culler.Handle)))
            {
                var corners = Corners(part);
                if (corners.Count == 0)
                    continue;
                var chain = new List<Sphere>();
                for (var above = Up(part); above != null && !ReferenceEquals(above, culler.Handle); above = Up(above))
                    if (regions.TryGetValue(above, out var region))
                        chain.Add(region);
                chain.Add(Game(culler));
                var follows = chain.FindIndex(sphere => Encloses(sphere, corners));
                if (follows < 0)
                {
                    regions[part] = Region(culler, CullerKind.Renderer, part);
                    escaped.Add(part);
                    Follows(culler).Add(new KeyValuePair<object, string?>(part, regions[part].Id));
                }
                else
                    Follows(culler)
                        .Add(
                            new KeyValuePair<object, string?>(
                                part,
                                follows == chain.Count - 1 ? null : chain[follows].Id
                            )
                        );
            }
        }

        foreach (var pair in handed.Where(p => p.Value.Any(f => f.Value != null)))
            plan.handOvers.Add(new PlannedHandOver(pair.Key, pair.Value));

        string? Key(object node) =>
            driver.TryGetValue(node, out var id) ? id
            : simpleAt.TryGetValue(node, out var culler) ? culler.Id
            : listedBy.ContainsKey(node) && !gates.ContainsKey(node) ? StandIn(node).Id
            : null;
        List<string>? Need(object node)
        {
            string? follows = null;
            for (var at = node; at != null && follows == null; at = Up(at))
                follows = Key(at);
            return follows == null ? null : new List<string> { follows };
        }
        List<string> Below(object node)
        {
            var need = Need(node);
            return extra.TryGetValue(node, out var more)
                ? more.Where(id => need == null || !need.Contains(id)).ToList()
                : new List<string>();
        }
        bool SameNeed(List<string>? a, List<string>? b) =>
            a == null || b == null ? a == b : a.Count == b.Count && a.All(b.Contains);
        var spine = new HashSet<object>(extra.Keys, ByIdentity.Instance);
        var written = new HashSet<object>(ByIdentity.Instance);
        foreach (var node in new[] { group }.Concat(observed.Parts.Select(p => p.Handle).OfType<object>()))
        {
            var above = Up(node);
            if (
                !spine.Contains(node)
                && !driver.ContainsKey(node)
                && !gates.ContainsKey(node)
                && (above == null || !spine.Contains(above))
            )
                continue;
            var need = Need(node);
            var below = Below(node);
            gates.TryGetValue(node, out var gate);
            if (gate == null && listedBy.ContainsKey(node) && !containers.Contains(node))
                continue;
            if (
                gate == null
                && (
                    need == null
                    || (
                        SameNeed(need, above == null ? null : Need(above))
                        && SameNeed(below, above == null ? new List<string>() : Below(above))
                    )
                )
            )
                continue;
            if (gate == null && below.Count == 0 && simpleAt.TryGetValue(node, out var own) && own.Id == need?[0])
                continue;
            plan.nodes.Add(new PlannedNode(node, Self(node), need == null, need ?? new List<string>(), gate, below));
            written.Add(node);
        }
        foreach (
            var culler in simpleAt.Values.Where(c =>
                plan.nodes.Any(n => n.Need.Contains(c.Id) || n.Below.Contains(c.Id))
            )
        )
            plan.hooks.Add(new PlannedHook(culler, written.Contains(culler.Handle)));
        return plan;
    }
}

public sealed class ObservedRegion
{
    public ObservedRegion(
        string id,
        object culler,
        object owner,
        IEnumerable<double>? centre,
        double radius,
        bool pending,
        bool shows
    )
    {
        Id = id;
        Culler = culler;
        Owner = owner;
        Centre = centre?.ToArray();
        Radius = radius;
        Pending = pending;
        Shows = shows;
    }

    public string Id { get; }
    public object Culler { get; }
    public object Owner { get; }
    public IReadOnlyList<double>? Centre { get; }
    public double Radius { get; }
    public bool Pending { get; }
    public bool Shows { get; }
}

public interface ICullingHost
{
    bool Available { get; }
    bool Alive(object target);
    bool Started(object culler);
    bool Visible(object simpleCuller);
    object Hook(object simpleCuller, bool replace, Func<bool> changed);
    bool Unhook(object simpleCuller, object hook);
    object? Register(
        object culler,
        CullerKind kind,
        object owner,
        IReadOnlyList<double> centre,
        double radius,
        Action<bool> changed
    );
    bool Live(object registration);
    void Move(object registration, IReadOnlyList<double> centre, double radius);
    void Release(object registration);
    IReadOnlyList<double>? Sphere(object registration);
    void SetActive(object node, bool active);
    IReadOnlyList<object> Renderers(object rendererCuller);
    void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers);
    bool Shows(object culler);
    void SetEnabled(object renderer, bool enabled);
    bool Under(object renderer, object node);
    int Unlist(object gameObjectCuller, object node);
    void Relist(object gameObjectCuller, object node, int index);
}

public sealed class PartCullingController
{
    readonly ICullingHost host;

    sealed class RegionState
    {
        internal RegionState(PlannedRegion plan)
        {
            Plan = plan;
        }

        internal PlannedRegion Plan;
        internal object? Registration;
        internal bool Shows = true,
            Released;
        internal List<object> Renderers = new List<object>();
    }

    sealed class NodeState
    {
        internal NodeState(PlannedNode plan)
        {
            Plan = plan;
        }

        internal PlannedNode Plan;
        internal bool Desired;
    }

    sealed class HookState
    {
        internal HookState(PlannedHook plan)
        {
            Plan = plan;
        }

        internal PlannedHook Plan;
        internal object? Token;
        internal bool Removed;
    }

    sealed class RendererState
    {
        internal RendererState(object culler, List<object> original)
        {
            Culler = culler;
            Original = original;
        }

        internal readonly object Culler;
        internal readonly List<object> Original;
        internal Dictionary<object, string> Holder = new Dictionary<object, string>(ByIdentity.Instance);
    }

    sealed class ListedState
    {
        internal ListedState(object culler, object node, int index, string region)
        {
            Culler = culler;
            Node = node;
            Index = index;
            Region = region;
        }

        internal readonly object Culler,
            Node;
        internal readonly int Index;
        internal string Region;
    }

    sealed class GroupState
    {
        internal GroupState(object group)
        {
            Group = group;
        }

        internal readonly object Group;
        internal CullingPlan Plan = CullingPlan.Empty;
        internal bool Dirty,
            AwaitRegister;
        internal readonly List<object> Awaiting = new List<object>();
        internal readonly Dictionary<string, RegionState> Regions = new Dictionary<string, RegionState>(
            StringComparer.Ordinal
        );
        internal readonly Dictionary<object, NodeState> Nodes = new Dictionary<object, NodeState>(ByIdentity.Instance);
        internal readonly Dictionary<string, HookState> Hooks = new Dictionary<string, HookState>(
            StringComparer.Ordinal
        );
        internal readonly Dictionary<object, RendererState> Renderers = new Dictionary<object, RendererState>(
            ByIdentity.Instance
        );
        internal readonly List<ListedState> Listed = new List<ListedState>();
        internal bool Empty =>
            Regions.Count == 0 && Nodes.Count == 0 && Hooks.Count == 0 && Renderers.Count == 0 && Listed.Count == 0;
    }

    readonly Dictionary<object, GroupState> groups = new Dictionary<object, GroupState>(ByIdentity.Instance);
    readonly List<string> leftovers = new List<string>();
    readonly HashSet<string> faults = new HashSet<string>(StringComparer.Ordinal);

    public PartCullingController(ICullingHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public Action<string>? Fault { get; set; }
    int reportedLeftovers;

    public void Report()
    {
        for (; reportedLeftovers < leftovers.Count; reportedLeftovers++)
        {
            var leftover = leftovers[reportedLeftovers];
            PatcherLog.Debug(() => SceneObjectRules.LeftoverWrapper(leftover));
        }
    }

    public void Apply(object group, CullingPlan plan)
    {
        if (group == null)
            throw new ArgumentNullException(nameof(group));
        if (plan == null)
            throw new ArgumentNullException(nameof(plan));
        if (!host.Available)
            return;
        if (!groups.TryGetValue(group, out var state))
        {
            if (plan.IsEmpty)
                return;
            groups[group] = state = new GroupState(group);
        }
        state.Plan = plan;
        Reconcile(state);
        if (state.Empty)
            groups.Remove(group);
    }

    public void Tick()
    {
        if (!host.Available || groups.Count == 0)
            return;
        foreach (var state in groups.Values.ToList())
        {
            try
            {
                if (!host.Alive(state.Group))
                {
                    foreach (var region in state.Regions.Values)
                    {
                        region.Released = true;
                        if (region.Registration != null && host.Live(region.Registration))
                            host.Release(region.Registration);
                    }
                    foreach (var hook in state.Hooks.Values)
                        hook.Removed = true;
                    groups.Remove(state.Group);
                    continue;
                }
                if (
                    !state.Dirty
                    && !state.Awaiting.Any(culler => !host.Alive(culler) || host.Started(culler))
                    && !(state.AwaitRegister && Probe(state))
                )
                    continue;
                Reconcile(state);
                if (state.Empty)
                    groups.Remove(state.Group);
            }
            catch (Exception e)
            {
                state.Dirty = true;
                UpdateFailed(state.Group, e);
            }
        }
    }

    public Func<object, string?>? GroupName { get; set; }
    readonly LogOnce updateFailures = new LogOnce();

    void UpdateFailed(object group, Exception error)
    {
        string? name = null;
        try
        {
            name = GroupName?.Invoke(group);
        }
        catch { }
        updateFailures.Warning(
            (name ?? "") + "\n" + error.GetBaseException().Message,
            SceneObjectRules.CullingUpdateFailure(name),
            error
        );
    }

    public void ReleaseAll()
    {
        if (!host.Available)
        {
            Unload();
            return;
        }
        foreach (var state in groups.Values.ToList())
        {
            try
            {
                state.Plan = CullingPlan.Empty;
                if (host.Alive(state.Group))
                    Reconcile(state);
                else
                    foreach (var region in state.Regions.Values)
                        if (region.Registration != null && host.Live(region.Registration))
                            host.Release(region.Registration);
            }
            catch (Exception e)
            {
                Failed(state, e);
            }
            foreach (var region in state.Regions.Values)
                region.Released = true;
            foreach (var hook in state.Hooks.Values)
                hook.Removed = true;
        }
        groups.Clear();
        leftovers.Clear();
        reportedLeftovers = 0;
    }

    public void Unload()
    {
        foreach (var state in groups.Values)
        {
            foreach (var region in state.Regions.Values)
                region.Released = true;
            foreach (var hook in state.Hooks.Values)
                hook.Removed = true;
        }
        groups.Clear();
        leftovers.Clear();
        reportedLeftovers = 0;
    }

    NodeState? NodeOf(object? node)
    {
        if (node == null)
            return null;
        foreach (var state in groups.Values)
            if (state.Nodes.TryGetValue(node, out var found))
                return found;
        return null;
    }

    public bool? Desired(object node) => NodeOf(node)?.Desired;

    public bool SetDesired(object node, bool desired)
    {
        foreach (var state in groups.Values)
            if (state.Nodes.TryGetValue(node, out var found))
            {
                found.Desired = desired;
                Write(state, found);
                return true;
            }
        return false;
    }

    public IReadOnlyList<object> HandedOver(object culler) =>
        groups
            .Values.SelectMany(g => g.Listed)
            .Where(l => ReferenceEquals(l.Culler, culler))
            .Select(l => l.Node)
            .ToArray();

    public IReadOnlyList<Tuple<object, object, bool>> HandedOver() =>
        groups
            .Values.SelectMany(g =>
                g.Listed.Select(l =>
                    Tuple.Create(l.Node, l.Culler, !g.Regions.TryGetValue(l.Region, out var region) || region.Shows)
                )
            )
            .ToArray();

    public IReadOnlyList<ObservedRegion> Regions(object group)
    {
        if (group == null || !groups.TryGetValue(group, out var state))
            return Array.Empty<ObservedRegion>();
        return state
            .Regions.Values.Select(region =>
            {
                var sphere =
                    host.Available && region.Registration != null && host.Live(region.Registration)
                        ? host.Sphere(region.Registration)
                        : null;
                return new ObservedRegion(
                    region.Plan.Id,
                    region.Plan.Culler,
                    region.Plan.Owner,
                    sphere?.Take(3),
                    sphere == null ? region.Plan.Radius : sphere[3],
                    region.Registration == null,
                    region.Shows
                );
            })
            .ToArray();
    }

    bool Visible(GroupState state, string id)
    {
        if (state.Regions.TryGetValue(id, out var region))
            return region.Shows;
        var hook = state.Plan.Hooks.FirstOrDefault(h => h.CullerId == id);
        return hook == null || !host.Alive(hook.Culler) || !host.Started(hook.Culler) || host.Visible(hook.Culler);
    }

    void Write(GroupState state, NodeState node)
    {
        if (!host.Alive(node.Plan.Handle))
            return;
        host.SetActive(
            node.Plan.Handle,
            CullingActivity.Active(
                node.Desired,
                node.Plan.Always,
                node.Plan.Need.Select(id => Visible(state, id)),
                node.Plan.Gate == null || Visible(state, node.Plan.Gate),
                node.Plan.Below.Select(id => Visible(state, id))
            )
        );
    }

    void Failed(GroupState state, Exception error)
    {
        state.Dirty = true;
        var message =
            "Moved parts may appear or disappear at the wrong distance because the patcher couldn't respond to a visibility change: "
            + (PatcherLog.Reason(error, useBaseException: true) ?? "").TrimEnd('.')
            + ". "
            + PatcherLog.ReportToAuthor;
        if (faults.Add(message))
            Fault?.Invoke(message);
    }

    void Changed(GroupState state, RegionState region, bool shows)
    {
        try
        {
            if (
                region.Released
                || region.Registration == null
                || !ReferenceEquals(groups.TryGetValue(state.Group, out var current) ? current : null, state)
            )
                return;
            if (!host.Live(region.Registration) || !host.Alive(region.Plan.Owner) || !host.Alive(region.Plan.Culler))
                return;
            region.Shows = shows;
            foreach (var renderer in region.Renderers)
                if (host.Alive(renderer))
                    host.SetEnabled(renderer, shows);
            foreach (var node in state.Nodes.Values)
                if (
                    node.Plan.Gate == region.Plan.Id
                    || node.Plan.Need.Contains(region.Plan.Id)
                    || node.Plan.Below.Contains(region.Plan.Id)
                )
                    Write(state, node);
        }
        catch (Exception e)
        {
            Failed(state, e);
        }
    }

    bool Hooked(GroupState state, HookState hook)
    {
        try
        {
            if (
                hook.Removed
                || !ReferenceEquals(groups.TryGetValue(state.Group, out var current) ? current : null, state)
            )
                return false;
            if (!host.Alive(hook.Plan.Culler))
                return true;
            foreach (var node in state.Nodes.Values)
                if (node.Plan.Need.Contains(hook.Plan.CullerId) || node.Plan.Below.Contains(hook.Plan.CullerId))
                    Write(state, node);
        }
        catch (Exception e)
        {
            Failed(state, e);
        }
        return true;
    }

    bool Register(GroupState state, RegionState region)
    {
        var planned = region.Plan;
        region.Shows = true;
        region.Registration = host.Register(
            planned.Culler,
            planned.Kind,
            planned.Owner,
            planned.Centre,
            planned.Radius,
            shows => Changed(state, region, shows)
        );
        return region.Registration != null;
    }

    bool Probe(GroupState state)
    {
        foreach (var region in state.Regions.Values)
            if (
                region.Registration == null
                && host.Alive(region.Plan.Culler)
                && (region.Plan.Kind != CullerKind.Renderer || host.Started(region.Plan.Culler))
                && Register(state, region)
            )
                return true;
        return false;
    }

    void Reconcile(GroupState state)
    {
        state.Awaiting.Clear();
        state.AwaitRegister = false;
        state.Dirty = false;
        var plan = state.Plan;
        void Await(object culler)
        {
            if (!state.Awaiting.Any(other => ReferenceEquals(other, culler)))
                state.Awaiting.Add(culler);
        }
        foreach (var planned in plan.Regions)
        {
            if (!state.Regions.TryGetValue(planned.Id, out var region))
                state.Regions[planned.Id] = region = new RegionState(planned);
            region.Plan = planned;
            if (region.Registration != null && host.Live(region.Registration))
            {
                host.Move(region.Registration, planned.Centre, planned.Radius);
                if (host.Live(region.Registration))
                    continue;
            }
            region.Registration = null;
            region.Shows = true;
            if (!host.Alive(planned.Culler))
                continue;
            if (planned.Kind == CullerKind.Renderer && !host.Started(planned.Culler))
            {
                Await(planned.Culler);
                continue;
            }
            if (!Register(state, region))
                state.AwaitRegister = true;
        }
        bool Registered(string? id) =>
            id != null
            && state.Regions.TryGetValue(id, out var region)
            && region.Registration != null
            && plan.Regions.Any(r => r.Id == id);

        foreach (var handOver in plan.HandOvers.Where(h => h.Kind == CullerKind.Renderer))
        {
            if (!host.Alive(handOver.Culler))
                continue;
            if (!host.Started(handOver.Culler))
            {
                Await(handOver.Culler);
                continue;
            }
            if (!state.Renderers.TryGetValue(handOver.Culler, out var renderers))
                state.Renderers[handOver.Culler] = renderers = new RendererState(
                    handOver.Culler,
                    host.Renderers(handOver.Culler).ToList()
                );
            Assign(state, renderers, handOver.Follows, Registered);
        }
        foreach (
            var renderers in state
                .Renderers.Values.Where(r => !plan.HandOvers.Any(h => ReferenceEquals(h.Culler, r.Culler)))
                .ToList()
        )
        {
            if (host.Alive(renderers.Culler))
                Assign(state, renderers, Array.Empty<KeyValuePair<object, string?>>(), Registered);
            state.Renderers.Remove(renderers.Culler);
        }

        var returned = new HashSet<object>(ByIdentity.Instance);
        foreach (
            var listed in state
                .Listed.Where(l =>
                    !plan.HandOvers.Any(h =>
                        ReferenceEquals(h.Culler, l.Culler)
                        && h.Follows.Any(f => ReferenceEquals(f.Key, l.Node) && f.Value != null)
                    )
                )
                .ToList()
        )
        {
            if (host.Alive(listed.Node) && host.Alive(listed.Culler))
            {
                var desired = !state.Nodes.TryGetValue(listed.Node, out var node) || node.Desired;
                host.SetActive(listed.Node, desired && host.Shows(listed.Culler));
                host.Relist(listed.Culler, listed.Node, listed.Index);
            }
            returned.Add(listed.Node);
            state.Listed.Remove(listed);
        }
        foreach (var handOver in plan.HandOvers.Where(h => h.Kind == CullerKind.GameObject && host.Alive(h.Culler)))
        foreach (var follow in handOver.Follows)
        {
            if (!(follow.Value is { } target) || !Registered(target))
                continue;
            var held = state.Listed.FirstOrDefault(l => ReferenceEquals(l.Node, follow.Key));
            if (held != null)
            {
                held.Region = target;
                continue;
            }
            var index = host.Unlist(handOver.Culler, follow.Key);
            if (index >= 0)
                state.Listed.Add(new ListedState(handOver.Culler, follow.Key, index, target));
        }

        var freed = new Dictionary<object, object>(ByIdentity.Instance);
        foreach (var hook in state.Hooks.Values.ToList())
        {
            var wanted = plan.Hooks.FirstOrDefault(h => h.CullerId == hook.Plan.CullerId);
            if (
                wanted != null
                && wanted.Replace == hook.Plan.Replace
                && ReferenceEquals(wanted.Culler, hook.Plan.Culler)
            )
            {
                hook.Plan = wanted;
                continue;
            }
            hook.Removed = true;
            state.Hooks.Remove(hook.Plan.CullerId);
            if (!host.Alive(hook.Plan.Culler))
                continue;
            if (
                hook.Token != null
                && !host.Unhook(hook.Plan.Culler, hook.Token)
                && !leftovers.Contains(hook.Plan.CullerId)
            )
                leftovers.Add(hook.Plan.CullerId);
            if (hook.Plan.Replace)
                freed[hook.Plan.Node] = hook.Plan.Culler;
        }
        foreach (var wanted in plan.Hooks)
        {
            if (state.Hooks.ContainsKey(wanted.CullerId) || !host.Alive(wanted.Culler))
                continue;
            if (!host.Started(wanted.Culler))
            {
                Await(wanted.Culler);
                continue;
            }
            var hook = new HookState(wanted);
            hook.Token = host.Hook(wanted.Culler, wanted.Replace, () => Hooked(state, hook));
            state.Hooks[wanted.CullerId] = hook;
        }

        foreach (
            var node in state
                .Nodes.Values.Where(n => !plan.Nodes.Any(p => ReferenceEquals(p.Handle, n.Plan.Handle)))
                .ToList()
        )
        {
            state.Nodes.Remove(node.Plan.Handle);
            if (returned.Contains(node.Plan.Handle) || !host.Alive(node.Plan.Handle))
                continue;
            var visible =
                !freed.TryGetValue(node.Plan.Handle, out var culler) || !host.Started(culler) || host.Visible(culler);
            host.SetActive(node.Plan.Handle, node.Desired && visible);
        }
        foreach (var planned in plan.Nodes)
        {
            if (!state.Nodes.TryGetValue(planned.Handle, out var node))
                state.Nodes[planned.Handle] = node = new NodeState(planned);
            node.Plan = planned;
            node.Desired = planned.Desired;
            Write(state, node);
        }

        foreach (var region in state.Regions.Values.Where(r => !plan.Regions.Any(p => p.Id == r.Plan.Id)).ToList())
        {
            region.Released = true;
            state.Regions.Remove(region.Plan.Id);
            if (region.Registration != null && host.Live(region.Registration))
                host.Release(region.Registration);
        }
    }

    void Assign(
        GroupState state,
        RendererState renderers,
        IReadOnlyList<KeyValuePair<object, string?>> follows,
        Func<string?, bool> registered
    )
    {
        var kept = new List<object>();
        var changed = false;
        foreach (var region in state.Regions.Values.Where(r => ReferenceEquals(r.Plan.Culler, renderers.Culler)))
            region.Renderers.Clear();
        foreach (var renderer in renderers.Original)
        {
            if (!host.Alive(renderer))
                continue;
            string? holder = null;
            foreach (var follow in follows)
                if (host.Under(renderer, follow.Key))
                    holder = follow.Value;
            if (!registered(holder))
                holder = null;
            renderers.Holder.TryGetValue(renderer, out var before);
            if (holder == null)
                kept.Add(renderer);
            else
                state.Regions[holder].Renderers.Add(renderer);
            if (before == holder)
                continue;
            changed = true;
            host.SetEnabled(renderer, holder == null ? host.Shows(renderers.Culler) : state.Regions[holder].Shows);
            if (holder == null)
                renderers.Holder.Remove(renderer);
            else
                renderers.Holder[renderer] = holder;
        }
        if (changed)
            host.SetRenderers(renderers.Culler, kept);
    }
}

public static class CullerTypes
{
    public const string SimpleCuller = "Helpers.SimpleCuller",
        RendererCuller = "Helpers.Culling.RendererCuller",
        GameObjectCuller = "Helpers.Culling.GameObjectCuller",
        CullingManager = "Helpers.Culling.CullingManager";
}
