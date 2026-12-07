// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Runtime {
    // New game reads spawn points before world-load apply (ApplyNewGameSetup), so a fixed placement of a map spawn
    // point applies early. Everything else waits for the world to load without recording a failure yet.
    internal static class EarlySpawnCheck {
        // unavailable says why a spawn point modification has to wait; it stays null for any other modification.
        internal static bool AppliesEarly(PatchEngine engine, string id, JObject entry, out string unavailable) {
            unavailable = null;
            Modification parsed;
            try {
                parsed = ModificationParser.Parse(entry, null, id);
            } catch (InvalidOperationException) {
                return false;
            }
            // Duplicated spawns stay below map priorities, so new games never start at them.
            if (parsed.Source != null || !IsSpawnPoint(parsed.Identity)) return false;
            if (NeedsLoadedWorld(parsed)) {
                unavailable = $"Modification {id} must wait for the world to load because it has dependencies, following placement, "
                    + "or relationships.";
                return false;
            }
            try {
                var matches = engine.Matches(parsed.Identity);
                if (TargetResolution.Unresolved(matches) != null) {
                    throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
                }
                if (engine.Guards.IsUnsafe(matches[0])) {
                    throw new InvalidOperationException("The patcher couldn't verify cleanup for this object.");
                }
                engine.Scene.Preflight(matches[0]);
                return true;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e);
                unavailable = $"A prerequisite for placing spawn points before the new game starts is unavailable: {reason}";
                return false;
            }
        }

        static bool IsSpawnPoint(TargetIdentity identity) =>
            identity.Component == SpawnPoints.Component && (identity.Structure == null || identity.Structure == SpawnPoints.Structure);

        static bool NeedsLoadedWorld(Modification parsed) {
            var state = parsed.State;
            var relates = state.Marker != null || state.Coverage != null || state.CrossingBell != null || state.Segments != null;
            var setsMore = state.Starter != null || state.MarkerId != null || state.PadLength != null;
            return parsed.Dependencies.Length != 0 || state.Placement?.Following != null || relates || setsMore;
        }
    }
}
