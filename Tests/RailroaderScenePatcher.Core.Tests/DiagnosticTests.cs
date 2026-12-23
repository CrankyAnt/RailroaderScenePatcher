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
using RailroaderScenePatcher.Core.Scene;

static class DiagnosticTests
{
    sealed class Warnings : ICurrentWarnings
    {
        public readonly List<CurrentWarning> Rows = new List<CurrentWarning>();
        public IEnumerable<CurrentWarning> Current => Rows;

        public void Remove(CurrentWarning row)
        {
            Rows.Remove(row);
        }
    }

    const string ScenePatchFile =
        "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"board\"},\"dependsOn\":[],\"active\":false}}}";
    static readonly TargetIdentity SignTarget = new TargetIdentity(
        "scene",
        "sign",
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );
    static readonly PatchSource ModSource = new PatchSource("example/mod", "Example Mod", "2.1");

    public static void Run()
    {
        InvalidDefinitionsAndEditingRecovery();
        EarlyCheckUsesCompleteScenePatchFileProtection();
        EarlyRepairAppliesRenameBeforeBindingWithoutRepeating();
        EarlyRepairIgnoresOnlyAnInvalidOverlappingDefinition();
        OnlyASettledMarkerSkipsTheNativeCheck();
        OnlyTheUnchangedRestoredWarningIsRemoved();
        ScenePatchFileAndOperationDiagnosticsAreDistinct();
        UnavailableEarlyPrerequisiteDefersWithoutFailingTheLoad();
        GroupActivityRefusalKeepsAccurateDiagnostics();
        FixedPlacementPreservesBrokenBindingWarning();
        GizmoPlacementPreservesBrokenBindingWarning();
        RemoveRepairRestoresTheNativeSerializedReference();
        EarlyRouteDefersWhatItCannotApplySafely();
        EarlyRouteAppliesOnceUntilTheNextLoad();
        EarlyRouteAppliesARenameBeforeOneThatCollides();
        RuntimeEarlyCheckReadsTheModsOncePerLoad();
        UndeliveredFailureRowIsDeliveredOnRetry();
        Console.WriteLine(
            "PASS: runtime diagnostics, early marker IDs, deferred marker checks and within-load deduplication"
        );
    }

    public enum NativeEnd
    {
        A,
        B,
    }

    public sealed class NativeSegment
    {
        public required string Id;
    }

    public sealed class NativeLocation
    {
        public NativeLocation(NativeSegment segment, float distance, NativeEnd end)
        {
            Segment = segment;
            Distance = distance;
            End = end;
        }

        public NativeSegment Segment;
        public float Distance;
        public NativeEnd End;
    }

    public struct SerializedLocation
    {
        public string? segmentId;
        public float distance;
        public NativeEnd end;
    }

    public sealed class NativeMarker
    {
        public SerializedLocation _location;
        public Action? OnLocationChanged { get; set; }
        public int Invalidations;

        public void InvalidateCache()
        {
            Invalidations++;
        }

        public NativeLocation? Location
        {
            get => null;
            set
            {
                _location =
                    value == null
                        ? default(SerializedLocation)
                        : new SerializedLocation
                        {
                            segmentId = value.Segment.Id,
                            distance = value.Distance,
                            end = value.End,
                        };
                InvalidateCache();
                OnLocationChanged?.Invoke();
            }
        }
    }

    sealed class SerializedWorld : FakeMarkerWorld
    {
        public int NativeChecks;
        public readonly NativeMarker Native = new NativeMarker
        {
            _location = new SerializedLocation
            {
                segmentId = "Shuo",
                distance = 58.69453f,
                end = NativeEnd.A,
            },
        };

        public override void SetLocation(object target, TrackLocation? value)
        {
            if (value == null)
                Native.Location = null;
            else if (Segments.ContainsKey(value.Segment))
                Native.Location = new NativeLocation(
                    new NativeSegment { Id = value.Segment },
                    (float)value.Distance,
                    value.End == "a" ? NativeEnd.A : NativeEnd.B
                );
            else
            {
                Native._location = new SerializedLocation
                {
                    segmentId = value.Segment,
                    distance = (float)value.Distance,
                    end = value.End == "a" ? NativeEnd.A : NativeEnd.B,
                };
                Native.InvalidateCache();
                Native.OnLocationChanged?.Invoke();
            }
            var stored = Native._location;
            base.SetLocation(
                target,
                stored.segmentId == null
                    ? null
                    : new TrackLocation(stored.segmentId, stored.end == NativeEnd.A ? "a" : "b", stored.distance)
            );
        }

