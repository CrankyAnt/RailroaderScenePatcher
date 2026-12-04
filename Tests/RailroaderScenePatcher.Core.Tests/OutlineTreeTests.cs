// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using OutlineNode = RailroaderScenePatcher.Core.Scene.InventoryPresentationState.OutlineNode;

static class OutlineTreeTests {
    static IEnumerable<OutlineNode> All(IEnumerable<OutlineNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
    static string Shape(IEnumerable<OutlineNode> nodes) => String.Join(" ", nodes.Select(n => n.Label + (n.Children.Count == 0 ? "" : "{" + Shape(n.Children) + "}")));
    static bool IsPlaceFolder(OutlineNode node) => node.Row == null && node.Key.Substring(node.Key.LastIndexOf('/') + 1).StartsWith(OutlineTree.PlaceKey, StringComparison.Ordinal);

    static void WithMap(BaseMapFixture map, Action<IReadOnlyList<SceneObservation>, IReadOnlyList<string>> body) {
        var entries = map.Observations(out var source);
        OutlinerGrouping.InvalidatePlaces(); OutlinerGrouping.Scene = map.Scene(source); OutlinerGrouping.LogPending = true;
        try { body(entries, map.Places.All.Select(p => p.Name).ToArray()); }
        finally { OutlinerGrouping.Scene = null; OutlinerGrouping.ByPlace = false; OutlinerGrouping.LogPending = true; OutlinerGrouping.InvalidatePlaces(); }
    }

    public static void Run() {
        Order();
        var map = new BaseMapFixture();
        WithMap(map, (entries, places) => {
            var inventory = new SceneInventory(new FakeInspectionScene(entries, "base map")); inventory.Refresh();
            OutlinerGrouping.ByPlace = false; var byCategory = OutlinerGrouping.Build(entries, entries, "", false, null);
            OutlinerGrouping.LogPending = true;
            OutlinerGrouping.ByPlace = true; var byPlace = OutlinerGrouping.Build(entries, entries, "", false, null);
            if (Environment.GetEnvironmentVariable("RSP_FIXTURE_READOUT") == "1") {
                foreach (var top in byCategory.Tops) Console.WriteLine("CATEGORY (" + top.Count + ") " + top.Label + ": " + String.Join(", ", top.Children.Select(c => "(" + c.Count + ") " + c.Label)));
                foreach (var top in byPlace.Tops) Console.WriteLine("PLACEVIEW (" + top.Count + ") " + top.Label + ": " + String.Join(", ", top.Children.Select(c => "(" + c.Count + ") " + c.Label)));
            }
            var signGroups = new Dictionary<string, string[]> {
                ["World/Large Scenery/Bryson/Bryson Signs"] = new[] { "Speed Sign (2)", "Yard Limit", "Yard Limit (1)" },
                ["World/Large Scenery/Ela/Signs"] = new[] { "Station Sign", "Station Sign (1)" },
                ["World/Large Scenery/Sylva/Sylva Signs"] = new[] { "Yard Limit Trackside" },
            };
            var nativeSpans = entries.Count(e => e.Family == SceneFamilies.TrackSpan && e.HolderPath == null);
            foreach (var (name, viewTree, place) in new[] { ("By category", byCategory, false), ("By place", byPlace, true) }) {
                OutlinerGrouping.ByPlace = place; var tops = viewTree.Tops;
                foreach (var signs in signGroups) {
                    var group = All(tops).SingleOrDefault(n => n.Row?.Identity.Path == signs.Key);
                    var found = group == null ? null : All(OutlinerGrouping.Build(OutlinerGrouping.Rows(inventory, group.Label, OutlinerFilter.All, null, null), inventory.Entries, group.Label, true, null).Tops).SingleOrDefault(n => n.Row?.Identity.Path == signs.Key);
                    Check(group != null && !group.Context && group.Children.Select(n => n.Label).SequenceEqual(signs.Value) && group.Children.All(n => n.Row.Family == SceneFamilies.TrackMarker)
                        && found != null && !found.Context && found.Children.Select(n => n.Label).SequenceEqual(signs.Value)
                        && found.Children.All(s => InventoryPresentationState.GroupOf(inventory, s.Row) == found.Row)
                        && SupportedEdits.PlacementModes(found.Row).Contains(CommandBand.NumericMode) && SupportedEdits.PlacementModes(found.Row).Contains(CommandBand.GizmoMode), name + " " + signs.Key);
                }
                var rows = All(tops).Where(n => n.Row != null).Select(n => n.Row).ToArray();
                Check(nativeSpans == 0 && OutlinerGrouping.HiddenCount(entries) == 0 && viewTree.Hidden.Count == 0
                    && viewTree.Violations.Count == 0 && viewTree.Listed == entries.Count && tops.Sum(t => t.Count) == viewTree.Listed
                    && viewTree.Unplaced == 0 && viewTree.CatchAll.Count == 0 && rows.Length == rows.Distinct().Count()
                    && !All(tops).Any(n => n.Label == OutlineTree.NoPlace || n.Label == SceneObjectCategories.Unclassified)
                    && All(tops).Where(IsPlaceFolder).SelectMany(f => f.Children).All(c => c.Row == null || (c.Row.GroupPath == null && c.Row.HolderPath == null)),
                    name + ": " + String.Join(" | ", viewTree.Violations.Take(10)));
                foreach (var node in All(tops).Where(n => n.Row != null))
                    foreach (var child in node.Children.Where(c => c.Row?.GroupPath != null))
                        Check(child.Row.GroupPath == node.Row.Identity.Path, child.Row.Identity.Path + " beneath group");
            }

            var tree = byCategory.Tops;
            Check(tree.Select(t => t.Label).SequenceEqual(new[] { "Bridge", "Grade crossing", "Industry building", "Lights", "Mileposts", "Platform", "Railroad service building", "Road scenery", "Sign", "Spawn point", "Starter placement", "Station building", "Station map icon", "Storage display", "Water" }), "Categories");
            var mileposts = tree.Single(t => t.Label == "Mileposts"); var postRows = All(new[] { mileposts }).Where(n => n.Row != null).Select(n => n.Row).ToArray();
            Check(mileposts.Count == 54 && postRows.Length == 54 && postRows.All(r => r.Family == SceneFamilies.Milepost) && entries.Count(e => e.Family == SceneFamilies.Milepost) == 54
                && !All(tree.Where(t => t.Label == "Sign")).Any(n => n.Row?.Family == SceneFamilies.Milepost) && mileposts.Children.All(IsPlaceFolder), "54 mileposts");

            var lights = tree.Single(t => t.Label == "Lights"); var shades = lights.Children.Single(c => c.Label == "Tall Post Shade");
            Check(Shape(lights.Children.Single(c => c.Label == "Spotlight Outdoor").Children) == "Whittier{Spotlight Outdoor Spotlight Outdoor (1) Whittier Stenzel{Spotlight Outdoor Spotlight Outdoor (1)}}"
                && shades.Children.All(IsPlaceFolder) && shades.Children.Select(c => c.Label).SequenceEqual(new[] { "Alarka", "Alarka Jct", "Almond", "Andrews", "Bryson", "Whittier" })
                && tree.Single(t => t.Label == "Industry building").Children.All(IsPlaceFolder) && tree.Single(t => t.Label == "Railroad service building").Children.All(IsPlaceFolder), "Lights & buildings");

            var crossings = tree.Single(t => t.Label == "Grade crossing");
            var controllers = All(new[] { crossings.Children[0] }).Where(n => n.Row?.Family == SceneFamilies.CrossingController).ToArray();
            var nodes = All(new[] { crossings.Children[1] }).Where(n => n.Row == null && byCategory.GroupNodes.ContainsKey(n.Key)).ToArray();
            var crossbuckParents = entries.Where(e => e.Family == SceneFamilies.SceneObject && e.GroupPath == null && e.Category == SceneObjectCategories.GradeCrossing)
                .Select(e => e.Identity.Path.Substring(0, e.Identity.Path.LastIndexOf('/'))).Distinct().Count();
            Check(crossings.Children.Select(c => c.Label).SequenceEqual(new[] { SceneClassification.ProtectedCrossings, SceneClassification.UnprotectedCrossings })
                && controllers.Length == 4 && controllers.All(c => c.Children.Count(m => m.Row.Family == SceneFamilies.CrossingMast) == 2 && c.Children.Count(m => m.Row.Family == SceneFamilies.CrossingBell) == 1
                    && c.Children.Any(m => m.Row.Family == SceneFamilies.CrossingPad) && c.Children.Any(m => m.Row.Family == SceneFamilies.TrackSpan))
                && nodes.Length == crossbuckParents && nodes.All(n => n.Children.Count(m => m.Row.Category == SceneObjectCategories.GradeCrossing) >= 2 && n.Children.Any(m => m.Row.Family == SceneFamilies.CrossingPad) && byCategory.GroupNodes[n.Key].Point != null)
                && !All(tree).Any(n => n.Row != null && n.Row.Family == SceneFamilies.CrossingPad && !All(new[] { crossings }).Contains(n))
                && All(tree.Where(t => t.Label == "Sign")).Count(n => n.Label.StartsWith("Whistle Sign", StringComparison.Ordinal)) == 60
                && All(tree).Any(n => n.Row?.Identity.Path == "World/Large Scenery/Whittier/Whittier Signs"), "Crossings & signs");

            var placeTops = byPlace.Tops;
            var narrowed = OutlinerGrouping.Build(entries.Where(e => e.Category == "Lights").ToArray(), entries, "", true, null);
            Check(placeTops.Select(t => t.Label).SequenceEqual(places.OrderBy(p => p, OutlineTree.NaturalComparer.Instance))
                && placeTops.Single(t => t.Label == "Log Camp").Count == 0 && placeTops.Count(t => t.Count == 0) == 1
                && placeTops.Single(t => t.Label == "Connelly Creek").Count >= 5 && !All(placeTops).Any(n => n.Row == null && n.Label == "Connelly")
                && placeTops.Single(t => t.Label == "Whittier").Children.Select(c => c.Label).SequenceEqual(new[] { "Bridge", "Grade crossing", "Industry building", "Lights", "Mileposts", "Sign", "Spawn point", "Station building", "Station map icon", "Storage display" })
                && narrowed.Tops.All(t => t.Count > 0) && narrowed.Tops.Select(t => t.Label).SequenceEqual(new[] { "Alarka", "Alarka Jct", "Almond", "Andrews", "Bryson", "Whittier" })
                && OutlineTree.Violations(narrowed.Tops, true, places).Count == 0, "Place view & narrowed search");
        });

        TrackMarkerCategoryKeepsItsName();
        Console.WriteLine("PASS: outline tree");
    }

    static void TrackMarkerCategoryKeepsItsName() {
        var spare = new BaseMapObject { Listed = true, Path = "Setups/Starter Equipment Setup/starter-spare", Family = SceneFamilies.TrackMarker, Structure = TrackMarkerScene.Structure, Components = new[] { "Track.TrackMarker" }, At = new[] { 12489.0, 4907 }, Today = "", Expected = "" };
        spare.Node = new Node(spare.Name) { Parent = new Node("Equipment").With(SceneObjectRules.SetupDescriptor) }.With(spare.Components);
        var map = new BaseMapFixture(new[] { spare });
        WithMap(map, (entries, _) => {
            OutlinerGrouping.ByPlace = false;
            var tree = OutlinerGrouping.Build(entries, entries, "", false, null);
            var category = tree.Tops.SingleOrDefault(t => t.Label == "Track marker");
            Check(map.ClassOf(spare).ToString() == "Track marker / Setup markers" && category != null && category.Count == 1
                && All(new[] { category }).Any(n => n.Row?.Identity.Path == spare.Path && n.Row.Family == "Generic track marker")
                && !tree.Tops.Any(t => t.Label == "Generic track marker"), "Track marker category keeps its name");
        });
    }

    static void Order() {
        Check(OutlineTree.NaturalComparer.Instance.Compare("T-2", "T-10") < 0 && OutlineTree.NaturalComparer.Instance.Compare("lights", "Station building") < 0
            && OutlineTree.NaturalComparer.Instance.Compare("Tall Post Shade", "Tall Post Shade (1)") < 0, "Natural order");
        OutlineEntry Entry(string label, string category, string kind, string place) => new OutlineEntry { Node = new OutlineNode { Key = label, Label = label, Count = 1 }, Category = category, Kind = kind, Place = place };
        var entries = new[] { Entry("b", "Lights", "Lamp", "Y"), Entry("a", "Lights", "Lamp", "X"), Entry("c", "Lights", "Lantern", "X"), Entry("d", "Mill", "One", "X"), Entry("e", "Mill", "Two", "X") };
        var kinds = OutlineTree.KindCategories(entries);
        Check(kinds.SetEquals(new[] { "Lights" })
            && Shape(OutlineTree.ByCategory(entries, kinds)) == "Lights{Lamp{X{a} Y{b}} Lantern{X{c}}} Mill{X{d e}}"
            && Shape(OutlineTree.ByPlace(entries, kinds, new[] { "Z" })) == "X{Lights{Lamp{a} Lantern{c}} Mill{d e}} Y{Lights{Lamp{b}}} Z"
            && OutlineTree.Violations(new List<OutlineNode> { new OutlineNode { Key = OutlineTree.CategoryKey + "B", Label = "B" }, new OutlineNode { Key = OutlineTree.CategoryKey + "A", Label = "A" } }, false, null).Any(v => v.StartsWith("order:", StringComparison.Ordinal)),
            "Order and violation checks");
    }
}
