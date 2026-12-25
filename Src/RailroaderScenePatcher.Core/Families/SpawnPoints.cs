// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public static class SpawnPoints
{
    public const string Component = "Character.SpawnPoint",
        Structure = "spawn-point-v1",
        RequiredVersion = VersionRequirement.Delivery;
    public const string Operations =
        "Move, rotate, enable, or disable this spawn point. Edit native spawns in the map data under Spawns in the Map Editor.";
    public const string Dependency =
        "Player start, rescue, and teleport use this spawn point's position when they run. The game offers active spawn points. A start setup can use this one even when it's disabled.";
    const string Group = "Spawn point",
        NameKey = "name",
        PriorityKey = "priority",
        SetupGroup = "Start",
        SetupKey = "setup";

    public static ObservedBinding NameBinding(string name) => ObservedBinding.Of(Group, (NameKey, name));

    public static ObservedBinding PriorityBinding(int priority) =>
        ObservedBinding.Of(Group, (PriorityKey, priority.ToString(CultureInfo.InvariantCulture)));

    public static ObservedBinding? SetupBinding(string identifier) =>
        String.IsNullOrWhiteSpace(identifier) ? null : ObservedBinding.Of(SetupGroup, (SetupKey, identifier));

    static IEnumerable<string> Values(IEnumerable<ObservedBinding> bindings, string group, string key) =>
        bindings
            .Where(binding => binding.Group == group)
            .SelectMany(binding => binding.Values)
            .Where(value => value.Key == key)
            .Select(value => value.Value);

    public static string? TeleportName(SceneObservation entry)
    {
        if (entry == null || entry.FamilyId != FamilyId.SpawnPoint || !ModObjects.IsRootPath(entry.Identity.Path))
            return null;
        var name = Name(entry.OtherBindings);
        return String.IsNullOrEmpty(name) || name == ModObjects.NameOf(entry.Identity.Path) ? null : name;
    }

    static int? Priority(IEnumerable<ObservedBinding> bindings) =>
        Int32.TryParse(
            Values(bindings, Group, PriorityKey).FirstOrDefault(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var value
        )
            ? value
            : (int?)null;

    public static SpawnRank Rank(
        SceneObservation selected,
        IEnumerable<SceneObservation>? entries,
        Func<SceneObservation, (string Name, string? Place)> listedName
    )
    {
        if (selected == null)
            throw new ArgumentNullException(nameof(selected));
        if (!selected.Active)
            return SpawnRank.Inactive;
        var priority = Priority(selected.OtherBindings);
        if (priority == null || entries == null)
            return SpawnRank.Alone;
        var others = entries
            .Where(entry =>
                entry != null
                && entry.FamilyId == FamilyId.SpawnPoint
                && entry.Active
                && !ReferenceEquals(entry, selected)
                && entry.Identity.Path != selected.Identity.Path
            )
            .Select(entry => (Entry: entry, Priority: Priority(entry.OtherBindings)))
            .ToArray();
        return new SpawnRank(
            true,
            others.Count(other => other.Priority == priority),
            others.Count(other => other.Priority > priority),
            others.Count(other => other.Priority == null)
        )
        {
            Teleport = Teleport(selected, priority.Value, others, listedName),
        };
    }

    static string? Teleport(
        SceneObservation selected,
        int priority,
        IEnumerable<(SceneObservation Entry, int? Priority)> others,
        Func<SceneObservation, (string Name, string? Place)> listedName
    )
    {
        if (Name(selected.OtherBindings) is not { } name)
            return null;
        var comparer = CultureInfo.CurrentCulture.CompareInfo;
        var namesakes = others
            .Where(other => comparer.Compare(Name(other.Entry.OtherBindings), name, CompareOptions.IgnoreCase) == 0)
            .ToArray();
        var highest = Math.Max(priority, namesakes.Max(other => other.Priority) ?? priority);
        var rivals = namesakes.Where(other => other.Priority == null || other.Priority == highest).ToArray();
        if (rivals.Length == 0)
            return null;
        var listed = rivals.Select(other => listedName(other.Entry)).ToArray();
        var selectedName = listedName(selected).Name;
        var points = listed
            .Select(other =>
                other.Place != null
                && (other.Name == selectedName || listed.Count(namesake => namesake.Name == other.Name) > 1)
                    ? other.Name + " at " + other.Place
                    : other.Name
            )
            .ToList();
        if (priority == highest)
            points.Insert(0, "this spawn point");
        var last = points[points.Count - 1];
        var start = "the /tp console command with the name " + name;
        return (
                points.Count == 1
                    ? start
                        + " goes to "
                        + last
                        + ", because that active spawn point has the same name and a higher priority."
                    : start
                        + " can go to "
                        + String.Join(", ", points.Take(points.Count - 1))
                        + " or "
                        + last
                        + ". "
                        + (
                            rivals.Any(other => other.Priority == null)
                                ? "These active spawn points have the same name, and the patcher couldn't read every priority. "
                                : "These active spawn points have the same name and the same priority. "
                        )
                        + (points.Count == 2 ? "Either can win." : "Any of them can win.")
            )
            + (
                ModObjects.IsRootPath(selected.Identity.Path)
                    ? " To teleport to this spawn point, set a different teleport name."
                    : ""
            );
    }

    static string? Name(IEnumerable<ObservedBinding> bindings) => Values(bindings, Group, NameKey).FirstOrDefault();

    static string Count(int count, string one) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + one + (count == 1 ? "" : "s");

    public static IReadOnlyList<string> Uses(
        IEnumerable<ObservedBinding> bindings,
        int? nativeSpawns,
        SpawnRank? rank = null
    )
    {
        rank ??= SpawnRank.Alone;
        var active = rank.Active;
        var lines = bindings.ToArray();
        var name = Name(lines) ?? "its object name";
        var priority = Values(lines, Group, PriorityKey).FirstOrDefault();
        var uses = new List<string>();
        if (active && priority != null && rank.HigherPriority == 0 && nativeSpawns.GetValueOrDefault() == 0)
        {
            var hidden = rank.UnreadPriority;
            var start =
                rank.SamePriority > 0
                    ? "a new game without a start setup begins at one of the "
                        + Count(rank.SamePriority + 1, "active spawn point")
                        + " with the highest priority ("
                        + priority
                        + "). The game can choose any of them, including this one."
                        + (
                            hidden > 0
                                ? " The patcher couldn't read the priority of "
                                    + Count(hidden, "other active spawn point")
                                    + ". The game might start there instead."
                                : ""
                        )
                    : "a new game without a start setup begins here, at the active spawn point with the highest priority ("
                        + priority
                        + ")"
                        + (
                            hidden == 0 ? "."
                            : hidden == 1
                                ? ". The patcher couldn't read the priority of one other active spawn point. The game starts here unless that point has a higher priority."
                            : ". The patcher couldn't read the priorities of "
                                + Count(hidden, "other active spawn point")
                                + ". The game starts here unless one of them has a higher priority."
                        );
            uses.Add(
                nativeSpawns == null
                    ? "New game: the map's native spawns couldn't be read. If the map declares none, " + start
                    : "New game: the map declares no native spawns, so " + start
            );
        }
        uses.Add(
            active
                ? "Rescue: the game moves a stuck player to the closest active spawn point."
                : "Rescue: the game moves a stuck player to the closest active spawn point. This spawn point is disabled, so the game skips it."
        );
        uses.Add(
            rank.Teleport != null ? "Teleport: " + rank.Teleport
            : active
                ? "Teleport: the /tp console command lists this spawn point as "
                    + name
                    + " and teleports you to its position."
            : "Teleport: the /tp console command lists only active spawn points. This spawn point is disabled, so the command doesn't list it."
        );
        var setups = Values(lines, SetupGroup, SetupKey).ToArray();
        var disabledToo = " This also applies when this spawn point is disabled.";
        var setupStart =
            "Start setup: a new company game using "
            + String.Join(", ", setups)
            + " starts here when the setup is applied to a company that has no cars and no balance yet";
        uses.Add(
            setups.Length == 0 ? "No start setup names this spawn point."
            : nativeSpawns == null
                ? setupStart
                    + ". The patcher couldn't read the map's native spawns. If the map declares any, the game might start there instead."
                    + disabledToo
            : nativeSpawns > 0
                ? "Start setup: this spawn point is named by "
                    + String.Join(", ", setups)
                    + ". The map declares "
                    + Count(nativeSpawns.Value, "native spawn")
                    + ". It's unclear whether a new company game using this setup starts here or at a native spawn."
            : setupStart + "." + disabledToo
        );
        return uses;
    }
}

public interface ISpawnPointPriorities
{
    IReadOnlyList<int> MapPriorities(string scene);
    int Priority(object spawnPoint);
    void SetPriority(object spawnPoint, int priority);
}

public static class SpawnPointCopies
{
    public const string Unavailable =
        "The patcher can't duplicate this spawn point because it can't read the other spawn points' priorities.";

    public static int Priority(IEnumerable<int> mapPriorities, int sourcePriority)
    {
        var lowest = (mapPriorities ?? Enumerable.Empty<int>()).DefaultIfEmpty(sourcePriority).Min();
        return lowest == Int32.MinValue ? Int32.MinValue : lowest - 1;
    }
}

public sealed class SpawnRank
{
    public static readonly SpawnRank Alone = new SpawnRank(true, 0, 0, 0),
        Inactive = new SpawnRank(false, 0, 0, 0);

    public SpawnRank(bool active, int samePriority, int higherPriority, int unreadPriority)
    {
        Active = active;
        SamePriority = samePriority;
        HigherPriority = higherPriority;
        UnreadPriority = unreadPriority;
    }

    public bool Active { get; }
    public int SamePriority { get; }
    public int HigherPriority { get; }
    public int UnreadPriority { get; }
    internal string? Teleport { get; set; }
}

public sealed class SpawnPointScene : PlacementTargetHandler<ObjectState>
{
    public SpawnPointScene(ITargetWorld<ObjectState> world, Capability capability, GroundMasks? masks = null)
        : base(world, capability, masks) { }

    public override FamilyId FamilyId => FamilyId.SpawnPoint;

    protected override ObjectState RootOf(ObjectState observation) => observation;

    protected override void PreflightObserved(object target, ObjectState current)
    {
        if (!PlacementMath.IsFinite(current.Placement))
            throw new RefusalException(RefusalCode.State, "The spawn point's map coordinates are unavailable.");
    }

    protected override void VerifyAfterApply(
        object target,
        ObjectState before,
        Placement? expectedPlacement,
        bool expectedActive,
        ObjectState after
    )
    {
        if (VerifyRoot(after, expectedPlacement, expectedActive) != null)
            throw new InvalidOperationException("The spawn point's placement or activity didn't match the edit.");
    }
}
