// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

// Place resolution: source priority order, name trust, 500 m moved boundary, and 1500/3000 m path-name reach.
static class ScenePlaceTests {
    static PlaceSource Source(PlaceSourceKind kind, string name, double x, double z) => new PlaceSource(kind, name, new[] { x, z });
    static PlaceSource Area(string name, double x, double z) => Source(PlaceSourceKind.MapDataArea, name, x, z);
    static string Points(ScenePlace place) => place == null ? "no place" : String.Join(" ", place.Points.Select(p => p[0] + "," + p[1]));

    public static void Run() {
        PositionsComeFromTheMostReliableSource();
        NamesKeepTheirTrust();
        AMovedObjectTakesTheNearestPlace();
        AnUnmovedObjectTakesThePlaceItsPathNames();
        Console.WriteLine("PASS: scene places");
    }

    static void PositionsComeFromTheMostReliableSource() {
        var sources = new List<PlaceSource> {
            Source(PlaceSourceKind.RoadsFolder, "Ashby", 70, 70),
            Source(PlaceSourceKind.SceneFolder, "Ashby", 60, 60), Source(PlaceSourceKind.SceneFolder, "Ashby", 62, 62), Source(PlaceSourceKind.SceneFolder, "Ashby", 66, 66),
            Source(PlaceSourceKind.StationMapIcon, "Ashby", 50, 50),
            Source(PlaceSourceKind.LocBoard, "Ashby", 40, 40), Source(PlaceSourceKind.LocBoard, "Ashby", 41, 41),
            Source(PlaceSourceKind.MapDataPassengerStop, "Ashby", 30, 30),
            Area("Ashby", 20, 20),
            Source(PlaceSourceKind.MapLabel, "Ashby", 10, 10),
        };
        foreach (var (kind, points) in new[] {
            (PlaceSourceKind.MapLabel, "10,10"), (PlaceSourceKind.MapDataArea, "20,20"), (PlaceSourceKind.MapDataPassengerStop, "30,30"),
            (PlaceSourceKind.LocBoard, "40,40 41,41"), (PlaceSourceKind.StationMapIcon, "50,50"), (PlaceSourceKind.SceneFolder, "62,62"), (PlaceSourceKind.RoadsFolder, "70,70") }) {
            var place = ScenePlaces.From(sources).All.Single();
            Check(place.PointsFrom == kind && Points(place) == points, kind + " expected " + points + ", got " + place.PointsFrom + " " + Points(place));
            sources.RemoveAll(s => s.Kind == kind);
        }
        var unplaced = ScenePlaces.From(new[] { new PlaceSource(PlaceSourceKind.MapLabel, "Ashby"), Area("Ashby", 20, 20) }).All.Single();
        Check(unplaced.PointsFrom == PlaceSourceKind.MapDataArea && Points(unplaced) == "20,20", "Unplaced label falls back to area");
        var both = ScenePlaces.From(new[] { Area("Ashby", 20, 20), Source(PlaceSourceKind.MapDataPassengerStop, "Ashby", 30, 40), Source(PlaceSourceKind.MapLabel, "Ashby", 10, 10) }).All.Single();
        Check(both.MapDataPoint != null && both.MapDataPoint[0] == 25 && both.MapDataPoint[1] == 30, "MapDataPoint is midpoint of area and stop");
    }

    static void NamesKeepTheirTrust() {
        var places = ScenePlaces.From(new[] {
            Area("Alarka", 0, 0), Source(PlaceSourceKind.MapDataPassengerStop, "Alarka", 10, 0),
            Area("Alarka Jct", 5000, 0), Source(PlaceSourceKind.MapDataPassengerStop, "Ashby Siding", 9000, 0), Area("Ashby", 9100, 0),
            Source(PlaceSourceKind.MapLabel, "Connelly", 20000, 0), Area("Connelly Creek", 20100, 0) });
        var names = String.Join(", ", places.All.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Check(names == "Alarka, Alarka Jct, Ashby, Ashby Siding, Connelly Creek", "Unexpected places: " + names);
        Check(places.Named("Alarka").From == PlaceSourceKind.MapDataArea && places.Named("Connelly").Name == "Connelly Creek" && Points(places.Named("Connelly")) == "20000,0",
            "Place keeps area name and label position");
    }

    static void AMovedObjectTakesTheNearestPlace() {
        var places = ScenePlaces.From(new[] { Area("Ashby", 0, 0), Area("Birch", 800, 0) });
        const string shed = "World/Large Scenery/Ashby/Shed";
        var placed = new[] { 0.0, 0 };
        foreach (var (x, z, expected) in new[] { (500.0, 0.0, "Ashby"), (500.01, 0.0, "Birch"), (0.0, 600.0, "Ashby") })
            Check(places.Of(shed, new[] { x, z }, placed)?.Name == expected, $"({x},{z}) -> {expected}");
        Check(places.Of(shed, new[] { 500.01, 0 })?.Name == "Ashby", "Without placed position, shed takes path place");
        Check(ScenePlaces.Moved == 500 && !ScenePlaces.IsMoved(new[] { 500.0, 0 }, placed) && ScenePlaces.IsMoved(new[] { 500.01, 0 }, placed) && !ScenePlaces.IsMoved(new[] { 900.0, 0 }, null),
            "Moved threshold is strictly > 500 m from known placement");
    }

    static void AnUnmovedObjectTakesThePlaceItsPathNames() {
        var places = ScenePlaces.From(new[] { Area("Ashby", 0, 0), Area("Birch", 4000, 0), Area("Cedar", 2700, 0), Area("Dale", -6000, 0) });
        const string birchShed = "World/Large Scenery/Ashby/Birch Shed", ashbyShed = "World/Large Scenery/Ashby/Shed";
        foreach (var (path, x, expected) in new[] {
            (birchShed, 2600.0, "Birch"), (birchShed, 2500.0, "Birch"), (birchShed, 1700.0, "Ashby"),
            (ashbyShed, -3000.0, "Ashby"), (ashbyShed, -3500.0, "Dale"), ("World/Signs/Speed 25", 2650.0, "Cedar") }) {
            var at = new[] { x, 0 };
            Check(places.Of(path, at, at)?.Name == expected, $"{path} at {x} -> {expected}");
        }
    }
}
