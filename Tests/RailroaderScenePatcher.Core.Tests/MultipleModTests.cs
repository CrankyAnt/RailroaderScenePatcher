// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class MultipleModTests
{
    const string Patcher = "crankyant/scene-patcher >=0.5.0";
    static readonly string[] FailedAndDependentOperations = { "after", "fail" };

    static string Info(string name, params string[] required) =>
        "{\"name\":\""
        + name
        + "\",\"version\":\"1.0\",\"dependencies\":{\"required\":["
        + String.Join(",", required.Select(r => "\"" + r + "\""))
        + "]}}";

    static string Move(string id, string path, double x, string deps = "[]") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x
        + ",0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":"
        + deps
        + "}";

    static string MarkerId(string path, string id) =>
        "\"replace\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\"},\"markerId\":\""
        + id
        + "\",\"dependsOn\":[]}";

    public static void Run()
    {
        DiscoveryConsidersOnlyDeclaringApplicableMods();
        ApplicationFollowsNativeLoadOrder();
        CompetingMarkerIdsFailBeforeEitherApplies();
        APartMarkerIdClaimsTheSameIdAsAReplacement();
        EditorChecksApplicableAndUnsavedDeclarations();
        ImportRefusesAnIdOfAnotherFile();
        PrerequisitesOrderOperationsIndependentOfArrayOrder();
        OverlapFromSeveralModsDoesNotBlockApplication();
        FailuresStayInsideTheirScenePatchFileOrOperation();
        Console.WriteLine(
            "PASS: multiple supplying mods in native load order with overlap notices and isolated failures"
        );
    }

    static void DiscoveryConsidersOnlyDeclaringApplicableMods()
    {
        var scene = new Scene { Origin = 0 };
        var declared = new Box();
        var undeclared = new Box();
        var otherMap = new Box();
        var layer = new Box();
        scene.Objects["declared"] = new List<object> { declared };
        scene.Objects["undeclared"] = new List<object> { undeclared };
        scene.Objects["other"] = new List<object> { otherMap };
        scene.Objects["layer"] = new List<object> { layer };
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.6.0", "game");
        var mods = new[]
        {
            LoadedMod.Read("a/declared", Info("Declared", Patcher), Doc(Move("m", "declared", 5))),
            LoadedMod.Read("b/undeclared", Info("Undeclared", "other/mod >=1.0"), Doc(Move("m", "undeclared", 5))),
            LoadedMod.Read("c/other-map", Info("Other map", Patcher), DocFor("elsewhere", Move("m", "other", 5))),
            LoadedMod.Read("d/layer", Info("Layer", "crankyant/scene-patcher"), DocFor("layer", Move("m", "layer", 5))),
        };
        var files = runtime.ApplyLoaded(mods, null);
        Check(
            declared.X == 5
                && layer.X == 5
                && undeclared.X == 0
                && otherMap.X == 0
                && files.Single(d => d.Mod.Source.Identifier == "b/undeclared").Result == null,
            "Only declaring applicable mods reach engine and apply"
        );
        var skip = messages.Rows.Single();
        Check(
            skip.ModIdentifier == "c/other-map"
                && skip.ReportTo == null
                && skip.Cause == FailureCause.NotApplicable
                && skip.Message.Contains("elsewhere"),
            "Other-map skip emits NotApplicable without blame"
        );
        runtime.ApplyLoaded(mods, null);
        Check(messages.Rows.Count == 1, "Repeated apply deduplicates skip warning");

        var editorMessages = new TestDiagnostics();
        new PatchRuntime(
            new PatchEngine(new Scene { Origin = 0, Maps = new[] { SceneTargetMapCheck.EditorDefaultMap } }),
            editorMessages,
            "0.6.0",
            "game"
        ).ApplyLoaded(mods, null);
        Check(
            SceneTargetMapCheck.EditorDefaultMap == "rr/editor-default-map" && editorMessages.Rows.Count == 0,
            "Editor default map suppresses map-applicability warnings"
        );

        runtime.ApplyLoaded(
            new[] { LoadedMod.Read("e/edited", Info("Edited"), Doc(Move("m", "undeclared", 7)), editTarget: true) },
            null
        );
        Check(undeclared.X == 7, "Active edit target applies before dependency declared");
        var editedElsewhere = new TestDiagnostics();
        new PatchRuntime(new PatchEngine(scene), editedElsewhere, "0.6.0", "game").ApplyLoaded(
            new[]
            {
                LoadedMod.Read(
                    "e/edited",
                    Info("Edited"),
                    DocFor("elsewhere", Move("m", "undeclared", 8)),
                    editTarget: true
                ),
            },
            null
        );
        Check(
            editedElsewhere.Rows.Count == 0 && undeclared.X == 7,
            "Edit target map mismatch emits no load diagnostic"
        );
        Check(
            LoadedMod.Read("e/edited", "{broken", Doc(Move("m", "declared", 9)), editTarget: true).Applicable,
            "The edited mod's modifications apply with an unreadable Info.json"
        );
        var unreadable = LoadedMod.Read("f/broken", "{broken", Doc(Move("m", "declared", 9)));
        Check(unreadable.Error != null && !unreadable.Applicable, "Unreadable metadata marks mod inapplicable");
    }

    static void ApplicationFollowsNativeLoadOrder()
    {
        foreach (var reversed in new[] { false, true })
        {
            var scene = new Scene { Origin = 0 };
            var sign = new Box();
            var first = new Box();
            var second = new Box();
            scene.Objects["sign"] = new List<object> { sign };
            scene.Objects["first"] = new List<object> { first };
            scene.Objects["second"] = new List<object> { second };
            var a = LoadedMod.Read(
                "a/early",
                Info("Early", Patcher),
                Doc(Move("own", "first", 1) + "," + Move("shared", "sign", 10))
            );
            var b = LoadedMod.Read(
                "b/late",
                Info("Late", Patcher),
                Doc(Move("own", "second", 2) + "," + Move("shared", "sign", 20))
            );
            var order = reversed ? new[] { b, a } : new[] { a, b };
            var files = new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.6.0", "game").ApplyLoaded(
                order,
                null
            );
            Check(
                files.Select(d => d.Mod.Source.Identifier).SequenceEqual(order.Select(p => p.Source.Identifier)),
                "Files processed in native load order"
            );
            int i1 = scene.MutationLog.IndexOf(first),
                i2 = scene.MutationLog.IndexOf(second);
            Check(
                (reversed ? i2 < i1 : i1 < i2) && sign.X == (reversed ? 10 : 20),
                "Later mod runs after earlier and writes last"
            );
        }
    }

    static (FakeMarkerWorld World, FakeMarker First, FakeMarker Second, SceneCapabilities Capabilities) TwoMarkerWorld()
    {
        var world = new FakeMarkerWorld();
        var first = new FakeMarker
        {
            Id = "Mfirst",
            Segment = "Sjdl",
            End = "a",
            Distance = 10,
        };
        var second = new FakeMarker
        {
            Id = "Msecond",
            Segment = "S9sc",
            End = "a",
            Distance = 20,
        };
        world.Objects["first"] = new List<object> { first };
        world.Objects["second"] = new List<object> { second };
        world.Load(first);
        world.Load(second);
        var caps = new SceneCapabilities(() => world.MapIds);
        caps.Add(new TrackMarkerScene(world, Capability.Unchecked));
        return (world, first, second, caps);
    }

    static void CompetingMarkerIdsFailBeforeEitherApplies()
    {
        foreach (var reversed in new[] { false, true })
        {
            var (_, first, second, caps) = TwoMarkerWorld();
            var runtime = new PatchRuntime(new PatchEngine(caps), new TestDiagnostics(), "0.6.0", "game");
            var a = LoadedMod.Read(
                "a/first",
                Info("First", Patcher),
                Doc(
                    MarkerId("first", "Mshared")
                        + ",\"independent\":{\"target\":{\"scene\":\"s\",\"path\":\"first\",\"component\":\"Track.TrackMarker\"},\"active\":false,\"dependsOn\":[]}"
                )
            );
            var b = LoadedMod.Read("b/second", Info("Second", Patcher), Doc(MarkerId("second", "Mshared")));
            var order = (reversed ? new[] { b, a } : new[] { a, b })
                .Concat(
                    new[]
                    {
                        LoadedMod.Read(
                            "c/wrong-map",
                            Info("Wrong map", Patcher),
                            DocFor("elsewhere", MarkerId("second", "Mshared"))
                        ),
                        LoadedMod.Read("d/no-dependency", Info("Undeclared"), Doc(MarkerId("second", "Mshared"))),
                    }
                )
                .ToArray();
            var result = runtime.ApplyLoaded(order, null);
            runtime.ApplyLoaded(order, null);
            Check(
                first.Id == "Mfirst"
                    && second.Id == "Msecond"
                    && result.Take(2).All(f => NotNull(f.Result).Outcomes["replace"].Failure == FailureKind.Refused)
                    && NotNull(result.Single(f => f.Mod == a).Result).Outcomes["independent"].Applied
                    && !first.Active,
                "Competing IDs refused while independent applies"
            );
        }
    }

    static void APartMarkerIdClaimsTheSameIdAsAReplacement()
    {
        const string crossing =
            "\"copy\":{\"target\":{\"scene\":\"s\",\"path\":\"Crossing Copy\",\"component\":\"c\"},\"source\":{\"scene\":\"s\",\"path\":\"Crossing Source\",\"component\":\"c\"},\"partMarkerIds\":[\"Mshared\"],\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";
        var (_, first, _, caps) = TwoMarkerWorld();
        var result = new PatchRuntime(new PatchEngine(caps), new TestDiagnostics(), "0.6.0", "game").ApplyLoaded(
            new[]
            {
                LoadedMod.Read("a/first", Info("First", Patcher), Doc(MarkerId("first", "Mshared"))),
                LoadedMod.Read("b/second", Info("Second", Patcher), Doc(crossing)),
            },
            null
        );
        Check(
            first.Id == "Mfirst"
                && result.All(f => NotNull(f.Result).Outcomes.Values.Single().Error?.Contains("Mshared") == true),
            "Part marker ID and replacement ID conflict"
        );
    }

    static void ImportRefusesAnIdOfAnotherFile()
    {
        foreach (var otherTarget in new[] { "second", "absent" })
        {
            const string owner = "a/edited";
            var (_, first, _, caps) = TwoMarkerWorld();
            var engine = new PatchEngine(caps)
            {
                AdditionalMarkerClaimSources = () =>
                    new[]
                    {
                        LoadedMod.Read("b/other", Info("Other", Patcher), Doc(MarkerId(otherTarget, "SP_Maaaaaa"))),
                    },
            };
            var store = new Store { Patch = Doc() };
            var session = new PatchEditingSession(engine, new NativeMapEditor(), store, scenePatchFileKey: owner);
            store.Patch = Doc(MarkerId("first", "SP_Maaaaaa"));
            session.CheckFileVersion();
            var before = session.ScenePatchFileText;
            Check(session.OpenImport().Applied, "Overview opens");
            var refused = session.ApplyImport();
            Check(
                !refused.Applied
                    && refused.Failure == FailureKind.Refused
                    && first.Id == "Mfirst"
                    && session.ScenePatchFileText == before,
                "Import refuses an ID that another file declares for " + otherTarget
            );
            store.Patch = Doc(MarkerId("first", "SP_Mbbbbbb"));
            session.CheckFileVersion();
            Check(
                session.OpenImport().Applied && session.ApplyImport().Applied && first.Id == "SP_Mbbbbbb",
                "Import applies a free ID"
            );
        }
    }

    static void EditorChecksApplicableAndUnsavedDeclarations()
    {
        const string owner = "a/edited";
        var (world, first, second, caps) = TwoMarkerWorld();
        var engine = new PatchEngine(caps)
        {
            AdditionalMarkerClaimSources = () =>
                new[]
                {
                    LoadedMod.Read(owner, Info("Edited", Patcher), Doc(MarkerId("first", "Mold"))),
                    LoadedMod.Read("b/other", Info("Other", Patcher), Doc(MarkerId("absent", "SP_Maaaaaa"))),
                    LoadedMod.Read(
                        "c/wrong-map",
                        Info("Wrong map", Patcher),
                        DocFor("elsewhere", MarkerId("absent", "Melse"))
                    ),
                },
        };
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, editor, new Store(), scenePatchFileKey: owner);
        editor.Session = session;
        var m1 = new TargetIdentity("s", "first", "Track.TrackMarker", TrackMarkerScene.Structure);
        var m2 = new TargetIdentity("s", "second", "Track.TrackMarker", TrackMarkerScene.Structure);
        var before = session.ScenePatchFileText;
        Check(
            session.MarkerIdRefusal(m1, "SP_Maaaaaa")?.Contains("b/other") == true,
            "Review flags ID declared in another applicable file"
        );
        Check(
            !session.SetMarkerId(m1, "SP_Maaaaaa", null).Applied
                && first.Id == "Mfirst"
                && before == session.ScenePatchFileText
                && !editor.CanUndo,
            "Apply refuses ID declared in another applicable file"
        );
        var draw = 0;
        Check(
            session.GenerateMarkerId(m1, _ => draw++ / ReplacementMarkerIds.GeneratedDraws, out _) == "SP_Mbbbbbb",
            "Generate skips ID declared in another applicable file"
        );
        Check(
            session.SetMarkerId(m1, "Melse", null).Applied && first.Id == "Melse",
            "ID in inapplicable-map file remains available"
        );
        world.UnregisterOwn(first);
        world.SetMarkerId(first, "Mfirst");
        world.Load(first);
        Check(
            session.MarkerIdRefusal(m2, "Melse") != null
                && !session.SetMarkerId(m2, "Melse", null).Applied
                && second.Id == "Msecond",
            "Unsaved document blocks same ID on another marker"
        );
        Check(
            session.SetMarkerId(m2, "Mold", null).Applied && second.Id == "Mold",
            "Unsaved document replaces edited mod's disk copy"
        );
    }

    sealed class Notices : IOverlapNotices
    {
        public readonly List<OverlapNotice> Rows = new List<OverlapNotice>();
        public Action<OverlapNotice>? Hook;

        public void Notice(OverlapNotice notice)
        {
            Hook?.Invoke(notice);
            Rows.Add(notice);
        }
    }

    static void OverlapFromSeveralModsDoesNotBlockApplication()
    {
        var scene = new Scene { Origin = 0 };
        var sign = new Box();
        var own = new Box();
        var other = new Box();
        scene.Objects["sign"] = new List<object> { sign };
        scene.Objects["own"] = new List<object> { own };
        scene.Objects["other"] = new List<object> { other };
        scene.Objects["twins"] = new List<object> { new Box(), new Box() };
        var messages = new TestDiagnostics();
        var notices = new Notices();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.6.0", "game");
        var baseMod = LoadedMod.Read(
            "a/base",
            Info("Layer Base", Patcher),
            Doc(
                Move("move", "sign", 10)
                    + ","
                    + Move("again", "sign", 11, "[\"move\"]")
                    + ","
                    + Move("twin", "twins", 1)
            )
        );
        var extension = LoadedMod.Read(
            "b/extension",
            Info("Extension", Patcher, "a/base >=1.0"),
            Doc(Move("move", "sign", 20) + "," + Move("twin", "twins", 2))
        );
        var unrelated = LoadedMod.Read("c/unrelated", Info("Unrelated", Patcher), Doc(Move("move", "other", 30)));
        var files = runtime.ApplyLoaded(new[] { baseMod, extension, unrelated }, notices);
        Check(
            messages.Rows.Count == 2
                && messages.Rows.All(r => r.Operation == "twin")
                && files.All(d =>
                    NotNull(d.Result).Outcomes.Values.Where(o => o.ResolvedTarget != null).All(o => o.Applied)
                )
                && sign.X == 20
                && other.X == 30,
            "Overlap does not block application"
        );
    }

    sealed class FailingMessages : IPatchDiagnostics
    {
        public int Calls;

        public void Warning(PatchFailure failure)
        {
            Calls++;
            throw new InvalidOperationException("injected warning delivery fault");
        }
    }

    static void FailuresStayInsideTheirScenePatchFileOrOperation()
    {
        var scene = new Scene { Origin = 0 };
        var shared = new Box();
        var earlier = new Box();
        var independent = new Box();
        var failing = new Box { X = 6 };
        var dependent = new Box();
        var later = new Box();
        foreach (
            var item in new Dictionary<string, Box>
            {
                ["shared"] = shared,
                ["earlier"] = earlier,
                ["independent"] = independent,
                ["failing"] = failing,
                ["dependent"] = dependent,
                ["later"] = later,
            }
        )
            scene.Objects[item.Key] = new List<object> { item.Value };
        scene.FailingTarget = failing;
        var messages = new TestDiagnostics();
        var notices = new Notices();
        var files = new PatchRuntime(new PatchEngine(scene), messages, "0.6.0", "game").ApplyLoaded(
            new[]
            {
                LoadedMod.Read(
                    "a/earlier",
                    Info("Earlier", Patcher),
                    Doc(Move("own", "earlier", 1) + "," + Move("shared", "shared", 1))
                ),
                LoadedMod.Read(
                    "b/partial",
                    Info("Partial", Patcher),
                    Doc(
                        Move("ok", "independent", 2)
                            + ","
                            + Move("fail", "failing", 2)
                            + ","
                            + Move("after", "dependent", 2, "[\"fail\"]")
                    )
                ),
                LoadedMod.Read("c/unreadable", Info("Unreadable", Patcher), "{broken"),
                LoadedMod.Read("d/no-metadata", "{broken", Doc(Move("own", "later", 99))),
                LoadedMod.Read(
                    "e/later",
                    Info("Later", Patcher),
                    Doc(Move("shared", "shared", 5) + "," + Move("own", "later", 5))
                ),
            },
            notices
        );
        var partial = NotNull(files[1].Result);
        Check(
            earlier.X == 1
                && partial.Outcomes["ok"].Applied
                && independent.X == 2
                && !partial.Outcomes["fail"].Applied
                && failing.X == 6
                && !partial.Outcomes["after"].Applied
                && dependent.X == 0,
            "Failures restore target and withhold dependents"
        );
        Check(
            NotNull(files[2].Result).Error != null
                && NotNull(files[2].Result).Outcomes.Count == 0
                && files[3].Result == null
                && files[3].Skipped != null
                && later.X == 5
                && shared.X == 5,
            "Unreadable files isolate without stopping later mods"
        );
        Check(
            messages.Rows.Select(r => r.Operation).OrderBy(x => x).SequenceEqual(FailedAndDependentOperations),
            "Only failed operation and dependent emit diagnostics"
        );

        shared = new Box();
        failing = new Box();
        later = new Box();
        scene = new Scene { Origin = 0 };
        scene.Objects["shared"] = new List<object> { shared };
        scene.Objects["failing"] = new List<object> { failing };
        scene.Objects["later"] = new List<object> { later };
        scene.FailingTarget = failing;
        var faulty = new FailingMessages();
        notices = new Notices { Hook = _ => throw new InvalidOperationException("injected notice fault") };
        files = new PatchRuntime(new PatchEngine(scene), faulty, "0.6.0", "game").ApplyLoaded(
            new[]
            {
                LoadedMod.Read("a/first", Info("First", Patcher), Doc(Move("shared", "shared", 1))),
                LoadedMod.Read(
                    "b/second",
                    Info("Second", Patcher),
                    Doc(Move("shared", "shared", 2) + "," + Move("fail", "failing", 2))
                ),
                LoadedMod.Read("c/third", Info("Third", Patcher), Doc(Move("own", "later", 3))),
            },
            notices
        );
        Check(
            faulty.Calls == 1
                && later.X == 3
                && shared.X == 2
                && files[1].PresentationError != null
                && NotNull(files[1].Result).Outcomes["shared"].Applied,
            "Presentation fault isolated without undoing applied work"
        );
    }

    static void PrerequisitesOrderOperationsIndependentOfArrayOrder()
    {
        foreach (var dependentFirst in new[] { true, false })
        {
            var scene = new Scene { Origin = 0 };
            var prerequisite = new Box();
            var dependent = new Box();
            scene.Objects["prerequisite"] = new List<object> { prerequisite };
            scene.Objects["dependent"] = new List<object> { dependent };
            var built = Move("build", "prerequisite", 3);
            var bound = Move("bind", "dependent", 4, "[\"build\"]");
            var mod = LoadedMod.Read(
                "a/pack",
                Info("Pack", Patcher),
                Doc(dependentFirst ? bound + "," + built : built + "," + bound)
            );
            var result = NotNull(
                new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.6.0", "game")
                    .ApplyLoaded(new[] { mod }, null)
                    .Single()
                    .Result
            );
            Check(
                result.Outcomes["build"].Applied
                    && result.Outcomes["bind"].Applied
                    && scene.MutationLog.SequenceEqual(new object[] { prerequisite, dependent }),
                "Prerequisites run before dependents regardless of JSON order"
            );
        }
    }
}
