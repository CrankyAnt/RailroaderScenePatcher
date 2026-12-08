// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Groups the world selection rows into the complexes the world chooses together, from the loaded objects they stand for.
    internal sealed class SceneComplexes {
        // The rows that can be complex members, in observation order; facts and roots share their indices.
        readonly List<SceneObservation> members;
        // Unprotected crossing roots by object; they are offered only through their complex.
        readonly Dictionary<object, List<SceneObservation>> crossingObjects = new Dictionary<object, List<SceneObservation>>();
        // Whether each member is the top scene object of a group or of an inspection-only category.
        bool[] roots;
        // Holder and original pad marker ID of each crossbuck that shares its holder, or null when none does.
        HashSet<Tuple<GameObject, string>> sharedPads;
        // Parent-chain arrays per Transform, so repeated ancestor scans pay one Unity call per unique parent.
        readonly Dictionary<Transform, object[]> ancestors = new Dictionary<Transform, object[]>();

        SceneComplexes(IReadOnlyList<SceneObservation> observations) {
            members = new List<SceneObservation>(observations.Count);
            for (var i = 0; i < observations.Count; i++) {
                var row = observations[i];
                if (!StandsInComplex(observations, row)) continue;
                if (NativeSceneObjects.OfferedOnlyByGroup(row)) AddCrossingObject(row);
                else members.Add(row);
            }
        }

        internal static IEnumerable<SceneComplex> Of(IReadOnlyList<SceneObservation> observations) {
            var complexes = new SceneComplexes(observations);
            if (!complexes.ReadRoots()) yield break;
            var splitCrossings = complexes.SplitCrossings();
            var facts = complexes.Facts();
            foreach (var group in Complexes.Of(facts)) yield return complexes.ComplexOf(group, splitCrossings);
        }

        static bool StandsInComplex(IReadOnlyList<SceneObservation> observations, SceneObservation row) {
            // Track spans are no world selection candidates, so they are no complex members either.
            if (TrackSpanListing.SpanWithoutRow(row)) return false;
            // A group the range dissolved is no group in the world either; its part stands alone.
            if (ObjectGroups.IsDissolved(observations, row)) return false;
            // A separate part stands alone in the world too: its group's frame and marker don't reach out to it.
            return !row.SeparatePart;
        }

        void AddCrossingObject(SceneObservation row) {
            if (!crossingObjects.TryGetValue(row.Handle, out var list)) {
                list = new List<SceneObservation>();
                crossingObjects[row.Handle] = list;
            }
            list.Add(row);
        }

        // Marks the roots and collects the shared pads; false when no member can start a complex.
        bool ReadRoots() {
            var verdicts = SceneVerdicts.Verdicts();
            roots = new bool[members.Count];
            var hasComplexCandidate = false;
            for (var i = 0; i < members.Count; i++) {
                var row = members[i];
                var isRoot = IsRoot(row, verdicts);
                roots[i] = isRoot;
                var crossbuck = CrossbuckIdentity.IsCrossbuck(row);
                if (isRoot || StartsComplex(row.Family) || crossbuck) hasComplexCandidate = true;
                var sharedPad = crossbuck ? SharedPadOf(row) : null;
                if (sharedPad == null) continue;
                if (sharedPads == null) sharedPads = new HashSet<Tuple<GameObject, string>>();
                sharedPads.Add(sharedPad);
            }
            return hasComplexCandidate;
        }

        static bool IsRoot(SceneObservation row, IReadOnlyDictionary<GameObject, SceneObjectVerdict> verdicts) {
            if (!SceneObjectRules.InFamilies(row.Family) || row.GroupPath != null) return false;
            if (!(row.Handle is GameObject go) || go == null) return false;
            if (!verdicts.TryGetValue(go, out var verdict) || verdict == null) return false;
            var inspectedCategory = verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Category != null;
            return verdict.Disposition == GroupDisposition.Group || inspectedCategory;
        }

        static bool StartsComplex(string family) =>
            family == SceneFamilies.CrossingController || family == SceneFamilies.BridgeConstruction;

        // Shared-holder crossings use the original pad marker ID to tell crossbucks and pads apart.
        static Tuple<GameObject, string> SharedPadOf(SceneObservation row) {
            var padMarkerId = row.Identity.PadMarkerId;
            if (padMarkerId == null || !(row.Handle is GameObject go) || go == null) return null;
            var holder = go.transform.parent;
            return holder == null ? null : Tuple.Create(holder.gameObject, padMarkerId);
        }

        // The holders whose crossbucks share them but stand on several pads, so they are no whole crossing.
        HashSet<GameObject> SplitCrossings() {
            if (sharedPads == null) return null;
            var holders = sharedPads
                .Select(pad => pad.Item1)
                .Distinct()
                .Where(CrossingObjectWorld.HasSeveralPads);
            return new HashSet<GameObject>(holders);
        }

        GroupObject[] Facts() {
            var facts = new GroupObject[members.Count];
            for (var i = 0; i < members.Count; i++) {
                var row = members[i];
                if (!(row.Handle is GameObject go) || go == null) continue;
                facts[i] = FactOf(row, go, roots[i]);
            }
            return facts;
        }

        GroupObject FactOf(SceneObservation row, GameObject go, bool root) {
            var parent = go.transform.parent;
            var targets = row.Family == SceneFamilies.BridgeConstruction ? NativeSceneObjects.ConstructionTargets(go) : null;
            var targetsAbove = targets == null ? null : TargetChains(targets);
            return new GroupObject(
                go,
                AncestorsOf(parent),
                crossingController: row.Family == SceneFamilies.CrossingController,
                trackMarker: row.Family == SceneFamilies.TrackMarker,
                topSceneObject: root,
                childObject: row.GroupPath != null,
                constructionController: targets != null,
                targets: targets,
                targetsAbove: targetsAbove,
                crossing: CrossingOf(row, parent));
        }

        IEnumerable<IEnumerable<object>> TargetChains(GameObject[] targets) {
            var chains = new object[targets.Length][];
            for (var t = 0; t < targets.Length; t++) chains[t] = AncestorsOf(targets[t]?.transform.parent);
            return chains;
        }

        object[] AncestorsOf(Transform parent) {
            if (parent == null) return Array.Empty<object>();
            if (ancestors.TryGetValue(parent, out var cached)) return cached;
            var chain = new List<object>();
            for (var t = parent; t != null; t = t.parent) {
                if (ancestors.TryGetValue(t, out var tail)) {
                    chain.AddRange(tail);
                    break;
                }
                chain.Add(t.gameObject);
            }
            var result = chain.ToArray();
            ancestors[parent] = result;
            return result;
        }

        // The crossing a crossbuck or pad belongs to: its holder, keyed with its pad marker ID when crossbucks share the holder.
        object CrossingOf(SceneObservation row, Transform parent) {
            var crossbuck = CrossbuckIdentity.IsCrossbuck(row);
            if (!crossbuck && row.Family != SceneFamilies.CrossingPad) return null;
            if (parent == null) return null;
            var holder = parent.gameObject;
            var id = crossbuck ? row.Identity.PadMarkerId : row.OriginalPadMarkerId ?? row.MarkerId;
            var pad = id == null ? null : Tuple.Create(holder, id);
            var sharesHolder = pad != null && sharedPads != null && sharedPads.Contains(pad);
            return sharesHolder ? (object)pad : holder;
        }

        SceneComplex ComplexOf(Complex group, HashSet<GameObject> splitCrossings) {
            var root = group.Anchor as GameObject ?? (group.Anchor as Tuple<GameObject, string>)?.Item1;
            var complexMembers = new (SceneObservation Row, bool Stands, bool ChoiceRoot)[group.Members.Count];
            for (var m = 0; m < group.Members.Count; m++) {
                var index = group.Members[m];
                var row = members[index];
                var choiceRoot = ReferenceEquals(row.Handle, root) && OffersComplex(row.Family);
                complexMembers[m] = (row, index == group.Root, choiceRoot);
            }
            var crossing = WholeCrossingOf(root, group.Kind, splitCrossings);
            return new SceneComplex(root, group.Kind, complexMembers, crossing);
        }

        static bool OffersComplex(string family) =>
            family == SceneFamilies.SceneObject || family == SceneFamilies.CrossingController || family == SceneFamilies.BridgeConstruction;

        // The pad key tells whole crossings apart at shared paths, unless the crossing is split by pad.
        SceneObservation WholeCrossingOf(GameObject root, ComplexKind kind, HashSet<GameObject> splitCrossings) {
            if (root == null || kind != ComplexKind.GradeCrossingSetup) return null;
            if (splitCrossings != null && splitCrossings.Contains(root)) return null;
            if (!crossingObjects.TryGetValue(root, out var candidates)) return null;
            for (var c = 0; c < candidates.Count; c++) {
                if (candidates[c].Position.Count == 3) return candidates[c];
            }
            return null;
        }
    }

    // One complex of world selection rows: the objects that move and are chosen together in the world.
    internal sealed class SceneComplex {
        internal SceneComplex(
            GameObject anchor, ComplexKind kind, IReadOnlyList<(SceneObservation, bool, bool)> members, SceneObservation wholeCrossing) {
            Anchor = anchor;
            Kind = kind;
            Members = members;
            WholeCrossing = wholeCrossing;
        }

        internal GameObject Anchor { get; }
        internal ComplexKind Kind { get; }
        internal IReadOnlyList<(SceneObservation Row, bool Stands, bool ChoiceRoot)> Members { get; }
        internal SceneObservation WholeCrossing { get; }
    }
}