        public override void AfterVerifiedState(object target)
        {
            if (!Segments.ContainsKey(Native._location.segmentId ?? "") && ((FakeMarker)target).Active)
                NativeChecks++;
        }
    }

    static (SerializedWorld World, FakeMarker Marker) SerializedSetup(string path = "sign")
    {
        var world = new SerializedWorld();
        var marker = new FakeMarker
        {
            Id = "M5pp",
            Segment = "Shuo",
            Distance = 58.69453,
        };
        world.Objects[path] = new List<object> { marker };
        return (world, marker);
    }

    static void FixedPlacementPreservesBrokenBindingWarning()
    {
        var (world, _) = SerializedSetup();
        world.Segments["replacement"] = new List<double> { 100 };
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, mapEditor, new Store());
        mapEditor.Session = session;
        Check(
            session.Edit(SignTarget, new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && world.NativeChecks == 0,
            "Fixed placement runs no native check"
        );
        Check(
            session.Bind(SignTarget, MarkerBinding.At(new TrackLocation("replacement", "a", 58.69453))).Applied,
            "Repair applies"
        );
        mapEditor.Undo();
        Check(
            world.Native._location.segmentId == "Shuo" && world.NativeChecks == 1,
            "Undo runs native check for restored broken binding"
        );
        mapEditor.Redo();
        Check(
            session.Remove(SignTarget).Applied && world.Native._location.segmentId == "Shuo" && world.NativeChecks == 2,
            "Remove runs native check for restored broken binding"
        );
    }

    static void GizmoPlacementPreservesBrokenBindingWarning()
    {
        var (world, marker) = SerializedSetup("World/Mile Posts/T-83");
        var scene = new SceneCapabilities(() => world.MapIds, new FakeMarkerInspection(world));
        scene.Add(new TrackMarkerScene(world, Capability.Checked));
        var engine = new PatchEngine(scene);
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, mapEditor, new Store());
        mapEditor.Session = session;
        var inventory = new SceneInventory(scene);
        inventory.Refresh();
        var entry = inventory.Entries.Single();
        var gesture = new PlacementGesture(engine, session, entry.Identity, inventory.PinCompared(entry));
        Check(
            gesture.Preview(new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                && world.NativeChecks == 0,
            "Preview runs no native check"
        );
        Check(
            gesture.Complete().Applied
                && world.Position(marker)[0] == 1040
                && world.Location(marker)?.Segment == "Shuo"
                && world.NativeChecks == 0,
            "Gizmo release moves marker without a native check"
        );
    }

