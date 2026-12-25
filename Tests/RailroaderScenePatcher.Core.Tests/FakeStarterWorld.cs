// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class FakeStarterWorld : FakeMarkerWorld, IStarterPlacementWorld
{
    public readonly Dictionary<string, double> Starts = new Dictionary<string, double>();
    public readonly HashSet<string> Unavailable = new HashSet<string>();
    public readonly HashSet<double> Against = new HashSet<double>();
    public readonly List<StarterCarPlacement> Placements = new List<StarterCarPlacement>();
    public readonly Dictionary<string, double> CarLengths = new Dictionary<string, double>
    {
        ["rr/ls-262-g16"] = 18,
        ["rr/ls-460-t17"] = 14,
        ["rr/gb-gondola3"] = 12,
        ["rr/gb-gondola02"] = 12,
    };
    public bool FailSetups,
        ThrowAfterWreck,
        FailWreckWrites,
        FailMarker;
    public double? NoPositionAt;
    public int WreckWrites;
    public Action? AfterWreckWrite;

    public void Line(string segment, double start, double length)
    {
        Segments[segment] = new List<double> { length };
        Starts[segment] = start;
    }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        identity.Component == "Track.TrackMarker"
        && identity.Structure == StarterPlacementScene.Structure
        && Objects.TryGetValue(identity.Path, out var found)
            ? found
            : Array.Empty<object>();

    public StarterSetups Setups() =>
        FailSetups ? StarterSetups.Unreadable("placements unavailable") : new StarterSetups(Placements.ToList());

    public TrackLocation? PlacementLocation(object marker) => Location(marker);

    public object Marker(object target) =>
        FailMarker ? throw new InvalidOperationException("marker unreadable") : target;

    public void SetWreck(StarterCarPlacement placement, bool wreck)
    {
        if (FailWreckWrites)
            throw new InvalidOperationException("injected: the wreck cannot be written");
        var index = Placements.FindIndex(p =>
            ReferenceEquals(p, placement)
            || (p.Setup == placement.Setup && p.Index == placement.Index && ReferenceEquals(p.Marker, placement.Marker))
        );
        if (index < 0)
            throw new InvalidOperationException("No such car placement");
        var p0 = Placements[index];
        Placements[index] = new StarterCarPlacement(
            p0.Setup,
            p0.SetupActive,
            p0.Index,
            p0.Count,
            p0.Marker,
            p0.Cars,
            wreck
        );
        WreckWrites++;
        Mutations++;
        AfterWreckWrite?.Invoke();
        if (ThrowAfterWreck)
        {
            ThrowAfterWreck = false;
            throw new InvalidOperationException("injected after the wreck write");
        }
    }

    public bool WreckOf(object marker) => Placements.Single(p => ReferenceEquals(p.Marker, marker)).Wreck;

    public double CutLength(IReadOnlyList<string> cars) =>
        cars.Count == 0
            ? 0
            : cars.Select(c =>
                    CarLengths.TryGetValue(c, out var l)
                        ? l
                        : throw new InvalidOperationException("No car for identifier: " + c)
                )
                .Sum() + (cars.Count - 1);

    double X(TrackLocation at) =>
        Segments.TryGetValue(at.Segment, out var lengths)
            ? Starts[at.Segment] + (at.End == "a" ? at.Distance : lengths[0] - at.Distance)
            : throw new StarterTrackException("No track at that location.");

    string? SegmentAt(double x, double direction) =>
        Starts
            .Where(s => Segments.ContainsKey(s.Key))
            .Where(s =>
                direction >= 0
                    ? x >= s.Value - 1e-9 && x < s.Value + Segments[s.Key][0] - 1e-9
                    : x > s.Value + 1e-9 && x <= s.Value + Segments[s.Key][0] + 1e-9
            )
            .Select(s => s.Key)
            .FirstOrDefault();

    public TrackLocation Move(TrackLocation from, double distance)
    {
        var direction = (from.End == "a" ? 1 : -1) * Math.Sign(distance);
        var x = X(from);
        var target = x + (from.End == "a" ? distance : -distance);
        var step = direction > 0 ? 0.25 : -0.25;
        var segment = from.Segment;
        for (
            var at = x;
            direction > 0 ? at < target : at > target;
            at = direction > 0 ? Math.Min(at + Math.Abs(step), target) : Math.Max(at + step, target)
        )
        {
            var next = direction > 0 ? Math.Min(at + Math.Abs(step), target) : Math.Max(at + step, target);
            var found = SegmentAt(next, direction);
            if (found == null)
                throw new StarterTrackException("Not enough track.");
            if (found != segment)
            {
                var node = direction > 0 ? Starts[found] : Starts[found] + Segments[found][0];
                if (Against.Any(n => Math.Abs(n - node) < 1e-6))
                    throw new StarterTrackException("Switch lined against.");
                segment = found;
            }
        }
        var start = Starts[segment];
        var length = Segments[segment][0];
        return from.End == "a"
            ? new TrackLocation(segment, "a", Math.Round(target - start, 6))
            : new TrackLocation(segment, "b", Math.Round(start + length - target, 6));
    }

    public string? Unplaceable(TrackLocation at) =>
        !Segments.ContainsKey(at.Segment) ? "No track there."
        : Unavailable.Contains(at.Segment) ? "Track not available."
        : null;

    public double[] Position(TrackLocation at)
    {
        if (NoPositionAt != null && Math.Abs(X(at) - NoPositionAt.Value) < 1e-6)
            throw new StarterTrackException("The track could not be walked: position injected");
        return new[] { X(at), 0.0, 0.0 };
    }
}
