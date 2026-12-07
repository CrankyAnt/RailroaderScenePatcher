// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // A group of scene objects that shows as one marker from a distance.
    internal sealed class InventoryGroup {
        internal GameObject Root;
        internal SpatialCandidate[] Objects;
        // Whether the outliner lists the object as a part of the group; a whole crossing added for its placement is not.
        internal bool[] Listed;
        // The index in Objects of the object that stands for the group, such as a top scene object; -1 without one.
        internal int Stands;
        // The index in Objects of the object a choice from the group starts at; -1 without one.
        internal int ChoiceRoot;
        internal ComplexKind Kind;
        // The object whose placement places the whole group; null when the group has none.
        internal SceneObservation PlacementTarget;

        // Geometry kept for as long as the groups stand; new groups start without it.
        internal CrossingFrame CrossingFrame;
        internal ObjectMarkingGroupPiece PartsPiece;

        internal bool IsCrossing => Kind == ComplexKind.GradeCrossingSetup;

        // The crossing itself has no form: its pivot would only stretch the frame away from its parts.
        internal bool FramesPart(int index) => Listed[index] && index != ChoiceRoot;
    }

    // Builds the groups from the inventory snapshot, or from the candidates when there is no inventory, and builds them
    // again when the snapshot or its count changes.
    internal sealed class InventoryGroups {
        static readonly InventoryGroup[] None = new InventoryGroup[0];

        readonly InventorySource inventory;
        // The group a crossing controller or an unprotected crossing stands for.
        readonly Dictionary<GameObject, InventoryGroup> crossingOf = new Dictionary<GameObject, InventoryGroup>();
        object builtFrom;
        int builtCount;
        InventoryGroup[] groups = None;
        // For each group, the index among the candidates of each of its objects; -1 for an object that is not offered.
        SpatialCandidate[] mappedFor;
        int[][] mapped = new int[0][];

        internal InventoryGroups(InventorySource inventory) {
            this.inventory = inventory;
        }

        internal InventoryGroup[] Of(SpatialCandidate[] candidates) {
            var snapshot = inventory.Snapshot();
            var hasInventory = snapshot != null && snapshot.Count != 0;
            var from = hasInventory ? (object)snapshot : candidates;
            var count = hasInventory ? snapshot.Count : candidates.Length;
            if (ReferenceEquals(from, builtFrom) && count == builtCount) return groups;
            builtFrom = from;
            builtCount = count;
            mappedFor = null;
            groups = None;
            crossingOf.Clear();
            try {
                groups = Read(hasInventory ? snapshot : ObservationsOf(candidates), candidates);
                IndexCrossings();
            } catch (Exception e) {
                PatcherLog.Warning($"The patcher couldn't read the groups used to select scene objects. {PatcherLog.ReportToAuthor}", e);
            }
            return groups;
        }

        // The index among the candidates of each object of each group built last.
        internal int[][] MappedTo(SpatialCandidate[] candidates) {
            if (ReferenceEquals(candidates, mappedFor)) return mapped;
            var byHandle = new Dictionary<object, List<int>>();
            for (var i = 0; i < candidates.Length; i++) {
                if (candidates[i].Observation == null) continue;
                var handle = candidates[i].Choice.Handle;
                if (!byHandle.TryGetValue(handle, out var list)) {
                    list = new List<int>();
                    byHandle[handle] = list;
                }
                list.Add(i);
            }
            int IndexOf(SpatialCandidate member) {
                if (!byHandle.TryGetValue(member.Choice.Handle, out var list)) return -1;
                foreach (var i in list) {
                    if (candidates[i].Is(member.Choice)) return i;
                }
                return -1;
            }
            mapped = groups
                .Select(group => group.Objects.Select(IndexOf).ToArray())
                .ToArray();
            mappedFor = candidates;
            return mapped;
        }

        internal bool TryCrossingOf(GameObject whole, out InventoryGroup crossing) => crossingOf.TryGetValue(whole, out crossing);

        // The scene changed, so the next pass builds the groups again.
        internal void Forget() => builtFrom = null;

        static IReadOnlyList<SceneObservation> ObservationsOf(SpatialCandidate[] candidates) =>
            candidates
                .Where(candidate => candidate.Observation != null)
                .Select(candidate => candidate.Observation)
                .ToArray();

        static InventoryGroup[] Read(IReadOnlyList<SceneObservation> observations, SpatialCandidate[] candidates) {
            var offered = new Dictionary<SceneObservation, SpatialCandidate>(candidates.Length);
            foreach (var candidate in candidates) {
                var observation = candidate.Observation;
                if (observation != null && !offered.ContainsKey(observation)) offered[observation] = candidate;
            }
            SpatialCandidate CandidateFor(SceneObservation row) =>
                offered.TryGetValue(row, out var existing) ? existing : SpatialSelectionScene.Observe(row);
            var found = new List<InventoryGroup>();
            foreach (var complex in NativeSceneObjects.ComplexesOf(observations)) {
                var group = NativeSceneObjects.ReadGroup(complex.Anchor, () => ReadGroup(complex, CandidateFor));
                if (group != null) found.Add(group);
            }
            return found.ToArray();
        }

        static InventoryGroup ReadGroup(NativeSceneObjects.SceneComplex complex, Func<SceneObservation, SpatialCandidate> candidateFor) {
            var placed = new List<(SpatialCandidate Object, bool Listed, bool Stands, bool ChoiceRoot)>(complex.Members.Count + 1);
            foreach (var member in complex.Members) {
                var candidate = candidateFor(member.Row);
                if (candidate.Points.Length != 0) placed.Add((candidate, true, member.Stands, member.ChoiceRoot));
            }
            if (placed.Count == 0) {
                NativeSceneObjects.SkipGroup(complex.Anchor, "none of its objects has a usable position");
                return null;
            }
            var choiceRoot = placed.FindIndex(member => member.ChoiceRoot);
            var stands = placed.FindIndex(member => member.Stands);
            if (choiceRoot < 0 && complex.WholeCrossing != null) {
                choiceRoot = placed.Count;
                placed.Add((candidateFor(complex.WholeCrossing), false, false, false));
            }
            return new InventoryGroup {
                Root = complex.Anchor,
                Objects = placed.Select(member => member.Object).ToArray(),
                Listed = placed.Select(member => member.Listed).ToArray(),
                Stands = stands,
                ChoiceRoot = choiceRoot,
                Kind = complex.Kind,
                PlacementTarget = choiceRoot < 0 ? null : placed[choiceRoot].Object.Observation
            };
        }

        void IndexCrossings() {
            // Crossings that share one holder have no object that stands for one of them alone.
            var shared = new HashSet<GameObject>();
            foreach (var group in groups) {
                if (!group.IsCrossing || !(group.PlacementTarget?.Handle is GameObject whole) || whole == null) continue;
                if (crossingOf.ContainsKey(whole)) {
                    shared.Add(whole);
                } else {
                    crossingOf[whole] = group;
                }
            }
            foreach (var whole in shared) {
                crossingOf.Remove(whole);
            }
        }
    }
}
