// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Keeps the last classification of the loaded world and answers the verdict queries from it, reading it again when
    // the World signature changes.
    internal static class SceneVerdicts {
        // The last classification. Forget makes it stale; the queries that don't refresh keep reading it until the next one.
        static WorldClassification classified = WorldClassification.Empty;
        static bool classifiedCurrent;
        static int classifiedFrame = -1;
        static readonly WorldSignature signature = new WorldSignature();
        static ClassificationEvidence evidence;
        static readonly Func<IHierarchyNode, Transform> evidenceTransform = node => (UnpatchedState.Live(node) as HierarchyNode)?.Transform;

        // The last classification as it stands, without reading it again.
        internal static WorldClassification Classified => classified;

        internal static HierarchyNode Facts(GameObject go) => new HierarchyNode(go.transform, classified.Driven);
        internal static IHierarchyNode ClassificationFacts(GameObject go) => go == null ? null : Facts(go);

        internal static ISceneEvidence Evidence => evidence;

        // Reads the classification evidence of this load attempt one part per step, so the first stepped scan doesn't read
        // the whole track in the frame that classifies the scene. A failure leaves the reading to Verdicts, which reports it.
        internal static IEnumerable<object> PrepareEvidence() {
            if (evidence != null && evidence.Current) yield break;
            var reading = new ClassificationEvidence(evidenceTransform, inSteps: true);
            using (var steps = reading.Steps().GetEnumerator()) {
                while (true) {
                    try {
                        if (!steps.MoveNext()) break;
                    } catch (Exception e) when (!(e is OutOfMemoryException)) {
                        yield break;
                    }
                    yield return null;
                }
            }
            if (evidence == null || !evidence.Current) evidence = reading;
        }

        // One evidence read per load attempt.
        static ClassificationEvidence CurrentEvidence() {
            if (evidence == null || !evidence.Current) evidence = new ClassificationEvidence(evidenceTransform);
            return evidence;
        }

        // Whether the verdicts were read since the last invalidation; a stepped scan reads them in a step of their own first.
        internal static bool VerdictsRead => classifiedCurrent;

        // Makes the verdicts stale, so the next query compares the World signature again.
        internal static void Forget() {
            classifiedCurrent = false;
            signature.Forget();
        }

        // The verdict of each top scene object below the loaded World roots, classified again when the World signature changes.
        internal static IReadOnlyDictionary<GameObject, SceneObjectVerdict> Verdicts() {
            // Per-frame verdict cache.
            if (classifiedCurrent && classifiedFrame == Time.frameCount) return classified.Verdicts;
            classifiedFrame = Time.frameCount;
            var loaded = signature.Read(classified.Driven);
            if (classifiedCurrent) {
                if (signature.Matches(loaded.Hash)) return classified.Verdicts;
                signature.LogChangedCategories();
            }
            signature.KeepCategories();
            classified = WorldClassification.Read(loaded.Worlds, CurrentEvidence);
            signature.Classified(loaded.Hash);
            classifiedCurrent = true;
            return classified.Verdicts;
        }

        internal static IReadOnlyDictionary<GameObject, PartVerdict> PartVerdicts() {
            Verdicts();
            return classified.Parts;
        }

        internal static ISet<string> SharedCrossingNames() {
            Verdicts();
            return classified.SharedCrossingNames;
        }

        internal static bool HoldsToggles(GameObject root) {
            if (root == null) return false;
            Verdicts();
            return classified.ToggleRoots.Contains(root);
        }

        internal static SceneObjectVerdict VerdictOf(GameObject go) =>
            go != null && Verdicts().TryGetValue(go, out var verdict) ? verdict : null;

        internal static PartVerdict PartVerdictOf(GameObject go) {
            if (go == null) return null;
            Verdicts();
            return classified.Parts.TryGetValue(go, out var verdict) ? verdict : null;
        }

        internal static bool IsPart(GameObject go) => PartVerdictOf(go)?.Disposition == PartDisposition.Part;

        internal static IEnumerable<GameObject> Parts() {
            return PartVerdicts()
                .Where(pair => pair.Key != null && pair.Value.Disposition == PartDisposition.Part)
                .Select(pair => pair.Key)
                .ToArray();
        }

        internal static bool ResolvesGroup(GameObject go) =>
            SceneObjectRefusals.ResolvesGroup(VerdictOf(go)) || PartVerdictOf(go)?.FormerBridgeGroup == true;

        internal static bool ResolvesPart(GameObject go) => SceneObjectRefusals.Resolves(PartVerdictOf(go), VerdictOf(go));

        internal static GameObject TopObjectOf(GameObject part) {
            if (part == null) return null;
            var current = Verdicts();
            for (var t = part.transform.parent; t != null; t = t.parent) {
                var isGroup = current.TryGetValue(t.gameObject, out var verdict) && verdict?.Disposition == GroupDisposition.Group;
                if (isGroup) return t.gameObject;
            }
            return null;
        }

        // Multiple crossbucks can share a path (e.g. Old River Rd); keyed with pad marker ID.
        internal static IReadOnlyList<KeyValuePair<object, string>> Crossbucks(string scene, string path) {
            return SceneHierarchy.LoadedAt(scene, path)
                .Where(g => SceneHierarchy.Loaded(g) && IsGroupCrossbuck(VerdictOf(g)))
                .Select(g => new KeyValuePair<object, string>(g, VerdictOf(g).PadMarkerId))
                .ToArray();
        }

        static bool IsGroupCrossbuck(SceneObjectVerdict verdict) =>
            verdict != null && verdict.Disposition == GroupDisposition.Group && verdict.Crossbuck;

        // PadMarkerId is only set on targets sharing a path with other crossbucks.
        internal static string TargetPadMarkerId(GameObject go) {
            var verdict = VerdictOf(go);
            if (verdict == null || !verdict.Crossbuck) return null;
            var sharesPath = Crossbucks(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count >= 2;
            return sharesPath ? verdict.PadMarkerId : null;
        }

        // True if t or an ancestor (below root) is animated at runtime.
        internal static bool MovesWhileRunning(Transform t) => Animated(t, null);

        internal static bool Animated(Transform part, Transform root) {
            var driven = classified.Driven;
            if (driven.Count == 0) return false;
            for (var t = part; t != null && t != root; t = t.parent) {
                if (driven.Contains(t)) return true;
            }
            return false;
        }
    }
}
