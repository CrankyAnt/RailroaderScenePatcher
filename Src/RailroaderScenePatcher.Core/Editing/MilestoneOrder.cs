// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class OpenedBy(params IReadOnlyCollection<string>[] milestones)
{
    internal bool Holds(HashSet<string> completed) => milestones.All(any => any.Any(completed.Contains));
}

public sealed class MilestoneNeeds(
    string id,
    IReadOnlyList<string> prerequisites,
    IReadOnlyCollection<string>? connectingGroups = null
)
{
    internal string Id { get; } = id;
    internal IReadOnlyList<string> Prerequisites { get; } = prerequisites;
    internal IReadOnlyCollection<string>? ConnectingGroups { get; } = connectingGroups;
}

public sealed class MilestoneMap(
    IReadOnlyList<MilestoneNeeds> milestones,
    IReadOnlyDictionary<string, OpenedBy> trackGroups,
    IReadOnlyList<(string Id, string Group, string NodeA, string NodeB)> segments,
    IReadOnlyList<IReadOnlyCollection<string>> turntables,
    IReadOnlyList<(IReadOnlyCollection<string> Segments, OpenedBy Opened)> interchanges
)
{
    internal IReadOnlyList<MilestoneNeeds> Milestones { get; } = milestones;
    internal IReadOnlyDictionary<string, OpenedBy> TrackGroups { get; } = trackGroups;
    internal IReadOnlyList<(string Id, string Group, string NodeA, string NodeB)> Segments { get; } = segments;
    internal IReadOnlyList<IReadOnlyCollection<string>> Turntables { get; } = turntables;
    internal IReadOnlyList<(IReadOnlyCollection<string> Segments, OpenedBy Opened)> Interchanges { get; } =
        interchanges;
}

public sealed class MilestoneOrder
{
    sealed class Stretch(string group, OpenedBy? opened)
    {
        internal string Group { get; } = group;
        internal HashSet<Stretch> Neighbors { get; } = new();
        internal HashSet<Stretch> AcrossTurntable { get; } = new();

        internal bool IsOpen(HashSet<string> completed) => opened?.Holds(completed) != false;
    }

    readonly MilestoneMap map;
    readonly Dictionary<string, Stretch> stretches = new(StringComparer.Ordinal);
    readonly Dictionary<string, Stretch[]?> neighbors;
    readonly Dictionary<string, IReadOnlyList<string>> prerequisites;
    readonly Dictionary<string, HashSet<string>> required;

    public MilestoneOrder(MilestoneMap map)
    {
        this.map = map;
        prerequisites = map.Milestones.ToDictionary(milestone => milestone.Id, milestone => milestone.Prerequisites);
        required = map.Milestones.ToDictionary(
            milestone => milestone.Id,
            _ => new HashSet<string>(StringComparer.Ordinal)
        );
        JoinTrack();
        neighbors = map.Milestones.ToDictionary(
            milestone => milestone.Id,
            milestone => milestone.ConnectingGroups is { } groups ? NeighborsOf(groups) : null
        );
        var completable = Completable(without: null);
        foreach (var other in map.Milestones)
        foreach (var milestone in completable.Except(Completable(other.Id)).Where(id => id != other.Id))
            required[milestone].Add(other.Id);
        foreach (var milestone in map.Milestones.Where(milestone => !completable.Contains(milestone.Id)))
            AddPrerequisites(milestone.Id, required[milestone.Id]);
    }

    internal IEnumerable<string> Milestones => required.Keys;

    public IReadOnlyCollection<string> Requires(string milestone) => required[milestone];

    public IReadOnlyCollection<string> DirectlyRequires(string milestone) =>
        required[milestone]
            .Where(other =>
                prerequisites[milestone].Contains(other)
                || !required[milestone].Any(between => required[between].Contains(other))
            )
            .ToArray();

    public IReadOnlyCollection<string> DirectlyRequiredBy(string milestone) =>
        required.Keys.Where(later => DirectlyRequires(later).Contains(milestone)).ToArray();

    void AddPrerequisites(string milestone, HashSet<string> found)
    {
        foreach (var prerequisite in prerequisites[milestone].Where(found.Add))
        {
            AddPrerequisites(prerequisite, found);
            found.UnionWith(required[prerequisite]);
        }
    }

    void JoinTrack()
    {
        var at = map
            .Segments.SelectMany(segment => new[] { (Node: segment.NodeA, segment), (Node: segment.NodeB, segment) })
            .ToLookup(end => end.Node, end => end.segment, StringComparer.Ordinal);
        foreach (var first in map.Segments.Where(segment => !stretches.ContainsKey(segment.Id)))
        {
            map.TrackGroups.TryGetValue(first.Group, out var opened);
            var stretch = new Stretch(first.Group, opened);
            stretches[first.Id] = stretch;
            var joined = new Stack<(string Id, string Group, string NodeA, string NodeB)>(new[] { first });
            while (joined.Count != 0)
            {
                var segment = joined.Pop();
                foreach (var next in at[segment.NodeA].Concat(at[segment.NodeB]))
                    if (next.Group == first.Group && !stretches.ContainsKey(next.Id))
                    {
                        stretches[next.Id] = stretch;
                        joined.Push(next);
                    }
            }
        }
        foreach (var node in at)
        foreach (var segment in node)
            stretches[segment.Id].Neighbors.UnionWith(node.Select(other => stretches[other.Id]));
        foreach (var turntable in map.Turntables.Select(nodes => nodes.SelectMany(node => at[node]).ToArray()))
        foreach (var segment in turntable)
            stretches[segment.Id].AcrossTurntable.UnionWith(turntable.Select(other => stretches[other.Id]));
    }

    Stretch[] NeighborsOf(IReadOnlyCollection<string> groups) =>
        stretches
            .Values.Distinct()
            .Where(own => groups.Contains(own.Group))
            .SelectMany(own => own.Neighbors.Where(other => other != own))
            .Distinct()
            .ToArray();

    HashSet<string> Completable(string? without)
    {
        var completed = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            var connected = Connected(completed);
            var next = map
                .Milestones.Where(milestone =>
                    milestone.Id != without
                    && !completed.Contains(milestone.Id)
                    && milestone.Prerequisites.All(completed.Contains)
                    && (neighbors[milestone.Id] is not { } others || others.Any(connected.Contains))
                )
                .ToArray();
            if (next.Length == 0)
                return completed;
            completed.UnionWith(next.Select(milestone => milestone.Id));
        }
    }

    HashSet<Stretch> Connected(HashSet<string> completed)
    {
        var connected = new HashSet<Stretch>();
        var reached = new Stack<Stretch>(
            map.Interchanges.Where(interchange => interchange.Opened.Holds(completed))
                .SelectMany(interchange => interchange.Segments)
                .Select(segment => stretches[segment])
        );
        while (reached.Count != 0)
        {
            var stretch = reached.Pop();
            if (!stretch.IsOpen(completed) || !connected.Add(stretch))
                continue;
            foreach (var next in stretch.Neighbors.Concat(stretch.AcrossTurntable))
                reached.Push(next);
        }
        return connected;
    }
}
