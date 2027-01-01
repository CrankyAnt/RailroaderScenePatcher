// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ReleasedFileTests
{
    const string Mod = "author/pack";

    static readonly string[] Expected =
    {
        "Bridge: [21,22,23][0,0,0,1]",
        "Crossing A [mod object author:pack copy-crossing] copies Crossing A at [4,5,6][0,0.6,0,0.8] with CA_Mpad001 at S1 a 5.5, CA_Mpad002 at S2 b 6.25",
        "Crossing A [mod object author:pack copy-crossing]: [4,5,6][0,0.6,0,0.8]",
        "Crossing A/Pad [mod object author:pack copy-pad] copies Crossing A/Pad at [34,35,36][0,0,0,1] as CA_Mpad004 at S2 a 40",
        "Crossing A/Pad [mod object author:pack copy-pad]: [34,35,36][0,0,0,1]; marker CA_Mpad004; at S2 a 40",
        "Crossing A: the game's bell",
        "Crossing B/Mast [mod object author:pack copy-mast]: [7,8,9][0,0,0,1]",
        "Crossing B/Pad: marker CA_Mpad003; at S1 b 33.25; length 12.5",
        "Crossing B: no bell; span-1: S1 a 1.5 to S1 a 20.25, S1 a 20.25 to S1 a 30, S1 b 30 to S1 b 45; span-2: off; addition added-1 of author/pack: S2 a 2 to S2 a 12, S2 a 12 to S2 a 22, S2 b 22 to S2 b 32",
        "Crossing C/Bell: off",
        "Crossing C: bell bell-modern",
        "Depot/Lamp [mod object author:pack copy-part] copies Depot/Lamp at [31,32,33][0,0,0,1]",
        "Depot/Lamp [mod object author:pack copy-part]: [31,32,33][0,0,0,1]",
        "Depot: [1200.125,15.5,-340.75][0,0.6,0,0.8]; off",
        "Jetty apart: [1600,10,20]",
        "Lamp with the mill: [1106,12,20]",
        "Lost post: [70,71,72][0,0.6,0,0.8]",
        "Milepost [mod object author:pack copy-milepost] copies Milepost at [37,38,39][0,0,0,1] as CA_Mpost01",
        "Milepost [mod object author:pack copy-milepost]: [37,38,39][0,0,0,1]; marker CA_Mpost01",
        "Milepost: at S1 a 12",
        "Moved shed [mod object author:pack copy-build] copies Moved shed of build-2 at [75.5,0.5,0][0,0,0,1]",
        "Moved shed [mod object author:pack copy-build]: [75.5,0.5,0][0,0,0,1]",
        "Old trestle: no segments",
        "Post: [500,1,0][0,0,0,1]",
        "Shed [mod object author:pack copy-key] copies Shed at [1,2,3][0,0,0,1]",
        "Shed [mod object author:pack copy-key]: [1,2,3][0,0,0,1]",
        "Sign: on; off track",
        "Spawn [mod object author:pack copy-spawn] copies Spawn at [10,11,12][0,0,0,1]",
        "Spawn [mod object author:pack copy-spawn] is named Bryson Yard",
        "Spawn [mod object author:pack copy-spawn]: [10,11,12][0,0,0,1]",
        "Spawn: [13,14,15][0,0,0,1]",
        "Starter: starts ewh-start at S2 a 8.75 as wreck",
        "Station icon: [27,28,29][0,0,0,1]",
        "Station sign: [24,25,26][0,0,0,1]",
        "Trestle: segments S1, S2",
    };

    sealed record Thing(string Path);

    sealed class World : SceneTargetHandler, ITrackPoseScene, ISpawnPointPriorities
    {
        static readonly string[] Absent = { "Moved shed" };
        static readonly Dictionary<string, TargetKey> KnownKeys = new Dictionary<string, TargetKey>
        {
            ["Shed"] = new TargetKey(null, new[] { 10.5, -30.75 }),
            ["Post"] = new TargetKey(null, new[] { 1.5, 3.5 }),
            ["Sign"] = new TargetKey("sign-marker", null),
        };
        readonly Dictionary<string, Thing> things = new Dictionary<string, Thing>();
        readonly Dictionary<object, int> priorities = new Dictionary<object, int>();
        public readonly List<string> Log = new List<string>();

        public Thing At(string path) =>
            things.TryGetValue(path, out var known) ? known : things[path] = new Thing(path);

        public static TargetKey KeyFor(object target) =>
            KnownKeys.TryGetValue((target as Thing)?.Path ?? "", out var key) ? key : new TargetKey(null, null);

        public override IEnumerable<string> MapIds => Array.Empty<string>();
        public override Capability Capability => Capability.Checked;
        public override bool AcceptsPadMarkerId => true;
        public override bool SupportsMarkerId => true;
        public override bool SupportsPadLength => true;
        public override bool SupportsConstructionSegments => true;
        public override bool SupportsCrossingBellChoice => true;

        public override PadMarkerProblem? PadMarkerRefusal(TargetIdentity identity) => null;

        public override MarkerIdProblem? MarkerIdRefusal(object target, string id) => null;

        public override MarkerIdProblem? NewMarkerIdRefusal(object source, string id) => null;

        public override void CheckRelationships(object target, ObjectState state) { }

        public override IReadOnlyList<object> Resolve(TargetIdentity identity)
        {
            var path = identity.Path;
            if (
                identity.Scene != "World"
                || FamilyDescriptors.ByStructure(identity.Structure)?.Component != identity.Component
                || Absent.Contains(path)
                || path.EndsWith(']') && !path.Contains("/Mast ") && !things.ContainsKey(path)
                || identity.PadMarkerId != (path == "Crossing B/Pad" ? "old-pad" : null)
            )
                return Array.Empty<object>();
            return KnownKeys.ContainsKey(path)
                ? new object[] { At(path), At(path + " elsewhere") }
                : new object[] { At(path) };
        }

        public override void Preflight(object target) { }

        public override object Capture(object target) => target;

        public override ObjectState Read(object target) => new ObjectState(null, true);

        public override bool Restore(object target, object snapshot) => true;

        public override void Apply(object target, ObjectState state) =>
            Log.Add(((Thing)target).Path + ": " + String.Join("; ", Values(state)));

        static IEnumerable<string> Values(ObjectState state)
        {
            if (state.Placement is { } placement)
                yield return Text(placement);
            if (state.Active is { } active)
                yield return active ? "on" : "off";
            if (state.MarkerId is { } id)
                yield return "marker " + id;
            if (state.Marker is { } marker)
                yield return marker.Location is { } location ? "at " + Text(location) : "off track";
            if (state.PadLength is { } length)
                yield return "length " + length;
            if (state.CrossingBell is { } bell)
                yield return bell == CrossingBellChoice.None ? "no bell"
                : bell == CrossingBellChoice.Default ? "the game's bell"
                : "bell " + bell;
            if (state.Segments is { } segments)
                yield return segments.IsDetached ? "no segments" : "segments " + String.Join(", ", segments.Ids);
            if (state.Starter is { Track.Location: { } start } starter)
                yield return "starts "
                    + starter.Setup
                    + " at "
                    + Text(start)
                    + (starter.Wreck == true ? " as wreck" : "");
            foreach (var (circuit, coverage) in state.Coverage?.Circuits ?? [])
                yield return (circuit.IsAddition ? "addition " + circuit.Id + " of " + circuit.Owner : circuit.Id)
                    + ": "
                    + (
                        coverage.Ranges is { } ranges
                            ? String.Join(", ", ranges.Select(range => Text(range.From) + " to " + Text(range.To)))
                            : "off"
                    );
        }

        public static string Text(Placement placement) => Vec(placement.Position) + Vec(placement.Rotation);

        public static string Text(TrackLocation at) => at.Segment + " " + at.End + " " + at.Distance;

        public bool HasTrackGraph => true;

        public IReadOnlyList<double> SegmentLengths(string segment) =>
            segment is "S1" or "S2" ? new[] { 100.0 } : Array.Empty<double>();

        public bool HasNode(string node) => node == "N1";

        public TrackPose TrackPose(FollowAnchor anchor)
        {
            var x =
                anchor.Location is not { } at ? 500
                : at.End == "a" ? at.Distance
                : 100 - at.Distance;
            return new TrackPose(new[] { x, 0, anchor.Location?.Segment == "S2" ? 10 : 0 }, new[] { 0.0, 0, 0, 1 });
        }

        public TrackLocation? TrackAt(double[] position) => null;

        public SegmentBuild? BuildOf(string segment) => null;

        public IReadOnlyList<int> MapPriorities(string scene) => Array.Empty<int>();

        public int Priority(object spawnPoint) => priorities.TryGetValue(spawnPoint, out var priority) ? priority : 0;

        public void SetPriority(object spawnPoint, int priority) => priorities[spawnPoint] = priority;
    }

    sealed class Builder(World world) : ModObjectHost
    {
        string? name;

        public override bool SupportsSources => true;
        public override bool SupportsPads => true;
        public override bool SupportsNames => true;

        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build)
        {
            var found = source.Path + " of " + build;
            return new[] { new SourceInstance(found, world.At(found)) };
        }

        public override IReadOnlyList<object> PartMarkers(object source) =>
            ((Thing)source).Path == "Crossing A" ? new object[] { "pad 1", "pad 2" } : Array.Empty<object>();

        Thing Made(TargetIdentity identity, object source, Placement placement, string detail)
        {
            world.Log.Add(identity.Path + " copies " + ((Thing)source).Path + " at " + World.Text(placement) + detail);
            return world.At(identity.Path);
        }

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId) =>
            Made(identity, source, placement, markerId == null ? "" : " as " + markerId);

        public override object BuildPad(
            TargetIdentity identity,
            object source,
            Placement placement,
            string id,
            TrackLocation location
        ) => Made(identity, source, placement, " as " + id + " at " + World.Text(location));

        public override object BuildCrossing(
            TargetIdentity identity,
            object source,
            Placement placement,
            IReadOnlyList<string> ids,
            IReadOnlyList<TrackLocation>? locations,
            IReadOnlyList<string> whistleSignIds
        ) =>
            Made(
                identity,
                source,
                placement,
                " with " + String.Join(", ", ids.Zip(NotNull(locations), (id, at) => id + " at " + World.Text(at)))
            );

        public override void Name(object modObject, string? value)
        {
            name = value;
            world.Log.Add(((Thing)modObject).Path + " is named " + value);
        }

        public override string? NameOf(object modObject) => name;

        public override void Remove(object modObject) { }
    }

    static FakeEditorTools EditsOnTop(World world)
    {
        var tools = new FakeEditorTools(Mod);
        double[] upright =  { 0, 0, 0, 1 },
            turned =  { 0, 0.6, 0, 0.8 };
        var edits = new[]
        {
            new EditorToolsEntry("Depot", new Placement(new[] { 1.0, 2, 3 }, upright), active: false),
            new EditorToolsEntry("Post", new Placement(new[] { 3.0, 2, 1 }, turned)),
        };
        foreach (var edit in edits)
            tools.Finds(edit.Id, world.At(edit.Id), () => edit, (_, _) => { });
        tools.Files["c/last"] = FakeEditorTools.Edits(edits);
        return tools;
    }

    public static void Run()
    {
        using var stream = NotNull(
            typeof(ReleasedFileTests).Assembly.GetManifestResourceStream("scene-patches-1.0.0.json")
        );
        using var reader = new StreamReader(stream);
        var file = reader.ReadToEnd();
        Assert(
            ScenePatchFile.Load(file).Diagnostics.Count == 0,
            "Every member is known: "
                + String.Join(", ", ScenePatchFile.Load(file).Diagnostics.Select(diagnostic => diagnostic.Path))
        );
        using var mill = new ChildObjectTests.Fixture(membership: true);
        mill.World.MapSeparate.Add(mill.Lamp);
        var world = new World();
        var scene = mill.Scene;
        scene.ModObjectWorld = new Builder(world);
        scene.SpawnPriorities = world;
        scene.Tracks = world;
        scene.Live = (_, _) => true;
        scene.Keys = World.KeyFor;
        scene.Add(world);
        var engine = mill.Engine;
        engine.EditorTools = new EditorToolsEdits(EditsOnTop(world), (_, message) => Assert(false, message.Shown));
        new PatchRuntime(engine, new TestDiagnostics(), "1.0.0", "test").EditorToolsActed(EditorToolsKind.Sign);
        var result = engine.Apply(file, Mod);
        Assert(
            result.Error == null && result.Outcomes.Values.All(outcome => outcome.Applied),
            result.Error
                + String.Join(
                    "\n",
                    result
                        .Outcomes.Where(pair => !pair.Value.Applied)
                        .Select(pair => pair.Key + ": " + pair.Value.Error)
                )
        );
        int Applied(string path) => world.Log.FindIndex(line => line.StartsWith(path + ": ", StringComparison.Ordinal));
        Assert(Applied("Depot") > Math.Max(Applied("Post"), Applied("Sign")), "The depot follows what it depends on");
        foreach (var (name, part) in new[] { ("Jetty", mill.Jetty), ("Lamp", mill.Lamp) })
            world.Log.Add(
                name
                    + (mill.World.IsSeparatePart(part) ? " apart: " : " with the mill: ")
                    + Vec(mill.MapOf(part).Position)
            );
        var values = world.Log.OrderBy(line => line, StringComparer.Ordinal).ToArray();
        Assert(values.SequenceEqual(Expected), "Every value is the same:\n" + String.Join("\n", values));
        var store = new Store { Patch = file };
        var history = new ActionMapEditor();
        var session = new PatchEditingSession(engine, history, store, LoadedMod.PatcherId, Mod);
        history.Session = session;
        Assert(history.Save() == null && store.Patch == file, "A Save without edits keeps the file");
        Console.WriteLine("PASS: scene patch files of released versions");
    }
}
