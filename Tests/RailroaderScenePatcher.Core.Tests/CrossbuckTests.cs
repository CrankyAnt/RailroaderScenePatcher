// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class CrossbuckTests
{
    const string Scene = "BushnellWhittier-MapManager";
    const string OldRiver = "World/Roads Bryson/Old River Rd/Crossing Unprotected",
        Own = "World/Roads Bryson/Crossing Unprotected (1)",
        Nantahala = "World/Large Scenery/Nantahala/Crossing Unprotected";
    static readonly string[] OldRiverIds = { "Mbkd", "M0sh", "Mgdu" };
    static readonly string[] SortedOldRiverIds = { "M0sh", "Mbkd", "Mgdu" };
    static readonly string[] CanonicalTargetProperties = { "scene", "path", "component", "structure", "padMarkerId" };
    static readonly string[] MapIds = { "map" };
    static readonly TargetIdentity Identity = new TargetIdentity(
        Scene,
        OldRiver + "/Sign-Crossing0 (1)",
        SceneObjects.ComponentType,
        SceneObjects.Structure,
        "Mbkd"
    );
    static readonly string IdentityKey = Key(OldRiver + "/Sign-Crossing0 (1)", "Mbkd");

    public static void Run()
    {
        InventoryListsEachCrossbuckOnce();
        CrossbucksKnowTheirPadMarkerId();
        PadMarkerIdIsRefusedElsewhere();
        PadMarkerIdentityResolvesOneCrossbuck();
        PadMarkerReplacementKeepsTheSameCrossbuck();
        MoveChangesOnlyThatCrossbuck();
        EnabledHoldsAndRepeatsWithoutOffset();
        PreflightRefusalLeavesEverythingUnchanged();
        FailureAfterMutationRestoresTheCrossbuck();
        IncompleteCleanupBlocksRetry();
        EditingHistoryRemovalAndSave();
        Console.WriteLine("PASS: crossbucks at unprotected crossings");
    }

    static void PadMarkerReplacementKeepsTheSameCrossbuck()
    {
        const string oldId = "M0sh",
            newId = "Mrepair",
            path = OldRiver + "/Sign-Crossing0 (1)";
        var fixture = new Fixture();
        var buck = fixture.Bucks[Key(path, oldId)];
        var oldTarget = new TargetIdentity(Scene, path, SceneObjects.ComponentType, SceneObjects.Structure, oldId);
        var newTarget = new TargetIdentity(Scene, path, SceneObjects.ComponentType, SceneObjects.Structure, newId);
        Check(
            ReferenceEquals(fixture.Scene.Resolve(oldTarget).SingleOrDefault(), buck),
            "Existing patch resolves before pad repair"
        );
        fixture.World.CrossbuckIds[path] = fixture
            .World.CrossbuckIds[path]
            .Select(pad =>
                ReferenceEquals(pad.Crossbuck, buck) ? new CrossbuckPadIdentity(buck, oldId, newId, "Msecondpad")
                : pad.OriginalId == "Mgdu" ? new CrossbuckPadIdentity(pad.Crossbuck, pad.OriginalId, oldId)
                : pad
            )
            .ToList();
        Check(
            ReferenceEquals(fixture.Scene.Resolve(oldTarget).SingleOrDefault(), buck)
                && ReferenceEquals(fixture.Scene.Resolve(newTarget).SingleOrDefault(), buck),
            "Stored and live pad IDs both resolve the repaired crossbuck"
        );
        const string ownPath = Own + "/Sign-Crossing0 (1)";
        fixture.World.CrossbuckIds[ownPath][0] = new CrossbuckPadIdentity(fixture.Bucks[ownPath], "Mown", newId);
        var unsharedTarget = new TargetIdentity(
            Scene,
            ownPath,
            SceneObjects.ComponentType,
            SceneObjects.Structure,
            newId
        );
        Check(
            fixture.Scene.Resolve(unsharedTarget).Count == 0
                && fixture.Scene.PadMarkerRefusal(unsharedTarget) == PadMarkerProblem.Unshared,
            "Unshared path rejects padMarkerId"
        );
        var reload = new Fixture();
        const string padPath = OldRiver + "/Crossing Pad",
            secondPath = OldRiver + "/Sign-Crossing0 (2)";
        var pad = new FakeMarker
        {
            Id = oldId,
            Segment = "Nnew",
            End = "a",
            Distance = 20,
        };
        var peer = new FakeMarker
        {
            Id = oldId,
            Segment = "Sjdl",
            End = "a",
            Distance = 30,
        };
        var padWorld = new FakePadWorld();
        padWorld.Objects[padPath] = new List<object> { pad };
        padWorld.Objects[Own + "/Crossing Pad"] = new List<object> { peer };
        foreach (var marker in new[] { pad, peer })
        {
            padWorld.Load(marker);
            padWorld.Relative(marker);
            padWorld.Generated(marker);
        }
        reload.World.LivePads[reload.Bucks[Key(path, oldId)]] = pad;
        reload.World.LivePads[reload.Bucks[Key(secondPath, oldId)]] = pad;
        var capabilities = new SceneCapabilities(() => padWorld.MapIds);
        capabilities.Add(reload.Scene);
        capabilities.Add(new CrossingPadScene(padWorld, Capability.Unchecked));
        var repair =
            "\"pad-repair\":{\"target\":{\"scene\":\""
            + Scene
            + "\",\"path\":\""
            + padPath
            + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
            + CrossingPadScene.Structure
            + "\"},\"markerId\":\""
            + newId
            + "\",\"dependsOn\":[]}";
        var fresh = Modification("new-key", secondPath, pad: newId)
            .Replace("\"dependsOn\":[]", "\"dependsOn\":[\"pad-repair\"]");
        var result = new PatchEngine(capabilities).Apply(
            Doc(Modification("existing-key", path, pad: oldId), fresh, repair)
        );
        var existing = result.Outcomes["existing-key"];
        var current = result.Outcomes["new-key"];
        Check(
            result.Outcomes["pad-repair"].Applied && pad.Id == newId && peer.Id == oldId,
            "Pad takes replacement ID on reload"
        );
        Check(
            existing.Applied
                && ReferenceEquals(existing.ResolvedTarget, reload.Bucks[Key(path, oldId)])
                && current.Applied
                && ReferenceEquals(current.ResolvedTarget, reload.Bucks[Key(secondPath, oldId)])
                && ReferenceEquals(reload.Scene.Resolve(oldTarget).SingleOrDefault(), existing.ResolvedTarget),
            "Stored and dependent edits resolve expected crossbucks across pad repair"
        );
    }

    static Node Pad(string? id)
    {
        var pad = new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family();
        return id is null ? pad : pad.Id(id);
    }

    static Node Whistle(string side) =>
        new Node("Whistle Sign " + side).With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();

    static Node Buck(string name) =>
        new Node(
            name,
            new Node(
                "Sign-Crossing0",
                new Node("SignCrossing_LOD0").Solid().Lod(),
                new Node("SignCrossing_LOD1").Solid().Lod()
            )
        ).With("Helpers.Culling.RendererCuller");

    static Node Crossing(string name, string? pad) =>
        new Node(name, Pad(pad), Whistle("E"), Whistle("W"), Buck("Sign-Crossing0 (1)"), Buck("Sign-Crossing0 (2)"));

    static Node World(params string?[] oldRiverIds) =>
        new Node(
            "World",
            new Node(
                "Roads Bryson",
                new Node("Old River Rd", oldRiverIds.Select(id => Crossing("Crossing Unprotected", id)).ToArray()),
                Crossing("Crossing Unprotected (1)", "Mown")
            ),
            Node.Scenery(
                new Node(
                    "Nantahala",
                    Crossing("Crossing Unprotected", "Mnan"),
                    new Node("Nantahala Station", new Node("Depot").Solid())
                )
            )
        );

    static SceneObjectVerdict? At(IEnumerable<SceneObjectVerdict> verdicts, string path) =>
        verdicts.SingleOrDefault(v => v.Path == path);

    static void InventoryListsEachCrossbuckOnce()
    {
        var verdicts = SceneObjectRules.Classify(World(OldRiverIds));
        var bucks = verdicts.Where(v => v.Node.Name.StartsWith("Sign-Crossing0 (", StringComparison.Ordinal)).ToArray();
        Check(
            bucks.Length == 10
                && bucks.All(v =>
                    v.Disposition == GroupDisposition.Group
                    && v.Crossbuck
                    && v.Category == SceneCategory.GradeCrossing
                    && v.Kind == SceneKind.CrossingsWithoutSignals
                ),
            "Ten crossbucks classified under Grade crossing, without signals"
        );
        Check(
            bucks.Select(v => v.Path + "|" + v.PadMarkerId).Distinct().Count() == 10
                && bucks.Count(v => v.Path.StartsWith(OldRiver + "/", StringComparison.Ordinal)) == 6,
            "Crossbucks unique with padMarkerId"
        );
        Check(
            !verdicts.Any(v =>
                v.Crossbuck
                && (v.Disposition == GroupDisposition.InspectionOnly || v.Category != SceneCategory.GradeCrossing)
            )
                && At(verdicts, Nantahala + "/Sign-Crossing0 (1)")?.Category == SceneCategory.GradeCrossing
                && At(verdicts, Own + "/Sign-Crossing0 (2)")?.Category == SceneCategory.GradeCrossing,
            "All crossbuck paths stand under Grade crossing"
        );
        Check(
            verdicts.Count(v =>
                v.Disposition == GroupDisposition.ExistingFamily
                && (v.Node.Name == "Crossing Pad" || v.Node.Name.StartsWith("Whistle Sign", StringComparison.Ordinal))
            ) == 15,
            "Pads and whistle signs keep own families"
        );
        var parts = SceneObjectRules.Parts(verdicts);
        var below = parts.Where(p => bucks.Any(b => b.Path == p.GroupPath)).ToArray();
        Check(
            below.Length == 30
                && below.All(p =>
                    p.Disposition == PartDisposition.NotListed && p.Reason == SceneObjectRules.CrossbuckModels
                )
                && parts.Any(p =>
                    p.Disposition == PartDisposition.Part
                    && p.GroupPath == "World/Large Scenery/Nantahala/Nantahala Station"
                ),
            "Crossbuck models/LODs excluded while other groups keep parts"
        );
    }

    static void CrossbucksKnowTheirPadMarkerId()
    {
        var verdicts = SceneObjectRules.Classify(World(OldRiverIds));
        foreach (var buck in new[] { "/Sign-Crossing0 (1)", "/Sign-Crossing0 (2)" })
            Check(
                verdicts
                    .Where(v => v.Path == OldRiver + buck)
                    .Select(v => v.PadMarkerId)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(SortedOldRiverIds),
                "Shared path collects three padMarkerIds"
            );
        Check(
            NotNull(At(verdicts, Own + "/Sign-Crossing0 (1)")).PadMarkerId == "Mown"
                && At(verdicts, Nantahala + "/Sign-Crossing0 (1)") != null,
            "Unique path crossbucks keep plain path"
        );
        var none = SceneObjectRules.Classify(World(null, "M0sh"));
        Check(
            none.Count(v => v.Path == OldRiver + "/Sign-Crossing0 (2)" && v.PadMarkerId == null) == 1,
            "Missing pad marker ID yields null"
        );
    }

    sealed class CrossbuckWorld : FakeGroupWorld
    {
        internal readonly Dictionary<object, FakeMarker> LivePads = new Dictionary<object, FakeMarker>();

        public override IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
            base.CrossbucksAt(scene, path)
                .Select(pad =>
                    LivePads.TryGetValue(pad.Crossbuck, out var marker)
                        ? new CrossbuckPadIdentity(pad.Crossbuck, pad.OriginalId, marker.Id)
                        : pad
                )
                .ToArray();
    }

    sealed class Fixture : IDisposable
    {
        internal readonly CrossbuckWorld World = new CrossbuckWorld();
        internal readonly Dictionary<string, FakeGroup> Bucks = new Dictionary<string, FakeGroup>();
        internal readonly List<FakeGroup> Others = new List<FakeGroup>();
        internal readonly SceneObjects Scene;

        internal Fixture(params string[] oldRiverIds)
        {
            var verdicts = SceneObjectRules.Classify(
                CrossbuckTests.World(oldRiverIds.Length == 0 ? OldRiverIds : oldRiverIds)
            );
            var x = 0.0;
            var crossbucks = verdicts.Where(v => v.Crossbuck).ToArray();
            foreach (var verdict in crossbucks)
            {
                var buck = new FakeGroup { Position = new[] { 100 + (x += 10), 0, 20 }, RootCulling = null };
                buck.Parts.Clear();
                var model = buck.Add(
                    new FakePart
                    {
                        Id = "Sign-Crossing0#1",
                        Offset = new[] { 0.0, 0, 0 },
                        Empty = true,
                    }
                );
                buck.Add(
                    new FakePart
                    {
                        Id = "SignCrossing_LOD0#2",
                        Offset = new[] { 0.0, 1, 0 },
                        Parent = model,
                    }
                );
                buck.Add(
                    new FakePart
                    {
                        Id = "SignCrossing_LOD1#3",
                        Offset = new[] { 0.0, 1, 0 },
                        Parent = model,
                    }
                );
                buck.Cullers.Clear();
                buck.Cullers.Add(
                    new FakeCuller
                    {
                        Id = "RendererCuller#4",
                        OnRoot = true,
                        Simple = false,
                    }
                );
                var shared = crossbucks.Count(v => v.Path == verdict.Path) > 1;
                Bucks.Add(Key(verdict.Path, shared ? verdict.PadMarkerId : null), buck);
                if (!World.Objects.TryGetValue(verdict.Path, out var at))
                    World.Objects[verdict.Path] = at = new List<object>();
                at.Add(buck);
                if (!World.CrossbuckIds.TryGetValue(verdict.Path, out var ids))
                    World.CrossbuckIds[verdict.Path] = ids = new List<CrossbuckPadIdentity>();
                ids.Add(new CrossbuckPadIdentity(buck, verdict.PadMarkerId, NotNull(verdict.PadMarkerId)));
            }
            foreach (var other in verdicts.Where(v => v.Disposition == GroupDisposition.ExistingFamily))
            {
                var held = new FakeGroup { Position = new[] { 500 + (x += 10), 0, 20 } };
                Others.Add(held);
                World.Objects["other:" + other.Path + "#" + Others.Count] = new List<object> { held };
            }
            foreach (var buck in Bucks.Values.Concat(Others))
                World.SetActive(buck, true);
            World.Mutations = 0;
            Scene = new SceneObjects(World);
        }

        public void Dispose() => Scene.Dispose();

        internal string State() =>
            String.Join(
                ";",
                Bucks
                    .Values.Concat(Others)
                    .Select(g =>
                        String.Join(",", g.Position)
                        + "/"
                        + String.Join(",", g.Rotation)
                        + "/"
                        + g.Active
                        + "/"
                        + String.Join(",", g.Parts.SelectMany(p => p.Offset))
                    )
            );
    }

    static string Key(string path, string? padMarkerId = null) => padMarkerId == null ? path : path + "|" + padMarkerId;

    static string Modification(
        string id,
        string path,
        double x = 1500,
        string extra = "",
        bool placement = true,
        string? pad = null
    ) =>
        $"\"{id}\":{{\"target\":{{\"scene\":\"{Scene}\",\"path\":\"{path}\",\"component\":\"UnityEngine.Transform\",\"structure\":\"scene-object-v1\"{(pad == null ? "" : ",\"padMarkerId\":\"" + pad + "\"")}}}"
        + (placement ? "," + FixedPlacement(new[] { x, 0, 25 }, new[] { 0, 0.707107, 0, 0.707107 }) : "")
        + extra
        + ",\"dependsOn\":[]}";

    static Outcome ApplyOne(Fixture fixture, string item) =>
        new PatchEngine(fixture.Scene).Apply(Doc(item)).Outcomes.Values.Single();

    static void PadMarkerIdentityResolvesOneCrossbuck()
    {
        var fixture = new Fixture();
        var buck = fixture.Bucks[Key(OldRiver + "/Sign-Crossing0 (1)", "M0sh")];
        TargetIdentity Id(string path, string? pad = null) =>
            new TargetIdentity(Scene, path, SceneObjects.ComponentType, SceneObjects.Structure, pad);
        Check(
            fixture.Scene.Resolve(Id(OldRiver + "/Sign-Crossing0 (1)", "M0sh")).Single() == buck
                && fixture.Scene.Resolve(Id(OldRiver + "/Sign-Crossing0 (1)")).Count == 3
                && fixture.Scene.Resolve(Id(Own + "/Sign-Crossing0 (2)")).Single()
                    == fixture.Bucks[Own + "/Sign-Crossing0 (2)"],
            "Resolve distinguishes shared and unshared paths"
        );
        var result = new PatchEngine(fixture.Scene).Apply(
            Doc(
                Modification("shared", OldRiver + "/Sign-Crossing0 (1)"),
                Modification("unknown", OldRiver + "/Sign-Crossing0 (1)", pad: "Mzzz"),
                Modification("m0sh", OldRiver + "/Sign-Crossing0 (1)", pad: "M0sh")
            )
        );
        Check(
            !result.Outcomes["shared"].Applied
                && result.Outcomes["shared"].ResolvedTarget == null
                && !result.Outcomes["unknown"].Applied
                && result.Outcomes["unknown"].ResolvedTarget == null
                && result.Outcomes["m0sh"].Applied
                && buck.Position[0] == 500
                && fixture.World.Mutations == 1,
            "Ambiguous/missing crossbuck fails while targeted one applies"
        );
        var empty = ApplyOne(fixture, Modification("empty", OldRiver + "/Sign-Crossing0 (1)", pad: ""));
        Check(
            !empty.Applied && empty.Failure == FailureKind.Refused && empty.MapEditorOnly,
            "Empty padMarkerId refused as invalid target"
        );
    }

    static void PadMarkerIdIsRefusedElsewhere()
    {
        var fixture = new Fixture();
        var result = new PatchEngine(fixture.Scene).Apply(
            Doc(
                Modification("own", Own + "/Sign-Crossing0 (1)", pad: "Mown"),
                Modification("station", "World/Large Scenery/Nantahala/Nantahala Station", pad: "Mbkd")
            )
        );
        Check(
            !result.Outcomes["own"].Applied
                && NotNull(result.Outcomes["own"].Error)
                    .Contains(TargetIdentity.PadMarkerText(PadMarkerProblem.Unshared))
                && !result.Outcomes["station"].Applied
                && NotNull(result.Outcomes["station"].Error)
                    .Contains(TargetIdentity.PadMarkerText(PadMarkerProblem.NotAccepted)),
            "Unshared path and non-crossbuck refuse padMarkerId"
        );
        var childDoc = Doc(
            Modification("part", OldRiver + "/Sign-Crossing0 (1)", pad: "Mbkd")
                .Replace("scene-object-v1", "child-object-v1")
        );
        var parts = new PatchEngine(new ChildObjects(fixture.World, new PartHolds())).Apply(childDoc).Outcomes["part"];
        var composed = new SceneCapabilities(() => fixture.World.Maps);
        composed.Add(fixture.Scene);
        composed.Add(new ChildObjects(fixture.World, new PartHolds()));
        var viaParts = new PatchEngine(composed).Apply(childDoc).Outcomes["part"];
        var viaGroups = new PatchEngine(composed)
            .Apply(Doc(Modification("group", OldRiver + "/Sign-Crossing0 (2)", pad: "Mgdu")))
            .Outcomes["group"];
        Check(
            !parts.Applied
                && NotNull(parts.Error).Contains(TargetIdentity.PadMarkerText(PadMarkerProblem.NotAccepted))
                && !viaParts.Applied
                && NotNull(viaParts.Error).Contains(TargetIdentity.PadMarkerText(PadMarkerProblem.NotAccepted))
                && viaGroups.Applied
                && fixture.Bucks[Key(OldRiver + "/Sign-Crossing0 (2)", "Mgdu")].Position[0] == 500
                && fixture.World.Mutations == 1,
            "Only crossbuck adapter accepts padMarkerId"
        );
        var store = new Store
        {
            Patch = Doc(
                Modification("hand", OldRiver + "/Sign-Crossing0 (1)", pad: "Mbkd")
                    .Replace(
                        "\"component\":\"UnityEngine.Transform\",\"structure\":\"scene-object-v1\"",
                        "\"component\":\"Other.Component\""
                    )
            ),
        };
        Check(
            new PatchEditingSession(new PatchEngine(fixture.Scene), new NativeMapEditor(), store).MinimumPatcherVersion
                == "0.5.0",
            "padMarkerId raises minimum version to 0.5.0"
        );
    }

    static void MoveChangesOnlyThatCrossbuck()
    {
        foreach (
            var (path, pad) in new[]
            {
                (OldRiver + "/Sign-Crossing0 (2)", "Mbkd"),
                (Own + "/Sign-Crossing0 (1)", (string?)null),
            }
        )
        {
            var fixture = new Fixture();
            var key = Key(path, pad);
            var buck = fixture.Bucks[key];
            var models = buck.Parts.SelectMany(p => p.Offset).ToArray();
            string Rest() =>
                String.Join(
                    ";",
                    fixture
                        .Bucks.Where(pair => pair.Key != key)
                        .Select(pair => String.Join(",", pair.Value.Position) + pair.Value.Active)
                ) + fixture.Others.Select(o => String.Join(",", o.Position) + o.Active).Aggregate("", (a, b) => a + b);
            var others = Rest();
            Check(
                ApplyOne(fixture, Modification("move", path, pad: pad)).Applied
                    && buck.Position.SequenceEqual(new[] { 500.0, 0, 25 })
                    && buck.Rotation[1] == 0.707107
                    && buck.Parts.SelectMany(p => p.Offset).SequenceEqual(models)
                    && buck.Cullers.Single().Registered.SequenceEqual(new[] { 500.0, 0, 25 })
                    && Rest() == others,
                "Move updates only target crossbuck and its culler"
            );
        }
    }

    static void EnabledHoldsAndRepeatsWithoutOffset()
    {
        var fixture = new Fixture();
        var path = OldRiver + "/Sign-Crossing0 (1)";
        var buck = fixture.Bucks[Key(path, "Mgdu")];
        Check(
            ApplyOne(
                fixture,
                Modification("off", path, extra: ",\"active\":false", placement: false, pad: "Mgdu")
            ).Applied
                && !buck.Active
                && buck.Cullers.Single().Registered == null,
            "Disable deactivates and releases culler"
        );
        Check(
            ApplyOne(
                fixture,
                Modification("on", path, extra: ",\"active\":true", placement: false, pad: "Mgdu")
            ).Applied
                && buck.Active
                && buck.Cullers.Single().Registered != null,
            "Enable re-registers culler"
        );
        var engine = new PatchEngine(fixture.Scene);
        engine.Apply(Doc(Modification("move", path, pad: "Mgdu")));
        Check(
            engine.Apply(Doc(Modification("move", path, pad: "Mgdu"))).Outcomes["move"].Applied
                && buck.Position.SequenceEqual(new[] { 500.0, 0, 25 }),
            "Repeat apply accumulates no offset"
        );
        fixture.World.Origin = 1010;
        Check(
            ApplyOne(fixture, Modification("move", path, pad: "Mgdu")).Applied && buck.Position[0] == 490,
            "Different origin reaches same map placement"
        );
    }

    static void PreflightRefusalLeavesEverythingUnchanged()
    {
        var fixture = new Fixture();
        var before = fixture.State();
        fixture.World.Refused = Refusal.Custom("The group's scene is not loaded");
        var outcome = ApplyOne(fixture, Modification("move", Identity.Path, pad: "Mbkd"));
        Check(
            !outcome.Applied
                && outcome.Failure == FailureKind.Refused
                && fixture.World.Mutations == 0
                && fixture.State() == before,
            "Refused crossbuck untouched"
        );
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(fixture.Scene), mapEditor, new Store());
        mapEditor.Session = session;
        var text = session.ScenePatchFileText;
        Check(
            !session.Edit(Identity, new Placement(new[] { 1500.0, 0, 25 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && session.ScenePatchFileText == text
                && fixture.World.Mutations == 0
                && !mapEditor.CanUndo,
            "Session refusal preserves scene, file, and history"
        );
    }

    static void FailureAfterMutationRestoresTheCrossbuck()
    {
        foreach (
            var (inject, extra) in new (Action<FakeGroupWorld>, string)[]
            {
                (w => w.ThrowAfterPlacement = true, ",\"active\":false"),
                (w => w.SkipCullingRefresh = true, ""),
                (w => w.LeavePartBehind = true, ""),
            }
        )
        {
            var fixture = new Fixture();
            var buck = fixture.Bucks[IdentityKey];
            var position = buck.Position.ToArray();
            var before = fixture.State();
            inject(fixture.World);
            var outcome = ApplyOne(fixture, Modification("move", Identity.Path, extra: extra, pad: "Mbkd"));
            Check(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && fixture.State() == before
                    && buck.Cullers.Single().Registered.SequenceEqual(position),
                "Failure restores placement, activity, and culling"
            );
        }
    }

    static void IncompleteCleanupBlocksRetry()
    {
        var fixture = new Fixture();
        fixture.World.LeavePartBehind = fixture.World.KeepPartBehind = true;
        var engine = new PatchEngine(fixture.Scene);
        var outcome = engine.Apply(Doc(Modification("move", Identity.Path, pad: "Mbkd"))).Outcomes["move"];
        Check(
            !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0,
            "Incomplete cleanup reported"
        );
        fixture.World.LeavePartBehind = fixture.World.KeepPartBehind = false;
        var mutations = fixture.World.Mutations;
        var retry = engine.Apply(Doc(Modification("again", Identity.Path, 1520, pad: "Mbkd"))).Outcomes["again"];
        Check(
            !retry.Applied && retry.Failure == FailureKind.Blocked && fixture.World.Mutations == mutations,
            "Retry blocked until verified"
        );
    }

    static void EditingHistoryRemovalAndSave()
    {
        var fixture = new Fixture();
        var buck = fixture.Bucks[IdentityKey];
        var position = buck.Position.ToArray();
        var store = new Store { Info = Store.UnlistedInfo };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(fixture.Scene), mapEditor, store);
        mapEditor.Session = session;
        var moved = new Placement(new[] { 1500.0, 0, 25 }, new[] { 0, 0.707107, 0, 0.707107 });
        Check(
            session.Edit(Identity, moved, null).Applied
                && buck.Position[0] == 500
                && session.Edit(Identity, null, false).Applied
                && !buck.Active,
            "Move and disable apply"
        );
        var item = NotNull(
            (JObject?)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single().First
        );
        var target = NotNull((JObject?)item["target"]);
        Check(
            (string?)target["path"] == OldRiver + "/Sign-Crossing0 (1)"
                && (string?)target["padMarkerId"] == "Mbkd"
                && (string?)target["structure"] == SceneObjects.Structure
                && item["placement"] != null
                && (bool)NotNull(item["active"]) == false
                && target.Properties().Select(p => p.Name).SequenceEqual(CanonicalTargetProperties),
            "File records crossbuck identity in canonical property order"
        );
        var all = new[] { SaveItem.MapData, SaveItem.PatchFile, SaveItem.PatcherDependency };
        void Persistence(bool dirty, SaveItem[] outstanding, string step) =>
            Check(
                mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding),
                step + ": dirty=" + mapEditor.IsDirty
            );
        Persistence(true, all, "After edits");
        mapEditor.Undo();
        Check(buck.Active && buck.Position[0] == 500, "Undo enables");
        Persistence(true, all, "After Undo disable");
        mapEditor.Undo();
        Check(buck.Position.SequenceEqual(position), "Undo restores placement");
        Persistence(false, Array.Empty<SaveItem>(), "After Undo all");
        mapEditor.Redo();
        Check(buck.Position[0] == 500, "Redo move");
        mapEditor.Redo();
        Check(!buck.Active, "Redo disable");
        Persistence(true, all, "After Redo");
        Check(
            mapEditor.Save() == null
                && !mapEditor.IsDirty
                && store.Info.Contains("crankyant/scene-patcher >=0.5.0")
                && (int)NotNull(JObject.Parse(NotNull(store.Patch))["formatVersion"]) == 1,
            "Save updates metadata and formatVersion 1"
        );
        Persistence(false, Array.Empty<SaveItem>(), "After Save");
        var reloaded = new Fixture();
        var replay = new PatchEngine(reloaded.Scene).Apply(NotNull(store.Patch));
        var again = reloaded.Bucks[IdentityKey];
        Check(
            replay.Outcomes.Values.Single().Applied
                && again.Position[0] == 500
                && !again.Active
                && again.Parts.Count == 3
                && reloaded.Bucks.Count == 10
                && reloaded.Bucks.Where(pair => pair.Key != IdentityKey).All(pair => pair.Value.Active),
            "Reload reproduces target crossbuck edits only"
        );
        Check(
            session.Remove(Identity).Applied && buck.Position.SequenceEqual(position) && buck.Active,
            "Remove restores native state"
        );
        mapEditor.Undo();
        Check(
            buck.Position[0] == 500 && !buck.Active && !mapEditor.IsDirty,
            "Undo removal restores edits and clean state"
        );
        var strict = new Store
        {
            Info =
                "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}",
        };
        var strictEditor = new NativeMapEditor();
        var kept = new PatchEditingSession(new PatchEngine(new Fixture().Scene), strictEditor, strict);
        strictEditor.Session = kept;
        Check(
            kept.Edit(Identity, moved, null).Applied
                && strictEditor.Save() == null
                && strict.Info.Contains(">=0.9.0")
                && !strict.Info.Contains(">=0.5.0"),
            "Stricter dependency constraint retained"
        );
        var row = new SceneObservation(
            buck,
            Identity,
            FamilyId.SceneObject,
            true,
            new double[] { 1, 2, 3 },
            new double[] { 0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "Move this crossbuck",
            new SceneObservationDetails { Category = SceneCategory.GradeCrossing, Crossbuck = true }
        );
        var copied = NotNull(JObject.Parse(PatchEditingSession.CopyId(MapIds, row))["target"]);
        Check(
            (string?)copied["path"] == OldRiver + "/Sign-Crossing0 (1)" && (string?)copied["padMarkerId"] == "Mbkd",
            "Copy ID includes raw path and padMarkerId"
        );
    }
}
