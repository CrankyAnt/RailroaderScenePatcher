// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // The mods that changed each resolved object in one world; a second mod on the same object raises one overlap notice.
    internal sealed class OverlapContributions {
        sealed class Contribution {
            internal string Key;
            internal TargetIdentity Target;
            internal readonly List<LoadedMod> Mods = new List<LoadedMod>();
        }

        readonly Dictionary<object, Contribution> contributions = new Dictionary<object, Contribution>(ByIdentity.Instance);
        readonly HashSet<string> noticed = new HashSet<string>(StringComparer.Ordinal);

        // Only uniquely resolved targets carry ResolvedTarget, so ambiguous/missing targets never trigger overlap notices.
        internal void Observe(LoadedMod mod, ScenePatchFileResult result, IOverlapNotices notices) {
            Exception fault = null;
            foreach (var outcome in result.Outcomes.Values) {
                if (outcome.ResolvedTarget == null || outcome.Target == null) continue;
                if (!contributions.TryGetValue(outcome.ResolvedTarget, out var contribution)) {
                    contribution = new Contribution { Target = outcome.Target, Key = "overlap/" + contributions.Count };
                    contributions.Add(outcome.ResolvedTarget, contribution);
                }
                if (contribution.Mods.Any(p => p.Source.Identifier == mod.Source.Identifier)) continue;
                contribution.Mods.Add(mod);
                if (contribution.Mods.Count < 2 || notices == null) continue;
                var signature = contribution.Key + "/" + String.Join("\n", contribution.Mods.Select(p => p.Source.Identifier));
                if (noticed.Contains(signature)) continue;
                try {
                    notices.Notice(new OverlapNotice(contribution.Key, contribution.Target, contribution.Mods.ToArray()));
                    noticed.Add(signature);
                } catch (Exception e) {
                    fault = fault ?? e;
                }
            }
            if (fault != null) throw fault;
        }
    }
}
