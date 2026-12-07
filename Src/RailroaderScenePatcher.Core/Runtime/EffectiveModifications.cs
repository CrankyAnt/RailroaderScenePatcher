// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Which modifications of a scene patch file take effect: the parseable ones with non-shared addition IDs whose
    // dependencies took effect. Diagnostics share these rules so they match execution.
    internal sealed class EffectiveModifications {
        readonly PatchEngine engine;
        readonly SortedDictionary<string, JObject> entries;
        readonly string owner;
        readonly HashSet<string> shared;
        // Per modification ID: the modification when it takes effect, null when it does not.
        readonly Dictionary<string, Modification> effective = new Dictionary<string, Modification>(StringComparer.Ordinal);
        readonly List<Modification> order = new List<Modification>();
        readonly Dictionary<Modification, object> targets = new Dictionary<Modification, object>();
        readonly HashSet<string> visiting = new HashSet<string>();

        // owner scopes mod-object marks and addition IDs to the scene patch file that supplies the modifications.
        internal EffectiveModifications(PatchEngine engine, JObject modifications, string owner = "") {
            this.engine = engine;
            this.owner = owner;
            entries = ModificationParser.Entries(modifications);
            shared = SharedAdditions.Among(entries.Values);
        }

        // The modifications that take effect on the target, each after the modifications it depends on.
        internal IReadOnlyList<Modification> For(object target) {
            foreach (var id in entries.Keys) Effective(id);
            return order
                .Where(modification => ReferenceEquals(targets[modification], target))
                .ToList();
        }

        Modification Effective(string id) {
            if (effective.TryGetValue(id, out var known)) return known;
            Modification result = null;
            // An ID that is already being visited closes a dependency cycle and takes no effect.
            if (visiting.Add(id)) {
                try {
                    result = Resolved(id);
                } catch (InvalidOperationException) {
                    // An entry that cannot be parsed, resolved or placed takes no effect; the apply pass reports why.
                }
                visiting.Remove(id);
            }
            effective[id] = result;
            return result;
        }

        Modification Resolved(string id) {
            var parsed = ModificationParser.Parse(entries[id], owner, id);
            if (SharedAdditions.IdsOf(entries[id]).Any(shared.Contains)) return null;
            if (!parsed.Dependencies.All(TakesEffect)) return null;
            var target = engine.ResolveUnique(parsed.Identity);
            engine.CheckModificationPlacement(target, parsed);
            targets[parsed] = target;
            order.Add(parsed);
            return parsed;
        }

        bool TakesEffect(string id) => entries.ContainsKey(id) && Effective(id) != null;

        // Why the modification takes no effect because of its dependencies; null when they are no reason.
        internal string IneffectiveReason(string key) {
            if (!entries.ContainsKey(key)) return null;
            return DependencyProblem(key, new List<string>());
        }

        // Walks dependsOn recursively to catch missing keys, cycles, and failing prerequisites.
        string DependencyProblem(string id, List<string> chain) {
            chain.Add(id);
            try {
                string[] dependencies;
                try {
                    dependencies = ModificationParser.Dependencies(entries[id]);
                } catch (InvalidOperationException) {
                    return $"the dependsOn of modification {id} must list modification IDs";
                }
                foreach (var dependency in dependencies) {
                    var problem = ProblemWith(dependency, chain);
                    if (problem != null) return problem;
                }
                return null;
            } finally {
                chain.RemoveAt(chain.Count - 1);
            }
        }

        string ProblemWith(string dependency, List<string> chain) {
            var loop = chain.IndexOf(dependency);
            if (loop >= 0) {
                var cycle = String.Join(" -> ", chain.Skip(loop).Concat(new[] { dependency }));
                return $"its dependencies form the cycle {cycle}";
            }
            if (!entries.ContainsKey(dependency)) return $"dependency {dependency} is missing from the scene patch file";
            var failure = DependencyFailure(dependency);
            if (failure != null) return $"dependency {dependency} didn't apply ({ScenePatchFile.Sentence(failure)})";
            return DependencyProblem(dependency, chain);
        }

        string DependencyFailure(string id) {
            try {
                var parsed = ModificationParser.Parse(entries[id], owner, id);
                var addition = SharedAdditions.IdsOf(entries[id]).FirstOrDefault(shared.Contains);
                if (addition != null) return SharedAdditions.Problem(addition);
                engine.CheckModificationPlacement(engine.ResolveUnique(parsed.Identity), parsed);
                return null;
            } catch (InvalidOperationException e) {
                return PatcherLog.Reason(e);
            }
        }
    }
}
