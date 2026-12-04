// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

// Complexes: group membership, display distance tiers, bounding frames, and click picking.
static class ComplexTests {
    static GroupObject Object(string at, string above, bool controller = false, bool marker = false, bool span = false, bool baked = false) =>
        new GroupObject(at, above.Length == 0 ? new string[0] : above.Split('/').Reverse().ToArray(), controller, marker, span, baked);
    static string Members(IReadOnlyList<Complex> groups) =>
        String.Join(" | ", groups.Select(g => g.Kind + ":" + String.Join(",", g.Members)));

    public static void Run() {
        Membership();
        SceneObjectMembership();
        CrossingWithoutControllerMembership();
        CategoryGroupMembership();
        RoadBridgeGroup();
        SkippedGroupLine();
        SkippedGroupOnce();
        SkippedFamilyOnce();
        Distances();
        Marking();
        Picking();
        Console.WriteLine("PASS: complexes");
    }

    static void CrossingWithoutControllerMembership() {
        const string Road = "World/Roads Whittier", Crossing = Road + "/Crossing Unprotected", Shared = "World/Roads Bryson/Old River Rd/Crossing Unprotected";
        GroupObject Up(string at, string above, object crossing, bool baked = false, bool marker = false) =>
            new GroupObject(at, above.Split('/').Reverse().ToArray(), trackMarker: marker, topSceneObject: baked, crossing: crossing);
        var groups = Complexes.Of(new[] {
            Up("Crossbuck 1", Crossing, Crossing, baked: true), Up("Crossbuck 2", Crossing, Crossing, baked: true),
            Up("Pad", Crossing, Crossing), Up("Whistle Sign E", Crossing, null, marker: true),
            Up("A1", Shared, Tuple.Create(Shared, "Mgdu"), baked: true), Up("A2", Shared, Tuple.Create(Shared, "Mgdu"), baked: true),
            Up("B1", Shared, Tuple.Create(Shared, "Mbkd"), baked: true), Up("B pad", Shared, Tuple.Create(Shared, "Mbkd")),
            Up("Lone crossbuck", "World/Roads Sylva/Crossing Unprotected Wye", "World/Roads Sylva/Crossing Unprotected Wye", baked: true),
        });
        Check(Members(groups) == "GradeCrossingSetup:0,1,2 | GradeCrossingSetup:4,5 | GradeCrossingSetup:6,7", "Crossing without controller groups crossbucks and pads by crossing: " + Members(groups));
        var held = Complexes.Of(new[] {
            new GroupObject("Controller", new[] { "Roads Sylva", "World" }, crossingController: true),
            new GroupObject("Controller pad", new object[] { "Controller", "Roads Sylva", "World" }, crossing: "Controller"),
        });
        Check(Members(held) == "GradeCrossingSetup:0,1" && Equals(held[0].Anchor, "Controller"), "Pad below crossing controller joins controller setup: " + Members(held));
    }

    static void SceneObjectMembership() {
        const string Town = "World/Large Scenery/Bryson";
        var coal = new[] {
            Object("Bryson Coal Dealer", Town, baked: true), Object("Coal Bin", Town + "/Bryson Coal Dealer"),
            Object("Shed", Town + "/Bryson Coal Dealer"), Object("Shed Door", Town + "/Bryson Coal Dealer/Shed"),
            Object("Platform", Town + "/Bryson House Track/Culled"), Object("Bryson House Track", Town, baked: true),
            Object("Lamp", Town), Object("Bryson Depot", Town, baked: true), Object("Sign", Town + "/Bryson Coal Dealer", marker: true),
        };
        var groups = Complexes.Of(coal);
        Check(Members(groups) == "SceneObject:0,1,2,3,8 | SceneObject:4,5", "Scene object group holds root and nested inventory objects: " + Members(groups));
        Check(ReferenceEquals(groups[0].Anchor, coal[0].Node) && groups[0].Listed.SequenceEqual(groups[0].Members), "Group anchored by root and lists all members");
        Check(!groups.Any(g => g.Members.Contains(6) || g.Members.Contains(7)), "Proximity and childless roots form no group");
        var nested = new[] { Object("Yard", Town, baked: true), Object("Setup", Town + "/Yard", controller: true), Object("Bell", Town + "/Yard/Setup") };
        Check(Members(Complexes.Of(nested)) == "SceneObject:0,1,2", "Outermost group owns nested crossing");
    }
    static string[] Up(string above) => above.Length == 0 ? new string[0] : above.Split('/').Reverse().ToArray();

