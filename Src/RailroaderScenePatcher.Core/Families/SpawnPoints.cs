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
        public const string Family = "Spawn point", Component = "Character.SpawnPoint", Structure = "spawn-point-v1";
        public const string RequiredVersion = VersionRequirement.Delivery;
        public const string Operations =
            "Move, rotate, enable, or disable this spawn point. Edit native spawns in the map data under Spawns in the Map Editor.";
        public const string Dependency = "Player start, rescue, and teleport use this spawn point's position when they run."
            + " The game offers active spawn points. A start setup can use this one even when it's disabled.";
        const string NamePrefix = "Spawn point name=", PriorityPrefix = "Spawn point priority=";
        const string SetupPrefix = "Start setup=", SetupsUnreadPrefix = "Start setups unread=";
        const string OtherActive = "other active spawn point", DisabledToo = " This also applies when this spawn point is disabled.";
        public static string NameBinding(string name) => NamePrefix + name;
        public static string PriorityBinding(int priority) => PriorityPrefix + priority.ToString(CultureInfo.InvariantCulture);
        public static string SetupBinding(string identifier) => String.IsNullOrWhiteSpace(identifier) ? null : SetupPrefix + identifier;
        public static string SetupsUnreadBinding(string reason) => SetupsUnreadPrefix + reason;
        static IEnumerable<string> After(IEnumerable<string> lines, string prefix) => (lines ?? Enumerable.Empty<string>())
            .Where(line => line != null && line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line.Substring(prefix.Length));
        public static string TeleportName(SceneObservation entry) {
            if (entry == null || entry.Family != Family || !ModObjects.IsPath(entry.Identity.Path)) return null;
            var name = After(entry.Bindings, NamePrefix).FirstOrDefault();
            return String.IsNullOrEmpty(name) || name == ModObjects.NameOf(entry.Identity.Path) ? null : name;
        }
        public static int? Priority(IEnumerable<string> bindings) {
            var text = After(bindings, PriorityPrefix).FirstOrDefault();
            return Int32.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;
        }
        public static SpawnRank Rank(SceneObservation selected, IEnumerable<SceneObservation> entries) {
            if (selected == null) throw new ArgumentNullException(nameof(selected));
            if (!selected.Active) return SpawnRank.Inactive;
            var priority = Priority(selected.Bindings);
            if (priority == null || entries == null) return SpawnRank.Alone;
            var others = entries
                .Where(entry => entry != null && entry.Family == Family && entry.Active)
                .Where(entry => !ReferenceEquals(entry, selected) && entry.Identity.Path != selected.Identity.Path)
                .Select(entry => Priority(entry.Bindings))
                .ToArray();
            return new SpawnRank(true, others.Count(o => o == priority), others.Count(o => o > priority), others.Count(o => o == null));
        }
        static string Count(int count, string one) => $"{count.ToString(CultureInfo.InvariantCulture)} {one}{(count == 1 ? "" : "s")}";
        public static IReadOnlyList<string> Uses(IEnumerable<string> bindings, int? nativeSpawns, SpawnRank rank = null) {
            rank = rank ?? SpawnRank.Alone;
            var active = rank.Active;
            var lines = bindings?.ToArray() ?? new string[0];
            var name = After(lines, NamePrefix).FirstOrDefault() ?? "its object name";
            var priority = After(lines, PriorityPrefix).FirstOrDefault();
            var uses = new List<string>();
            if (active && priority != null && rank.HigherPriority == 0 && nativeSpawns.GetValueOrDefault() == 0) {
                var start = NewGameStart(rank, priority);
                uses.Add(nativeSpawns == null ? "New game: the map's native spawns couldn't be read. If the map declares none, " + start
                    : "New game: the map declares no native spawns, so " + start);
            }
            const string rescue = "Rescue: the game moves a stuck player to the closest active spawn point.";
            uses.Add(active ? rescue : rescue + " This spawn point is disabled, so the game skips it.");
            uses.Add(active ? $"Teleport: the /tp console command lists this spawn point as {name} and teleports you to its position."
                : "Teleport: the /tp console command lists only active spawn points."
                    + " This spawn point is disabled, so the command doesn't list it.");
            uses.Add(SetupUse(After(lines, SetupsUnreadPrefix).FirstOrDefault(), After(lines, SetupPrefix).ToArray(), nativeSpawns));
            return uses;
        }
        static string NewGameStart(SpawnRank rank, string priority) {
            var hidden = rank.UnreadPriority;
            if (rank.SamePriority > 0) {
                var shared = $"a new game without a start setup starts at one of the {Count(rank.SamePriority + 1, "active spawn point")}"
                    + $" with the highest priority ({priority}), including this one. The game can choose any of them.";
                if (hidden <= 0) return shared;
                return shared + $" The priority of {Count(hidden, OtherActive)} couldn't be read, so the game might start there instead.";
            }
            var start = $"a new game without a start setup starts here, at the active spawn point with the highest priority ({priority})";
            return hidden switch {
                0 => start + ".",
                1 => start + ", unless the other active spawn point whose priority couldn't be read has a higher one.",
                _ => start + $", unless one of the {Count(hidden, OtherActive)} whose priority couldn't be read has a higher one.",
            };
        }
        static string SetupUse(string unread, string[] setups, int? nativeSpawns) {
            if (unread != null) return $"Start setup: the patcher couldn't read the start setups. Reason: {unread}.";
            if (setups.Length == 0) return "No start setup names this spawn point.";
            var startsHere = $"Start setup: a new company game using {String.Join(", ", setups)} starts here"
                + " when the setup is applied to a company that has no cars and no balance yet";
            if (nativeSpawns == null) {
                return startsHere + ". The map's native spawns couldn't be read;"
                    + " if the map declares any, the game might start there instead." + DisabledToo;
            }
            if (nativeSpawns > 0) {
                return $"Start setup: named by {String.Join(", ", setups)}. The map declares {Count(nativeSpawns.Value, "native spawn")},"
                    + " so it isn't known whether a new company game using this setup starts here or at a native spawn.";
            }
            return startsHere + "." + DisabledToo;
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
        public const string Unavailable =
            "The patcher can't duplicate this spawn point because it can't read the other spawn points' priorities.";
        public static int Priority(IEnumerable<int> mapPriorities, int sourcePriority) {
            var lowest = (mapPriorities ?? Enumerable.Empty<int>()).DefaultIfEmpty(sourcePriority).Min();
            return lowest == Int32.MinValue ? Int32.MinValue : lowest - 1;
        }
    }

    public sealed class SpawnRank {
        public static readonly SpawnRank Alone = new SpawnRank(true, 0, 0, 0), Inactive = new SpawnRank(false, 0, 0, 0);
        public SpawnRank(bool active, int samePriority, int higherPriority, int unreadPriority) {
            Active = active;
            SamePriority = samePriority;
            HigherPriority = higherPriority;
            UnreadPriority = unreadPriority;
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

        public override FamilyId FamilyId => FamilyId.SpawnPoint;
        protected override ObjectState RootOf(ObjectState observation) => observation;

        protected override void PreflightObserved(object target, ObjectState current) {
            if (!PlacementMath.IsFinite(current.Placement))
                throw new RefusalException(RefusalCode.State, "The spawn point's map coordinates are unavailable.");
        }

        protected override void VerifyAfterApply(
            object target, ObjectState before, Placement expectedPlacement, bool expectedActive, ObjectState after) {
            if (VerifyRoot(after, expectedPlacement, expectedActive) != null)
                throw new InvalidOperationException("The spawn point's placement or activity didn't match the edit.");
        }
    }
}
