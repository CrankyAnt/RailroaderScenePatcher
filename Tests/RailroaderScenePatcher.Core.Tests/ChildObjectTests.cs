// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Whole scene patch file tests for single child objects against a controlled group with nested parts and
// cullers: part identity and ambiguity, part-only edits, a part's own placement relative to its group through a later
// group move and a group gizmo preview, ordering, removal, repeated application, refusal and restoration.
static class ChildObjectTests {
    const string SceneName = "BushnellWhittier-MapManager", Mill = "World/Large Scenery/Whittier/Whittier Saw Mill";
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static string N(IEnumerable<double> values) => String.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
    static readonly double[] Identity = { 0, 0, 0, 1 };
    static string Mod(string id, string path, string structure, double[] position = null, double[] rotation = null, bool? active = null) =>
        "\"" + id + "\":{\"target\":{\"scene\":\"" + SceneName + "\",\"path\":\"" + path + "\",\"component\":\"UnityEngine.Transform\",\"structure\":\"" + structure + "\"}" +
        (position == null ? "" : ",\"placement\":{\"mode\":\"fixed\",\"position\":[" + N(position) + "],\"rotation\":[" + N(rotation ?? Identity) + "]}") +
        (active == null ? "" : ",\"active\":" + (active.Value ? "true" : "false")) + ",\"dependsOn\":[]}";
    static string Part(string id, string name, double[] position = null, double[] rotation = null, bool? active = null) => Mod(id, Mill + "/" + name, ChildObjects.Structure, position, rotation, active);
    static string Group(string id, double[] position, double[] rotation) => Mod(id, Mill, SceneObjects.Structure, position, rotation);
    static string Doc(params string[] items) => "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + String.Join(",", items) + "}}";
    static TargetIdentity PartId(string name) => new TargetIdentity(SceneName, Mill + "/" + name, ChildObjects.ComponentType, ChildObjects.Structure);
    static readonly TargetIdentity GroupId = new TargetIdentity(SceneName, Mill, SceneObjects.ComponentType, SceneObjects.Structure);
    static readonly double[] JettyTarget = { 1130, 10, 30 }, GroupTarget = { 1110, 10, 20 };
    static readonly double[] JettyTurn = Turn.Yaw(30), GroupTurn = Turn.Yaw(15);

    // A saw mill group: a platform, a ramp, a culled lamp, and a jetty with a post below it; a renderer culler stands on
    // the jetty and a simple culler on the root.
    // As an inspection scene it observes what belongs with an edited top scene object or part: the object and every part
    // below it, as the native inventory does. ObjectOnly observes the object alone, as the native inventory did before.
    internal sealed class Fixture : FakeInspectionScene {
        public bool ObjectOnly;
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Group = new FakeGroup();
        public readonly FakePart Platform, Ramp, Lamp, Jetty, Post;
        public readonly PartHolds Holds = new PartHolds();
        public readonly SceneCapabilities Scene;
        public readonly ChildObjects Parts;
        public readonly PatchEngine Engine;
        public Fixture(bool membership = false) {
            World.SupportsMembership = membership;
            Platform = Group.Parts[0]; Ramp = Group.Parts[1]; Lamp = Group.Parts[2];
            Jetty = Group.Add(new FakePart { Id = "Jetty#4", Offset = new[] { 0.0, 0, -6 } });
            Post = Group.Add(new FakePart { Id = "Jetty/Post#5", Offset = new[] { 1.0, 0, -6 }, Parent = Jetty });
            Group.Cullers.Add(new FakeCuller { Id = "Jetty|Helpers.Culling.RendererCuller", On = Jetty, Renders = { Jetty.Renderer, Post.Renderer } });
            World.Objects[Mill] = new List<object> { Group };
            foreach (var (name, part) in new[] { ("Platform", Platform), ("Ramp", Ramp), ("Lamp", Lamp), ("Jetty", Jetty), ("Jetty/Post", Post) }) World.PartsAt[Mill + "/" + name] = new List<object> { part };
            World.SetActive(Group, true); World.Mutations = 0;
            Scene = new SceneCapabilities(() => World.Maps, this);
            Scene.Add(new SceneObjects(World, holds: Holds)); Scene.Add(Parts = new ChildObjects(World, Holds));
            Engine = new PatchEngine(Scene);
        }
        public override IEnumerable<string> MapIds => World.Maps;
        public override IEnumerable<SceneObservation> Discover() {
            yield return Of(Group);
            foreach (var pair in World.PartsAt) yield return Of(pair.Value[0]);
        }
        // An object's observation; a part is active while it and every part above it are on, as the scene or the
        // modder set them: what the camera makes of a part through its culling is no part of it.
        SceneObservation Of(object handle) {
            var observed = World.Observe(Group);
            if (handle == Group) {
                var root = observed.Root;
                return new SceneObservation(Group, GroupId, SceneObjectRules.Family, root.Active == true, root.Placement.Position, root.Placement.Rotation, new string[0], new string[0], new string[0], "group");
            }
            var part = (FakePart)handle; var state = World.ObservePart(part).Part; var path = World.PartsAt.Single(p => p.Value.Contains(part)).Key;
            var active = observed.Root.Active == true; for (var p = part; p != null; p = p.Parent) active &= observed.Parts.Single(o => ReferenceEquals(o.Handle, p)).ActiveSelf;
            return new SceneObservation(part, new TargetIdentity(SceneName, path, ChildObjects.ComponentType, ChildObjects.Structure), SceneObjectRules.ChildFamily,
                active, state.Placement.Position, state.Placement.Rotation, new string[0], new string[0], new string[0], "part", groupPath: Mill);
        }
        public override bool CanObserveSingle => true;
        public override SceneObservation Observe(object handle, TargetIdentity identity) => Of(handle);
        public override bool CanObserveRelated => true;
        public override IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) {
            var found = new List<SceneObservation> { Of(handle) };
            if (!ObjectOnly) found.AddRange(World.PartsAt.Select(p => p.Value[0]).Where(part => World.Below(part, handle)).Select(Of));
            return found;
        }
        public override bool Present(object handle) => true;
        public Placement MapOf(FakePart part) => World.ObservePart(part).Part.Placement;
    }
    static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance = 0.001) => a.Count == b.Count && a.Zip(b, (x, y) => Math.Abs(x - y)).All(d => d <= tolerance);
    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) => Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;
    static double[] Plus(double[] a, double[] b) => a.Zip(b, (x, y) => x + y).ToArray();
    // Where a part stands in map coordinates when it keeps its place relative to the root at rootPosition, rootTurn.
    static double[] InGroup(double[] rootPosition, double[] rootTurn, double[] offset) => Plus(rootPosition, Turn.Rotate(rootTurn, offset));
    static string Where(Fixture f) => String.Join("; ", f.Group.Parts.Select(p => p.Id + "=" + N(f.MapOf(p).Position.Select(v => Math.Round(v, 3)))));
    // Where the mill stands in the unedited scene, in map coordinates.
    static readonly double[] MillAt = { 1100, 10, 20 };
    // Where the jetty with its own placement JettyTarget, JettyTurn stands when the mill stands at rootPosition, rootTurn:
    // its own placement keeps its place relative to the mill.
    static double[] JettyAt(double[] rootPosition, double[] rootTurn) => InGroup(rootPosition, rootTurn, new[] { JettyTarget[0] - MillAt[0], JettyTarget[1] - MillAt[1], JettyTarget[2] - MillAt[2] });
    static double[] JettyTurnAt(double[] rootTurn) => Turn.Multiply(rootTurn, JettyTurn);

    public static void Run() {
        PartRuleListsSceneObjectsOfListedGroups();
        PartEditChangesOnlyThatPart();
        OwnPlacementMovesWithTheGroup();
        GroupAndPartInOneFileInEitherKeyOrder();
        GroupAndPartInTwoModsInEitherLoadOrder();
        SeparatePlacementSurvivesSaveAndReload();
        SeparatePartKeepsItsCullingDuringGroupDisable();
        RecordedMembershipIgnoresKeyAndLoadOrder();
        RemovingSeparatePlacementRestoresMapMembership();
        FailedSeparatePlacementRestoresPreviousMembership();
        OwnPlacementMovesThroughAGroupGizmoPreview();
        RemovalReturnsThePartToItsPlaceInTheGroup();
        UnmatchedAndAmbiguousPartPathsFailBeforeMutation();
        RepeatedApplicationAccumulatesNoOffset();
        CullingFollowsAPartMove();
        PreflightRefusalLeavesSceneAndScenePatchFileUnchanged();
        FailureAfterMutationRestoresThePart();
        IncompleteCleanupBlocksTheRetry();
        ActivityOfACullerSwitchedPartIsRefused();
        EditingHistorySaveAndReload();
        PartsAreNamedWithTheirGroupAndDecorative();
        NestedPartKeepsItsPlaceInItsParent();
        CullerSwitchedPartKeepsTheCullersState();
        EditOfAPartWithAChildLeavesTheInventoryCurrent();
        SearchMatchesThePartNameAsShown();
        RefreshClearsTheStaleRefusal();
        PartsTheGameAnimatesDoNotMakeTheInventoryStale();
        CullerOnlyChildrenAreNoPartsButTheirChildrenAre();
        CullerOnlyChildPathFailsBeforeMutation();
        GroupHolderAndTopObjectPathsFailBeforeMutation();
        Console.WriteLine("PASS: child objects: part rule, part-only edits, own placement through group moves and previews, ordering, removal, culling, refusal, restoration and scene patch editing");
    }

    // A part is one scene object at any depth below a listed top scene object. Sibling objects that share a path, levels of a
    // LOD group, objects without physical presence, runtime objects and objects of another family are no parts, and an
    // inspection-only group has no part entries at all.
    static void PartRuleListsSceneObjectsOfListedGroups() {
        var spawned = new Node("Spawned Sawdust").Solid(); spawned.Serialized = false;
        var world = new Node("World", Node.Scenery(
            new Node("Whittier",
                new Node("Whittier Saw Mill",
                    new Node("Jetty", new Node("Piece").Solid(), new Node("Piece (1)").Solid()),
                    new Node("Platform").Solid(),
                    new Node("Board", new Node("Nail").Solid()).Solid(), new Node("Board", new Node("Nail").Solid()).Solid(),
                    new Node("Lamp", new Node("LOD0").Solid().Lod(), new Node("LOD1").Solid().Lod()).With("UnityEngine.LODGroup"),
                    new Node("Anchor"), spawned, new Node("Sign").Solid().Family())),
            new Node("Bryson", new Node("Bryson Depot", new Node("Agent").With("Model.StationAgent"), new Node("Bench").Solid()))));
        var verdicts = SceneObjectRules.Classify(world);
        var parts = SceneObjectRules.Parts(verdicts);
        PartVerdict At(string name) => parts.SingleOrDefault(v => v.Path == Mill + "/" + name);
        var listed = parts.Where(v => v.Disposition == PartDisposition.Part).Select(v => v.Path.Substring(Mill.Length + 1)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert(listed.SequenceEqual(new[] { "Jetty", "Jetty/Piece", "Jetty/Piece (1)", "Lamp", "Platform" }), "Each scene object with physical presence at any depth is a part: " + String.Join(", ", listed));
        Assert(parts.All(v => v.GroupPath == Mill), "Every part names its top scene object");
        Assert(parts.Count(v => v.Path.StartsWith(Mill + "/Board", StringComparison.Ordinal)) == 4 && parts.Where(v => v.Path.StartsWith(Mill + "/Board", StringComparison.Ordinal)).All(v => v.Disposition == PartDisposition.NotListed && v.Reason == SceneObjectRules.AmbiguousParts),
            "Siblings that share one path, and the objects below them, are no parts");
        Assert(At("Lamp/LOD0")?.Reason == SceneObjectRules.LodLevels && At("Lamp/LOD1")?.Reason == SceneObjectRules.LodLevels, "A level of a LOD group belongs to the object that holds the LOD group");
        Assert(At("Anchor")?.Reason == SceneObjectRules.NoPhysicalPresence && At("Spawned Sawdust")?.Reason == SceneObjectRules.RuntimeObject && At("Sign")?.Disposition == PartDisposition.ExistingFamily,
            "Objects without physical presence, runtime objects and objects of another family are no parts");
        Assert(!parts.Any(v => v.Path.StartsWith("World/Large Scenery/Bryson/", StringComparison.Ordinal)), "An inspection-only group has no part entries");
    }

    // A child object that only carries a simple culler, such as Bryson House Track/Culled, holds parts for a culler and has no renderer, collider or
    // light of its own: it is no part, and its parts stay listed under their group, named with it in their path. A
    // top scene object that carries the culler itself, such as Sylva Culled, stays the top scene object with its models as parts.
    // An object with a culler and a renderer of its own is an ordinary part.
    static void CullerOnlyChildrenAreNoPartsButTheirChildrenAre() {
        const string House = "World/Large Scenery/Bryson/Bryson House Track", Sylva = "World/Large Scenery/Sylva/Sylva Culled";
        var world = new Node("World", Node.Scenery(
            new Node("Bryson", new Node("Bryson House Track",
                new Node("Culled", new Node("Wood Platform 2 x 2").Solid(), new Node("Wood Platform 2 x 2 (1)").Solid(),
                    new Node("Culled Ramp", new Node("Ramp").Solid()).With(SceneObjectRules.SimpleCuller)).With(SceneObjectRules.SimpleCuller),
                new Node("Lamp").Solid().With(SceneObjectRules.RendererCuller),
                // A lamp post prefab culls its own children with a renderer culler on its root: it is a part.
                new Node("Tall Post Shade (5)", new Node("Bulb").Solid(), new Node("Tall Post Shade").Solid(), new Node("Spotlight Outdoor").Solid()).With(SceneObjectRules.RendererCuller),
                // A simple culler on an object with a renderer of its own: an ordinary part.
                new Node("Stenzel Mfg", new Node("Sign").Solid()).Solid().With(SceneObjectRules.SimpleCuller),
                // Another family and a level of a LOD group keep their rule, whatever culler they carry.
                new Node("Pad", new Node("Mesh").Solid()).With(SceneObjectRules.SimpleCuller).Family(),
                new Node("Shed", new Node("LOD0", new Node("Mesh").Solid()).With(SceneObjectRules.SimpleCuller).Lod()).With("UnityEngine.LODGroup").Solid())),
            new Node("Sylva", new Node("Sylva Culled", new Node("Depot Model").Solid(), new Node("Shed Model").Solid()).With(SceneObjectRules.SimpleCuller))));
        var verdicts = SceneObjectRules.Classify(world);
        Assert(verdicts.Single(v => v.Path == House).Disposition == GroupDisposition.Group && verdicts.Single(v => v.Path == Sylva).Disposition == GroupDisposition.Group, "Both groups are listed top scene objects");
        var parts = SceneObjectRules.Parts(verdicts);
        var listed = parts.Where(v => v.Disposition == PartDisposition.Part).Select(v => v.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert(listed.SequenceEqual(new[] { House + "/Culled/Culled Ramp/Ramp", House + "/Culled/Wood Platform 2 x 2", House + "/Culled/Wood Platform 2 x 2 (1)", House + "/Lamp", House + "/Shed",
                House + "/Stenzel Mfg", House + "/Stenzel Mfg/Sign", House + "/Tall Post Shade (5)", House + "/Tall Post Shade (5)/Bulb", House + "/Tall Post Shade (5)/Spotlight Outdoor", House + "/Tall Post Shade (5)/Tall Post Shade",
                Sylva + "/Depot Model", Sylva + "/Shed Model" }),
            "The parts in child objects that only carry a simple culler stay listed under their group, and a top scene object with the culler lists its models: " + String.Join(", ", listed));
        var containers = parts.Where(v => v.Reason == SceneObjectRules.CullerOnlyChildren).Select(v => v.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert(containers.SequenceEqual(new[] { House + "/Culled", House + "/Culled/Culled Ramp" }) && parts.Where(v => containers.Contains(v.Path)).All(v => v.Disposition == PartDisposition.NotListed && v.GroupPath == House),
            "A child object that only carries a simple culler is no part, at any depth: " + String.Join(", ", containers));
        Assert(parts.Single(v => v.Path == House + "/Pad").Disposition == PartDisposition.ExistingFamily && parts.Single(v => v.Path == House + "/Shed/LOD0").Reason == SceneObjectRules.LodLevels,
            "An object of another family and a level of a LOD group keep their own rule, also with a simple culler");
        Assert(SceneObjectRules.PartName(House, House + "/Culled/Wood Platform 2 x 2") == "Bryson House Track / Culled / Wood Platform 2 x 2", "A part in a child object that only carries a simple culler is named with its group and its path");
        Assert(SceneObjectRules.PartRefusal(parts.Single(v => v.Path == House + "/Culled")) == SceneObjectRules.CullerOnlyRefusal && SceneObjectRules.PartRefusal(parts.Single(v => v.Path == House + "/Lamp")) == null,
            "The part rule refuses a child object that only carries a simple culler with its reason and refuses no part");
    }

    // A modification that names a holder as a group, such as Bryson Yard, or a top scene object as a part, such as one of
    // its lamp posts, fails before mutation with its own reason, and the file's other modifications still apply.
    static void GroupHolderAndTopObjectPathsFailBeforeMutation() {
        const string Yard = "World/Large Scenery/Bryson/Bryson Yard", Post = Yard + "/Tall Post Shade";
        var f = new Fixture();
        var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Bryson", new Node("Bryson Yard",
            new Node("Tall Post Shade", new Node("Bulb").Solid()).With(SceneObjectRules.RendererCuller),
            new Node("Tall Post Shade (1)", new Node("Bulb").Solid()).With(SceneObjectRules.RendererCuller))))));
        var yardVerdict = verdicts.Single(v => v.Path == Yard);
        var lamp = verdicts.Single(v => v.Path == Post);
        Assert(yardVerdict.Disposition == GroupDisposition.GroupHolder && SceneObjectRules.GroupRefusal(yardVerdict) == "This path names an object that only contains other groups, which isn't a group itself. Edit the groups inside it." && SceneObjectRules.GroupRefusal(lamp) == null && SceneObjectRules.GroupRefusal(null) == null, "Only a scene object that only holds other groups is refused with the scene object that only holds other groups message");
        Assert(SceneObjectRules.PartRefusal(null, lamp) == SceneObjectRules.TopObjectRefusal && SceneObjectRules.PartRefusal(null, null) == null, "A top scene object is refused as a part with its own reason");
        Assert(SceneObjectRules.ResolvesGroup(yardVerdict) && SceneObjectRules.ResolvesGroup(lamp) && !SceneObjectRules.ResolvesGroup(null), "A scene object that only holds other groups resolves as a group target so that it fails with its reason; any other unlisted path does not resolve");
        f.World.GroupVerdicts = verdicts.ToDictionary(v => v.Path);
        f.World.GroupVerdicts[Mill] = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Whittier", new Node("Whittier Saw Mill", new Node("Platform").Solid()))))).Single();
        var post = new FakeGroup();
        f.World.Objects[Yard] = new List<object> { new FakeGroup() }; f.World.Objects[Post] = new List<object> { post };
        var before = f.World.Mutations;
        var json = Doc(Mod("yard", Yard, SceneObjects.Structure, active: false),
            Mod("post-as-part", Post, ChildObjects.Structure, GroupTarget, null), Part("move-jetty", "Jetty", JettyTarget, JettyTurn));
        var diagnostics = new Diagnostics();
        var runtime = new PatchRuntime(f.Engine, diagnostics, "0.5.0", "0.6.3");
        var mod = new LoadedMod(new PatchSource("example/map", "Example Map", "1.0.0", "Example author"), json, null, editTarget: true);
        var result = runtime.ApplyLoaded(new[] { mod }, null).Single().Result;
        var warning = diagnostics.Failures.Single(failure => failure.Operation == "yard");
        const string expectedWarning = "Example Map [example/map; version 1.0.0]. Definition Data/scene-patches.json; operation yard; object " +
            "BushnellWhittier-MapManager/World/Large Scenery/Bryson/Bryson Yard [UnityEngine.Transform]. " +
            "This path names an object that only contains other groups, which isn't a group itself. Edit the groups inside it. " +
            "Patcher 0.5.0; game 0.6.3. Report this to the mod author: Example author.";
        Assert(warning.Message == expectedWarning, "The native warning gives the author the reason to correct the file entry: " + warning.Message);
        Assert(warning.Cause == FailureCause.InvalidDefinition, "The container path is an invalid definition.");
        var yard = result.Outcomes["yard"]; var part = result.Outcomes["post-as-part"];
        Assert(!yard.Applied && (yard.Error ?? "").Contains(SceneObjectRules.GroupHolderRefusal), "A group modification that names a scene object that only holds other groups fails with the scene object that only holds other groups's reason: " + yard.Error);
        Assert(!part.Applied && (part.Error ?? "").Contains(SceneObjectRules.TopObjectRefusal), "A part modification that names a top scene object fails with the top scene object's reason: " + part.Error);
        Assert(result.Outcomes["move-jetty"].Applied && f.World.Mutations == before + 1 && Near(f.MapOf(f.Jetty).Position, JettyTarget), "The other modification still applies, and the refused ones mutate nothing");
        // An identity without a structure names the top scene object once: the part capability claims a top scene object only
        // for an identity that asks for a part.
        Assert(f.Scene.Resolve(new TargetIdentity(SceneName, Post, SceneObjects.ComponentType)).Count == 1 && ReferenceEquals(f.Scene.Resolve(new TargetIdentity(SceneName, Post, SceneObjects.ComponentType))[0], post),
            "A top scene object named without a structure resolves to the group alone");
        Assert(f.Engine.Apply(Doc(Mod("post", Post, SceneObjects.Structure, GroupTarget, null))).Outcomes["post"].Applied, "The lamp post still takes a group modification");
    }

    // A modification whose path names a child object that only carries a simple culler fails before mutation with the container's reason, and the
    // other modifications of the scene patch file still apply.
    static void CullerOnlyChildPathFailsBeforeMutation() {
        var f = new Fixture();
        // The saw mill as the part rule reads it: its listed parts, and a child object that only carries a simple culler with a piece in it. The
        // world resolves and refuses paths by those verdicts, as GroupWorld does.
        var mill = new Node("Whittier Saw Mill", new Node("Platform").Solid(), new Node("Ramp").Solid(), new Node("Lamp").Solid(), new Node("Jetty", new Node("Post").Solid()).Solid(),
            new Node("Culled", new Node("Piece").Solid()).With(SceneObjectRules.SimpleCuller));
        f.World.Verdicts = SceneObjectRules.Parts(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Whittier", mill))))).ToDictionary(v => v.Path);
        f.World.PartsAt[Mill + "/Culled"] = new List<object> { f.Group.Add(new FakePart { Id = "Culled#8", Offset = new[] { 4.0, 0, 4 } }) };
        f.World.PartsAt[Mill + "/Culled/Piece"] = new List<object> { f.Group.Add(new FakePart { Id = "Culled/Piece#9", Offset = new[] { 4.0, 0, 5 } }) };
        Assert(f.World.FindParts(SceneName, Mill + "/Culled").Count == 1 && f.World.FindParts(SceneName, Mill + "/Culled/Piece").Count == 1, "A child object that only carries a simple culler and the part in it resolve");
        var before = f.World.Mutations;
        var result = f.Engine.Apply(Doc(Part("container", "Culled", JettyTarget), Part("move-jetty", "Jetty", JettyTarget, JettyTurn)));
        var failure = result.Outcomes["container"];
        Assert(!failure.Applied && (failure.Error ?? "").Contains("This path names an object that only carries a simple culler, which isn't an editable part."), "A path that names a child object that only carries a simple culler fails that modification with the reason: " + failure.Error);
        Assert(result.Outcomes["move-jetty"].Applied && f.World.Mutations == before + 1 && Near(f.MapOf(f.Jetty).Position, JettyTarget), "The other modification still applies, and the refused one mutates nothing");
    }

    static void PartEditChangesOnlyThatPart() {
        var f = new Fixture();
        var root = f.World.Observe(f.Group).Root.Placement; var others = new[] { f.Platform, f.Ramp, f.Lamp }.Select(p => (double[])p.Offset.Clone()).ToArray();
        var outcome = f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn))).Outcomes["move-jetty"];
        Assert(outcome.Applied, "A part move applies: " + outcome.Error);
        Assert(Near(f.MapOf(f.Jetty).Position, JettyTarget) && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurn), "The part takes its map placement: " + Where(f));
        Assert(Near(f.MapOf(f.Post).Position, Plus(JettyTarget, Turn.Rotate(JettyTurn, new[] { 1.0, 0, 0 }))), "The object below the part moves with it: " + Where(f));
        var now = f.World.Observe(f.Group).Root;
        Assert(Near(now.Placement.Position, root.Position) && now.Active == true && new[] { f.Platform, f.Ramp, f.Lamp }.Select(p => p.Offset).Zip(others, (a, b) => Near(a, b)).All(x => x), "The top scene object and the other parts keep their placement");
        outcome = f.Engine.Apply(Doc(Part("hide-platform", "Platform", active: false))).Outcomes["hide-platform"];
        Assert(outcome.Applied && !f.Platform.Active && f.Ramp.Active && f.Jetty.Active && f.Post.Active && f.Group.Active, "Disabling a part disables only that part: " + outcome.Error);
        Assert(Near(f.MapOf(f.Jetty).Position, JettyTarget), "An activity edit leaves the placement");
    }

    static void OwnPlacementMovesWithTheGroup() {
        var f = new Fixture();
        f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn)), "first");
        var outcome = f.Engine.Apply(Doc(Group("move-mill", GroupTarget, GroupTurn)), "second").Outcomes["move-mill"];
        Assert(outcome.Applied, "The group move applies: " + outcome.Error);
        Assert(Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)) && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurnAt(GroupTurn)), "The part with its own placement moves with the group and keeps its placement relative to it: " + Where(f));
        Assert(Near(f.MapOf(f.Post).Position, Plus(f.MapOf(f.Jetty).Position, Turn.Rotate(f.MapOf(f.Jetty).Rotation, new[] { 1.0, 0, 0 }))), "What stands below the part keeps its place in it: " + Where(f));
        Assert(Near(f.MapOf(f.Platform).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, 5 })), "A part without a fixed placement moves with the group: " + Where(f));
    }

    // The final placements of a group move and a part move, for comparing orders.
    static string Final(Fixture f) => Where(f) + " | root " + N(f.World.Observe(f.Group).Root.Placement.Position.Select(v => Math.Round(v, 3)));
    static void GroupAndPartInOneFileInEitherKeyOrder() {
        var first = new Fixture(); var second = new Fixture();
        var a = first.Engine.Apply(Doc(Group("a-mill", GroupTarget, GroupTurn), Part("b-jetty", "Jetty", JettyTarget, JettyTurn)));
        var b = second.Engine.Apply(Doc(Part("a-jetty", "Jetty", JettyTarget, JettyTurn), Group("b-mill", GroupTarget, GroupTurn)));
        Assert(a.Outcomes.Values.All(o => o.Applied) && b.Outcomes.Values.All(o => o.Applied), "Both orders apply: " + String.Join("; ", a.Outcomes.Values.Concat(b.Outcomes.Values).Select(o => o.Error)));
        Assert(Final(first) == Final(second), "A part and its group in one scene patch file reach the same placements in either key order: " + Final(first) + " / " + Final(second));
        Assert(Near(first.MapOf(first.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "The part keeps its placement relative to the moved group: " + Where(first));
    }
    static void GroupAndPartInTwoModsInEitherLoadOrder() {
        var first = new Fixture(); var second = new Fixture();
        var parts = Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn)); var groups = Doc(Group("move-mill", GroupTarget, GroupTurn));
        var runtime = new PatchRuntime(first.Engine, new Diagnostics(), "0.5.0", "test");
        runtime.ApplyLoaded(new[] { new LoadedMod(new PatchSource("author/parts", "Parts", "1.0.0"), parts, new[] { "crankyant/scene-patcher" }), new LoadedMod(new PatchSource("author/groups", "Groups", "1.0.0"), groups, new[] { "crankyant/scene-patcher" }) }, null);
        runtime = new PatchRuntime(second.Engine, new Diagnostics(), "0.5.0", "test");
        runtime.ApplyLoaded(new[] { new LoadedMod(new PatchSource("author/groups", "Groups", "1.0.0"), groups, new[] { "crankyant/scene-patcher" }), new LoadedMod(new PatchSource("author/parts", "Parts", "1.0.0"), parts, new[] { "crankyant/scene-patcher" }) }, null);
        Assert(Final(first) == Final(second) && Near(first.MapOf(first.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "A part and its group in two mods reach the same placements in either load order: " + Final(first) + " / " + Final(second));
    }
    sealed class Diagnostics : IPatchDiagnostics { public readonly List<PatchFailure> Failures = new List<PatchFailure>(); public void Warning(PatchFailure failure) => Failures.Add(failure); }

    static (Store, NativeMapEditor, PatchEditingSession) Session(Fixture f, Store store = null) {
        store = store ?? new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        return (store, mapEditor, session);
    }
    static void OwnPlacementMovesThroughAGroupGizmoPreview() {
        foreach (var complete in new[] { true, false }) {
            var f = new Fixture(); var (_, _, session) = Session(f);
            Assert(session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied, "The part edit applies");
            var inventory = new SceneInventory(f.Scene); inventory.Refresh();
            var gesture = new PlacementGesture(f.Engine, session, GroupId, inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Group))));
            foreach (var x in new[] { 1105.0, 1110.0 }) {
                var preview = gesture.Preview(new Placement(new[] { x, 10.0, 20 }, GroupTurn));
                Assert(preview.Applied, "The group preview applies: " + preview.Error);
                Assert(Near(f.MapOf(f.Jetty).Position, JettyAt(new[] { x, 10.0, 20 }, GroupTurn)) && Near(f.MapOf(f.Platform).Position, InGroup(new[] { x, 10.0, 20 }, GroupTurn, new[] { 0.0, 0, 5 })), "During the preview the part with its own placement moves with the group: " + Where(f));
            }
            var end = complete ? gesture.Complete() : gesture.Cancel();
            Assert(end.Applied, "The gesture ends: " + end.Error);
            var root = complete ? GroupTarget : MillAt; var turn = complete ? GroupTurn : Identity;
            Assert(Near(f.MapOf(f.Jetty).Position, JettyAt(root, turn)) && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurnAt(turn)), "After the preview the part keeps its placement relative to the group: " + Where(f));
            Assert(Near(f.MapOf(f.Platform).Position, InGroup(complete ? GroupTarget : new[] { 1100.0, 10, 20 }, complete ? GroupTurn : Identity, new[] { 0.0, 0, 5 })), "The group ends where the gesture leaves it: " + Where(f));
        }
    }

    static void RemovalReturnsThePartToItsPlaceInTheGroup() {
        var f = new Fixture(); var (_, mapEditor, session) = Session(f);
        Assert(session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied, "The part edit applies");
        Assert(session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied && Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "The group move takes the part with its own placement along: " + Where(f));
        var removed = session.Remove(PartId("Jetty"));
        Assert(removed.Applied, "Remove modification applies: " + removed.Error);
        Assert(Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 })) && SameTurn(f.MapOf(f.Jetty).Rotation, GroupTurn), "The part returns to its unedited placement relative to its group: " + Where(f));
        Assert(Near(f.MapOf(f.Post).Position, InGroup(GroupTarget, GroupTurn, new[] { 1.0, 0, -6 })), "What stands below the part returns with it: " + Where(f));
        Assert(f.Group.Cullers.Single(c => c.OnRoot).Radius == 10, "Without a held part the root culler keeps its authored radius");
        Assert(f.World.Native.Registered.Count == 0, "Remove modification releases the part's own culling spheres");
        Assert(session.Edit(GroupId, new Placement(new[] { 1120.0, 10, 20 }, GroupTurn), null).Applied && Near(f.MapOf(f.Jetty).Position, InGroup(new[] { 1120.0, 10, 20 }, GroupTurn, new[] { 0.0, 0, -6 })), "The returned part moves with its group again: " + Where(f));
        mapEditor.Undo(); mapEditor.Undo();
        Assert(Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "Undo of the removal holds the part at its own placement in the group again: " + Where(f));
    }

    static void SeparatePlacementSurvivesSaveAndReload() {
        var outside = new[] { 1600.0, 10, 20 };
        var f = new Fixture(membership: true); var (store, editor, session) = Session(f);
        var edit = session.Edit(PartId("Jetty"), new Placement(outside, JettyTurn), null);
        Assert(edit.Applied, "Placing the jetty outside the group range succeeds: " + edit.Error);
        Assert(editor.Save() == null, "Save succeeds");
        var placement = (JObject)JObject.Parse(store.Patch)["modifications"].Children<JProperty>().Single().Value["placement"];
        Assert((bool?)placement["separatePart"] == true && Near(placement["position"].Values<double>().ToArray(), outside), "Save records separation and the map placement");
        var reload = new Fixture(membership: true);
        Assert(reload.Engine.Apply(store.Patch).Outcomes.Values.Single().Applied, "Reload applies the recorded membership");
        var move = reload.Engine.Apply(Doc(Group("mill", GroupTarget, GroupTurn))).Outcomes["mill"];
        Assert(move.Applied, "The group can still move and rotate: " + move.Error);
        Assert(Near(reload.MapOf(reload.Jetty).Position, outside) && SameTurn(reload.MapOf(reload.Jetty).Rotation, JettyTurn), "The separate part keeps its map placement");
        Assert(Near(reload.MapOf(reload.Platform).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, 5 })), "A member still moves with the group");
    }

    static void SeparatePartKeepsItsCullingDuringGroupDisable() {
        var outside = new[] { 1504.0, 10, 20 };
        foreach (var placedByPatch in new[] { true, false }) {
            var f = new Fixture(membership: true);
            f.Group.Cullers.RemoveAll(c => c.OnRoot);
            f.Group.RootCulling = null;
            var holder = f.Group.Add(new FakePart { Id = "Culled#6", Offset = new double[3], Empty = true });
            f.Ramp.Parent = holder;
            f.Platform.Parent = holder;
            var culler = new FakeCuller { Id = "Culled/SimpleCuller#7", On = holder, Simple = true };
            f.Group.Cullers.Add(culler);
            f.World.PartsAt[Mill + "/Culled/Ramp"] = f.World.PartsAt[Mill + "/Ramp"];
            f.World.PartsAt.Remove(Mill + "/Ramp");
            string Activity(bool enabled) => Mod("mill", Mill, SceneObjects.Structure, active: enabled);
            if (placedByPatch) {
                var ramp = Part("ramp", "Culled/Ramp", outside).Replace("\"mode\":\"fixed\"", "\"mode\":\"fixed\",\"separatePart\":true");
                var placed = f.Engine.Apply(Doc(ramp)).Outcomes["ramp"];
                Assert(placed.Applied, "The file places the ramp outside the group: " + placed.Error);
            } else {
                f.Ramp.Offset = new[] { 404.0, 0, 0 };
                f.World.MapSeparate.Add(f.Ramp);
            }
            Assert(f.World.Renders(f.Ramp) && f.World.Renders(f.Platform), "The separate ramp and the member start visible");
            Assert(f.Engine.Apply(Doc(Activity(false))).Outcomes["mill"].Applied, "The file disables the group");
            Assert(!f.World.Renders(f.Platform), "Disable hides the member child even while the holder is visible");
            f.World.See(f.Group, culler, false);
            Assert(f.World.Renders(f.Ramp), "Disable leaves the separate ramp visible when the holder's sphere is out of sight");
            Assert(Near(f.MapOf(f.Ramp).Position, outside), "Disable leaves the ramp at its map placement");
            var sphere = f.World.Native.Registered.Single(r => r.Owner == f.Ramp && r.Culler == culler);
            f.World.Show(sphere, false);
            Assert(!f.World.Renders(f.Ramp), "The separate ramp still culls at its own position");
            f.World.Show(sphere, true);
            f.Group.Active = false;
            Assert(!f.World.Renders(f.Ramp), "A game switch of the top object still hides the separate ramp");
            f.Group.Active = true;
            Assert(f.Engine.Apply(Doc(Activity(true))).Outcomes["mill"].Applied, "The file enables the group again");
            Assert(f.World.Renders(f.Ramp) && !f.World.Renders(f.Platform), "Enable restores culling for the member without hiding the separate ramp");
            f.World.See(f.Group, culler, true);
            Assert(f.World.Renders(f.Platform), "The member reappears when the holder's sphere comes back into view");
        }
    }

    static void RecordedMembershipIgnoresKeyAndLoadOrder() {
        var movedRoot = new[] { 1580.0, 10, 20 };
        // The group's move would put the separate placement back within range if loading recalculated membership.
        // The same move makes the recorded member coordinates look out of range until converted through the group frame.
        foreach (var separate in new[] { true, false }) {
            var position = separate ? new[] { 1600.0, 10, 20 } : JettyTarget;
            var expected = separate ? position : JettyAt(movedRoot, GroupTurn);
            foreach (var partFirst in new[] { true, false }) {
                var part = Part(partFirst ? "a-jetty" : "b-jetty", "Jetty", position, JettyTurn)
                    .Replace("\"mode\":\"fixed\"", "\"mode\":\"fixed\",\"separatePart\":" + (separate ? "true" : "false"));
                var group = Group(partFirst ? "b-mill" : "a-mill", movedRoot, GroupTurn);
                var oneFile = Arrange();
                Assert(oneFile.Engine.Apply(Doc(group, part)).Outcomes.Values.All(o => o.Applied), "Both modifications apply in one file");
                CheckOrder(oneFile);

                var twoFiles = Arrange();
                var runtime = new PatchRuntime(twoFiles.Engine, new Diagnostics(), "0.5.0", "test");
                var mods = new[] {
                    new LoadedMod(new PatchSource("author/parts", "Parts", "1.0.0"), Doc(part), new[] { "crankyant/scene-patcher" }),
                    new LoadedMod(new PatchSource("author/groups", "Groups", "1.0.0"), Doc(group), new[] { "crankyant/scene-patcher" })
                };
                var results = runtime.ApplyLoaded(partFirst ? mods : mods.Reverse(), null).ToArray();
                Assert(results.Length == 2 && results.All(result => result.Result.Outcomes.Values.Single().Applied), "Both mods apply in load order");
                CheckOrder(twoFiles);
            }
            Fixture Arrange() {
                var f = new Fixture(membership: true);
                if (!separate) {
                    f.World.SetPartPlacement(f.Jetty, new Placement(new[] { 1600.0, 10, 20 }, JettyTurn));
                    f.World.MapSeparate.Add(f.Jetty);
                }
                return f;
            }
            void CheckOrder(Fixture f) {
                Assert(f.World.IsSeparatePart(f.Jetty) == separate && Near(f.MapOf(f.Jetty).Position, expected), "Stored membership and placement survive either order: " + Where(f));
            }
        }
    }

    static void RemovingSeparatePlacementRestoresMapMembership() {
        var f = new Fixture(membership: true); var (_, editor, session) = Session(f);
        var outside = new[] { 1600.0, 10, 20 };
        Assert(session.Edit(PartId("Jetty"), new Placement(outside, JettyTurn), null).Applied && f.World.IsSeparatePart(f.Jetty), "The placed jetty is separate");
        Assert(session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied, "The group moves while the jetty is separate");
        var removed = session.Remove(PartId("Jetty"));
        Assert(removed.Applied && !f.World.IsSeparatePart(f.Jetty), "Removing the edit returns the map's membership: " + removed.Error);
        Assert(Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 })) && SameTurn(f.MapOf(f.Jetty).Rotation, GroupTurn), "Removal returns the part to its unedited placement relative to the moved group");
        editor.Undo();
        Assert(f.World.IsSeparatePart(f.Jetty) && Near(f.MapOf(f.Jetty).Position, outside), "Undo restores the separate placement");
        var rejoin = session.Edit(PartId("Jetty"), new Placement(JettyAt(GroupTarget, GroupTurn), JettyTurnAt(GroupTurn)), null);
        Assert(rejoin.Applied && !f.World.IsSeparatePart(f.Jetty), "Placing the part in range again makes it a member: " + rejoin.Error);
        Assert(editor.Save() == null, "The rejoined part saves");
        var entries = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"];
        var savedPart = entries.Properties().Single(p => (string)p.Value["target"]["path"] == PartId("Jetty").Path).Value;
        Assert((bool?)savedPart["placement"]["separatePart"] == false, "Save records that the part belongs again");
    }

    static void FailedSeparatePlacementRestoresPreviousMembership() {
        var f = new Fixture(membership: true); var (_, _, session) = Session(f);
        var original = f.MapOf(f.Jetty);
        var document = session.ScenePatchFileText;
        var outside = new Placement(new[] { 1600.0, 10, 20 }, JettyTurn);
        f.World.ThrowAfterPartPlacement = true;
        var failed = session.Edit(PartId("Jetty"), outside, null);
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && session.ScenePatchFileText == document, "A failed separate placement restores the document: " + failed.Error);
        Assert(!f.World.IsSeparatePart(f.Jetty) && Near(f.MapOf(f.Jetty).Position, original.Position) && SameTurn(f.MapOf(f.Jetty).Rotation, original.Rotation), "Recovery restores the prior placement and membership");
        Assert(session.Edit(PartId("Jetty"), outside, null).Applied && f.World.IsSeparatePart(f.Jetty), "The separate placement can be retried after recovery");
    }

    static void UnmatchedAndAmbiguousPartPathsFailBeforeMutation() {
        var f = new Fixture();
        f.World.PartsAt[Mill + "/Twin"] = new List<object> { f.Group.Add(new FakePart { Id = "Twin#6", Offset = new[] { 2.0, 0, 2 } }), f.Group.Add(new FakePart { Id = "Twin#7", Offset = new[] { 2.0, 0, 3 } }) };
        var result = f.Engine.Apply(Doc(Part("missing", "Shed", JettyTarget), Part("twin", "Twin", JettyTarget), Part("move-jetty", "Jetty", JettyTarget, JettyTurn)));
        Assert(!result.Outcomes["missing"].Applied && !result.Outcomes["twin"].Applied && result.Outcomes["twin"].ResolvedTarget == null, "A part path that matches no part or several parts fails that modification");
        Assert(result.Outcomes["move-jetty"].Applied && f.World.Mutations == 1 && Near(f.MapOf(f.Jetty).Position, JettyTarget), "The other modification still applies, and the failed ones mutate nothing");
        Assert(!f.Engine.Apply(Doc(Part("group-path", "Jetty").Replace(ChildObjects.Structure, SceneObjects.Structure).Replace("\"dependsOn\"", "\"active\":false,\"dependsOn\""))).Outcomes["group-path"].Applied, "A part path does not resolve as a group");
    }

    static void RepeatedApplicationAccumulatesNoOffset() {
        var f = new Fixture();
        var doc = Doc(Group("move-mill", GroupTarget, GroupTurn), Part("move-jetty", "Jetty", JettyTarget, JettyTurn));
        f.Engine.Apply(doc); var first = Final(f);
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && Final(f) == first, "Repeated application keeps the same placements: " + first + " / " + Final(f));
        f.World.Origin = 1010;
        Assert(new PatchEngine(f.Scene).Apply(doc).Outcomes.Values.All(o => o.Applied) && Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "A load at another origin reaches the same map placements: " + Where(f));
    }

    // A part moved out of the root culler's sphere leaves that culler at the radius the scene gives it and gets a
    // sphere of its own; the cullers on the part move with it.
    static void CullingFollowsAPartMove() {
        var f = new Fixture();
        var far = new[] { 1160.0, 10, 20 };
        Assert(f.Engine.Apply(Doc(Part("far-jetty", "Jetty", far))).Outcomes["far-jetty"].Applied, "A far part move applies");
        var root = f.Group.Cullers.Single(c => c.OnRoot); var jetty = f.Group.Cullers.Single(c => c.On == f.Jetty);
        Assert(root.Radius == 10 && jetty.Radius == 10, "Every culler keeps the radius the scene gives it: " + root.Radius + ", " + jetty.Radius);
        Assert(f.World.Plan.Regions.Any(r => r.CullerId == root.Id && r.Owner == f.Jetty) && f.World.Native.Registered.Any(r => r.Culler == root && r.Owner == f.Jetty), "The moved part gets a culling sphere of its own");
        Assert(Near(jetty.Registered, new[] { 160.0, 10, 20 }), "The renderer culler on the moved part is refreshed: " + N(jetty.Registered));
        // A culling refresh that does not happen fails the edit, which restores the part.
        var g = new Fixture(); g.World.SkipCullingRefresh = true;
        var outcome = g.Engine.Apply(Doc(Part("far-jetty", "Jetty", far))).Outcomes["far-jetty"];
        Assert(!outcome.Applied && outcome.Error.StartsWith("The change failed. The object is back as it was. Reason:", StringComparison.Ordinal) && Near(g.MapOf(g.Jetty).Position, new[] { 1100.0, 10, 14 }), "A culler that did not follow fails and restores the part: " + outcome.Error);
        Assert(g.Group.Cullers.Single(c => c.OnRoot).Radius == 10 && Near(g.Group.Cullers.Single(c => c.On == g.Jetty).Registered, new[] { 100.0, 10, 14 }) && g.World.Native.Registered.Count == 0, "The restoration returns the culling as it was");
    }

    static void PreflightRefusalLeavesSceneAndScenePatchFileUnchanged() {
        var f = new Fixture(); f.World.PartRefused = "The part's scene is not loaded";
        var outcome = f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget))).Outcomes["move-jetty"];
        Assert(!outcome.Applied && outcome.Error.Contains("not loaded") && f.World.Mutations == 0, "A refused part is not touched: " + outcome.Error);
        var g = new Fixture(); var (_, editor, refused) = Session(g); g.World.PartRefused = "The part's scene is not loaded";
        var before = refused.ScenePatchFileText;
        Assert(!refused.Edit(PartId("Jetty"), new Placement(JettyTarget, Identity), null).Applied && refused.ScenePatchFileText == before && g.World.Mutations == 0 && !editor.CanUndo,
            "A scene patch editing refusal leaves the scene, the scene patch file and the history unchanged");
    }

    static void FailureAfterMutationRestoresThePart() {
        var cases = new (Action<FakeGroupWorld> inject, bool? active)[] { (w => w.ThrowAfterPartPlacement = true, false), (w => w.MoveSibling = true, null) };
        foreach (var (inject, active) in cases) {
            var f = new Fixture(); var platform = (double[])f.Platform.Offset.Clone(); inject(f.World);
            var outcome = f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn, active))).Outcomes["move-jetty"];
            Assert(!outcome.Applied && outcome.Error.StartsWith("The change failed. The object is back as it was. Reason:", StringComparison.Ordinal), "A failure after mutation is restored: " + outcome.Error);
            Assert(Near(f.MapOf(f.Jetty).Position, new[] { 1100.0, 10, 14 }) && SameTurn(f.MapOf(f.Jetty).Rotation, Identity) && f.Jetty.Active && Near(f.Platform.Offset, platform), "The captured placement and activity of the part are restored: " + Where(f));
            Assert(Near(f.Engine.Apply(Doc(Group("move-mill", GroupTarget, GroupTurn))).Outcomes.Values.Single().Applied ? f.MapOf(f.Jetty).Position : new double[3], InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 })), "The restored part holds no own placement: " + Where(f));
        }
    }

    static void IncompleteCleanupBlocksTheRetry() {
        var f = new Fixture(); f.World.MoveSibling = f.World.KeepSiblingMoved = true;
        var outcome = f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget))).Outcomes["move-jetty"];
        Assert(!outcome.Applied && outcome.Error.Contains("could not be verified"), "Incomplete cleanup is reported explicitly: " + outcome.Error);
        f.World.KeepSiblingMoved = false; var mutations = f.World.Mutations;
        var retry = f.Engine.Apply(Doc(Part("again", "Jetty", new[] { 1120.0, 10, 30 }))).Outcomes["again"];
        Assert(!retry.Applied && retry.Error.Contains("Cleanup") && f.World.Mutations == mutations, "A retry on the affected part is blocked until cleanup is verified or the world reloads: " + retry.Error);
    }

    static void ActivityOfACullerSwitchedPartIsRefused() {
        var f = new Fixture(); f.Lamp.Switched = true;
        var outcome = f.Engine.Apply(Doc(Part("hide-lamp", "Lamp", active: false))).Outcomes["hide-lamp"];
        Assert(!outcome.Applied && outcome.Error.Contains("culler") && f.World.Mutations == 0 && f.Lamp.Active, "A part a culler switches refuses an activity edit before mutation: " + outcome.Error);
        Assert(f.Engine.Apply(Doc(Part("move-lamp", "Lamp", new[] { 1095.0, 12, 20 }))).Outcomes["move-lamp"].Applied, "Its placement can still be edited");
    }

    static void EditingHistorySaveAndReload() {
        var f = new Fixture(); var (store, mapEditor, session) = Session(f);
        Assert(session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied && session.Edit(PartId("Platform"), null, false).Applied, "Two part edits apply");
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) {
            var now = session.Outstanding(mapEditor.NativeDirty);
            Assert(mapEditor.IsDirty == dirty && now.SequenceEqual(outstanding), step + ": title indication and Save availability read " + mapEditor.IsDirty + " for outstanding " + String.Join(", ", now));
        }
        Persistence(true, all, "After a part move and a part disable");
        mapEditor.Undo(); Assert(f.Platform.Active, "Undo re-enables the part"); Persistence(true, all, "After Undo of the disable");
        mapEditor.Undo(); Assert(Near(f.MapOf(f.Jetty).Position, new[] { 1100.0, 10, 14 }), "Undo returns the part"); Persistence(false, new string[0], "After Undo back to the unedited group");
        mapEditor.Redo(); Assert(Near(f.MapOf(f.Jetty).Position, JettyTarget), "Redo reapplies the move"); Persistence(true, all, "After Redo of the move");
        mapEditor.Redo(); Assert(!f.Platform.Active, "Redo reapplies the disable"); Persistence(true, all, "After Redo of the disable");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0") && (int)JObject.Parse(store.Patch)["formatVersion"] == 1, "Save keeps format version 1 and raises the minimum patcher dependency: " + store.Info);
        Persistence(false, new string[0], "After Save");
        var item = (JObject)JObject.Parse(store.Patch)["modifications"].Children<JProperty>().Single(p => ((string)p.Value["target"]["path"]).EndsWith("/Jetty", StringComparison.Ordinal)).Value;
        Assert((string)item["target"]["structure"] == ChildObjects.Structure && (string)item["target"]["component"] == "UnityEngine.Transform", "The scene patch file records the part target");
        var fresh = new Fixture();
        var reload = fresh.Engine.Apply(store.Patch);
        Assert(reload.Outcomes.Values.All(o => o.Applied) && Near(fresh.MapOf(fresh.Jetty).Position, JettyTarget) && !fresh.Platform.Active && fresh.Group.Parts.Count == 5, "A reloaded world reproduces the part edits without duplicated state");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var (_, strictEditor, kept) = Session(new Fixture(), strict);
        Assert(kept.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied && strictEditor.Save() == null && strict.Info.Contains(">=0.9.0") && !strict.Info.Contains(">=0.5.0"), "A stricter existing constraint is retained: " + strict.Info);
        var bare = new Store { Patch = Doc(Part("move-jetty", "Jetty", JettyTarget)) }; var bareEditor = new NativeMapEditor();
        var without = new PatchEditingSession(new PatchEngine(new Scene { Maps = new[] { "map" } }), bareEditor, bare); bareEditor.Session = without;
        Assert(without.MinimumPatcherVersion == ChildObjects.RequiredVersion, "A part scene patch file requires the part capability version whether or not this build offers it: " + without.MinimumPatcherVersion);
    }

    // A part without an own placement stands in the object directly above it: a part below a held part keeps its place
    // in that part through an activity edit, an Undo and a removal. A held part keeps its place in its group when the
    // part above it moves.
    static void NestedPartKeepsItsPlaceInItsParent() {
        double[] PostOnJetty(Fixture f) => Plus(f.MapOf(f.Jetty).Position, Turn.Rotate(f.MapOf(f.Jetty).Rotation, new[] { 1.0, 0, 0 }));
        foreach (var undo in new[] { false, true }) {
            var f = new Fixture(); var (_, mapEditor, session) = Session(f);
            Assert(session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied && session.Edit(PartId("Jetty/Post"), null, false).Applied, "The jetty holds and the post is disabled");
            Assert(session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied, "The group moves");
            if (undo) { mapEditor.Undo(); mapEditor.Undo(); } else Assert(session.Edit(PartId("Jetty/Post"), null, true).Applied, "Enable applies");
            Assert(f.Post.Active && Near(f.MapOf(f.Post).Position, PostOnJetty(f)) && Near(f.MapOf(f.Jetty).Position, undo ? JettyTarget : JettyAt(GroupTarget, GroupTurn)),
                "The post comes back on in its place on the held jetty after " + (undo ? "Undo of the disable" : "Enable") + ": " + Where(f));
        }
        var g = new Fixture(); var (_, _, edits) = Session(g);
        var postTarget = new[] { 1150.0, 10, 40 };
        Assert(edits.Edit(PartId("Jetty/Post"), new Placement(postTarget, Identity), null).Applied && edits.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied, "The post holds and the jetty moves");
        Assert(Near(g.MapOf(g.Post).Position, postTarget), "The held post stays when the jetty moves: " + Where(g));
        Assert(edits.Remove(PartId("Jetty/Post")).Applied && Near(g.MapOf(g.Post).Position, PostOnJetty(g)), "Removal returns the post to its place on the moved jetty: " + Where(g));
        Assert(edits.Remove(PartId("Jetty")).Applied && Near(g.MapOf(g.Jetty).Position, new[] { 1100.0, 10, 14 }) && Near(g.MapOf(g.Post).Position, new[] { 1101.0, 10, 14 }), "After both removals the post is back at its authored map placement: " + Where(g));
    }

    // A game-object culler switches a part by camera distance. Its activity read when the edit captured the part can
    // differ from the activity at a later placement edit; the edit leaves the culler's state.
    static void CullerSwitchedPartKeepsTheCullersState() {
        var f = new Fixture(); f.Lamp.Switched = true; var (_, _, session) = Session(f);
        Assert(session.Edit(PartId("Lamp"), new Placement(new[] { 1095.0, 12, 20 }, Identity), null).Applied, "A placement edit of the culled lamp applies");
        f.Lamp.Active = false; f.Lamp.Shown = false;
        var outcome = session.Edit(PartId("Lamp"), new Placement(new[] { 1094.0, 12, 20 }, Identity), null);
        Assert(outcome.Applied && !f.Lamp.Active, "A later placement edit leaves the lamp as its culler switched it: " + outcome.Error);
        f.Lamp.Active = true; f.Lamp.Shown = true;
        Assert(session.Remove(PartId("Lamp")).Applied && f.Lamp.Active && Near(f.MapOf(f.Lamp).Position, new[] { 1097.0, 12, 20 }), "Removal returns the placement and leaves the culler's state: " + Where(f));
        // The activity captured with the part reads off while the culler has not switched it on yet; the culler switches
        // it on afterwards, and a placement edit leaves it on.
        var g = new Fixture(); g.Lamp.Switched = true; g.Lamp.Active = false; var (store, editor, edits) = Session(g);
        Assert(edits.Edit(PartId("Lamp"), new Placement(new[] { 1095.0, 12, 20 }, Identity), null).Applied && !g.Lamp.Active, "A placement edit of the lamp applies and leaves it off");
        g.Lamp.Active = true;
        outcome = edits.Edit(PartId("Lamp"), new Placement(new[] { 1094.0, 12, 20 }, Identity), null);
        Assert(outcome.Applied && g.Lamp.Active, "A placement edit does not switch the lamp off against its culler: " + outcome.Error);
        // Save writes the placement and no activity, and a reload applies it without touching the culler's state.
        Assert(editor.Save() == null, "Save succeeds");
        var saved = JObject.Parse(store.Patch)["modifications"].Children<JProperty>().Single().Value;
        Assert(saved["placement"] != null && saved["active"] == null, "The written modification holds no active key: " + saved);
        var reloaded = new Fixture(); reloaded.Lamp.Switched = true; reloaded.Lamp.Active = false;
        Assert(reloaded.Engine.Apply(store.Patch).Outcomes.Values.Single().Applied && !reloaded.Lamp.Active && Near(reloaded.MapOf(reloaded.Lamp).Position, new[] { 1094.0, 12, 20 }), "A reload places the lamp and leaves it as its culler switched it: " + Where(reloaded));
    }

    // The edit of a part moves and switches the parts below it, and the edit of a top scene object every part: those entries
    // take their new observations with the edited object, so a completed edit leaves the inventory current. Observing
    // the object alone, as the game test showed, leaves the child's old observation and marks the inventory stale.
    static void EditOfAPartWithAChildLeavesTheInventoryCurrent() {
        foreach (var objectOnly in new[] { false, true }) {
            var f = new Fixture { ObjectOnly = objectOnly }; var (_, _, session) = Session(f);
            var inventory = new SceneInventory(f); inventory.Refresh();
            SceneObservation Entry(object handle) => inventory.Entries.Single(e => ReferenceEquals(e.Handle, handle));
            var steps = new (string name, Func<bool> edit, object handle)[] {
                ("moving the jetty", () => session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied, f.Jetty),
                ("disabling the jetty", () => session.Edit(PartId("Jetty"), null, false).Applied, f.Jetty),
                ("moving the group", () => session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied, f.Group) };
            foreach (var (name, edit, handle) in steps) {
                Assert(edit(), name + " applies");
                Assert(inventory.ReobserveRelated(Entry(handle)) != null, "the edited object is observed again");
                inventory.CheckFreshness();
                if (objectOnly) { Assert(inventory.IsStale && inventory.StaleReason.Contains("Post"), "Observing the edited object alone leaves the post stale: " + inventory.StaleReason); break; }
                Assert(!inventory.IsStale, "After " + name + " the inventory stays current: " + inventory.StaleReason);
            }
        }
    }

    // Railroader 0.6.3 turns the hands of the Bryson depot clock while the editor runs: a ClockController sets the value of a
    // GaugeNeedle, which rotates its needle transform. Such a transform and everything below it is no part, so its
    // rotation never makes the inventory stale, and the group's layout guard does not count it, so the group still moves.
    // The hand stays in its group and moves with it. A native edit of a sibling part still makes the inventory stale.
    static void PartsTheGameAnimatesDoNotMakeTheInventoryStale() {
        var world = new Node("World", Node.Scenery(new Node("Whittier", new Node("Whittier Saw Mill",
            new Node("Ramp").Solid(),
            new Node("Clock", new Node("Minutes", new Node("Hand", new Node("Tip").Solid()).Solid().Driven())).Solid()))));
        var parts = SceneObjectRules.Parts(SceneObjectRules.Classify(world));
        PartVerdict At(string name) => parts.SingleOrDefault(v => v.Path == Mill + "/" + name);
        Assert(At("Clock/Minutes/Hand")?.Disposition == PartDisposition.NotListed && At("Clock/Minutes/Hand")?.Reason == SceneObjectRules.AnimatedParts
            && At("Clock/Minutes/Hand/Tip")?.Reason == SceneObjectRules.AnimatedParts, "A transform the game animates, and what moves with it, is no part");
        Assert(At("Clock")?.Disposition == PartDisposition.Part && At("Ramp")?.Disposition == PartDisposition.Part, "Its still siblings and ancestors stay parts");

        // The fixture lists the parts the rule lists; the hand stands in the group without an entry.
        var f = new Fixture(); var (_, _, session) = Session(f);
        var hand = f.Group.Add(new FakePart { Id = "Clock/Minutes/Hand#7", Offset = new[] { 2.0, 3, 0 }, Animated = true });
        var inventory = new SceneInventory(f); inventory.Refresh();
        Assert(!inventory.Entries.Any(e => ReferenceEquals(e.Handle, hand)), "The animated hand has no inventory entry");
        hand.Rotation = Turn.Yaw(90); inventory.CheckFreshness();
        Assert(!inventory.IsStale, "The game turning the hand leaves the inventory current: " + inventory.StaleReason);
        Assert(session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied, "The group still moves after the hand turned");
        hand.Rotation = Turn.Yaw(180);
        Assert(session.Edit(GroupId, new Placement(Plus(GroupTarget, new[] { 1.0, 0, 0 }), GroupTurn), null).Applied, "A hand that turned between two edits does not stop the group");
        Assert(inventory.ReobserveRelated(inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Group))) != null, "The moved group is observed again");
        inventory.CheckFreshness();
        Assert(!inventory.IsStale, "After the group moves the inventory stays current: " + inventory.StaleReason);
        var groups = new SceneObjects(f.World, holds: f.Holds);
        var captured = groups.Capture(f.Group);
        hand.Rotation = Turn.Yaw(270);
        Assert(groups.Restore(f.Group, captured), "A group restores to a snapshot taken before the hand turned");
        f.Ramp.Offset = new[] { 4.0, 0, 2 };
        Assert(!groups.Restore(f.Group, captured), "A sibling that moved still fails the restore check");
        f.Ramp.Offset = new[] { 4.0, 0, 0 };
        inventory.CheckFreshness();
        Assert(!inventory.IsStale, "The inventory is current before the native edit: " + inventory.StaleReason);
        f.Ramp.Offset = new[] { 4.0, 0, 2 }; inventory.CheckFreshness();
        Assert(inventory.IsStale && inventory.StaleReason.Contains("Ramp"), "A native edit of a sibling part still makes the inventory stale: " + inventory.StaleReason);
    }

    static void SearchMatchesThePartNameAsShown() {
        var f = new Fixture(); var inventory = new SceneInventory(f); inventory.Refresh();
        var found = inventory.Search("Whittier Saw Mill / Jetty").Select(e => e.Handle).ToArray();
        Assert(found.Length == 2 && found.Contains(f.Jetty) && found.Contains(f.Post), "A search for a part row's name finds that part and the parts below it: " + found.Length);
        Assert(inventory.Search("whittier saw mill / jetty / post").Single().Handle == f.Post, "The search ignores case and finds a nested part by its full row name");
    }

    static void RefreshClearsTheStaleRefusal() {
        var feedback = new EditFeedback();
        feedback.Refuse("Placement", "Placement", SceneInventory.StaleRefusal + " (World/Jetty changed)");
        feedback.InventoryCurrent();
        Assert(feedback.Messages.Count == 0, "A refresh that makes the inventory current removes the stale refusal");
        feedback.Refuse("Placement", "Placement", "the object is no longer present");
        feedback.InventoryCurrent();
        Assert(feedback.Messages.Count == 1, "Another refusal stays");
    }

    static void PartsAreNamedWithTheirGroupAndDecorative() {
        var f = new Fixture();
        var post = f.Discover().Single(o => ReferenceEquals(o.Handle, f.Post));
        Assert(InventoryPresentationState.Name(post) == "Whittier Saw Mill / Jetty / Post", "A part entry is named with its group: " + InventoryPresentationState.Name(post));
        Assert(InventoryPresentationState.Name(f.Discover().First()) == "Whittier Saw Mill", "The group entry keeps its own name");
        Assert(CommandBand.PartDecorative == "Decorative. Moving or disabling this part does not affect game functions.", "The Object tab states that a part is decorative");
        Assert(CommandBand.PartOperations.Contains("this part") && CommandBand.PartOperations.Contains("group"), "Supported edits name the part and its group: " + CommandBand.PartOperations);
    }
}