    static void CategoryGroupMembership() {
        const string Town = "World/Large Scenery/Bryson";
        var station = new[] {
            Object("Bryson Depot", Town, baked: true), Object("Sign E", Town + "/Bryson Depot", marker: true),
            new GroupObject("Clock", Up(Town + "/Bryson Depot"), childObject: true), Object("Milepost", Town),
        };
        var depot = Complexes.Of(station);
        Check(Members(depot) == "SceneObject:0,1,2" && depot[0].Root == 0, "Station group holds parts and sets root");

        var bridge = new[] {
            new GroupObject("Ela Bridge Scenery", Up("World/Large Scenery/Ela"), constructionController: true, targets: new[] { "Steel", "Abutments" }),
            Object("Steel", "World/Large Scenery/Ela/Ela Bridge"), Object("Abutment W", "World/Large Scenery/Ela/Ela Bridge/Abutments"),
            Object("Ela Bridge", "World/Large Scenery/Ela"), Object("Board", "World/Large Scenery/Ela"),
        };
        var construction = Complexes.Of(bridge);
        Check(Members(construction) == "RailBridgeConstruction:0,1,2" && ReferenceEquals(construction[0].Anchor, bridge[0].Node) && construction[0].Root < 0, "Rail bridge construction holds controller and targets");

        // Railroader 0.6.3: Ela controller targets un-listed Steel/Abutments, which pull in parent Ela Bridge.
        var ela = new[] {
            new GroupObject("Ela Bridge Scenery", Up("World/Large Scenery/Ela"), constructionController: true, targets: new[] { "Steel", "Abutments" },
                targetsAbove: new[] { Up("World/Large Scenery/Ela/Ela Bridge"), Up("World/Large Scenery/Ela/Ela Bridge") }),
            Object("Ela Bridge", "World/Large Scenery/Ela"), Object("Bridge Board", "World/Large Scenery/Ela/Ela Bridge"), Object("Ela Station", "World/Large Scenery/Ela"),
        };
        Check(Members(Complexes.Of(ela)) == "RailBridgeConstruction:0,1", "Unlisted target brings nearest parent inventory object");
        var targetsAsRoots = new[] {
            new GroupObject("Controller", Up("World/Large Scenery/Somewhere"), constructionController: true, targets: new[] { "Steel", "Abutments" }),
            Object("Steel", "World/Large Scenery/Somewhere", baked: true), new GroupObject("Girder", Up("World/Large Scenery/Somewhere/Steel"), childObject: true),
            Object("Abutments", "World/Large Scenery/Somewhere", baked: true),
        };
        Check(Members(Complexes.Of(targetsAsRoots)) == "RailBridgeConstruction:0,1,2,3", "Construction with top-object targets holds their parts");

        var almond = new[] {
            Object("Almond Bridge", "World/Large Scenery", baked: true),
            new GroupObject("Steel", Up("World/Large Scenery/Almond Bridge"), childObject: true),
            new GroupObject("Truss", Up("World/Large Scenery/Almond Bridge/Steel"), childObject: true),
            new GroupObject("Abutments", Up("World/Large Scenery/Almond Bridge"), childObject: true),
            Object("Almond Depot", "World/Large Scenery/Almond", baked: true),
        };
        var almondGroups = Complexes.Of(almond);
        Check(Members(almondGroups) == "SceneObject:0,1,2,3" && almondGroups[0].Root == 0, "Almond Bridge forms one group");

        var industry = new[] {
            new GroupObject("Pile 1", Up("World/Large Scenery/Stockyard/Pulpwood")), new GroupObject("Pile 2", Up("World/Large Scenery/Stockyard/Pulpwood")),
            new GroupObject("Log Pond", Up("World/Large Scenery/Stockyard")), new GroupObject("Log Pile", Up("World/Large Scenery/Stockyard/Mill")),
            Object("Mill", "World/Large Scenery/Stockyard", baked: true), new GroupObject("Saw Shed", Up("World/Large Scenery/Stockyard/Mill"), childObject: true),
            Object("Office", "World/Large Scenery/Stockyard", baked: true),
        };
        var displays = Complexes.Of(industry);
        Check(Members(displays) == "SceneObject:3,4,5" && displays[0].Root == 4, "Loose piles show alone; nested mill pile joins mill group");

        var connelly = new[] {
            Object("Connelly", "World/Large Scenery/Whittier", baked: true),
            new GroupObject("Log Pile L1a", Up("World/Large Scenery/Whittier/Connelly"), childObject: true),
            new GroupObject("Log Pile L1b", Up("World/Large Scenery/Whittier/Connelly"), childObject: true),
            new GroupObject("Pulpwood Pile P1a", Up("World/Large Scenery/Whittier/Connelly"), childObject: true),
            Object("Andrews Snowbird Paper", "World/Large Scenery/Andrews", baked: true),
            new GroupObject("Pulpwood Piles", Up("World/Large Scenery/Andrews/Andrews Snowbird Paper"), childObject: true),
            new GroupObject("Pile", Up("World/Large Scenery/Andrews/Andrews Snowbird Paper/Pulpwood Piles"), childObject: true),
            new GroupObject("Pile (1)", Up("World/Large Scenery/Andrews/Andrews Snowbird Paper/Pulpwood Piles"), childObject: true),
        };
        var whole = Complexes.Of(connelly);
        Check(Members(whole) == "SceneObject:0,1,2,3 | SceneObject:4,5,6,7" && whole[0].Root == 0 && whole[1].Root == 4 && whole[1].Listed.Contains(6) && whole[1].Listed.Contains(7), "Nested piles belong to outermost display group");

        foreach (var shows in new[] { GroupShows.Objects, GroupShows.MarkerAndFrame, GroupShows.MarkerOnly }) {
            Check(!Complexes.ShowsOwn(shows, false, false, root: true), "Group root hides own marker");
            Check(Complexes.ShowsOwn(shows, true, false, root: true) && Complexes.ShowsOwn(shows, false, true, root: true), "Inspected or chosen root shows own marker");
        }
        Check(Complexes.ShowsOwn(GroupShows.Objects, false, false, root: false), "Near group part shows on its own");
        Check(Complexes.RootStands(0, new[] { 0, 2 }) && !Complexes.RootStands(0, new[] { 0 }) && !Complexes.RootStands(-1, new[] { 1, 2 }) && !Complexes.RootStands(0, new[] { 1, 2 }),
            "Root stands for group only when choice holds root and another member");
        Check(Complexes.Of(new[] { Object("Bryson Signs", Town, baked: true), Object("Yard Limit", Town + "/Bryson Signs", marker: true) })[0].Root < 0, "Partless group keeps root visible");

        var plus = ObjectMarkingGeometry.MarkerSymbol(false); var square = ObjectMarkingGeometry.MarkerSymbol(true);
        bool Covers(IReadOnlyList<ScreenRect> bars, double x, double y) => bars.Any(b => x >= b.X && x < b.Right && y >= b.Y && y < b.Bottom);
        Check(plus.Count == 2 && Covers(plus, 0, 0) && Covers(plus, -4, 0) && Covers(plus, 0, 4) && !Covers(plus, -4, -4), "Part marker shows plus");
        Check(!Covers(square, 0, 0) && Covers(square, -4, -4) && Covers(square, 4, 4) && Covers(square, -4, 4) && Covers(square, 0, -5), "Group marker shows hollow square");
        Check(plus.Concat(square).All(b => b.X >= -ObjectMarkingGeometry.MarkerSize / 2 && b.Right <= ObjectMarkingGeometry.MarkerSize / 2 && b.Y >= -ObjectMarkingGeometry.MarkerSize / 2 && b.Bottom <= ObjectMarkingGeometry.MarkerSize / 2), "Symbols stay inside marker");
    }

