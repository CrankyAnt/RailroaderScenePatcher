// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Scene spawn points (World/POIs); native Map.json spawns are edited in Map Editor.
    public static class SpawnPoints {
        public const string Family = "Spawn point", Component = "Character.SpawnPoint", Structure = "spawn-point-v1", RequiredVersion = VersionRequirement.Delivery;
        public const string Operations = "Move, rotate, enable, or disable this spawn point. Edit native spawns in the map data under Spawns in the Map Editor.";
        public const string Dependency = "Player start, rescue, and teleport read this spawn point's placement when they run. Only active spawn points are offered. A start setup reads it even when it's disabled.";
        const string NamePrefix = "Spawn point name=", PriorityPrefix = "Spawn point priority=", SetupPrefix = "Start setup=", SetupsUnreadPrefix = "Start setups unread=";
        public static string NameBinding(string name) => NamePrefix + name;
        public static string PriorityBinding(int priority) => PriorityPrefix + priority.ToString(CultureInfo.InvariantCulture);
        public static string SetupBinding(string identifier) => String.IsNullOrWhiteSpace(identifier) ? null : SetupPrefix + identifier;
        public static string SetupsUnreadBinding(string reason) => SetupsUnreadPrefix + reason;
        static IEnumerable<string> After(IEnumerable<string> lines, string prefix) =>
            (lines ?? Enumerable.Empty<string>()).Where(line => line != null && line.StartsWith(prefix, StringComparison.Ordinal)).Select(line => line.Substring(prefix.Length));
        public static string TeleportName(SceneObservation entry) {
            if (entry == null || entry.Family != Family || !ModObjects.IsPath(entry.Identity.Path)) return null;
            var name = After(entry.Bindings, NamePrefix).FirstOrDefault();
            return String.IsNullOrEmpty(name) || name == ModObjects.NameOf(entry.Identity.Path) ? null : name;
        }
        public static int? Priority(IEnumerable<string> bindings) =>
            Int32.TryParse(After(bindings, PriorityPrefix).FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;
        public static SpawnRank Rank(SceneObservation selected, IEnumerable<SceneObservation> entries) {
            if (selected == null) throw new ArgumentNullException(nameof(selected));
            if (!selected.Active) return SpawnRank.Inactive;
            var priority = Priority(selected.Bindings);
            if (priority == null || entries == null) return SpawnRank.Alone;
            var others = entries.Where(entry => entry != null && entry.Family == Family && entry.Active && !ReferenceEquals(entry, selected) && entry.Identity.Path != selected.Identity.Path)
                .Select(entry => Priority(entry.Bindings)).ToArray();
            return new SpawnRank(true, others.Count(other => other == priority), others.Count(other => other > priority), others.Count(other => other == null));
        }
        static string Count(int count, string one) => count.ToString(CultureInfo.InvariantCulture) + " " + one + (count == 1 ? "" : "s");
        public static IReadOnlyList<string> Uses(IEnumerable<string> bindings, int? nativeSpawns, SpawnRank rank = null) {
            rank = rank ?? SpawnRank.Alone;
            var active = rank.Active;
            var lines = bindings?.ToArray() ?? new string[0];
            var name = After(lines, NamePrefix).FirstOrDefault() ?? "its object name";
            var priority = After(lines, PriorityPrefix).FirstOrDefault();
            var uses = new List<string>();
            if (active && priority != null && rank.HigherPriority == 0 && nativeSpawns.GetValueOrDefault() == 0) {
                var hidden = rank.UnreadPriority;
                var start = rank.SamePriority > 0
                    ? "a new game without a start setup is expected to start at one of the " + Count(rank.SamePriority + 1, "active spawn point") + " with the highest priority (" + priority + "), this one among them. Which one isn't fixed."
                        + (hidden > 0 ? " The priority of " + Count(hidden, "other active spawn point") + " couldn't be read, so the game might start there instead." : "")
                    : "a new game without a start setup is expected to start here, at the active spawn point with the highest priority (" + priority + ")"
                        + (hidden == 0 ? "." : hidden == 1 ? ", unless the other active spawn point whose priority couldn't be read has a higher one."
                            : ", unless one of the " + Count(hidden, "other active spawn point") + " whose priority couldn't be read has a higher one.");
                uses.Add(nativeSpawns == null ? "New game: the map's native spawns couldn't be read. If the map declares none, " + start
                    : "New game: the map declares no native spawns, so " + start);
            }
            uses.Add(active ? "Rescue: a stuck player is expected to be moved to the closest active spawn point."
                : "Rescue: a stuck player is expected to be moved to the closest active spawn point. This spawn point is disabled, so the game is expected to skip it.");
            uses.Add(active ? "Teleport: the /tp console command is expected to list this spawn point as " + name + " and teleport you to its position."
                : "Teleport: the /tp console command lists only active spawn points. This spawn point is disabled, so the command isn't expected to list it.");
            var unread = After(lines, SetupsUnreadPrefix).FirstOrDefault();
            var setups = After(lines, SetupPrefix).ToArray();
            var disabledToo = " This also applies when this spawn point is disabled.";
            var setupStart = "Start setup: a new company game using " + String.Join(", ", setups) + " is expected to start here when the setup is applied to a company that has no cars and no balance yet";
            uses.Add(unread != null ? "Start setup: the start setups couldn't be read. Reason: " + unread + "."
                : setups.Length == 0 ? "No start setup names this spawn point."
                : nativeSpawns == null ? setupStart + ". The map's native spawns couldn't be read; if the map declares any, the game might start there instead." + disabledToo
                : nativeSpawns > 0 ? "Start setup: named by " + String.Join(", ", setups) + ". The map declares " + Count(nativeSpawns.Value, "native spawn")
                    + ", so it isn't known whether a new company game using this setup starts here or at a native spawn."
                : setupStart + "." + disabledToo);
            return uses;
        }
    }

    // Duplicated spawn points take priority below all map spawns so they never override New Game start or /tp order.
    public interface ISpawnPointPriorities {
        // Excludes mod objects.
        IReadOnlyList<int> MapPriorities(string scene);
        int Priority(object spawnPoint);
        void SetPriority(object spawnPoint, int priority);
    }

    public static class SpawnPointCopies {
        public const string Unavailable = "The patcher can't build the duplicated spawn point because it can't read the priorities of the map's spawn points.";
        public static int Priority(IEnumerable<int> mapPriorities, int sourcePriority) {
            var lowest = (mapPriorities ?? Enumerable.Empty<int>()).DefaultIfEmpty(sourcePriority).Min();
            return lowest == Int32.MinValue ? Int32.MinValue : lowest - 1;
        }
    }

    public sealed class SpawnRank {
        public static readonly SpawnRank Alone = new SpawnRank(true, 0, 0, 0), Inactive = new SpawnRank(false, 0, 0, 0);
        public SpawnRank(bool active, int samePriority, int higherPriority, int unreadPriority) {
            Active = active; SamePriority = samePriority; HigherPriority = higherPriority; UnreadPriority = unreadPriority;
        }
        public bool Active { get; }
        public int SamePriority { get; }
        public int HigherPriority { get; }
        public int UnreadPriority { get; }
    }

    // Game reads spawn transform on demand, so no collider or culling updates are needed.
    public sealed class SpawnPointScene : PlacementTargetHandler<ObjectState> {
        public SpawnPointScene(ITargetWorld<ObjectState> world, Capability capability, GroundMasks masks = null)
            : base(world, capability, masks) { }

        protected override string ComponentType => SpawnPoints.Component;
        protected override string StructureId => SpawnPoints.Structure;
        protected override string MinimumVersion => SpawnPoints.RequiredVersion;
        protected override ObjectState RootOf(ObjectState observation) => observation;

        protected override void PreflightObserved(object target, ObjectState current) {
            if (!PlacementMath.IsFinite(current.Placement))
                throw new RefusalException(RefusalCode.State, "The spawn point's map coordinates are unavailable.");
        }

        protected override void VerifyAfterApply(object target, ObjectState before, Placement expectedPlacement, bool expectedActive, ObjectState after) {
            if (VerifyRoot(after, expectedPlacement, expectedActive) != null)
                throw new InvalidOperationException("Applied spawn point placement or activity did not verify.");
        }
    }
}