    static void RemoveRepairRestoresTheNativeSerializedReference()
    {
        var (world, marker) = SerializedSetup();
        world.Segments["replacement"] = new List<double> { 100 };
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        const string json =
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":58.69453}}}}}";
        Check(
            RuntimeRuns.Early(engine, json, "fixture", SignTarget, marker) == null
                && world.Native._location.segmentId == "Shuo"
                && engine.Apply(json, "fixture").Outcomes["repair"].Applied,
            "The load repairs the link and the early route leaves it alone"
        );
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json });
        mapEditor.Session = session;
        Check(
            session.Remove(SignTarget).Applied
                && world.Native._location.segmentId == "Shuo"
                && Math.Abs(world.Native._location.distance - 58.69453) < 0.001
                && world.Registrations(marker).Count == 0,
            "Remove restores native broken reference"
        );
        Check(
            world.NativeChecks == 1 && world.Native.Invalidations == 2,
            "Remove invalidates cache and runs the native check"
        );
        mapEditor.Undo();
        Check(
            world.Native._location.segmentId == "replacement"
                && world.Registrations(marker).Count == 1
                && world.NativeChecks == 1,
            "Undo restores repair without a native check"
        );
        mapEditor.Redo();
        Check(
            world.Native._location.segmentId == "Shuo"
                && world.Registrations(marker).Count == 0
                && world.NativeChecks == 2,
            "Redo restores broken binding and runs the native check"
        );
        var invalidations = world.Native.Invalidations;
        Check(
            !new PatchEngine(new TrackMarkerScene(world, Capability.Checked))
                .Apply(json.Replace("\"segment\":\"replacement\"", "\"segment\":\"Shuo\""))
                .Outcomes["repair"]
                .Applied
                && world.Native.Invalidations == invalidations,
            "Preflight rejects newly defined missing replacement"
        );
    }

    static void GroupActivityRefusalKeepsAccurateDiagnostics()
    {
        var world = new FakeMarkerWorld();
        var marker = new FakeMarker
        {
            Id = "sign",
            Segment = "S9sc",
            Distance = 20,
        };
        world.Objects["sign"] = new List<object> { marker };
        world.Relative(marker);
        world.LoadFollower(marker);
        var capabilities = new SceneCapabilities(() => world.MapIds);
        capabilities.Add(new TrackMarkerScene(world, Capability.Checked));
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        var json = ScenePatchFile
            .Replace("\"component\":\"board\"", "\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"")
            .Replace("\"active\":false", "\"active\":true");
        Check(
            !RuntimeRuns.Load(runtime, json, ModSource).Outcomes["move"].Applied
                && world.Mutations == 0
                && messages.Rows.Single().Cause == FailureCause.InvalidDefinition,
            "Group activity refusal is an invalid definition"
        );
        runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        Check(
            RuntimeRuns
                .Load(runtime, json.Replace("\"active\":true", "\"active\":false"), ModSource)
                .Outcomes["move"]
                .Applied,
            "Explicit disable applies"
        );
        world.SetGroupEnabled("ela", false);
        world.SetGroupEnabled("ela", true);
        Check(!marker.Active && marker.Held, "Explicit disable holds on group activation");
    }

    static void UnavailableEarlyPrerequisiteDefersWithoutFailingTheLoad()
    {
        var world = new FakeMarkerWorld();
        var marker = new FakeMarker { Id = "sign", Segment = "missing" };
        world.Objects["sign"] = new List<object> { marker };
        var messages = new TestDiagnostics();
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var runtime = new PatchRuntime(engine, messages, "0.5.0", "game-build");
        const string json =
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"late-track\",\"end\":\"a\",\"distance\":10}},\"markerId\":\"NEW1\"}}}";
        var early = NotNull(RuntimeRuns.Early(engine, json, ModSource.Identifier, SignTarget, marker, messages));
        Check(
            early.Outcomes.Count == 0
                && NotNull(early.EarlyRouteUnavailable).Contains("late-track")
                && messages.Rows.Count == 0
                && marker.Segment == "missing",
            "Unavailable prerequisite defers cleanly"
        );
        world.Segments["late-track"] = new List<double> { 100 };
        Check(
            RuntimeRuns.Load(runtime, json, ModSource).Outcomes["repair"].Applied
                && marker.Segment == "late-track"
                && messages.Rows.Count == 0,
            "Load repairs once prerequisite exists"
        );
    }

    static void ScenePatchFileAndOperationDiagnosticsAreDistinct()
    {
        var scene = new Scene { Capability = Capability.Incompatible };
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        RuntimeRuns.Load(runtime, ScenePatchFile, ModSource);
        scene.Capability = Capability.Checked;
        RuntimeRuns.Load(runtime, ScenePatchFile.Replace("\"move\":{", "\"document\":{"), ModSource);
        Check(messages.Rows.Count == 2, "Whole-file failure and 'document' operation failure are distinct");
    }

    static void OnlyTheUnchangedRestoredWarningIsRemoved()
    {
        var row = new CurrentWarning(new object(), "System", "marker-id", "Sign", "Original invalid binding");
        var other = new CurrentWarning(new object(), "System", "other-id", "Other sign", "Unrelated warning");
        var changed = new CurrentWarning(row.Token, row.Source, row.Key, row.Originator, "Changed warning");
        var twin = new CurrentWarning(new object(), row.Source, row.Key, row.Originator, row.Description);
        foreach (
            var (name, rows, removed) in new[]
            {
                ("unchanged", new[] { row, other }, true),
                ("changed", new[] { changed, other }, false),
                ("ambiguous", new[] { row, twin, other }, false),
            }
        )
        {
            var warnings = new Warnings();
            warnings.Rows.AddRange(rows);
            Check(
                row.RemoveUnchanged(warnings) == removed
                    && warnings.Rows.SequenceEqual(removed ? new[] { other } : rows),
                "A repaired marker's warning that is " + name
            );
        }
    }

    static void OnlyASettledMarkerSkipsTheNativeCheck()
    {
        const string markers = "World/Markers",
            m1 = "World/Markers/M1";
        static string Marker(string path, string content, string? id = null) =>
            "\"a\":{"
            + (id == null ? EarlyTarget(path) : EarlyTarget(path)[..^1] + ",\"markerId\":\"" + id + "\"}")
            + ",\"dependsOn\":[],"
            + content
            + "}";
        const string Twin = "#twin",
            disable = "\"active\":false",
            detach = "\"relationships\":{\"trackMarker\":{\"detach\":true}}",
            broken = "\"relationships\":{\"trackMarker\":{\"segment\":\"gone\",\"end\":\"a\",\"distance\":1}}";
        var rows = new (string Name, string Path, string Content, bool Active, bool Waits, bool Settled)[]
        {
            ("a disable of another marker with its path", m1 + Twin, disable, false, true, false),
            ("a detached link of another marker with its path", m1 + Twin, detach, true, true, false),
            ("a disable of another object with its parent's path", markers + Twin, disable, false, true, false),
            ("a disable of the marker", m1, disable, false, true, true),
            ("a disable of its parent", markers, disable, false, true, true),
            ("a disable that something else undid", m1, disable, true, true, false),
            ("a detached link", m1, detach, true, true, true),
            ("a detached link of its parent", markers, detach, true, true, false),
            ("a refused link", m1, broken, true, true, false),
            ("a refused link on a marker the game turned off", m1, broken, false, true, false),
            ("a refused disable", m1, disable + "," + broken, false, true, false),
            (
                "a fixed position only",
                m1,
                "\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]}",
                true,
                true,
                false
            ),
            ("a disable of its child", m1 + "/Child", disable, false, false, false),
            ("a disable of a sibling with a longer name", m1 + "0", disable, false, false, false),
        };
        foreach (var row in rows)
        {
            var world = new EarlyWorld();
            foreach (var path in new[] { markers, m1, m1 + "/Child", m1 + "0" })
                world.Objects[path] = new[] { path, path + Twin }
                    .Select(id => id == m1 ? world.M1 : new FakeMarker { Id = id, Segment = "missing" })
                    .ToList<object>();
            world.Unregister(world.M1);
            world.M1.Id = m1;
            world.M1.Segment = "missing";
            var capabilities = new SceneCapabilities(() => world.MapIds)
            {
                Keys = target => new TargetKey(((FakeMarker)target).Id, new double[2]),
            };
            capabilities.Add(new TrackMarkerScene(world, Capability.Checked));
            var runtime = new PatchRuntime(new PatchEngine(capabilities), new TestDiagnostics(), "0.5.0", "game");
            var mods = new[] { EarlyMod("a/mod", Marker(row.Path.Replace(Twin, ""), row.Content, row.Path)) };
            var parents = new[] { world.Objects[markers][0] };
            var waits = runtime.Modifies(() => mods, EarlyM1);
            var before = runtime.SettlesOffTrack(world.M1, parents, row.Active);
            var applied = runtime.ApplyLoaded(mods, null).Single().Result?.Outcomes["a"];
            var settled = runtime.SettlesOffTrack(world.M1, parents, row.Active);
            Check(
                waits == row.Waits && !before && settled == row.Settled,
                row.Name + ": waits " + waits + ", settled " + settled + ", error " + applied?.Error
            );
            Check(
                applied?.Applied == !row.Name.StartsWith("a refused", StringComparison.Ordinal),
                row.Name + ": " + applied?.Error
            );
        }
        var other = new LoadedMod(
            new PatchSource("a/mod", "a/mod", "1.0"),
            Doc(Marker(m1, disable)).Replace("\"mapId\":\"map\"", "\"mapId\":\"other\""),
            PatcherDependency
        );
        var undeclared = new LoadedMod(
            new PatchSource("a/mod", "a/mod", "1.0"),
            Doc(Marker(m1, disable)),
            Array.Empty<string>()
        );
        foreach (var mod in new[] { other, undeclared })
            Check(
                !new EarlyWorld().Runtime().Modifies(() => new[] { mod }, EarlyM1),
                "A file that doesn't apply never puts off the native check"
            );
    }

    static void InvalidDefinitionsAndEditingRecovery()
    {
        var scene = new Scene();
        var sign = new Box { Active = false };
        scene.Objects["sign"] = new List<object> { sign };
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        RuntimeRuns.Load(runtime, ScenePatchFile.Replace("\"active\":false", "\"active\":42"), ModSource);
        Check(
            messages.Rows.Count == 1
                && messages.Rows[0].Cause == FailureCause.InvalidDefinition
                && !sign.Active
                && scene.MutationCalls == 0,
            "Invalid activity is an invalid definition without mutation"
        );
        runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        foreach (
            var bad in new[]
            {
                ScenePatchFile.Replace("\"active\":false", "\"futureOperation\":true"),
                "{broken",
                ScenePatchFile.Replace("\"formatVersion\":1", "\"formatVersion\":2"),
                ScenePatchFile.Replace("\"mapId\":\"map\"", "\"mapId\":\"other\""),
            }
        )
            RuntimeRuns.Load(runtime, bad, ModSource);
        Check(scene.MutationCalls == 0, "Unknown fields, unreadable files and mismatched maps change nothing");
    }

    static void EarlyRepairAppliesRenameBeforeBindingWithoutRepeating()
    {
        var world = new FakeMarkerWorld();
        var sign = new FakeMarker { Id = "shared", Segment = "missing" };
        var peer = new FakeMarker { Id = "shared", Segment = "Sjdl" };
        world.Objects["sign"] = new List<object> { sign };
        world.Objects["yard"] = new List<object> { peer };
        world.Load(peer);
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        const string json =
            @"{""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{""bind"":{""target"":{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""},""dependsOn"":[""rename""],""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}},""markerId"":""NEW1""},""rename"":{""target"":{""scene"":""scene"",""path"":""yard"",""component"":""Track.TrackMarker""},""dependsOn"":[],""markerId"":""yard""}}}";
        world.Segments.Remove("Nnew");
        var deferred = NotNull(RuntimeRuns.Early(engine, json, "fixture", SignTarget, sign));
        Check(
            deferred.Outcomes.Count == 0
                && NotNull(deferred.EarlyRouteUnavailable).Contains("Nnew")
                && world.Mutations == 0
                && peer.Id == "shared"
                && sign.Segment == "missing",
            "Unavailable binding leaves prerequisite untouched"
        );
        world.Segments["Nnew"] = new List<double> { 120 };
        var early = NotNull(RuntimeRuns.Early(engine, json, "fixture", SignTarget, sign));
        Check(
            early.Outcomes.TryGetValue("bind", out var binding)
                && binding.Applied
                && peer.Id == "yard"
                && sign.Segment == "Nnew",
            "Early check applies rename and binding"
        );
        var mutations = world.Mutations;
        var normal = engine.Apply(json, "fixture");
        Check(
            normal.Outcomes.Count == 2 && normal.Outcomes.Values.All(o => o.Applied) && world.Mutations == mutations,
            "Normal pass converges without rewriting"
        );
        Check(
            engine.Apply(json.Replace(@"""distance"":10", @"""distance"":20"), "fixture").Outcomes["bind"].Applied
                && sign.Distance == 20
                && world.Mutations > mutations,
            "Revised file applies updated values"
        );
    }

    static void EarlyRepairIgnoresOnlyAnInvalidOverlappingDefinition()
    {
        const string targetJson = @"{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""}";
        foreach (var (activity, shouldApplyEarly) in new[] { ("\"invalid\"", true), ("false", false) })
        {
            var world = new FakeMarkerWorld();
            var sign = new FakeMarker { Id = "Whistle", Segment = "missing" };
            world.Objects["sign"] = new List<object> { sign };
            var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
            var json =
                @"{""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{""other"":{""target"":"
                + targetJson
                + @",""dependsOn"":[],""active"":"
                + activity
                + @"},""repair"":{""target"":"
                + targetJson
                + @",""dependsOn"":[],""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}},""markerId"":""NEW1""}}}";
            var early = RuntimeRuns.Early(engine, json, "fixture", SignTarget, sign);
            Check(
                (early != null && early.Outcomes.TryGetValue("repair", out var repair) && repair.Applied)
                    == shouldApplyEarly
                    && sign.Segment == (shouldApplyEarly ? "Nnew" : "missing")
                    && (early == null || !early.Outcomes.ContainsKey("other")),
                "Overlapping invalid vs valid definition"
            );
            var normal = engine.Apply(json, "fixture");
            Check(
                normal.Outcomes["repair"].Applied
                    && sign.Segment == "Nnew"
                    && normal.Outcomes["other"].Applied == !shouldApplyEarly,
                "Normal pass accounts for both"
            );
        }
    }

    static void EarlyCheckUsesCompleteScenePatchFileProtection()
    {
        var world = new FakeMarkerWorld();
        var marker = new FakeMarker { Id = "sign", Segment = "missing" };
        world.Objects["sign"] = new List<object> { marker };
        world.Segments["replacement"] = new List<double> { 100 };
        var messages = new TestDiagnostics();
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var runtime = new PatchRuntime(engine, messages, "0.5.0", "game-build");
        const string json =
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":10}},\"markerId\":\"NEW1\"}}}";
        RuntimeRuns.Early(
            engine,
            string.Concat(json.AsSpan(0, json.Length - 2), ",\"\":{}}}"),
            ModSource.Identifier,
            SignTarget,
            marker,
            messages
        );
        Check(marker.Segment == "missing", "Invalid complete file blocks early repair");
        Check(
            RuntimeRuns
                .Early(engine, json, ModSource.Identifier, SignTarget, marker, messages)
                ?.Outcomes["repair"]
                .Applied == true
                && marker.Segment == "replacement"
                && world.Registrations(marker).Count == 1
                && messages.Rows.Count == 0,
            "Early repair applies cleanly"
        );
        RuntimeRuns.Load(runtime, json, ModSource);
        Check(world.Registrations(marker).Count == 1, "Load converges without duplicate registrations");
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json });
        mapEditor.Session = session;
        Check(
            session.Remove(SignTarget).Applied && marker.Segment == "missing" && world.Registrations(marker).Count == 0,
            "Editing remove restores original broken state"
        );
        var unresolved = new FakeMarker { Id = "unpatched", Segment = "missing" };
        world.Objects["unpatched"] = new List<object> { unresolved };
        Check(
            RuntimeRuns
                .Early(
                    engine,
                    json,
                    ModSource.Identifier,
                    new TargetIdentity("scene", "unpatched", "Track.TrackMarker", "track-marker-v1"),
                    unresolved,
                    messages
                )
                ?.Outcomes.Count
                is null
                    or 0
                && unresolved.Segment == "missing"
                && messages.Rows.Count == 0,
            "Unpatched target stays untouched"
        );
        RuntimeRuns.Load(
            new PatchRuntime(
                new PatchEngine(new TrackMarkerScene(world, Capability.Checked)),
                messages,
                "0.5.0",
                "game-build"
            ),
            json.Replace("\"segment\":\"replacement\"", "\"segment\":\"absent\""),
            ModSource
        );
        Check(
            messages.Rows.Count == 1 && messages.Rows[0].Cause == FailureCause.InvalidDefinition,
            "Missing replacement target reports InvalidDefinition"
        );
    }

    static readonly TargetIdentity EarlyM1 = new TargetIdentity(
        "s",
        "World/Markers/M1",
        TargetKeys.MarkerComponent,
        TrackMarkerScene.Structure
    );
    static readonly string[] PatcherDependency = { LoadedMod.PatcherId };

    static string EarlyTarget(string path) =>
        "\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}";

    static string EarlyBind(string id, string deps = "[]") =>
        "\""
        + id
        + "\":{"
        + EarlyTarget("World/Markers/M1")
        + ",\"relationships\":{\"trackMarker\":{\"segment\":\"S2\",\"end\":\"a\",\"distance\":15}},\"markerId\":\"NEW9\",\"dependsOn\":"
        + deps
        + "}";

    static string EarlyDisable(string id, string path) =>
        "\"" + id + "\":{" + EarlyTarget(path) + ",\"active\":false,\"dependsOn\":[]}";

    static string EarlyMarkerId(string id, string path, string markerId) =>
        "\"" + id + "\":{" + EarlyTarget(path) + ",\"markerId\":\"" + markerId + "\",\"dependsOn\":[]}";

    static LoadedMod EarlyMod(string identifier, params string[] items) =>
        new LoadedMod(new PatchSource(identifier, identifier, "1.0"), Doc(items), PatcherDependency);

    sealed class EarlyWorld : FakeMarkerWorld
    {
        public int Verified;
        public readonly FakeMarker M1,
            M2,
            M3;
        public readonly PatchEngine Engine;

        public EarlyWorld()
        {
            Segments["S2"] = new List<double> { 100 };
            M1 = Add("World/Markers/M1", "M1");
            M2 = Add("World/Markers/M2", "M2");
            M3 = Add("World/Markers/M3", "M3");
            Add("World/Markers/M1/Child", "MC");
            Engine = new PatchEngine(new TrackMarkerScene(this, Capability.Checked));
            Mutations = 0;
        }

        FakeMarker Add(string path, string id)
        {
            var marker = new FakeMarker
            {
                Id = id,
                Segment = "Sjdl",
                Distance = 10,
            };
            Objects[path] = new List<object> { marker };
            Load(marker);
            return marker;
        }

        public PatchRuntime Runtime() => new PatchRuntime(Engine, new TestDiagnostics(), "0.5.0", "game");

        public override void AfterVerifiedState(object target)
        {
            Verified++;
            base.AfterVerifiedState(target);
        }
    }

    static void EarlyRouteDefersWhatItCannotApplySafely()
    {
        var rows = new (string Name, Func<EarlyWorld, Func<ScenePatchFileResult?>> Prepare)[]
        {
            ("two readable roots for the marker", w =>
                () => RuntimeRuns.Early(w.Engine, Doc(EarlyBind("a"), EarlyBind("b")), "pack", EarlyM1, w.M1)
            ),
            ("a skipped entry on a child path", w =>
                () =>
                    RuntimeRuns.Early(
                        w.Engine,
                        Doc(EarlyBind("a"), EarlyDisable("c", "World/Markers/M1/Child")),
                        "pack",
                        EarlyM1,
                        w.M1
                    )
            ),
            ("a cyclic early dependency", w =>
                () => RuntimeRuns.Early(w.Engine, Doc(EarlyBind("a", "[\"a\"]")), "pack", EarlyM1, w.M1)
            ),
            ("a marker ID that two entries of the file claim", w =>
                () =>
                    RuntimeRuns.Early(
                        w.Engine,
                        Doc(
                            EarlyMarkerId("a", "World/Markers/M1", "NEW1"),
                            EarlyMarkerId("b", "World/Markers/M2", "NEW1")
                        ),
                        "pack",
                        EarlyM1,
                        w.M1
                    )
            ),
            ("a native target that is another marker", w =>
                () => w.Runtime().BeforeNativeCheck(() => new[] { EarlyMod("a/mod", EarlyBind("a")) }, EarlyM1, w.M2)
            ),
            ("another mod that targets a related path", w =>
                () =>
                    w.Runtime()
                        .BeforeNativeCheck(
                            () =>
                                new[]
                                {
                                    EarlyMod("a/mod", EarlyBind("a")),
                                    EarlyMod("b/mod", EarlyDisable("b", "World/Markers/M1/Child")),
                                },
                            EarlyM1,
                            w.M1
                        )
            ),
            ("a marker whose cleanup could not be verified", w =>
            {
                w.ThrowAfterLocation = true;
                w.FailRestoreLocation = true;
                var failed = w.Engine.Apply(Doc(EarlyBind("a")), "pack").Outcomes["a"];
                Assert(
                    failed.Failure == FailureKind.IncompleteCleanup,
                    "The failed apply leaves an unverified cleanup: " + failed.Failure
                );
                w.FailRestoreLocation = false;
                return () => RuntimeRuns.Early(w.Engine, Doc(EarlyBind("a")), "other", EarlyM1, w.M1);
            }),
        };
        foreach (var (name, prepare) in rows)
        {
            var w = new EarlyWorld();
            var check = prepare(w);
            var mutations = w.Mutations;
            var verified = w.Verified;
            var result = check();
            Check(
                result != null
                    && result.Outcomes.Count == 0
                    && result.EarlyRouteUnavailable != null
                    && w.Mutations == mutations
                    && w.Verified == verified,
                name + ": the early route defers without touching the marker"
            );
        }
        var control = new EarlyWorld();
        Check(
            control
                .Runtime()
                .BeforeNativeCheck(() => new[] { EarlyMod("a/mod", EarlyBind("a")) }, EarlyM1, control.M1)
                ?.Outcomes["a"]
                .Applied == true
                && control.M1.Segment == "S2",
            "A single readable root for the native marker applies early"
        );
    }

    static void EarlyRouteAppliesOnceUntilTheNextLoad()
    {
        var w = new EarlyWorld();
        var doc = Doc(EarlyBind("bind"));
        Check(
            RuntimeRuns.Early(w.Engine, doc, "pack", EarlyM1, w.M1)?.Outcomes["bind"].Applied == true
                && w.M1.Segment == "S2"
                && w.Verified == 1,
            "The early check applies once"
        );
        Check(
            RuntimeRuns.Early(w.Engine, doc, "pack", EarlyM1, w.M1)?.Outcomes["bind"].Applied == true
                && w.Verified == 1,
            "A repeated early check confirms without applying again"
        );
        Check(
            w.Engine.Apply(doc, "pack").Outcomes["bind"].Applied && w.Verified == 1,
            "The normal pass confirms the early application without applying again"
        );
        w.Engine.Reenter();
        Check(
            w.Engine.Apply(doc, "pack").Outcomes["bind"].Applied && w.Verified == 2,
            "The next load applies normally"
        );
    }

    static void EarlyRouteAppliesARenameBeforeOneThatCollides()
    {
        var w = new EarlyWorld();
        const string span =
            "{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}}";
        var doc = Doc(
            EarlyBind("r", "[\"a\",\"b\"]"),
            EarlyMarkerId("a", "World/Markers/M2", "N2"),
            EarlyMarkerId("b", "World/Markers/M3", "X1"),
            "\"d\":{\"target\":{\"scene\":\"s\",\"path\":\"Other/p\",\"component\":\"c\"},"
                + "\"relationships\":{\"crossingCoverage\":{\"additions\":{\"marker ID X1\":{\"approachA\":"
                + span
                + ",\"island\":"
                + span
                + ",\"approachB\":"
                + span
                + "}}}},\"dependsOn\":[]}"
        );
        var early = NotNull(RuntimeRuns.Early(w.Engine, doc, "pack", EarlyM1, w.M1));
        Check(
            early.Outcomes.Count == 1
                && early.Outcomes.TryGetValue("a", out var renamed)
                && renamed.Applied
                && w.M2.Id == "N2"
                && w.M3.Id == "M3"
                && w.M1.Segment == "Sjdl"
                && early.EarlyRouteUnavailable != null,
            "The early route applies the first rename and defers the rename whose marker ID a detection addition claims"
        );
    }

    static void RuntimeEarlyCheckReadsTheModsOncePerLoad()
    {
        var w = new EarlyWorld();
        var runtime = w.Runtime();
        var reads = 0;
        var mods = new[] { EarlyMod("a/mod", EarlyBind("a")) };
        Check(
            runtime
                .BeforeNativeCheck(
                    () =>
                    {
                        reads++;
                        return mods;
                    },
                    EarlyM1,
                    w.M1
                )
                ?.Outcomes["a"]
                .Applied == true
                && reads == 1,
            "The first early check reads the mods"
        );
        var untargeted = new TargetIdentity(
            "s",
            "World/Markers/M2",
            TargetKeys.MarkerComponent,
            TrackMarkerScene.Structure
        );
        Check(
            runtime.BeforeNativeCheck(
                () =>
                {
                    reads++;
                    return mods;
                },
                untargeted,
                w.M2
            ) == null
                && reads == 1,
            "A later early check in the same load reads them from its index"
        );
    }

    sealed class ThrowOnceDiagnostics : IPatchDiagnostics
    {
        public bool ThrowNext = true;
        public readonly List<PatchFailure> Rows = new List<PatchFailure>();

        public void Warning(PatchFailure failure)
        {
            if (ThrowNext)
            {
                ThrowNext = false;
                throw new InvalidOperationException("sink failure");
            }
            Rows.Add(failure);
        }
    }

    sealed class MissingBellScene : Scene
    {
        public bool Missing = true;

        public override void CheckRelationships(object target, ObjectState state)
        {
            if (Missing)
            {
                Missing = false;
                throw CrossingBellChoice.Missing("missing-bell");
            }
            base.CheckRelationships(target, state);
        }
    }

    static void UndeliveredFailureRowIsDeliveredOnRetry()
    {
        var scene = new MissingBellScene { Origin = 0 };
        scene.Objects["p"] = new List<object>
        {
            new Box { Position = new[] { 4.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        var diagnostics = new ThrowOnceDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), diagnostics, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "1.0");
        var doc = Doc(
            "\"bell\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}"
        );
        var first = runtime.ApplyLoaded(new[] { RuntimeRuns.Mod(source, doc) }, null).Single();
        Check(
            first.PresentationError != null && diagnostics.Rows.Count == 0,
            "A failed delivery leaves the row undelivered"
        );
        var retry = RuntimeRuns.Load(runtime, doc, source).Outcomes["bell"];
        Check(
            retry.Failure == FailureKind.AlreadyFailed
                && retry.Cause == FailureCause.InvalidDefinition
                && diagnostics.Rows.Count == 1
                && diagnostics.Rows[0].Cause == FailureCause.InvalidDefinition,
            "The retry delivers one row with the original cause"
        );
    }
}