    static void RoadBridgeGroup() {
        const string Road = "World/Roads Sylva", Bridge = Road + "/Sylva Road Bridge";
        var world = new Node("World", new Node("Roads Sylva", new Node("Sylva Road Bridge", new Node("Deck").Solid(),
            new Node("Sign N").With("Track.TrackMarker").Solid().Family(), new Node("Sign S").With("Track.TrackMarker").Solid().Family())
            .With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask")));
        var verdict = SceneObjectRules.Classify(world).Single(v => v.Path == Bridge);
        Check(verdict.Disposition == GroupDisposition.Group && verdict.Category == "Bridge" && verdict.Subcategory == "Road bridges", "Road bridge classified as top group");
        var objects = new[] { Object("Sylva Road Bridge", Road, baked: true), Object("Sign N", Bridge, marker: true), Object("Sign S", Bridge, marker: true), Object("Milepost", Road) };
        var groups = Complexes.Of(objects);
        Check(Members(groups) == "SceneObject:0,1,2" && groups[0].Listed.SequenceEqual(new[] { 0, 1, 2 }) && groups[0].Root < 0, "Road bridge with signs forms one group");
        var anchors = new[] { new WorldPoint(0, 0, 1000), new WorldPoint(-30, 0, 1000), new WorldPoint(30, 0, 1000) };
        GroupMarking At(double z, out ObjectMarkingFrame[] own) {
            var eye = new WorldPoint(0, 0, z);
            own = new[] {
                ObjectMarkingGeometry.Frame(anchors[0], eye, new[] { Box("deck", 0, 1, 1000, 30, 1, 4) }, Camera(eye), View, null),
                ObjectMarkingGeometry.Frame(anchors[1], eye, new[] { Box("north", -30, 3, 1000, 1, 3, 1) }, Camera(eye), View, null),
                ObjectMarkingGeometry.Frame(anchors[2], eye, new[] { Box("south", 30, 3, 1000, 1, 3, 1) }, Camera(eye), View, null),
            };
            return ObjectMarkingGeometry.GroupFrame(eye, anchors, own, null, null, Camera(eye), View);
        }
        var far = At(800, out var frames);
        Check(far.Shows == GroupShows.MarkerAndFrame && far.Frame.HasValue && Math.Abs(far.Distance - 196) < 1e-9, "Beyond 125m road bridge shows marker and frame");
        Check(frames.All(f => f.Frame.HasValue && far.Frame.Value.X <= f.Frame.Value.X + 1e-6 && far.Frame.Value.Right >= f.Frame.Value.Right - 1e-6 && far.Frame.Value.Y <= f.Frame.Value.Y + 1e-6 && far.Frame.Value.Bottom >= f.Frame.Value.Bottom - 1e-6),
            "Group frame surrounds bridge objects");
        Check(Enumerable.Range(0, 3).All(i => !Complexes.ShowsOwn(far.Shows, false, false)), "Beyond 125m bridge objects hide own markers");
        var picked = WorldPick.Resolve(300, 300, new[] { T(260, 300), T(250, 300), T(350, 300), T(600, 300) }, new[] { new PickGroup(T(300, 300, true), groups[0].Members.ToArray(), new int[0]) });
        Check(Picked(picked) == "0,1,2 g0", "Click on road bridge marker picks its objects");
        foreach (var z in new double[] { 900, 871 }) {
            var near = At(z, out _);
            Check(near.Shows == GroupShows.Objects && Enumerable.Range(0, 3).All(i => Complexes.ShowsOwn(near.Shows, false, false, i == groups[0].Root)), "At <=125m bridge objects show individually");
        }
        Check(At(400, out _).Shows == GroupShows.MarkerOnly, "Beyond 500m road bridge shows only marker");
    }
    static void SkippedGroupLine() {
        var line = Complexes.SkippedLine("BrysonCoalDealer/World/Large Scenery/Bryson/Bryson Coal Dealer", "none of its objects has a usable position");
        Check(line.Contains("BrysonCoalDealer/World/Large Scenery/Bryson/Bryson Coal Dealer") && line.Contains("none of its objects has a usable position"), "Skipped line includes root path and reason");
    }
    static void SkippedFamilyOnce() {
        var lines = new List<string>();
        var skips = new GroupSkips(lines.Add);
        var computed = 0; var read = 0;
        for (var pass = 0; pass < 3; pass++) {
            Check(!skips.ReadParts(() => "s/World/A", () => throw new InvalidOperationException("broken")), "Unreadable parts group is skipped");
            Check(skips.ReadParts(() => { computed++; return "s/World/B"; }, () => read++), "Readable parts group is not skipped");
        }
        Check(computed == 0 && read == 3, "Root is not computed when parts are read");
        Check(lines.Count == 1 && lines[0].Contains("s/World/A") && lines[0].Contains("broken"), "Skipped family logs once");
    }
    static void SkippedGroupOnce() {
        var lines = new List<string>();
        var skips = new GroupSkips(lines.Add);
        var computed = 0;
        for (var pass = 0; pass < 3; pass++) {
            Check(skips.Read<object>(() => "s/World/A", () => throw new InvalidOperationException("broken")) == null, "Unreadable group is skipped");
            skips.Skip("s/World/A", "none of its objects has a usable position");
            Check(skips.Read(() => { computed++; return "s/World/B"; }, () => "read") == "read", "Readable group is read");
        }
        Check(computed == 0, "Root of readable group is not computed");
        Check(skips.Read<object>(() => throw new InvalidOperationException("no root"), () => throw new InvalidOperationException("broken")) == null && skips.Read(() => "s/World/B", () => "read") == "read",
            "Group whose root fails is skipped alone");
        Check(lines.Count == 3 && lines[0].Contains("s/World/A") && lines[0].Contains("broken")
            && lines[1].Contains("s/World/A") && lines[1].Contains("usable position")
            && lines[2].Contains("broken"), "One log line per top scene object and reason");
    }

    static void Membership() {
        // The Andrews crossing as the game holds it: the controller on "Setup", below it two masts with a light and
        // a gate each, a bell, a pad marker and two whistle signs; beside it a board that belongs to nothing.
        var andrews = new[] {
            Object("Setup", "World/Roads", controller: true),          // 0
            Object("Light 1", "World/Roads/Setup/Signal 1"),            // 1
            Object("Gate 1", "World/Roads/Setup/Signal 1"),             // 2
            Object("Light 2", "World/Roads/Setup/Signal 2"),            // 3
            Object("Bell", "World/Roads/Setup"),                        // 4
            Object("Pad", "World/Roads/Setup"),                         // 5
            Object("Whistle E", "World/Roads/Setup", marker: true),     // 6
            Object("Whistle W", "World/Roads/Setup", marker: true),     // 7
            Object("Board", "World/Roads"),                             // 8
        };
        var groups = Complexes.Of(andrews);
        Check(Members(groups) == "GradeCrossingSetup:0,1,2,3,4,5", "a grade-crossing setup holds its controller and the inventory objects below the controller's root, without its whistle signs and without what stands beside it (got " + Members(groups) + ")");
        Check(ReferenceEquals(groups[0].Anchor, andrews[0].Node), "the group is anchored by its controller's scene object");
        Check(Complexes.Of(andrews.Reverse().ToArray())[0].Members.SequenceEqual(new[] { 3, 4, 5, 6, 7, 8 }), "membership does not depend on the order of the inventory");

        // The detection spans below the controller's root are members of the setup, but its controller manages them:
        // the setup's choice list and frame leave them out, which the listed members say.
        var spans = new[] {
            Object("Setup", "World/Roads", controller: true),           // 0
            Object("Approach A", "World/Roads/Setup/Spans", span: true), // 1
            Object("Light 1", "World/Roads/Setup/Signal 1"),             // 2
            Object("Island", "World/Roads/Setup/Spans", span: true),     // 3
            Object("Bell", "World/Roads/Setup"),                         // 4
            Object("Whistle E", "World/Roads/Setup", marker: true),      // 5
            Object("Approach B", "World/Roads/Setup", span: true),       // 6
            Object("Loose span", "World/Roads", span: true),             // 7
        };
        var spanned = Complexes.Of(spans);
        Check(Members(spanned) == "GradeCrossingSetup:0,1,2,3,4,6", "the detection spans below the controller's root are members of the setup (got " + Members(spanned) + ")");
        Check(spanned[0].Listed.SequenceEqual(new[] { 0, 2, 4 }), "the setup lists and frames its members other than its detection spans (got " + String.Join(",", spanned[0].Listed) + ")");
        Check(groups[0].Listed.SequenceEqual(groups[0].Members), "a setup without detection spans lists and frames every member");
        // A setup whose only other members are detection spans is still a group of its objects; its list holds the controller.
        var bare = Complexes.Of(new[] { Object("Setup", "World", controller: true), Object("Island", "World/Setup", span: true) });
        Check(Members(bare) == "GradeCrossingSetup:0,1" && bare[0].Listed.SequenceEqual(new[] { 0 }), "a setup of a controller and its spans lists the controller");

        // A whistle sign is its own object at any depth below the controller's root, and a track marker outside a
        // setup is no whistle sign of it.
        var deep = new[] { Object("Setup", "World", controller: true), Object("Light", "World/Setup/Signal"), Object("Whistle", "World/Setup/Signs", marker: true), Object("Speed sign", "World", marker: true) };
        Check(Members(Complexes.Of(deep)) == "GradeCrossingSetup:0,1", "a whistle sign below the controller's root is no member of the setup");

        // An object held by two groups belongs to the outermost one. A controller below another controller's root,
        // with a light of its own: both are objects of the outer setup, and the inner one forms no group.
        var nested = new[] { Object("Inner", "World/Outer/Part", controller: true), Object("Inner light", "World/Outer/Part/Inner"), Object("Outer", "World", controller: true), Object("Outer light", "World/Outer"),
            Object("Inner whistle", "World/Outer/Part/Inner", marker: true) };
        Check(Members(Complexes.Of(nested)) == "GradeCrossingSetup:0,1,2,3", "an object held by two groups belongs to the outermost (got " + Members(Complexes.Of(nested)) + ")");

        // A group with one inventory object shows as that object: it is no group. A controller whose only other
        // inventory objects are its whistle signs stands alone.
        var alone = new[] { Object("Setup", "World", controller: true), Object("Whistle E", "World/Setup", marker: true), Object("Board", "World") };
        Check(Complexes.Of(alone).Count == 0, "a group with one inventory object is that object and no group");
        Check(Complexes.Of(new GroupObject[0]).Count == 0 && Complexes.Of(new[] { Object("Board", "World") }).Count == 0, "without a crossing controller there is no grade-crossing setup");
        // Two inventory entries on the controller's own scene object are two objects of the setup.
        var shared = new[] { Object("Setup", "World", controller: true), Object("Setup", "World") };
        Check(Members(Complexes.Of(shared)) == "GradeCrossingSetup:0,1", "an inventory object on the controller's own scene object belongs to the setup");
    }

    static void Distances() {
        Check(Complexes.GroupDistance == 125 && ObjectMarkingGeometry.FrameDistance == 500, "Group distance 125m, frame distance 500m");
        foreach (var (d, expected) in new[] {
            (0.0, GroupShows.Objects), (124.9, GroupShows.Objects), (125.0, GroupShows.Objects), (Double.NaN, GroupShows.Objects),
            (125.1, GroupShows.MarkerAndFrame), (499.9, GroupShows.MarkerAndFrame), (500.0, GroupShows.MarkerAndFrame),
            (500.1, GroupShows.MarkerOnly), (20000.0, GroupShows.MarkerOnly)
        }) Check(Complexes.Shows(d) == expected, "Distance " + d + " shows " + expected);
        foreach (var far in new[] { GroupShows.MarkerAndFrame, GroupShows.MarkerOnly }) {
            Check(!Complexes.ShowsOwn(far, false, false), "Distant group member shows no own marker");
            Check(Complexes.ShowsOwn(far, true, false) && Complexes.ShowsOwn(far, false, true), "Candidate or inspected member shows own marker");
        }
        Check(Complexes.ShowsOwn(GroupShows.Objects, false, false), "Near group objects show on their own");
        Check(Double.IsPositiveInfinity(Complexes.OwnFrameDistance(GroupShows.MarkerAndFrame)) && Complexes.OwnFrameDistance(GroupShows.MarkerOnly) == 500 && Complexes.OwnFrameDistance(GroupShows.Objects) == 500,
            "Candidate own frame follows group frame distance");
    }

    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    const double Near = .3, Far = 20000;
    static Func<WorldPoint, ClipPoint> Camera(WorldPoint eye) => p => {
        double depth = p.Z - eye.Z;
        return new ClipPoint((p.X - eye.X) * View.Height / View.Width, p.Y - eye.Y, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
    };
    static ObjectMarkingBox Box(string name, double x, double y, double z, double ex, double ey, double ez) =>
        new ObjectMarkingBox(name, new WorldPoint(x, y, z), new WorldPoint(ex, ey, ez));
    static ScreenPoint Screen(WorldPoint p, WorldPoint eye) {
        var clip = Camera(eye)(p);
        return new ScreenPoint(View.X + (clip.X / clip.W + 1) * View.Width / 2, View.Y + (1 - clip.Y / clip.W) * View.Height / 2);
    }
    static void Marking() {
        WorldPoint west = new WorldPoint(-10, 0, 1000), east = new WorldPoint(10, 0, 1000), middle = new WorldPoint(0, 0, 1000);
        var anchors = new[] { west, east, middle };
        GroupMarking At(double z, out ObjectMarkingFrame[] own, WorldBasis? orientation = null, Func<double, double, double?> ground = null) {
            var eye = new WorldPoint(0, 0, z);
            own = new[] {
                ObjectMarkingGeometry.Frame(west, eye, new[] { Box("west", -10, 3, 1000, 1, 3, 1) }, Camera(eye), View, null),
                ObjectMarkingGeometry.Frame(east, eye, new[] { Box("east", 10, 1, 1000, 1, 1, 1) }, Camera(eye), View, null),
                null
            };
            return ObjectMarkingGeometry.GroupFrame(eye, anchors, own, orientation, ground, Camera(eye), View);
        }
        var eye800 = new WorldPoint(0, 0, 800);
        var near = At(800, out var frames);
        Check(Math.Abs(near.Distance - 199) < 1e-9 && near.Shows == GroupShows.MarkerAndFrame, "Distance runs to group bounds");
        Check(Math.Abs(near.Center.X) < 1e-9 && Math.Abs(near.Center.Y - 3) < 1e-9 && Math.Abs(near.Center.Z - 1000) < 1e-9, "Group square marker at bounds centre");
        Check(near.Frame.HasValue && near.Outline != null && near.Outline.Count >= 3, "Group within frame distance has object frame");
        ScreenRect a = frames[0].Frame.Value, b = frames[1].Frame.Value, g = near.Frame.Value;
        Check(Math.Abs(g.X - a.X) < 1e-6 && Math.Abs(g.Right - b.Right) < 1e-6 && Math.Abs(g.Y - a.Y) < 1e-6 && Math.Abs(g.Bottom - a.Bottom) < 1e-6, "Group frame surrounds objects");
        foreach (var frame in frames.Where(f => f != null))
            foreach (var point in frame.Outline) Check(ObjectMarkingGeometry.Contains(near.Outline, point.X, point.Y), "Group frame holds object outline points");
        var span = new WorldPoint(200, 0, 1300);
        var spanned = ObjectMarkingGeometry.GroupFrame(eye800, anchors.Concat(new[] { span }).ToArray(), frames.Concat(new ObjectMarkingFrame[] { null }).ToArray(), null, null, Camera(eye800), View,
            new[] { true, true, true, false });
        Check(Math.Abs(spanned.Distance - near.Distance) < 1e-9 && Math.Abs(spanned.Center.X - near.Center.X) < 1e-9 && Math.Abs(spanned.Center.Z - near.Center.Z) < 1e-9
            && spanned.Frame.HasValue && Math.Abs(spanned.Frame.Value.X - g.X) < 1e-6 && Math.Abs(spanned.Frame.Value.Right - g.Right) < 1e-6
            && Math.Abs(spanned.Frame.Value.Y - g.Y) < 1e-6 && Math.Abs(spanned.Frame.Value.Bottom - g.Bottom) < 1e-6, "Detection span excluded from bounds and frame");
        var counted = ObjectMarkingGeometry.GroupFrame(eye800, anchors.Concat(new[] { span }).ToArray(), frames.Concat(new ObjectMarkingFrame[] { null }).ToArray(), null, null, Camera(eye800), View);
        Check(counted.Spread && !counted.Frame.HasValue, "Without listed members every object counts");
        var above = Screen(new WorldPoint(10, 5.5, 999), eye800);
        Check(ObjectMarkingGeometry.Contains(near.Outline, above.X, above.Y) && !ObjectMarkingGeometry.Contains(frames[1].Outline, above.X, above.Y), "Group frame is one enclosing box");
        foreach (var corner in new[] { new ScreenPoint(g.X + 1, g.Y + 1), new ScreenPoint(g.Right - 1, g.Y + 1), new ScreenPoint(g.Right - 1, g.Bottom - 1), new ScreenPoint(g.X + 1, g.Bottom - 1) })
            Check(ObjectMarkingGeometry.Contains(near.Outline, corner.X, corner.Y), "Outline fills enclosing rectangle");
        Check(!ObjectMarkingGeometry.Contains(near.Outline, g.X - 5, (g.Y + g.Bottom) / 2), "Group frame excludes outside points");

        var raised = At(800, out _, null, (x, z) => 1).Frame.Value;
        var level = Screen(new WorldPoint(0, 1, 1001), eye800);
        Check(Math.Abs(raised.Y - g.Y) < 1e-6 && Math.Abs(raised.X - g.X) < 1e-6 && Math.Abs(raised.Right - g.Right) < 1e-6 && raised.Bottom < g.Bottom - 2 && Math.Abs(raised.Bottom - (level.Y + ObjectMarkingGeometry.Margin)) < 1e-3,
            "Group box cut off at ground");
        var under = At(800, out _, null, (x, z) => 50).Frame.Value;
        Check(Math.Abs(under.Y - g.Y) < 1e-6 && Math.Abs(under.Bottom - g.Bottom) < 1e-6, "Group wholly under surface framed whole");

        var diagonal = new[] { new WorldPoint(-10, 0, -10), new WorldPoint(10, 0, 10), new WorldPoint(-10, 6, -10), new WorldPoint(10, 6, 10) };
        double Edge(WorldPoint[] box, int bit) => Math.Sqrt(Math.Pow(box[bit].X - box[0].X, 2) + Math.Pow(box[bit].Y - box[0].Y, 2) + Math.Pow(box[bit].Z - box[0].Z, 2));
        var straight = ObjectMarkingGeometry.Enclose(diagonal, WorldBasis.World);
        var turned = ObjectMarkingGeometry.Enclose(diagonal, new WorldBasis(new WorldPoint(1, 0, 1), new WorldPoint(0, 2, 0), new WorldPoint(-1, 0, 1)));
        Check(Math.Abs(Edge(straight, 1) - 20) < 1e-9 && Math.Abs(Edge(straight, 2) - 6) < 1e-9 && Math.Abs(Edge(straight, 4) - 20) < 1e-9, "World-aligned box around diagonal");
        Check(Math.Abs(Edge(turned, 1) - 20 * Math.Sqrt(2)) < 1e-9 && Math.Abs(Edge(turned, 2) - 6) < 1e-9 && Edge(turned, 4) < 1e-9, "Anchor-aligned box lies along diagonal");
        foreach (var point in diagonal) Check(turned.Any(c => Math.Abs(c.X - point.X) < 1e-9 && Math.Abs(c.Y - point.Y) < 1e-9 && Math.Abs(c.Z - point.Z) < 1e-9), "Turned box holds corners");
        Check(ObjectMarkingGeometry.Enclose(new WorldPoint[0], WorldBasis.World) == null
            && Edge(ObjectMarkingGeometry.Enclose(diagonal, new WorldBasis(new WorldPoint(0, 0, 0), new WorldPoint(0, 1, 0), new WorldPoint(0, 0, 1))), 1) == 20, "Empty and degenerate basis handling");
        var quarter = At(800, out _, new WorldBasis(new WorldPoint(1, 0, 1), new WorldPoint(0, 1, 0), new WorldPoint(-1, 0, 1))).Frame.Value;
        Check(Math.Abs(quarter.Right - g.Right) < 1e-6 && Math.Abs(quarter.X - g.X) < 1e-6 && Math.Abs(quarter.Y - g.Y) < 1e-6 && Math.Abs(quarter.Bottom - g.Bottom) < 1e-6,
            "Group box lies along objects, not turned anchor");

        Check(At(999 - 125, out _).Shows == GroupShows.Objects && !At(999 - 125, out _).Frame.HasValue && At(999 - 125.5, out _).Shows == GroupShows.MarkerAndFrame, "125m threshold");
        var within = At(999 - 500, out _);
        var beyond = At(999 - 500.5, out _);
        Check(within.Shows == GroupShows.MarkerAndFrame && within.Frame.HasValue && beyond.Shows == GroupShows.MarkerOnly && !beyond.Frame.HasValue && beyond.Outline == null && Math.Abs(beyond.Distance - 500.5) < 1e-9,
            "500m threshold");

        var edge = new WorldPoint(0, 0, 499.05);
        var mixed = At(499.05, out frames);
        Check(frames[0].Distance > 500 && !frames[0].Frame.HasValue && frames[0].Outline == null && frames[0].Bounds.HasValue && !frames[1].Frame.HasValue, "Object beyond 500m has bounds and no outline");
        Check(Math.Abs(mixed.Distance - 499.95) < 1e-9 && mixed.Shows == GroupShows.MarkerAndFrame && mixed.Frame.HasValue, "Group frame uses bounds of objects");
        ScreenPoint left = Screen(new WorldPoint(-11, 6, 999), edge), right = Screen(new WorldPoint(11, 0, 999), edge);
        Check(Math.Abs(mixed.Frame.Value.X - (left.X - ObjectMarkingGeometry.Margin)) < 1e-3 && Math.Abs(mixed.Frame.Value.Right - (right.X + ObjectMarkingGeometry.Margin)) < 1e-3 && Math.Abs(mixed.Frame.Value.Y - (left.Y - ObjectMarkingGeometry.Margin)) < 1e-3,
            "Group box surrounds objects with and without own frame");
        var candidate = ObjectMarkingGeometry.Frame(west, edge, new[] { Box("west", -10, 3, 1000, 1, 3, 1) }, Camera(edge), View, null, Complexes.OwnFrameDistance(GroupShows.MarkerAndFrame));
        var withCandidate = ObjectMarkingGeometry.GroupFrame(edge, anchors, new[] { candidate, frames[1], null }, null, null, Camera(edge), View);
        Check(candidate.Frame.HasValue && candidate.Distance > 500 && Math.Abs(withCandidate.Frame.Value.X - mixed.Frame.Value.X) < 1e-6 && Math.Abs(withCandidate.Frame.Value.Right - mixed.Frame.Value.Right) < 1e-6 && Math.Abs(withCandidate.Center.X) < 1e-9,
            "Candidate frame does not alter group box");

        var bare = ObjectMarkingGeometry.GroupFrame(eye800, anchors, new ObjectMarkingFrame[] { null, null, null }, null, null, Camera(eye800), View);
        Check(Math.Abs(bare.Distance - 200) < 1e-9 && bare.Shows == GroupShows.MarkerAndFrame && bare.Frame.HasValue && bare.Frame.Value.Height <= 2 * ObjectMarkingGeometry.Margin + 1e-3 && Math.Abs(bare.Frame.Value.Width - (72 + 2 * ObjectMarkingGeometry.Margin)) < 1e-3,
            "Partless group bounded by object positions");
        var behind = new WorldPoint(0, 0, 1200);
        var unseen = ObjectMarkingGeometry.GroupFrame(behind, anchors, new ObjectMarkingFrame[] { null, null, null }, null, null, Camera(behind), View);
        Check(unseen.Shows == GroupShows.MarkerAndFrame && !unseen.Frame.HasValue, "Group behind camera has no frame");
        Check(Double.IsNaN(ObjectMarkingGeometry.GroupFrame(new WorldPoint(0, 0, 0), new WorldPoint[0], new ObjectMarkingFrame[0], null, null, Camera(new WorldPoint(0, 0, 0)), View).Distance), "Empty group has NaN distance");
    }

    static PickTarget T(double x, double y, bool marked = true, bool area = false) => new PickTarget(x, y, marked, area);
    static string Picked(WorldPickResult result) => String.Join(",", result.Objects) + (result.Groups.Count == 0 ? "" : " g" + String.Join(",", result.Groups));
    static void Picking() {
        PickTarget[] Objects(bool frame4 = false, double boardX = 600) => new[] { T(280, 300), T(290, 300), T(310, 300), T(320, 300), T(400, 300, true, frame4), T(boardX, 300) };
        PickGroup Setup(bool framed = false, params int[] own) => new PickGroup(T(300, 300, true, framed), new[] { 0, 1, 2, 3 }, own);
        PickGroup Spanned(params int[] own) => new PickGroup(T(300, 300), new[] { 0, 1, 2, 3 }, own, new[] { 1, 3 });
        var away = new PickGroup(T(0, 0, false, false), new[] { 0, 1, 2, 3 });
        var second = new PickGroup(T(304, 300), new[] { 4, 5 });
        foreach (var (x, y, objs, grps, expected, label) in new[] {
            (302.0, 298.0, Objects(), new[] { Setup() }, "0,1,2,3 g0", "group square marker"),
            (280.0, 270.0, Objects(), new[] { Setup() }, "", "outside marker and frame"),
            (330.0, 300.0, Objects(), new[] { Setup() }, "", "distant group object has no own marker"),
            (340.0, 330.0, Objects(), new[] { Setup(true) }, "0,1,2,3 g0", "inside group frame"),
            (370.0, 330.0, Objects(true), new[] { Setup(true) }, "4", "overlapping frames pick nearest marker (whistle)"),
            (330.0, 330.0, Objects(true), new[] { Setup(true) }, "0,1,2,3 g0", "overlapping frames pick nearest marker (group)"),
            (400.0, 300.0, Objects(), new[] { Setup() }, "4", "whistle sign picked alone"),
            (300.0, 300.0, Objects(boardX: 306), new[] { Setup() }, "0,1,2,3,5 g0", "overlapping markers group first"),
            (310.0, 300.0, Objects(boardX: 306), new[] { Setup() }, "5,0,1,2,3 g0", "overlapping markers nearest leads"),
            (322.0, 300.0, Objects(), new[] { Setup(false, 3) }, "3", "candidate picked on own marker"),
            (296.0, 300.0, Objects(), new[] { Setup(false, 3) }, "0,1,2,3 g0", "group marker lists all with candidate"),
            (300.0, 300.0, Objects(), new[] { Setup(false, 1) }, "0,1,2,3 g0", "candidate on group spot listed once"),
            (300.0, 300.0, Objects(), new[] { Setup(), second }, "0,1,2,3,4,5 g0,1", "two groups on one spot"),
            (0.0, 0.0, Objects(), new[] { away }, "", "out-of-view group takes no click"),
            (300.0, 300.0, Objects(), new[] { away }, "", "out-of-view group ignores group spot"),
            (282.0, 300.0, Objects(), new[] { away }, "", "out-of-view group ignores member spot"),
            (400.0, 300.0, Objects(), new[] { away }, "4", "whistle in view picked beside unseen group"),
            (604.0, 300.0, Objects(), new[] { away }, "5", "board in view picked beside unseen group"),
            (322.0, 300.0, Objects(), new[] { new PickGroup(T(0, 0, false, false), new[] { 0, 1, 2, 3 }, new[] { 3 }) }, "3", "candidate of unseen group picked"),
            (2.0, 2.0, new[] { T(0, 0), T(50, 50), T(60, 60) }, new[] { new PickGroup(T(0, 0, false, false), new[] { 1, 2 }) }, "0", "marker on unseen group spot picked alone"),
            (300.0, 300.0, Objects(), new[] { Spanned() }, "0,2 g0", "setup marker omits detection spans"),
            (290.0, 300.0, Objects(), new[] { Spanned() }, "0,2 g0", "setup marker near span"),
            (330.0, 300.0, Objects(), new[] { Spanned() }, "", "span of distant setup has no own marker"),
            (300.0, 300.0, Objects(boardX: 306), new[] { Spanned() }, "0,2,5 g0", "spanned group with overlapping board"),
            (322.0, 300.0, Objects(), new[] { Spanned(3) }, "3", "candidate detection span picked on own marker"),
            (402.0, 300.0, Objects(), null, "4", "null groups"),
            (402.0, 300.0, Objects(), new PickGroup[0], "4", "empty groups")
        }) {
            var got = Picked(WorldPick.Resolve(x, y, objs, grps));
            Check(got == expected, label + ": expected '" + expected + "', got '" + got + "'");
        }
        Check(WorldPick.Resolve(0, 0, null, null).Objects.Count == 0, "null inputs resolve empty");
    }
}
