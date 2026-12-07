// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The base of the group worlds that reuse GroupWorld for placement, culling, membership and parts, and decide
    // themselves how to find, observe and switch their groups and which objects stay behind.
    internal abstract class GroupWorldAdapter : IGroupWorld {
        protected readonly GroupWorld Groups;

        protected GroupWorldAdapter(GroupWorld groups) {
            Groups = groups ?? throw new ArgumentNullException(nameof(groups));
        }

        protected abstract GameObject RequireGroup(object group);

        public IEnumerable<string> MapIds => Groups.MapIds;
        public virtual IReadOnlyList<object> Find(string scene, string path) => Array.Empty<object>();
        public virtual string Refusal(object group) => GroupRefusals.ForMask(group as GameObject)?.Detail;
        public abstract GroupObservation Observe(object group);
        public abstract void SetActive(object group, bool active);
        public virtual void SetPlacement(object group, Placement placement) => Groups.SetPlacement(group, placement);
        public virtual IReadOnlyList<object> FindParts(string scene, string path) => Array.Empty<object>();
        public virtual string PartRefusal(object part) => Groups.PartRefusal(part);
        public virtual string ActivityRefusal(object part) => Groups.ActivityRefusal(part);
        public virtual string DisableRefusal(object target) => Groups.DisableRefusal(target);
        public virtual string FollowingRefusal(object target) => null;
        public virtual string PlacementRefusal(object target) => Groups.PlacementRefusal(target);
        public virtual PartObservation ObservePart(object part) => Groups.ObservePart(part);
        public virtual void SetPartActive(object part, bool active) => Groups.SetPartActive(part, active);
        public virtual void SetPartPlacement(object part, Placement placement) => Groups.SetPartPlacement(part, placement);
        public void RefreshCulling(object group, CullingPlan plan) => Groups.RefreshCulling(group, plan);
        public IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without) =>
            Groups.Presence(part, without);
        public IReadOnlyList<double> Anchor(object part) => Groups.Anchor(part);
        public bool Below(object part, object above) => Groups.Below(part, above);
        public bool Alive(object handle) => Groups.Alive(handle);
        public virtual object FrameAbove(object handle) => Groups.FrameAbove(handle);
        public virtual object ModObjectOf(object handle) => Groups.ModObjectOf(handle);
        public Placement PlacementOf(object handle) => Groups.PlacementOf(handle);
        public object PartGroup(object part) => Groups.PartGroup(part);
        public bool IsSeparatePart(object part) => Groups.IsSeparatePart(part);
        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) => Groups.SeparateAt(part, inMap, held);
        public bool? PartMembership(object part) => Groups.PartMembership(part);
        public void SetPartMembership(object part, bool? separate) => Groups.SetPartMembership(part, separate);
        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) => Array.Empty<CrossbuckPadIdentity>();
        public string GroupActivityRefusal(object group) => null;
        public object MarkerGroup(object target) => null;
        public Placement MarkerParentPlacement(object target) => null;
        public abstract IReadOnlyList<object> Stays(object group);
        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) =>
            Groups.SetPlacementKeeping(RequireGroup(group), placement, kept);
    }
}
