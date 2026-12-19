// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

internal sealed class FakeMarkerIdWorld : IDisposable
{
    public const string Scene = "BushnellWhittier";
    public const string SpeedPath = "World/Large Scenery/Signs/Speed - Fontana South Curve (3)",
        YardPath = "World/Large Scenery/Signs/Yard Limit",
        UnrelatedPath = "World/Large Scenery/Signs/Unrelated";
    static readonly string[] WhistleSegments = { "Sa", "Sb", "Sc" };
    public static readonly string[] WhistlePaths =
    {
        "World/Roads/Grade Crossing - A/Whistle Sign W",
        "World/Roads/Grade Crossing - B/Whistle Sign W",
        "World/Roads/Grade Crossing - C/Whistle Sign W",
    };
    public const string PadPath = "World/Roads/Crossing/Crossing Pad",
        OtherPadPath = "World/Roads/Crossing (1)/Crossing Pad";

    public static TargetIdentity Marker(string path) =>
        new TargetIdentity(Scene, path, "Track.TrackMarker", TrackMarkerScene.Structure);

    public static TargetIdentity PadMarker(string path) =>
        new TargetIdentity(Scene, path, "Track.TrackMarker", CrossingPadScene.Structure);

    public static string Item(string key, string path, string body) =>
        "\""
        + key
        + "\":{\"target\":{\"scene\":\""
        + Scene
        + "\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},"
        + body
        + ",\"dependsOn\":[]}";

    public static string PadItem(string key, string path, string body) =>
        "\""
        + key
        + "\":{\"target\":{\"scene\":\""
        + Scene
        + "\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
        + CrossingPadScene.Structure
        + "\"},"
        + body
        + ",\"dependsOn\":[]}";

    public static string Fix(double x) => FixedPlacement(new[] { x, 1, 2 });

    public static Placement Place(double x) => new Placement(new[] { x, 1, 2 }, new[] { 0.0, 0, 0, 1 });

    public readonly FakeMarkerWorld Markers;
    public FakeMarker Speed,
        Yard,
        Unrelated;
    public FakeMarker[] Whistles;
    public FakeTrackScene Tracks = new FakeTrackScene();
    public Store Store;
    public NativeMapEditor MapEditor = new NativeMapEditor();
    public PatchEditingSession Session;
    public SceneCapabilities Capabilities;
    public PatchEngine Engine;

    public FakeMarkerIdWorld(Store? store = null, FakeMarkerWorld? markers = null)
    {
        Markers = markers ?? new FakeMarkerWorld();
        Store = store ?? new Store();
        foreach (var s in new[] { "Sa", "Sb", "Sc", "pi3pzp", "Sps" })
        {
            Markers.Segments[s] = new List<double> { 50 };
            Markers.Groups[s] = null;
        }
        Speed = new FakeMarker
        {
            Id = "Mg6m",
            Segment = "Sjdl",
            End = "a",
            Distance = 10,
        };
        Yard = new FakeMarker
        {
            Id = "Mg6m",
            Segment = "S9sc",
            End = "b",
            Distance = 20,
            Active = false,
            Position = new double[] { 40, 1, 2 },
        };
        Unrelated = new FakeMarker
        {
            Id = "Mown",
            Segment = "Nnew",
            End = "a",
            Distance = 5,
            Position = new double[] { 60, 1, 2 },
        };
        Whistles = WhistleSegments
            .Select(
                (s, i) =>
                    new FakeMarker
                    {
                        Id = "Mkft",
                        Segment = s,
                        End = "a",
                        Distance = 5 + i,
                        Position = new double[] { 80 + i, 1, 2 },
                    }
            )
            .ToArray();
        Add(SpeedPath, Speed);
        Add(YardPath, Yard);
        Add(UnrelatedPath, Unrelated);
        for (var i = 0; i < Whistles.Length; i++)
            Add(WhistlePaths[i], Whistles[i]);
        NotNull(Markers.MapObjects).Add("water-tower-1");
        Markers.Buckets["Sps"] = new Dictionary<string, (string, double, object)>
        {
            ["passengerStop:ela:Sps"] = ("a", 1, new object()),
        };
        Tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        Capabilities = new SceneCapabilities(() => Markers.MapIds) { Tracks = Tracks };
        Capabilities.Add(new TrackMarkerScene(Markers, Capability.Unchecked));
        Engine = new PatchEngine(Capabilities);
        Session = new PatchEditingSession(new PatchEngine(Capabilities), MapEditor, Store);
        MapEditor.Session = Session;
        Markers.Mutations = 0;
    }

    public void Dispose() => Capabilities.Dispose();

    void Add(string path, FakeMarker m)
    {
        Markers.Objects[path] = new List<object> { m };
        Markers.Load(m);
        Markers.Relative(m);
    }

    public string Registrations() =>
        String.Join(
            " ",
            new[] { Speed, Yard, Unrelated }
                .Concat(Whistles)
                .Select(m =>
                    m.Id
                    + ":"
                    + m.Active
                    + ":"
                    + m.Segment
                    + ":"
                    + String.Join(
                        ",",
                        Markers
                            .Registrations(m)
                            .Select(r =>
                                r.Bucket
                                + "|"
                                + r.ObservedLocation.End
                                + "|"
                                + r.ObservedLocation.Distance
                                + (r.HoldsMarker ? "" : "|" + (r.OwnerName ?? "foreign"))
                            )
                    )
                )
        );

    public string Own(FakeMarker m)
    {
        var own = Markers
            .Registrations(m)
            .Where(r => r.HoldsMarker)
            .Select(r => r.Bucket + "|" + r.ObservedLocation.End + "|" + r.ObservedLocation.Distance)
            .ToArray();
        return own.Length == 0 ? "none" : String.Join(",", own);
    }

    public static (
        FakePadWorld World,
        FakeMarker Pad,
        FakeMarker Other,
        SceneCapabilities Capabilities,
        NativeMapEditor Editor,
        PatchEditingSession Session
    ) PadWorld(bool padActive = true)
    {
        var world = new FakePadWorld();
        world.Segments["Sj7c"] = new List<double> { 400 };
        world.Segments["Sx"] = new List<double> { 100 };
        var pad = new FakeMarker
        {
            Id = "Mpad",
            Segment = "Sj7c",
            End = "a",
            Distance = 185,
            Active = padActive,
        };
        var other = new FakeMarker
        {
            Id = "Mpad",
            Segment = "Sx",
            End = "a",
            Distance = 10,
            Position = new double[] { 45, 1, 2 },
        };
        world.Objects[PadPath] = new List<object> { pad };
        world.Objects[OtherPadPath] = new List<object> { other };
        foreach (var m in new[] { pad, other })
        {
            world.Load(m);
            world.Relative(m);
            world.Generated(m);
        }
        world.Mutations = 0;
        var tracks = new FakeTrackScene();
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        var caps = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
        caps.Add(new CrossingPadScene(world, Capability.Unchecked));
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(caps), editor, new Store());
        editor.Session = session;
        return (world, pad, other, caps, editor, session);
    }
}
