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
using RailroaderScenePatcher.Core.Scene;

static class LakeSurfaceTests
{
    const string LogPond = "World/Large Scenery/Whittier/Whittier Log Pond",
        Water = LogPond + "/Whittier Saw Mill Log Pond",
        Logs = LogPond + "/LogPond",
        Fontana1 = "World/Rivers/Fontana Lake (1)",
        Fontana2 = "World/Rivers/Fontana Lake (2)";
    const string Lake = "LakePolygon",
        Renderer = "UnityEngine.MeshRenderer",
        Culler = "Helpers.Culling.RendererCuller";

    internal static Node World() =>
        new Node(
            "World",
            Node.Scenery(
                new Node(
                    "Whittier",
                    new Node(
                        "Whittier Log Pond",
                        new Node("Whittier Saw Mill Log Pond").With(Lake, Renderer).Solid(),
                        new Node("LogPond").With("Scenery.LogPond")
                    ),
                    new Node("Whittier Saw Mill Culled", new Node("Saw Shed").Solid())
                )
            ),
            new Node(
                "Rivers",
                new Node("Fontana Lake (1)").With(Lake, Renderer, Culler).Solid(),
                new Node("Fontana Lake (2)").With(Lake, Renderer, Culler).Solid()
            )
        );

    static SceneObjectVerdict? At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) =>
        verdicts.SingleOrDefault(v => v.Path == path);

    public static void Run()
    {
        InventoryListsLakeSurfacesWithTheirParts();
        StaticBatchRefusesAMove();
        LakeEditsApplyRepeatAndRestore();
        Console.WriteLine("PASS: lake surfaces");
    }

    static void InventoryListsLakeSurfacesWithTheirParts()
    {
        var verdicts = SceneObjectRules.Classify(World());
        foreach (var path in new[] { LogPond, Fontana1, Fontana2 })
        {
            var group = verdicts.Where(v => v.Path == path).ToArray();
            Assert(
                group.Length == 1 && group[0].Disposition == GroupDisposition.Group,
                path
                    + " is listed once as a group: "
                    + String.Join(", ", group.Select(g => g.Disposition + " " + g.Reason))
            );
        }
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        Assert(
            parts.Count(p => p.Path == Water) == 1 && parts.Count(p => p.Path == Logs) == 1,
            "The water mesh and the logs are each one part of the log pond: "
                + String.Join(", ", parts.Select(p => p.Path))
        );
        Assert(
            parts
                .Where(p => p.Path.StartsWith(LogPond + "/", StringComparison.Ordinal))
                .All(p => p.GroupPath == LogPond),
            "The log pond's parts belong to its group"
        );
        Assert(
            !parts.Any(p => p.GroupPath == Fontana1 || p.GroupPath == Fontana2),
            "A Fontana lake is one object without parts"
        );
        var bare = At(
            SceneObjectRules.Classify(
                new Node(
                    "World",
                    Node.Scenery(
                        new Node("Whittier", new Node("Whittier Log Pond", new Node("LogPond").With("Scenery.LogPond")))
                    )
                )
            ),
            LogPond
        );
        Assert(
            bare?.Disposition == GroupDisposition.Group,
            "The logs alone give the log pond physical presence: " + bare?.Disposition + " " + bare?.Reason
        );
    }

    static void StaticBatchRefusesAMove()
    {
        Assert(
            SceneObjectRules.StaticBatchRefusal(Array.Empty<StaticBatchedRenderer>()) == null,
            "An object without static-batched renderers may move"
        );
        var lake = new StaticBatchedRenderer("Fontana Lake (1)", new[] { Lake, Renderer, Culler });
        var clockFace = new StaticBatchedRenderer("Bryson Depot Clock Face", new[] { Renderer });
        var turned = new[] { 0, 0.7071068, 0, 0.7071068 };
        foreach (
            var (name, batched, named) in new[]
            {
                ("lake surface", new[] { lake }, lake),
                ("static-batched scenery", new[] { clockFace }, clockFace),
                ("lake below other scenery", new[] { clockFace, lake }, lake),
            }
        )
        {
            bool NamesOnly(string? reason) =>
                !String.IsNullOrEmpty(reason)
                && reason.Contains(named.Name)
                && batched.Where(other => other.Name != named.Name).All(other => !reason.Contains(other.Name));
            foreach (
                var (edit, position, rotation) in new[]
                {
                    ("move", FontanaTarget, Upright),
                    ("rotation", FontanaSerialized, turned),
                }
            )
            {
                var f = new Lakes();
                f.World.StaticBatched[f.Fontana] = batched.ToList();
                var outcome = f
                    .Engine.Apply(Doc(GroupMod("move-fontana", Fontana1, position, rotation: rotation)))
                    .Outcomes["move-fontana"];
                Assert(
                    !outcome.Applied
                        && outcome.Failure == FailureKind.Refused
                        && outcome.RefusalCode == RefusalCode.StaticBatch
                        && NamesOnly(outcome.Error)
                        && f.World.Mutations == 0
                        && Near(f.At(f.Fontana), FontanaSerialized),
                    "A "
                        + edit
                        + " of "
                        + name
                        + " is refused before mutation with its reason: "
                        + outcome.Failure
                        + " "
                        + outcome.RefusalCode
                        + " "
                        + outcome.Error
                );
                var s = new Lakes();
                s.World.StaticBatched[s.Fontana] = batched.ToList();
                var store = new Store();
                var mapEditor = new NativeMapEditor();
                var editing = new PatchEditingSession(s.Engine, mapEditor, store);
                mapEditor.Session = editing;
                var before = editing.ScenePatchFileText;
                var result = editing.Edit(GroupId(Fontana1), new Placement(position, rotation), null);
                Assert(
                    !result.Applied
                        && NamesOnly(result.Error)
                        && editing.ScenePatchFileText == before
                        && editing.ModificationCount == 0
                        && s.World.Mutations == 0
                        && !mapEditor.IsDirty
                        && Near(s.At(s.Fontana), FontanaSerialized),
                    "In scene patch editing a "
                        + edit
                        + " of "
                        + name
                        + " is refused and the file and the world stay unchanged: "
                        + result.Error
                );
            }
        }
        var hidden = new Lakes();
        hidden.World.StaticBatched[hidden.Fontana] = new List<StaticBatchedRenderer> { lake };
        var hide = hidden.Engine.Apply(Doc(GroupMod("hide-fontana", Fontana1, active: false))).Outcomes["hide-fontana"];
        Assert(hide.Applied && !hidden.Fontana.Active, "Disabling a batched lake still applies: " + hide.Error);
        var part = new Lakes();
        part.World.StaticBatched[part.WaterMesh] = new List<StaticBatchedRenderer>
        {
            new StaticBatchedRenderer("Whittier Saw Mill Log Pond", new[] { Lake, Renderer }),
        };
        var water = part.Engine.Apply(Doc(Mod("move-water", Water, ChildObjects.Structure, LogsTarget))).Outcomes[
            "move-water"
        ];
        Assert(
            !water.Applied
                && water.Failure == FailureKind.Refused
                && water.RefusalCode == RefusalCode.StaticBatch
                && part.World.Mutations == 0,
            "A batched water part move is refused before mutation with its code: "
                + water.RefusalCode
                + " "
                + water.Error
        );
        var g = new ChildObjectTests.Fixture();
        g.World.StaticBatched[g.Group] = new List<StaticBatchedRenderer> { lake };
        var gStore = new Store();
        var gEditor = new NativeMapEditor();
        var gSession = new PatchEditingSession(g.Engine, gEditor, gStore);
        gEditor.Session = gSession;
        var inventory = new SceneInventory(g.Scene);
        inventory.Refresh();
        string? refused = null;
        try
        {
            _ = OneObjectGesture.Begin(
                g.Engine,
                gSession,
                new TargetIdentity(
                    SceneName,
                    "World/Large Scenery/Whittier/Whittier Saw Mill",
                    SceneObjects.ComponentType,
                    SceneObjects.Structure
                ),
                inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, g.Group)))
            );
        }
        catch (InvalidOperationException e)
        {
            refused = e.Message;
        }
        Assert(
            refused != null && g.World.Mutations == 0,
            "A gizmo gesture on a batched lake is refused before it moves anything: " + refused
        );
    }

    const string SceneName = "BushnellWhittier-MapManager";

    sealed class Lakes : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Pond = new FakeGroup
        {
            Parts = new List<FakePart>(),
            Cullers = new List<FakeCuller>(),
            RootCulling = null,
        };
        public readonly FakeGroup Fontana = new FakeGroup
        {
            Position = new[] { -400.0, 5, 300 },
            Parts = new List<FakePart>(),
            Cullers = new List<FakeCuller>(),
            RootCulling = null,
        };
        public readonly FakeCuller FontanaCuller = new FakeCuller
        {
            Id = "RendererCuller#7",
            OnRoot = true,
            Simple = false,
            Radius = 150,
            Serialized = 150,
        };
        public readonly FakePart WaterMesh,
            LogsPart;
        public readonly PatchEngine Engine;
        public SceneCapabilities Scene;

        public Lakes()
        {
            WaterMesh = Pond.Add(
                new FakePart { Id = "Whittier Saw Mill Log Pond#1", Offset = new[] { 284.0, -3, -870 } }
            );
            LogsPart = Pond.Add(new FakePart { Id = "LogPond#2", Offset = new[] { 257.0, -3, -904 } });
            Fontana.Cullers.Add(FontanaCuller);
            var verdicts = SceneObjectRules.Classify(LakeSurfaceTests.World());
            World.GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v);
            World.Verdicts = SceneObjectRules.Parts(verdicts).ToDictionary(v => v.Path, v => v);
            World.Objects[LogPond] = new List<object> { Pond };
            World.Objects[Fontana1] = new List<object> { Fontana };
            World.PartsAt[Water] = new List<object> { WaterMesh };
            World.PartsAt[Logs] = new List<object> { LogsPart };
            World.SetActive(Pond, true);
            World.SetActive(Fontana, true);
            World.Mutations = 0;
            var holds = new PartHolds();
            var scene = Scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds));
            scene.Add(new ChildObjects(World, holds));
            Engine = new PatchEngine(scene);
        }

        public void Dispose()
        {
            Scene.Dispose();
            World.Dispose();
        }

        public double[] At(FakePart part) =>
            (
                World.ObservePart(part).Part.Placement
                ?? throw new InvalidOperationException("The fake has no placement")
            ).Position.ToArray();

        public double[] At(FakeGroup group) =>
            (
                World.Observe(group).Root.Placement ?? throw new InvalidOperationException("The fake has no placement")
            ).Position.ToArray();

        public double[]? Culls() =>
            FontanaCuller.Registered == null
                ? null
                : new[]
                {
                    FontanaCuller.Registered[0] + World.Origin,
                    FontanaCuller.Registered[1],
                    FontanaCuller.Registered[2],
                };

        public string Where() =>
            "pond="
            + N(At(Pond))
            + "; water="
            + N(At(WaterMesh))
            + "; logs="
            + N(At(LogsPart))
            + "; fontana="
            + N(At(Fontana))
            + "; culls="
            + (Culls() is { } culls ? N(culls) : "none");
    }

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(
        string id,
        string path,
        string structure,
        double[]? position = null,
        bool? active = null,
        double[]? rotation = null
    ) => SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, position, rotation, active);

    static string GroupMod(
        string id,
        string path,
        double[]? position = null,
        bool? active = null,
        double[]? rotation = null
    ) => Mod(id, path, SceneObjects.Structure, position, active, rotation);

    static TargetIdentity GroupId(string path) =>
        new TargetIdentity(SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure);

    static TargetIdentity PartId(string path) =>
        new TargetIdentity(SceneName, path, ChildObjects.ComponentType, ChildObjects.Structure);

    static readonly double[] Upright =  { 0, 0, 0, 1 },
        PondTarget =  { 1350, 10, 60 },
        FontanaTarget =  { 700, 5, 420 },
        LogsTarget =  { 1300, 7, -800 };
    static readonly double[] PondSerialized =  { 1100, 10, 20 },
        FontanaSerialized =  { 600, 5, 300 },
        LogsSerialized =  { 1357, 7, -884 };

    static void LakeEditsApplyRepeatAndRestore()
    {
        var f = new Lakes();
        Assert(Near(f.Culls(), FontanaSerialized), "The unedited lake culls at its serialized place");
        var doc = Doc(GroupMod("move-pond", LogPond, PondTarget), GroupMod("move-fontana", Fontana1, FontanaTarget));
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied), "The lake modifications apply");
        Assert(
            Near(f.At(f.Pond), PondTarget)
                && Near(f.At(f.WaterMesh), new[] { 1634.0, 7, -810 })
                && Near(f.At(f.LogsPart), new[] { 1607.0, 7, -844 }),
            "Water mesh and logs move with the log pond"
        );
        Assert(
            Near(f.At(f.Fontana), FontanaTarget) && Near(f.Culls(), FontanaTarget),
            "The moved lake culls at its new place"
        );
        var first = f.Where();
        Assert(
            f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && f.Where() == first,
            "Repeated application accumulates no offset"
        );
        var shifted = new Lakes();
        shifted.World.Origin = 1010;
        Assert(
            shifted.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied)
                && N(shifted.At(shifted.Pond)) == N(PondTarget)
                && N(shifted.At(shifted.Fontana)) == N(FontanaTarget),
            "A load at another origin reaches the same map placements"
        );
        var hidden = new Lakes();
        Assert(
            hidden
                .Engine.Apply(
                    Doc(
                        GroupMod("hide-fontana", Fontana1, active: false),
                        Mod("move-logs", Logs, ChildObjects.Structure, LogsTarget, false)
                    )
                )
                .Outcomes.Values.All(o => o.Applied)
                && !hidden.Fontana.Active
                && hidden.Culls() == null
                && !hidden.LogsPart.Active
                && Near(hidden.At(hidden.LogsPart), LogsTarget)
                && Near(hidden.At(hidden.WaterMesh), new[] { 1384.0, 7, -850 }),
            "A disabled lake holds no culling sphere, and logs move and disable on their own"
        );
        var wrong = new Lakes().Engine.Apply(
            Doc(
                Mod("root-as-part", LogPond, ChildObjects.Structure, PondTarget),
                Mod("logs-as-group", Logs, SceneObjects.Structure, PondTarget)
            )
        );
        Assert(
            wrong.Outcomes.Values.All(o => !o.Applied),
            "A lake root does not resolve as a part, nor its logs as a group"
        );
    }
}
