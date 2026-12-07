// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    public interface ICullingHost {
        bool Available { get; }
        bool Alive(object target);
        bool Started(object culler);
        bool Visible(object simpleCuller);
        // Hook returns false to relinquish ownership to the game; Unhook returns false if superseded (stays pass-through).
        object Hook(object simpleCuller, bool replace, Func<bool> changed);
        bool Unhook(object simpleCuller, object hook);
        object Register(object culler, CullerKind kind, object owner, IReadOnlyList<double> centre, double radius, Action<bool> changed);
        bool Live(object registration);
        void Move(object registration, IReadOnlyList<double> centre, double radius);
        void Release(object registration);
        IReadOnlyList<double> Sphere(object registration);
        void SetActive(object node, bool active);
        IReadOnlyList<object> Renderers(object rendererCuller);
        void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers);
        bool Shows(object culler);
        void SetEnabled(object renderer, bool enabled);
        bool Under(object renderer, object node);
        int Unlist(object gameObjectCuller, object node);
        void Relist(object gameObjectCuller, object node, int index);
    }

    public sealed class PartCullingController {
        readonly ICullingHost host;
        sealed class RegionState {
            internal PlannedRegion Plan;
            internal object Registration;
            internal bool Shows = true, Released;
            internal List<object> Renderers = new List<object>();
        }
        sealed class NodeState { internal PlannedNode Plan; internal bool Desired; }
        sealed class HookState { internal PlannedHook Plan; internal object Token; internal bool Removed; }
        sealed class RendererState {
            internal object Culler;
            internal List<object> Original;
            internal Dictionary<object, string> Holder = new Dictionary<object, string>(ByIdentity.Instance);
        }
        sealed class ListedState { internal object Culler, Node; internal int Index; internal string Region; }
        sealed class GroupState {
            internal object Group;
            internal CullingPlan Plan = CullingPlan.Empty;
            internal bool Dirty, AwaitRegister;
            internal readonly List<object> Awaiting = new List<object>();
            internal bool Pending => AwaitRegister || Awaiting.Count != 0;
            internal readonly Dictionary<string, RegionState> Regions = new Dictionary<string, RegionState>(StringComparer.Ordinal);
            internal readonly Dictionary<object, NodeState> Nodes = new Dictionary<object, NodeState>(ByIdentity.Instance);
            internal readonly Dictionary<string, HookState> Hooks = new Dictionary<string, HookState>(StringComparer.Ordinal);
            internal readonly Dictionary<object, RendererState> Renderers =
                new Dictionary<object, RendererState>(ByIdentity.Instance);
            internal readonly List<ListedState> Listed = new List<ListedState>();
            internal bool Empty =>
                Regions.Count == 0 && Nodes.Count == 0 && Hooks.Count == 0 && Renderers.Count == 0 && Listed.Count == 0;
        }
        readonly Dictionary<object, GroupState> groups = new Dictionary<object, GroupState>(ByIdentity.Instance);
        readonly List<string> leftovers = new List<string>();
        readonly HashSet<string> faults = new HashSet<string>(StringComparer.Ordinal);
        readonly LogOnce updateFailures = new LogOnce();
        int reportedLeftovers;

        public PartCullingController(ICullingHost host) { this.host = host ?? throw new ArgumentNullException(nameof(host)); }
        public Action<string> Fault;
        public Func<object, string> GroupName { get; set; }
        public IReadOnlyList<string> Leftovers => leftovers;
        public int RegionCount => groups.Values.Sum(g => g.Regions.Count);
        public bool Waiting => groups.Values.Any(g => g.Pending || g.Dirty);

        public void Report() {
            for (; reportedLeftovers < leftovers.Count; reportedLeftovers++) {
                var leftover = leftovers[reportedLeftovers];
                PatcherLog.Debug(() => PartCullingMessages.LeftoverWrapper(leftover));
            }
        }

        public void Apply(object group, CullingPlan plan) {
            if (group == null) throw new ArgumentNullException(nameof(group));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (!host.Available) return;
            if (!groups.TryGetValue(group, out var state)) {
                if (plan.IsEmpty) return;
                groups[group] = state = new GroupState { Group = group };
            }
            state.Plan = plan;
            Reconcile(state);
            if (state.Empty) groups.Remove(group);
        }

        public void Tick() {
            if (!host.Available || groups.Count == 0) return;
            foreach (var state in groups.Values.ToList()) {
                try {
                    if (!host.Alive(state.Group)) {
                        foreach (var region in state.Regions.Values) {
                            region.Released = true;
                            ReleaseRegistration(region);
                        }
                        foreach (var hook in state.Hooks.Values) hook.Removed = true;
                        groups.Remove(state.Group);
                        continue;
                    }
                    // Skip work per frame until dirty, an awaited culler starts, or a missing manager appears.
                    if (!state.Dirty && !state.Awaiting.Any(culler => !host.Alive(culler) || host.Started(culler))
                        && !(state.AwaitRegister && Probe(state))) continue;
                    Reconcile(state);
                    if (state.Empty) groups.Remove(state.Group);
                } catch (Exception e) {
                    state.Dirty = true;
                    UpdateFailed(state.Group, e);
                }
            }
        }

        void UpdateFailed(object group, Exception error) {
            string name = null;
            try { name = GroupName?.Invoke(group); } catch { }
            updateFailures.Warning(
                (name ?? "") + "\n" + error.GetBaseException().Message, PartCullingMessages.CullingUpdateFailure(name), error);
        }

        public void ReleaseAll() {
            if (!host.Available) {
                Unload();
                return;
            }
            foreach (var state in groups.Values.ToList()) {
                try {
                    state.Plan = CullingPlan.Empty;
                    if (host.Alive(state.Group)) Reconcile(state);
                    else {
                        foreach (var region in state.Regions.Values) ReleaseRegistration(region);
                    }
                } catch (Exception e) { Failed(state, e); }
                MarkRetired(state);
            }
            groups.Clear();
            leftovers.Clear();
            reportedLeftovers = 0;
        }

        public void Unload() {
            foreach (var state in groups.Values) MarkRetired(state);
            groups.Clear();
            leftovers.Clear();
            reportedLeftovers = 0;
        }

        static void MarkRetired(GroupState state) {
            foreach (var region in state.Regions.Values) region.Released = true;
            foreach (var hook in state.Hooks.Values) hook.Removed = true;
        }

        void ReleaseRegistration(RegionState region) {
            if (region.Registration != null && host.Live(region.Registration)) host.Release(region.Registration);
        }

        NodeState NodeOf(object node) {
            if (node == null) return null;
            foreach (var state in groups.Values)
                if (state.Nodes.TryGetValue(node, out var found)) return found;
            return null;
        }

        public bool? Desired(object node) => NodeOf(node)?.Desired;

        public bool SetDesired(object node, bool desired) {
            foreach (var state in groups.Values) {
                if (!state.Nodes.TryGetValue(node, out var found)) continue;
                found.Desired = desired;
                Write(state, found);
                return true;
            }
            return false;
        }

        public IReadOnlyList<object> HandedOver(object culler) =>
            groups.Values.SelectMany(g => g.Listed).Where(l => ReferenceEquals(l.Culler, culler)).Select(l => l.Node).ToArray();

        public IReadOnlyList<Tuple<object, object, bool>> HandedOver() =>
            groups.Values.SelectMany(g => g.Listed.Select(l => Tuple.Create(l.Node, l.Culler, ShowsRegion(g, l.Region))))
                .ToArray();

        static bool ShowsRegion(GroupState state, string id) => !state.Regions.TryGetValue(id, out var region) || region.Shows;

        public IReadOnlyList<ObservedRegion> Regions(object group) {
            if (group == null || !groups.TryGetValue(group, out var state)) return new ObservedRegion[0];
            return state.Regions.Values.Select(ObservedOf).ToArray();
        }

        ObservedRegion ObservedOf(RegionState region) {
            var live = host.Available && region.Registration != null && host.Live(region.Registration);
            var sphere = live ? host.Sphere(region.Registration) : null;
            var radius = sphere == null ? region.Plan.Radius : sphere[3];
            return new ObservedRegion(
                region.Plan.Id, region.Plan.Culler, region.Plan.Owner, sphere?.Take(3), radius, region.Registration == null, region.Shows);
        }

        GroupState Current(object group) => groups.TryGetValue(group, out var state) ? state : null;

        bool Visible(GroupState state, string id) {
            if (state.Regions.TryGetValue(id, out var region)) return region.Shows;
            var hook = state.Plan.Hooks.FirstOrDefault(h => h.CullerId == id);
            // Unstarted cullers have not culled anything yet.
            return hook == null || !host.Alive(hook.Culler) || !host.Started(hook.Culler) || host.Visible(hook.Culler);
        }

        void Write(GroupState state, NodeState node) {
            if (!host.Alive(node.Plan.Handle)) return;
            var need = node.Plan.Need.Select(id => Visible(state, id));
            var gate = node.Plan.Gate == null || Visible(state, node.Plan.Gate);
            var below = node.Plan.Below.Select(id => Visible(state, id));
            host.SetActive(node.Plan.Handle, CullingActivity.Active(node.Desired, node.Plan.Always, need, gate, below));
        }

        void Failed(GroupState state, Exception error) {
            state.Dirty = true;
            var reason = PatcherLog.Reason(error, useBaseException: true).TrimEnd('.');
            var message = "Moved parts may appear or disappear at the wrong distance because the patcher couldn't respond "
                + $"to a visibility change: {reason}. {PatcherLog.ReportToAuthor}";
            if (faults.Add(message)) Fault?.Invoke(message);
        }

        void Changed(GroupState state, RegionState region, bool shows) {
            try {
                if (region.Released || region.Registration == null || Current(state.Group) != state) return;
                if (!host.Live(region.Registration) || !host.Alive(region.Plan.Owner) || !host.Alive(region.Plan.Culler)) return;
                region.Shows = shows;
                foreach (var renderer in region.Renderers)
                    if (host.Alive(renderer)) host.SetEnabled(renderer, shows);
                foreach (var node in state.Nodes.Values) {
                    if (node.Plan.Gate == region.Plan.Id || ReadsSphere(node.Plan, region.Plan.Id)) Write(state, node);
                }
            } catch (Exception e) { Failed(state, e); }
        }

        static bool ReadsSphere(PlannedNode node, string id) => node.Need.Contains(id) || node.Below.Contains(id);

        // Returning false restores the game's original handler.
        bool Hooked(GroupState state, HookState hook) {
            try {
                if (hook.Removed || Current(state.Group) != state) return false;
                if (!host.Alive(hook.Plan.Culler)) return true;
                foreach (var node in state.Nodes.Values)
                    if (ReadsSphere(node.Plan, hook.Plan.CullerId)) Write(state, node);
            } catch (Exception e) { Failed(state, e); }
            return true;
        }

        bool Register(GroupState state, RegionState region) {
            var planned = region.Plan;
            region.Shows = true;
            region.Registration = host.Register(
                planned.Culler, planned.Kind, planned.Owner, planned.Centre, planned.Radius, shows => Changed(state, region, shows));
            return region.Registration != null;
        }

        bool Probe(GroupState state) {
            foreach (var region in state.Regions.Values) {
                if (region.Registration != null || !host.Alive(region.Plan.Culler)) continue;
                if (region.Plan.Kind == CullerKind.Renderer && !host.Started(region.Plan.Culler)) continue;
                if (Register(state, region)) return true;
            }
            return false;
        }

        void Reconcile(GroupState state) {
            state.Awaiting.Clear();
            state.AwaitRegister = false;
            state.Dirty = false;
            var plan = state.Plan;
            void Await(object culler) {
                if (!state.Awaiting.Any(other => ReferenceEquals(other, culler))) state.Awaiting.Add(culler);
            }
            // Register/move new spheres before handing over renderers or listed objects.
            foreach (var planned in plan.Regions) {
                if (!state.Regions.TryGetValue(planned.Id, out var region)) state.Regions[planned.Id] = region = new RegionState();
                region.Plan = planned;
                if (region.Registration != null && host.Live(region.Registration)) {
                    host.Move(region.Registration, planned.Centre, planned.Radius);
                    // Re-register below if the manager dropped the registration.
                    if (host.Live(region.Registration)) continue;
                }
                region.Registration = null;
                region.Shows = true;
                if (!host.Alive(planned.Culler)) continue;
                // Renderer culler builds its renderer list lazily on wake.
                if (planned.Kind == CullerKind.Renderer && !host.Started(planned.Culler)) {
                    Await(planned.Culler);
                    continue;
                }
                if (!Register(state, region)) state.AwaitRegister = true;
            }
            bool Registered(string id) {
                if (id == null || !state.Regions.TryGetValue(id, out var region)) return false;
                return region.Registration != null && plan.Regions.Any(r => r.Id == id);
            }

            foreach (var handOver in plan.HandOvers.Where(h => h.Kind == CullerKind.Renderer)) {
                if (!host.Alive(handOver.Culler)) continue;
                if (!host.Started(handOver.Culler)) {
                    Await(handOver.Culler);
                    continue;
                }
                if (!state.Renderers.TryGetValue(handOver.Culler, out var renderers)) {
                    renderers = new RendererState { Culler = handOver.Culler, Original = host.Renderers(handOver.Culler).ToList() };
                    state.Renderers[handOver.Culler] = renderers;
                }
                Assign(state, renderers, handOver.Follows, Registered);
            }
            var departed = state.Renderers.Values
                .Where(r => !plan.HandOvers.Any(h => ReferenceEquals(h.Culler, r.Culler)))
                .ToList();
            foreach (var renderers in departed) {
                if (host.Alive(renderers.Culler)) Assign(state, renderers, new KeyValuePair<object, string>[0], Registered);
                state.Renderers.Remove(renderers.Culler);
            }

            var returned = new HashSet<object>(ByIdentity.Instance);
            foreach (var listed in state.Listed.Where(l => !StillHanded(plan, l)).ToList()) {
                if (host.Alive(listed.Node) && host.Alive(listed.Culler)) {
                    var desired = !state.Nodes.TryGetValue(listed.Node, out var node) || node.Desired;
                    host.SetActive(listed.Node, desired && host.Shows(listed.Culler));
                    host.Relist(listed.Culler, listed.Node, listed.Index);
                }
                returned.Add(listed.Node);
                state.Listed.Remove(listed);
            }
            foreach (var handOver in plan.HandOvers.Where(h => h.Kind == CullerKind.GameObject && host.Alive(h.Culler))) {
                foreach (var follow in handOver.Follows.Where(f => f.Value != null && Registered(f.Value))) {
                    // Reassign already-unlisted node if its target sphere changed.
                    var held = state.Listed.FirstOrDefault(l => ReferenceEquals(l.Node, follow.Key));
                    if (held != null) {
                        held.Region = follow.Value;
                        continue;
                    }
                    var index = host.Unlist(handOver.Culler, follow.Key);
                    if (index < 0) continue;
                    state.Listed.Add(new ListedState { Culler = handOver.Culler, Node = follow.Key, Index = index, Region = follow.Value });
                }
            }

            var freed = new Dictionary<object, object>(ByIdentity.Instance);
            foreach (var hook in state.Hooks.Values.ToList()) {
                var cullerId = hook.Plan.CullerId;
                var wanted = plan.Hooks.FirstOrDefault(h => h.CullerId == cullerId);
                if (wanted != null && wanted.Replace == hook.Plan.Replace && ReferenceEquals(wanted.Culler, hook.Plan.Culler)) {
                    hook.Plan = wanted;
                    continue;
                }
                hook.Removed = true;
                state.Hooks.Remove(cullerId);
                if (!host.Alive(hook.Plan.Culler)) continue;
                if (!host.Unhook(hook.Plan.Culler, hook.Token) && !leftovers.Contains(cullerId)) leftovers.Add(cullerId);
                if (hook.Plan.Replace) freed[hook.Plan.Node] = hook.Plan.Culler;
            }
            foreach (var wanted in plan.Hooks) {
                if (state.Hooks.ContainsKey(wanted.CullerId) || !host.Alive(wanted.Culler)) continue;
                // Defer hooking until the game's culler has started.
                if (!host.Started(wanted.Culler)) {
                    Await(wanted.Culler);
                    continue;
                }
                var hook = new HookState { Plan = wanted };
                hook.Token = host.Hook(wanted.Culler, wanted.Replace, () => Hooked(state, hook));
                state.Hooks[wanted.CullerId] = hook;
            }

            var departedNodes = state.Nodes.Values.Where(n => !plan.Nodes.Any(p => ReferenceEquals(p.Handle, n.Plan.Handle))).ToList();
            foreach (var node in departedNodes) {
                var handle = node.Plan.Handle;
                state.Nodes.Remove(handle);
                if (returned.Contains(handle) || !host.Alive(handle)) continue;
                var visible = !freed.TryGetValue(handle, out var culler) || !host.Started(culler) || host.Visible(culler);
                host.SetActive(handle, node.Desired && visible);
            }
            foreach (var planned in plan.Nodes) {
                if (!state.Nodes.TryGetValue(planned.Handle, out var node)) state.Nodes[planned.Handle] = node = new NodeState();
                node.Plan = planned;
                node.Desired = planned.Desired;
                Write(state, node);
            }

            // Release departed spheres last, after returning everything they held.
            var departedRegions = state.Regions.Values.Where(r => !plan.Regions.Any(p => p.Id == r.Plan.Id)).ToList();
            foreach (var region in departedRegions) {
                region.Released = true;
                state.Regions.Remove(region.Plan.Id);
                ReleaseRegistration(region);
            }
        }

        static bool StillHanded(CullingPlan plan, ListedState listed) {
            return plan.HandOvers.Any(h => ReferenceEquals(h.Culler, listed.Culler)
                && h.Follows.Any(f => ReferenceEquals(f.Key, listed.Node) && f.Value != null));
        }

        // Last matching moved ancestor wins when assigning renderers top-down.
        void Assign(
            GroupState state, RendererState renderers, IReadOnlyList<KeyValuePair<object, string>> follows, Func<string, bool> registered) {
            var kept = new List<object>();
            var changed = false;
            foreach (var region in state.Regions.Values.Where(r => ReferenceEquals(r.Plan.Culler, renderers.Culler)))
                region.Renderers.Clear();
            foreach (var renderer in renderers.Original) {
                if (!host.Alive(renderer)) continue;
                string holder = null;
                foreach (var follow in follows)
                    if (host.Under(renderer, follow.Key)) holder = follow.Value;
                if (!registered(holder)) holder = null;
                renderers.Holder.TryGetValue(renderer, out var before);
                if (holder == null) kept.Add(renderer);
                else state.Regions[holder].Renderers.Add(renderer);
                if (before == holder) continue;
                changed = true;
                host.SetEnabled(renderer, holder == null ? host.Shows(renderers.Culler) : state.Regions[holder].Shows);
                if (holder == null) renderers.Holder.Remove(renderer);
                else renderers.Holder[renderer] = holder;
            }
            if (changed) host.SetRenderers(renderers.Culler, kept);
        }
    }
}
