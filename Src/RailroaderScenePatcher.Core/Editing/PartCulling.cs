// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Editing {
    public enum CullerKind { Simple, Renderer, GameObject }

    public static class CullingActivity {
        // always: no simple culler sits at or above the object; below: visible own spheres of moved parts underneath.
        public static bool Active(bool desired, bool always, IEnumerable<bool> need, bool gate = true, IEnumerable<bool> below = null) =>
            desired && ((gate && (always || AnyVisible(need))) || AnyVisible(below));
        public static bool Desired(bool activeSelf, bool? controlled) => controlled ?? activeSelf;
        // Distinguishes culler-hidden from serialized-disabled so ownDesired or active simple/listing cullers count as enabled.
        public static bool OffThroughCuller(
            bool? ownDesired, bool simpleSwitches, bool simpleShows, IEnumerable<KeyValuePair<bool, bool>> listing) =>
            ownDesired ?? ((simpleSwitches && !simpleShows) || (listing != null && listing.Any(culler => culler.Key && !culler.Value)));
        // Simple cullers ignore distance bands; GameObject cullers in distance-band mode ignore visibility.
        public static bool Shows(CullerKind kind, bool distanceBandMode, bool visible, int band, int visibleBand) {
            if (kind == CullerKind.Simple) return visible;
            if (kind == CullerKind.GameObject && distanceBandMode) return band <= visibleBand;
            return visible && band <= visibleBand;
        }
        static bool AnyVisible(IEnumerable<bool> values) => values != null && values.Any(visible => visible);
    }

    public static class ListedObjects {
        public static IReadOnlyList<object> Union(IEnumerable<object> listed, IEnumerable<object> handedOver) {
            var all = new List<object>();
            foreach (var item in (listed ?? Enumerable.Empty<object>()).Concat(handedOver ?? Enumerable.Empty<object>()))
                if (item != null && !all.Any(other => ReferenceEquals(other, item))) all.Add(item);
            return all;
        }
    }

    sealed class ByIdentity : IEqualityComparer<object> {
        internal static readonly ByIdentity Instance = new ByIdentity();
        public new bool Equals(object a, object b) => ReferenceEquals(a, b);
        public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }

    public sealed class PlannedRegion {
        internal PlannedRegion(string id, GroupCuller culler, CullerKind kind, object owner, double[] centre, double radius) {
            Id = id; CullerId = culler.Id; Culler = culler.Culler; Kind = kind; Owner = owner; Centre = centre; Radius = radius;
        }
        public string Id { get; }
        public string CullerId { get; }
        public object Culler { get; }
        public CullerKind Kind { get; }
        public object Owner { get; }
        public IReadOnlyList<double> Centre { get; }
        public double Radius { get; }
    }

    public sealed class PlannedNode {
        internal PlannedNode(object handle, bool desired, bool always, IEnumerable<string> need, string gate, IEnumerable<string> below) {
            Handle = handle; Desired = desired; Always = always;
            Need = need.ToArray(); Gate = gate; Below = below.ToArray();
        }
        public IReadOnlyList<string> Below { get; }
        public object Handle { get; }
        public bool Desired { get; }
        public bool Always { get; }
        public IReadOnlyList<string> Need { get; }
        public string Gate { get; }
    }

    public sealed class PlannedHook {
        internal PlannedHook(GroupCuller culler, bool replace) {
            CullerId = culler.Id; Culler = culler.Culler; Node = culler.Handle; Replace = replace;
        }
        public string CullerId { get; }
        public object Culler { get; }
        public object Node { get; }
        public bool Replace { get; }
    }

    public sealed class PlannedHandOver {
        internal PlannedHandOver(GroupCuller culler, List<KeyValuePair<object, string>> follows) {
            CullerId = culler.Id; Culler = culler.Culler; Kind = culler.Kind; Follows = follows;
        }
        public string CullerId { get; }
        public object Culler { get; }
        public CullerKind Kind { get; }
        public IReadOnlyList<KeyValuePair<object, string>> Follows { get; }
    }

    public sealed class ObservedRegion {
        public ObservedRegion(string id, object culler, object owner, IEnumerable<double> centre, double radius, bool pending, bool shows) {
            Id = id; Culler = culler; Owner = owner; Centre = centre?.ToArray(); Radius = radius; Pending = pending; Shows = shows;
        }
        public string Id { get; }
        public object Culler { get; }
        public object Owner { get; }
        public IReadOnlyList<double> Centre { get; }
        public double Radius { get; }
        public bool Pending { get; }
        public bool Shows { get; }
    }

    public sealed class CullingPlan {
        // Max distance outside sphere radius still considered enclosed.
        public const double Tolerance = 0.01;
        readonly List<PlannedRegion> regions = new List<PlannedRegion>();
        readonly List<PlannedNode> nodes = new List<PlannedNode>();
        readonly List<PlannedHook> hooks = new List<PlannedHook>();
        readonly List<PlannedHandOver> handOvers = new List<PlannedHandOver>();
        public bool Suspended { get; private set; }
        public IReadOnlyList<PlannedRegion> Regions => regions;
        public IReadOnlyList<PlannedNode> Nodes => nodes;
        public IReadOnlyList<PlannedHook> Hooks => hooks;
        public IReadOnlyList<PlannedHandOver> HandOvers => handOvers;
        public bool IsEmpty => regions.Count == 0 && nodes.Count == 0 && hooks.Count == 0 && handOvers.Count == 0;
        public static CullingPlan Empty => new CullingPlan();

        sealed class Sphere {
            internal string Id; internal IReadOnlyList<double> Centre; internal double Radius;
            internal object Node; internal GroupCuller Culler; internal bool Game;
        }
        // Distance from a corner to a sphere centre.
        static double Gap(IReadOnlyList<double> corner, IReadOnlyList<double> centre) {
            double sum = 0;
            for (var i = 0; i < 3; i++) sum += (corner[i] - centre[i]) * (corner[i] - centre[i]);
            return Math.Sqrt(sum);
        }
        static bool Encloses(Sphere sphere, IReadOnlyList<IReadOnlyList<double>> corners) {
            foreach (var corner in corners)
                if (Gap(corner, sphere.Centre) > sphere.Radius + Tolerance) return false;
            return true;
        }

        // presence returns a node's world-bounds corners without the moved parts below it, which get their own spheres;
        // anchor is the fallback for zero-bounds objects.
        public static CullingPlan Compute(
            object group,
            GroupObservation observed,
            IEnumerable<object> moved,
            Func<object, IReadOnlyList<object>, IReadOnlyList<IReadOnlyList<double>>> presence,
            Func<object, IReadOnlyList<double>> anchor = null) {
            if (observed == null) throw new ArgumentNullException(nameof(observed));
            var plan = new CullingPlan();
            if (observed.Root.Active == false && !observed.SelectiveActivity) { plan.Suspended = true; return plan; }
            var parts = new Dictionary<object, GroupPart>(ByIdentity.Instance);
            foreach (var part in observed.Parts) if (part.Handle != null) parts[part.Handle] = part;
            object Up(object node) {
                if (ReferenceEquals(node, group)) return null;
                var parent = parts[node].Parent;
                return parent != null && parts.ContainsKey(parent) ? parent : group;
            }
            bool Self(object node) => ReferenceEquals(node, group) || parts[node].ActiveSelf;
            bool On(object node) { for (; node != null; node = Up(node)) if (!Self(node)) return false; return true; }
            int Depth(object node) { var depth = 0; for (; !ReferenceEquals(node, group); node = Up(node)) depth++; return depth; }
            bool AtOrBelow(object node, object above) {
                for (; node != null; node = Up(node)) if (ReferenceEquals(node, above)) return true;
                return false;
            }
            var edited = (moved ?? Enumerable.Empty<object>())
                .Where(part => part != null && parts.ContainsKey(part))
                .Distinct(ByIdentity.Instance)
                .OrderBy(Depth)
                .ToList();
            if (edited.Count == 0) return plan;
            // Disabled parts never show, so skip creating spheres for them.
            var held = edited.Where(On).ToList();
            var cache = new Dictionary<object, IReadOnlyList<IReadOnlyList<double>>>(ByIdentity.Instance);
            IReadOnlyList<IReadOnlyList<double>> Own(object node) {
                if (!cache.TryGetValue(node, out var corners)) {
                    var movedBelow = edited.Where(part => !ReferenceEquals(part, node) && AtOrBelow(part, node)).ToArray();
                    cache[node] = corners = presence?.Invoke(node, movedBelow) ?? new IReadOnlyList<double>[0];
                }
                return corners;
            }
            IReadOnlyList<IReadOnlyList<double>> Corners(object node) {
                var corners = Own(node);
                if (corners.Count != 0 || anchor == null) return corners;
                var at = anchor(node);
                return at == null ? corners : new[] { at };
            }
            var cullers = observed.Cullers
                .Where(c => c.Handle != null && c.Culler != null && (c.Serialized ?? c.Radius) != null)
                .Where(c => ReferenceEquals(c.Handle, group) || parts.ContainsKey(c.Handle))
                .ToList();
            string IdOf(GroupCuller culler, object owner) => culler.Id + "→" + parts[owner].Id;
            Sphere Game(GroupCuller culler) => new Sphere {
                Id = culler.Id, Centre = culler.Expected, Radius = (culler.Serialized ?? culler.Radius).Value,
                Node = culler.Handle, Culler = culler, Game = culler.Kind == CullerKind.Simple,
            };
            Sphere Region(GroupCuller culler, CullerKind kind, object owner) {
                var corners = Corners(owner);
                var centre = new double[3];
                for (var i = 0; i < 3; i++) centre[i] = (corners.Min(c => c[i]) + corners.Max(c => c[i])) / 2;
                var radius = corners.Max(c => Gap(c, centre));
                var region = new PlannedRegion(IdOf(culler, owner), culler, kind, owner, centre, radius);
                plan.regions.Add(region);
                return new Sphere { Id = region.Id, Centre = centre, Radius = radius, Node = owner, Culler = culler };
            }
            Sphere Fixed(GroupCuller culler, object owner) {
                var id = IdOf(culler, owner);
                var radius = (culler.Serialized ?? culler.Radius).Value;
                var region = new PlannedRegion(id, culler, CullerKind.GameObject, owner, culler.Expected.ToArray(), radius);
                plan.regions.Add(region);
                return new Sphere { Id = region.Id, Centre = region.Centre, Radius = region.Radius, Node = owner, Culler = culler };
            }
            var escaped = new HashSet<object>(ByIdentity.Instance);
            var handed = new Dictionary<GroupCuller, List<KeyValuePair<object, string>>>();
            List<KeyValuePair<object, string>> Follows(GroupCuller culler) {
                if (!handed.TryGetValue(culler, out var list)) handed[culler] = list = new List<KeyValuePair<object, string>>();
                return list;
            }

            var gates = new Dictionary<object, string>(ByIdentity.Instance);
            var gateSpheres = new Dictionary<object, Sphere>(ByIdentity.Instance);
            var listedBy = new Dictionary<object, GroupCuller>(ByIdentity.Instance);
            bool Moved(object node) => edited.Any(part => AtOrBelow(node, part));
            foreach (var culler in cullers.Where(c => c.Kind == CullerKind.GameObject)) {
                foreach (var listed in culler.Listed) {
                    if (listed == null || !parts.ContainsKey(listed) || listedBy.ContainsKey(listed)) continue;
                    listedBy[listed] = culler;
                    if (!On(listed)) continue;
                    if (!Moved(listed) && (ReferenceEquals(culler.Handle, group) || !Moved(culler.Handle))) continue;
                    var corners = Corners(listed);
                    if (corners.Count == 0 || Encloses(Game(culler), corners)) continue;
                    var region = Region(culler, CullerKind.GameObject, listed);
                    gates[listed] = region.Id;
                    gateSpheres[listed] = region;
                    escaped.Add(listed);
                    Follows(culler).Add(new KeyValuePair<object, string>(listed, region.Id));
                }
            }
            Sphere StandIn(object listed) {
                var culler = listedBy[listed];
                return new Sphere {
                    Id = IdOf(culler, listed), Centre = culler.Expected, Radius = (culler.Serialized ?? culler.Radius).Value,
                    Node = listed, Culler = culler,
                };
            }

            var simpleAt = new Dictionary<object, GroupCuller>(ByIdentity.Instance);
            foreach (var culler in cullers.Where(c => c.Kind == CullerKind.Simple))
                if (!simpleAt.ContainsKey(culler.Handle)) simpleAt[culler.Handle] = culler;
            var ownSimple = new Dictionary<object, Sphere>(ByIdentity.Instance);
            var driver = new Dictionary<object, string>(ByIdentity.Instance);
            var extra = new Dictionary<object, List<string>>(ByIdentity.Instance);
            foreach (var part in held) {
                var corners = Corners(part);
                if (corners.Count == 0) continue;
                var chain = new List<Sphere>();
                for (var above = Up(part); above != null; above = Up(above)) {
                    if (ownSimple.TryGetValue(above, out var region)) chain.Add(region);
                    if (gateSpheres.TryGetValue(above, out var gate)) chain.Add(gate);
                    else if (listedBy.ContainsKey(above)) chain.Add(StandIn(above));
                    if (simpleAt.TryGetValue(above, out var culler)) chain.Add(Game(culler));
                }
                if (chain.Count == 0) continue;
                var follows = chain.FindIndex(sphere => Encloses(sphere, corners));
                // Still needs an own sphere if an outer simple culler was escaped.
                int first = -1, outer = -1;
                // Own spheres of moved ancestors already replace the cullers they escaped.
                var checksOuter = follows >= 0 && !ownSimple.ContainsKey(chain[follows].Node);
                for (var later = follows + 1; checksOuter && later < chain.Count; later++)
                    if (chain[later].Game && !Encloses(chain[later], corners)) { if (first < 0) first = later; outer = later; }
                if (follows == 0 && first < 0) continue;
                escaped.Add(part);
                string id;
                if (simpleAt.TryGetValue(part, out var own)) id = own.Id;
                else if (follows < 0 || first >= 0) {
                    var left = chain[follows < 0 ? 0 : first].Culler;
                    var kind = left.Kind == CullerKind.GameObject ? CullerKind.GameObject : CullerKind.Simple;
                    var region = Region(left, kind, part);
                    ownSimple[part] = region;
                    id = region.Id;
                }
                else id = chain[follows].Id;
                driver[part] = id;
                var home = follows < 0 || first >= 0 ? null : chain[follows].Node;
                var last = first >= 0 ? chain[outer].Node : null;
                for (var above = Up(part); above != null && !ReferenceEquals(above, home); above = Up(above)) {
                    if (!extra.TryGetValue(above, out var list)) extra[above] = list = new List<string>();
                    if (!list.Contains(id)) list.Add(id);
                    if (ReferenceEquals(above, last)) break;
                }
            }

            // Snapshot owned region IDs before creating stand-ins so listed iteration order has no effect.
            var owned = new HashSet<string>(plan.regions.Select(r => r.Id), StringComparer.Ordinal);
            var containers = new HashSet<object>(ByIdentity.Instance);
            var listedWithPlan = listedBy.Keys
                .Where(l => !gates.ContainsKey(l) && (extra.ContainsKey(l) || driver.ContainsKey(l)))
                .ToList();
            foreach (var listed in listedWithPlan) {
                // Empty listed containers (e.g. outer crossing mast) reuse child own spheres when all children own one.
                if (!driver.ContainsKey(listed) && Own(listed).Count == 0 && extra[listed].All(owned.Contains)) {
                    gates[listed] = extra[listed][0];
                    Follows(listedBy[listed]).Add(new KeyValuePair<object, string>(listed, gates[listed]));
                    continue;
                }
                var standIn = Fixed(listedBy[listed], listed);
                Follows(listedBy[listed]).Add(new KeyValuePair<object, string>(listed, standIn.Id));
                if (driver.ContainsKey(listed)) gates[listed] = standIn.Id;
                else containers.Add(listed);
            }

            foreach (var culler in cullers.Where(c => c.Kind == CullerKind.Renderer)) {
                var regions = new Dictionary<object, Sphere>(ByIdentity.Instance);
                foreach (var part in held.Where(p => !ReferenceEquals(p, culler.Handle) && AtOrBelow(p, culler.Handle))) {
                    var corners = Corners(part);
                    if (corners.Count == 0) continue;
                    var chain = new List<Sphere>();
                    for (var above = Up(part); !ReferenceEquals(above, culler.Handle); above = Up(above)) {
                        if (regions.TryGetValue(above, out var region)) chain.Add(region);
                    }
                    chain.Add(Game(culler));
                    var follows = chain.FindIndex(sphere => Encloses(sphere, corners));
                    if (follows >= 0) {
                        Follows(culler).Add(new KeyValuePair<object, string>(part, follows == chain.Count - 1 ? null : chain[follows].Id));
                        continue;
                    }
                    regions[part] = Region(culler, CullerKind.Renderer, part);
                    escaped.Add(part);
                    Follows(culler).Add(new KeyValuePair<object, string>(part, regions[part].Id));
                }
            }

            foreach (var pair in handed.Where(p => p.Value.Any(f => f.Value != null)))
                plan.handOvers.Add(new PlannedHandOver(pair.Key, pair.Value));

            string Key(object node) {
                if (driver.TryGetValue(node, out var id)) return id;
                if (simpleAt.TryGetValue(node, out var culler)) return culler.Id;
                return listedBy.ContainsKey(node) && !gates.ContainsKey(node) ? StandIn(node).Id : null;
            }
            List<string> Need(object node) {
                string follows = null;
                for (var at = node; at != null && follows == null; at = Up(at)) follows = Key(at);
                return follows == null ? null : new List<string> { follows };
            }
            List<string> Below(object node) {
                var need = Need(node);
                if (!extra.TryGetValue(node, out var more)) return new List<string>();
                return more.Where(id => need == null || !need.Contains(id)).ToList();
            }
            bool SameNeed(List<string> a, List<string> b) => a == null || b == null ? a == b : a.Count == b.Count && a.All(b.Contains);
            var spine = new HashSet<object>(extra.Keys, ByIdentity.Instance);
            var written = new HashSet<object>(ByIdentity.Instance);
            foreach (var node in new[] { group }.Concat(observed.Parts.Select(p => p.Handle).Where(h => h != null))) {
                var above = Up(node);
                var relevant = spine.Contains(node) || driver.ContainsKey(node) || gates.ContainsKey(node)
                    || (above != null && spine.Contains(above));
                if (!relevant) continue;
                var need = Need(node);
                var below = Below(node);
                gates.TryGetValue(node, out var gate);
                if (gate == null && listedBy.ContainsKey(node) && !containers.Contains(node)) continue;
                var aboveNeed = above == null ? null : Need(above);
                var aboveBelow = above == null ? new List<string>() : Below(above);
                if (gate == null && (need == null || (SameNeed(need, aboveNeed) && SameNeed(below, aboveBelow)))) continue;
                if (gate == null && below.Count == 0 && simpleAt.TryGetValue(node, out var own) && own.Id == need[0]) continue;
                plan.nodes.Add(new PlannedNode(node, Self(node), need == null, need ?? new List<string>(), gate, below));
                written.Add(node);
            }
            foreach (var culler in simpleAt.Values.Where(c => plan.nodes.Any(n => n.Need.Contains(c.Id) || n.Below.Contains(c.Id))))
                plan.hooks.Add(new PlannedHook(culler, written.Contains(culler.Handle)));
            return plan;
        }
    }

    public static class CullerTypes {
        public const string SimpleCuller = "Helpers.SimpleCuller", RendererCuller = "Helpers.Culling.RendererCuller",
            GameObjectCuller = "Helpers.Culling.GameObjectCuller", CullingManager = "Helpers.Culling.CullingManager";
    }
}
