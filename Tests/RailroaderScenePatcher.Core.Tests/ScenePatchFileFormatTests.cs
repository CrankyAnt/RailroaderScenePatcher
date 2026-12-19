// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class ScenePatchFileFormatTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c");
    static readonly double[] At130 =  { 130.0, 2.0, 3.0 },
        At170 =  { 170.0, 2.0, 3.0 },
        Identity =  { 0.0, 0.0, 0.0, 1.0 };
    const string Head = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":";

    static string Target(string path) => "\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"}";

    static string Place(string path, double x = 112) =>
        "{"
        + Target(path)
        + ",\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";

    static string Cover(string path, string coverage) =>
        "{" + Target(path) + ",\"relationships\":{\"crossingCoverage\":" + coverage + "},\"dependsOn\":[]}";

    const string Ranges =
        "\"approachA\":{\"from\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":1},\"to\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":2}},\"island\":{\"from\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":2},\"to\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":3}},\"approachB\":{\"from\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":3},\"to\":{\"segment\":\"S\",\"end\":\"a\",\"distance\":4}}";

    sealed class World
    {
        public Scene Scene = new Scene();
        public Box Box = new Box { Position = new[] { 7.0, 8.0, 9.0 }, Rotation = new[] { 1.0, 0.0, 0.0, 0.0 } };
        public Box Other = new Box { Position = new[] { -50.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };

        public World()
        {
            Scene.Objects["p"] = new List<object> { Box };
            Scene.Objects["q"] = new List<object> { Other };
        }

        public bool Untouched =>
            Box.Position.SequenceEqual(new[] { 7.0, 8.0, 9.0 })
            && Box.Rotation.SequenceEqual(new[] { 1.0, 0.0, 0.0, 0.0 });
    }

    public static void Run()
    {
        KeyedScenePatchFileApplies();
        WholeScenePatchFileIsRejectedAndProtected();
        ModificationFaultsFailOnlyTheirModification();
        UnsupportedAndInvalidDefinitionsAreRefusedBeforeMutation();
        Console.WriteLine(
            "PASS: keyed shape, whole scene patch file rejection with overwrite protection and faults isolated to their modification"
        );
    }

    static void KeyedScenePatchFileApplies()
    {
        var w = new World();
        var result = new PatchEngine(w.Scene).Apply(
            Head + "{\"move-p\":" + Place("p") + ",\"move-q\":" + Place("q", 160) + "}}"
        );
        Assert(
            result.Error == null
                && result.Outcomes.Count == 2
                && result.Outcomes["move-p"].Applied
                && result.Outcomes["move-q"].Applied
                && w.Box.X == 12
                && w.Other.X == 60,
            "Modifications are read from an object keyed by modification ID: " + result.Error
        );
    }

    static void WholeScenePatchFileIsRejectedAndProtected()
    {
        var valid = "\"valid\":" + Place("p");
        var cases = new[]
        {
            (
                "an array-form modifications of the earlier shape",
                string.Concat(Head + "[{\"id\":\"valid\",", Place("p").AsSpan(1), "]}")
            ),
            ("an empty array-form modifications", Head + "[]}"),
            ("modifications that is a string", Head + "\"none\"}"),
            ("modifications that is null", Head + "null}"),
            ("a missing modifications", "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"}}"),
            ("an empty modification key", Head + "{" + valid + ",\"\":" + Place("q") + "}}"),
            ("a modification key of only whitespace", Head + "{" + valid + ",\" \\t\":" + Place("q") + "}}"),
            ("a modification value that is an array", Head + "{" + valid + ",\"list\":[]}}"),
            ("a modification value that is a number", Head + "{" + valid + ",\"number\":42}}"),
            ("a modification value that is null", Head + "{" + valid + ",\"nothing\":null}}"),
            ("a repeated modification key", Head + "{" + valid + ",\"valid\":" + Place("q") + "}}"),
            (
                "a repeated property name inside a modification",
                Head
                    + "{"
                    + valid
                    + ",\"twice\":"
                    + Place("q").Replace("\"mode\":\"fixed\"", "\"mode\":\"fixed\",\"mode\":\"fixed\"")
                    + "}}"
            ),
            (
                "a repeated property name deep inside unknown content",
                "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"future\":{\"list\":[{\"x\":{\"y\":1,\"y\":2}}]},\"modifications\":{"
                    + valid
                    + "}}"
            ),
        };
        foreach (var (scenario, text) in cases)
        {
            var w = new World();
            var engine = new PatchEngine(w.Scene);
            var result = engine.Apply(text);
            Assert(
                !String.IsNullOrEmpty(result.Error) && result.MapEditorOnly && result.Outcomes.Count == 0,
                scenario
                    + ": the whole scene patch file is rejected as structurally invalid without individual outcomes: "
                    + result.Error
            );
            Assert(
                w.Scene.ResolveCalls == 0 && w.Scene.MutationCalls == 0 && w.Untouched,
                scenario + ": no operation runs, including the valid modification"
            );
            Assert(
                ScenePatchFile.Load(text) is UnreadableScenePatchFile { Error.Length: > 0 },
                scenario + ": the scene patch file is not writable"
            );
            var store = new Store { Patch = text };
            var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(engine, mapEditor, store);
            mapEditor.Session = session;
            Assert(session.Blocked != null, scenario + ": scene patch editing reports the protected scene patch file");
            var edit = session.Edit(P, new Placement(At130, Identity), null);
            Assert(
                !edit.Applied
                    && w.Untouched
                    && mapEditor.Save() == null
                    && store.PatchWrites == 0
                    && ReferenceEquals(store.Patch, text),
                scenario + ": an edit is refused and a Save leaves the file's text as it is"
            );
        }
    }

    static void ModificationFaultsFailOnlyTheirModification()
    {
        var addition = "{\"additions\":{\"shared\":{" + Ranges + "}}}";
        var cases = new[]
        {
            ("a crossingCoverage that is an array", Cover("p", "[]")),
            ("a crossingCoverage that is a string", Cover("p", "\"all\"")),
            ("a crossingCoverage that is null", Cover("p", "null")),
            ("an empty crossingCoverage", Cover("p", "{}")),
            ("circuits that is an array", Cover("p", "{\"circuits\":[]}")),
            ("additions that is a number", Cover("p", "{\"additions\":7}")),
            ("an empty circuits", Cover("p", "{\"circuits\":{}}")),
            ("an empty additions", Cover("p", "{\"circuits\":{\"Pipr\":{\"detach\":true}},\"additions\":{}}")),
            ("an empty circuit key", Cover("p", "{\"circuits\":{\"\":{\"detach\":true}}}")),
            ("an addition key of only whitespace", Cover("p", "{\"additions\":{\" \":{" + Ranges + "}}}")),
            ("a circuit entry that is not an object", Cover("p", "{\"circuits\":{\"Pipr\":true}}")),
        };
        foreach (var (scenario, bad) in cases)
        {
            var w = new World();
            var text = Head + "{\"bad\":" + bad + ",\"good\":" + Place("q", 160) + "}}";
            var engine = new PatchEngine(w.Scene);
            var result = engine.Apply(text);
            Assert(
                result.Error == null && result.Outcomes.Count == 2,
                scenario + ": the scene patch file itself is read: " + result.Error
            );
            var outcome = result.Outcomes["bad"];
            Assert(
                !outcome.Applied
                    && outcome.Cause == FailureCause.InvalidDefinition
                    && !outcome.MapEditorOnly
                    && w.Untouched,
                scenario + ": the modification fails as an invalid definition before any mutation: " + outcome.Error
            );
            Assert(
                result.Outcomes["good"].Applied && w.Other.X == 60,
                scenario + ": the other modification still applies"
            );
            AssertPreserved(w, engine, text, scenario);
        }

        var shared = new World();
        var sharing = new PatchEngine(shared.Scene).Apply(
            Head
                + "{\"first\":"
                + Cover("p", addition)
                + ",\"second\":"
                + Cover("q", addition)
                + ",\"third\":"
                + Place("q", 160)
                + "}}"
        );
        Assert(
            !sharing.Outcomes["first"].Applied
                && !sharing.Outcomes["second"].Applied
                && sharing.Outcomes["first"].Cause == FailureCause.InvalidDefinition
                && sharing.Outcomes["third"].Applied
                && shared.Untouched,
            "An addition ID that two modifications use fails both"
        );

        var blank = new World();
        var blankAddition = "{\"additions\":{\" \":{" + Ranges + "}}}";
        var blanks = new PatchEngine(blank.Scene).Apply(
            Head
                + "{\"first\":"
                + Cover("p", blankAddition)
                + ",\"second\":"
                + Cover("q", blankAddition)
                + ",\"third\":"
                + Place("q", 160)
                + "}}"
        );
        foreach (var key in new[] { "first", "second" })
            Assert(
                !blanks.Outcomes[key].Applied && blanks.Outcomes[key].Cause == FailureCause.InvalidDefinition,
                "A whitespace-only addition key in two modifications fails as an invalid definition"
            );
        Assert(blanks.Outcomes["third"].Applied && blank.Untouched, "The modification beside them still applies");

        var left = new World();
        var leftover =
            Head
            + "{\"old-style\":{\"id\":\"old-style\","
            + Place("p").Substring(1)
            + ",\"good\":"
            + Place("q", 160)
            + "}}";
        var leftEngine = new PatchEngine(left.Scene);
        var applied = leftEngine.Apply(leftover);
        var failed = applied.Outcomes["old-style"];
        Assert(
            applied.Error == null && !failed.Applied && failed.MapEditorOnly && failed.Error != null && left.Untouched,
            "A modification that carries an id member fails as unsupported content: " + failed.Error
        );
        Assert(
            applied.Outcomes["good"].Applied && left.Other.X == 60,
            "The modification beside a leftover id still applies"
        );
        AssertPreserved(left, leftEngine, leftover, "a leftover id member");
    }

    static void UnsupportedAndInvalidDefinitionsAreRefusedBeforeMutation()
    {
        const string validTarget = "\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"}";
        var cases = new (string Name, string Json, bool MapEditorOnly)[]
        {
            ("id member", "{\"id\":\"x\"," + validTarget + ",\"active\":false,\"dependsOn\":[]}", true),
            (
                "unknown top-level member",
                "{" + validTarget + ",\"active\":false,\"futureFlag\":1,\"dependsOn\":[]}",
                true
            ),
            (
                "invalid target extra member",
                "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"extra\":1},\"active\":false,\"dependsOn\":[]}",
                true
            ),
            (
                "invalid target bad mapPosition",
                "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"mapPosition\":[1]},\"active\":false,\"dependsOn\":[]}",
                true
            ),
            (
                "invalid target two keys",
                "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"markerId\":\"M1\",\"mapPosition\":[1,2]},\"active\":false,\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported placement mode",
                "{" + validTarget + ",\"placement\":{\"mode\":\"orbit\"},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported fixed placement extra member",
                "{"
                    + validTarget
                    + ",\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"scale\":2},\"dependsOn\":[]}",
                true
            ),
            ("empty modification with no settings", "{" + validTarget + ",\"dependsOn\":[]}", true),
            (
                "unsupported following anchor type",
                "{"
                    + validTarget
                    + ",\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"road\",\"id\":\"r1\"},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}",
                true
            ),
            ("unsupported relationships empty", "{" + validTarget + ",\"relationships\":{},\"dependsOn\":[]}", true),
            (
                "unsupported relationships unknown member",
                "{" + validTarget + ",\"relationships\":{\"futureRel\":{}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported trackMarker non-object",
                "{" + validTarget + ",\"relationships\":{\"trackMarker\":5},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported trackMarker location extra member",
                "{"
                    + validTarget
                    + ",\"relationships\":{\"trackMarker\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1,\"extra\":2}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported constructionSegments extra member",
                "{"
                    + validTarget
                    + ",\"relationships\":{\"constructionSegments\":{\"segments\":[\"S1\"],\"extra\":1}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported starterPlacement extra member",
                "{"
                    + validTarget
                    + ",\"starterPlacement\":{\"setup\":\"main\",\"wreck\":true,\"extra\":1},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported starter track extra member",
                "{"
                    + validTarget
                    + ",\"starterPlacement\":{\"setup\":\"main\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1,\"extra\":2}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported coverage extra member",
                "{"
                    + validTarget
                    + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{},\"extra\":1}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported coverage circuit extra member",
                "{"
                    + validTarget
                    + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"c1\":{\"extra\":1}}}},\"dependsOn\":[]}",
                true
            ),
            (
                "unsupported coverage span extra member",
                "{"
                    + validTarget
                    + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"c1\":{\"approachA\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1},\"extra\":1},\"island\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}},\"approachB\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}}}}},\"dependsOn\":[]}",
                true
            ),
            (
                "invalid crossingBell empty",
                "{" + validTarget + ",\"relationships\":{\"crossingBell\":\" \"},\"dependsOn\":[]}",
                false
            ),
            (
                "invalid crossingBell non-string",
                "{" + validTarget + ",\"relationships\":{\"crossingBell\":42},\"dependsOn\":[]}",
                false
            ),
            (
                "invalid separatePart non-bool",
                "{"
                    + validTarget
                    + ",\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"separatePart\":\"yes\"},\"dependsOn\":[]}",
                false
            ),
            ("invalid padLength non-number", "{" + validTarget + ",\"padLength\":\"wide\",\"dependsOn\":[]}", false),
            ("invalid padLength non-positive", "{" + validTarget + ",\"padLength\":0,\"dependsOn\":[]}", false),
            ("invalid dependsOn non-array", "{" + validTarget + ",\"active\":false,\"dependsOn\":\"x\"}", false),
            ("invalid dependsOn blank item", "{" + validTarget + ",\"active\":false,\"dependsOn\":[\" \"]}", false),
            (
                "invalid teleportName non-string",
                "{\"target\":{\"scene\":\"s\",\"path\":\"p [mod object pack m]\",\"component\":\"c\",\"structure\":\"spawn-point-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"structure\":\"spawn-point-v1\"},\"teleportName\":99,\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}",
                false
            ),
            (
                "invalid destinationController without source",
                "{"
                    + validTarget
                    + ",\"destinationController\":{\"scene\":\"s\",\"path\":\"ctrl\",\"component\":\"Track.CrossingController\",\"structure\":\"crossing-coverage-v1\"},\"active\":false,\"dependsOn\":[]}",
                false
            ),
            (
                "invalid mast source without destinationController",
                "{\"target\":{\"scene\":\"s\",\"path\":\"ctrl/mast [mod object pack m]\",\"component\":\"c\",\"structure\":\"crossing-mast-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"ctrl/mast\",\"component\":\"c\",\"structure\":\"crossing-mast-v1\"},\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}",
                false
            ),
            (
                "invalid partTrackLocations shape",
                "{\"target\":{\"scene\":\"s\",\"path\":\"p [mod object pack m]\",\"component\":\"c\",\"structure\":\"crossing-coverage-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"structure\":\"crossing-coverage-v1\"},\"partMarkerIds\":[\"M1\"],\"partTrackLocations\":[123],\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}",
                false
            ),
        };
        foreach (var (name, json, expectedMapEditorOnly) in cases)
        {
            var w = new World();
            var outcome = new PatchEngine(w.Scene).Apply(Doc("\"m\":" + json), "pack").Outcomes["m"];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && outcome.MapEditorOnly == expectedMapEditorOnly
                    && w.Untouched
                    && w.Scene.MutationCalls == 0,
                name
                    + ": expected refused with MapEditorOnly="
                    + expectedMapEditorOnly
                    + ", got MapEditorOnly="
                    + outcome.MapEditorOnly
            );
            Assert(
                expectedMapEditorOnly || outcome.Cause == FailureCause.InvalidDefinition,
                name + ": an invalid definition has the InvalidDefinition cause"
            );
        }

        var shared = new World();
        var sharing = new PatchEngine(shared.Scene).Apply(
            Doc(
                "\"first\":{" + Target("p") + ",\"markerId\":\"DUP\",\"dependsOn\":[]}",
                "\"second\":{" + Target("q") + ",\"markerId\":\"DUP\",\"dependsOn\":[]}"
            ),
            "pack"
        );
        foreach (var key in new[] { "first", "second" })
        {
            var o = sharing.Outcomes[key];
            Assert(
                !o.Applied
                    && !o.MapEditorOnly
                    && o.Failure == FailureKind.Refused
                    && o.Cause == FailureCause.InvalidDefinition
                    && o.Target == null
                    && shared.Scene.MutationCalls == 0,
                key + ": a markerId that two modifications claim fails both before target resolution"
            );
        }

        var blockedEdits = new (string Name, string Entry)[]
        {
            (
                "unknown follow anchor",
                "{"
                    + validTarget
                    + ",\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"road\",\"id\":\"r1\"},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}"
            ),
            (
                "unsupported relationships",
                "{" + validTarget + ",\"relationships\":{\"futureRel\":{}},\"dependsOn\":[]}"
            ),
            (
                "unsupported starter placement",
                "{"
                    + validTarget
                    + ",\"starterPlacement\":{\"setup\":\"main\",\"wreck\":true,\"extra\":1},\"dependsOn\":[]}"
            ),
        };
        foreach (var (name, entry) in blockedEdits)
        {
            var w = new World();
            var doc = Doc("\"m\":" + entry);
            var store = new Store { Patch = doc };
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(new PatchEngine(w.Scene), editor, store);
            editor.Session = session;
            var edit = session.Edit(P, new Placement(new[] { 10.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null);
            Assert(
                !edit.Applied && w.Untouched && ScenePatchFile.SameContent(session.ScenePatchFileText, doc),
                name + ": Edit is blocked and preserves file"
            );
            var remove = session.Remove(P, null);
            Assert(
                !remove.Applied && w.Untouched && ScenePatchFile.SameContent(session.ScenePatchFileText, doc),
                name + ": Remove is blocked and preserves file"
            );
        }
    }

    static void AssertPreserved(World w, PatchEngine engine, string text, string scenario)
    {
        var store = new Store { Patch = text };
        var mapEditor = new NativeMapEditor();
        store.Info = store.Info.Replace(
            "\"rr/game >=0.6.2\"",
            "\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=0.5.0\""
        );
        var session = new PatchEditingSession(engine, mapEditor, store);
        mapEditor.Session = session;
        Assert(
            session.Blocked == null,
            scenario + ": the scene patch file opens in scene patch editing: " + session.Blocked
        );
        var key = NotNull(JObject.Parse(text)["modifications"]).Children<JProperty>().First().Name;
        var edit = session.Edit(Q, new Placement(At170, Identity), null);
        Assert(
            edit.Applied && w.Other.X == 70 && mapEditor.Save() == null && store.PatchWrites == 1,
            scenario + ": the valid modification is edited and saved: " + edit.Error
        );
        var saved = NotNull(JObject.Parse(store.Patch)["modifications"]);
        Assert(
            JToken.DeepEquals(saved[key], NotNull(JObject.Parse(text)["modifications"])[key])
                && (double)NotNull(NotNull(NotNull(NotNull(saved["good"])["placement"])["position"])[0]) == 170,
            scenario + ": the failed modification is preserved through the Save: " + saved[key]
        );
    }
}
