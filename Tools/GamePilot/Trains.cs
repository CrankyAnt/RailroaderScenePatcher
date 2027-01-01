// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Game;
using Game.Messages;
using Game.State;
using Helpers;
using KeyValue.Runtime;
using Model;
using Model.AI;
using Model.Ops;
using Model.Ops.Definition;
using Newtonsoft.Json.Linq;
using RollingStock;
using RollingStock.Controls;
using Track;
using UI.EngineControls;
using UnityEngine;
using World = Game.Scripting.Modules.Railroader.World;

namespace GamePilot;

// Places and drives trains, through the same game calls as the Placer and the AutoEngineer controls.
static class Trains
{
    // Trains placed here, by locomotive id.
    static readonly Dictionary<string, List<Car>> placed = new Dictionary<string, List<Car>>();

    // Track positions as Scene Patcher shows them: segment, end (a|b), distance from that end in metres.
    static TrackSegment Segment(string id) =>
        Graph.Shared.GetSegment(id) ?? throw new InvalidDataException("no track segment " + id);

    static Location At(JObject q)
    {
        var segment = Segment(
            Request.Texts(q, "segment").FirstOrDefault() ?? throw new InvalidDataException("give segment")
        );
        var end = Request.Text(q, "end").ToLowerInvariant();
        if (end != "a" && end != "b")
            throw new InvalidDataException("end must be a or b");
        var distance = (float)Request.Number(q, "distance");
        if (distance < 0f || distance > segment.GetLength() + 0.01f)
            throw new InvalidDataException($"distance must be 0..{segment.GetLength():0.###}");
        return new Location(segment, distance, end == "a" ? TrackSegment.End.A : TrackSegment.End.B);
    }

    static JObject Describe(Location location)
    {
        var p = Graph.Shared.GetPosition(location);
        var end = location.end == TrackSegment.End.A ? "a" : "b";
        return new JObject
        {
            ["segment"] = location.segment.id,
            ["end"] = end,
            ["distance"] = Math.Round(location.distance, 3),
            ["text"] =
                $"Segment {location.segment.id} / end {end} / {location.distance.ToString("0.###", CultureInfo.InvariantCulture)} m",
            ["x"] = Math.Round(p.x, 3),
            ["y"] = Math.Round(p.y, 3),
            ["z"] = Math.Round(p.z, 3),
        };
    }

    static float DistanceToEnd(Location location, TrackSegment.End end) =>
        Vector3.Distance(
            Graph.Shared.GetPosition(location),
            Graph.Shared.GetPosition(new Location(location.segment, 0f, end))
        );

    // The locomotive stands at the given position and the rest of the train lies from there toward the segment end named by "toward".
    internal static JObject Place(JObject q)
    {
        StateManager.AssertIsHost();
        var location = At(q);
        var toward = Request.Text(q, "toward").ToLowerInvariant();
        if (toward != "a" && toward != "b")
            throw new InvalidDataException("toward must be a or b");
        var towardEnd = toward == "a" ? TrackSegment.End.A : TrackSegment.End.B;
        var types = Request.Texts(q, "cars");
        if (types.Count == 0)
            types.Add("rr/ls-440-a23");
        // placeTrain lays the cut behind the Location (against its direction of travel): pick the direction that leaves "toward" behind.
        var ahead = Graph.Shared.LocationByMoving(location, 1f);
        var attempt =
            DistanceToEnd(ahead, towardEnd) > DistanceToEnd(location, towardEnd) ? location : location.Flipped();
        var cars = World.placeTrain(attempt, types);
        if (cars.Count == 0)
            throw new InvalidOperationException("the game placed no cars");
        foreach (var car in cars)
            car.ResetAtRest();
        var loco = cars[0];
        placed[loco.id] = cars;
        var result = Train(cars);
        result["line"] =
            $"placed {cars.Count} cars toward end {toward}, locomotive {loco.id} facing end {(Faces(cars, TrackSegment.End.A) ? "a" : "b")}, front at {(string?)result["front"]?["text"]}, rear at {(string?)result["rear"]?["text"]}";
        return result;
    }

    static bool Faces(List<Car> cars, TrackSegment.End end)
    {
        var first = cars[0];
        var last = cars[cars.Count - 1];
        var front = first.FrontIsA ? first.LocationA : first.LocationB;
        var rear = last == first ? (first.FrontIsA ? first.LocationB : first.LocationA) : last.LocationR;
        return DistanceToEnd(front, end) < DistanceToEnd(rear, end);
    }

    // waypoint: to segment, end, distance at up to maxMph, as an AutoEngineer waypoint. yard: toward an end over metres.
    // road: toward an end at up to maxMph. stop: brakes to a stand and holds. off: AutoEngineer off, the train coasts.
    internal static IEnumerator<JObject?> Drive(JObject q)
    {
        StateManager.AssertIsHost();
        var loco = Locomotive(q);
        var helper = new AutoEngineerOrdersHelper(loco, new AutoEngineerPersistence(loco.KeyValueObject));
        var mode = Request.Text(q, "target").ToLowerInvariant();
        string line;
        switch (mode)
        {
            case "waypoint":
            {
                var target = At(q);
                var mph = (int?)q["maxMph"] ?? 15;
                var waypoint = new OrderWaypoint(Graph.LocationToString(target), null);
                helper.SetWaypointOrder(waypoint, mph);
                line = $"{loco.id} waypoint {(string?)Describe(target)["text"]} at up to {mph} mph";
                break;
            }
            case "yard":
            {
                var forward = Forward(loco, Request.Text(q, "toward"));
                var metres = (float)Request.Number(q, "metres");
                helper.SetOrdersValue(AutoEngineerMode.Yard, forward, null, metres);
                line = $"{loco.id} yard {metres:0.#} m toward end {Request.Text(q, "toward")}";
                break;
            }
            case "road":
            {
                var forward = Forward(loco, Request.Text(q, "toward"));
                var mph = (int?)q["maxMph"] ?? 15;
                helper.SetOrdersValue(AutoEngineerMode.Road, forward, mph);
                line = $"{loco.id} road at up to {mph} mph toward end {Request.Text(q, "toward")}";
                break;
            }
            case "stop":
                // Road at 0 mph: AutoEngineer brakes the train to a stand and holds it, like the speed slider at 0.
                helper.SetOrdersValue(AutoEngineerMode.Road, null, 0);
                line = $"{loco.id} stopping (AutoEngineer road at 0 mph)";
                break;
            case "off":
                helper.SetOrdersValue(AutoEngineerMode.Off);
                line = $"{loco.id} AutoEngineer off";
                break;
            default:
                throw new InvalidDataException("DriveTrain takes waypoint, yard, road, stop or off");
        }
        var train = placed.TryGetValue(loco.id, out var cars) ? cars : new List<Car> { loco };
        if (Request.On(q, "wait"))
        {
            // Arrived: it has moved (a stopping train may stand already) and then stood still for 3 s.
            var moved = mode == "stop";
            var still = -1f;
            while (still < 0f || Time.realtimeSinceStartup - still < 3f)
            {
                var mph = Math.Abs(loco.velocity * 2.23694f);
                if (mph >= 0.5f)
                {
                    moved = true;
                    still = -1f;
                }
                else if (moved && mph < 0.1f && still < 0f)
                    still = Time.realtimeSinceStartup;
                yield return null;
            }
            line = "arrived: " + (string?)Train(train)["summary"];
        }
        var result = Train(train);
        result["line"] = line;
        yield return result;
    }

    // AutoEngineer's forward is the locomotive's front. "toward" names the segment end the train should move to,
    // judged on the segment the locomotive's front stands on.
    static bool Forward(Car loco, string toward)
    {
        toward = toward.ToLowerInvariant();
        if (toward != "a" && toward != "b")
            throw new InvalidDataException("toward must be a or b");
        var end = toward == "a" ? TrackSegment.End.A : TrackSegment.End.B;
        var front = loco.FrontIsA ? loco.LocationA : loco.LocationB;
        var back = loco.FrontIsA ? loco.LocationB : loco.LocationA;
        return DistanceToEnd(front, end) < DistanceToEnd(back, end);
    }

    static Car Locomotive(JObject q)
    {
        var id = (string?)q["locomotive"];
        if (string.IsNullOrEmpty(id))
        {
            if (placed.Count == 0)
                throw new InvalidDataException("no locomotive given and none placed");
            id = placed.Keys.Last();
        }
        var car = TrainController.Shared.Cars.FirstOrDefault(c => c != null && c.id == id)
            ?? throw new InvalidDataException("no car " + id);
        if (!(car is BaseLocomotive))
            throw new InvalidDataException(id + " is not a locomotive");
        return car;
    }

    // The trains placed here, or the train of the named locomotive.
    internal static JObject Show(JObject q)
    {
        var trains = new JArray();
        var ids = string.IsNullOrEmpty((string?)q["locomotive"])
            ? placed.Keys.ToList()
            : new List<string> { Locomotive(q).id };
        foreach (var id in ids)
        {
            var cars = placed.TryGetValue(id, out var list)
                ? list.Where(c => c != null).ToList()
                : new List<Car> { Locomotive(q) };
            if (cars.Count > 0)
                trains.Add(Train(cars));
        }
        return new JObject
        {
            ["trains"] = trains,
            ["line"] =
                trains.Count == 0 ? "no pilot trains" : string.Join("; ", trains.Select(t => (string?)t["summary"])),
        };
    }

    static JObject Train(List<Car> cars)
    {
        var loco = cars[0];
        var front = loco.FrontIsA ? loco.LocationA : loco.LocationB;
        var last = cars[cars.Count - 1];
        var rear = last == loco ? (loco.FrontIsA ? loco.LocationB : loco.LocationA) : last.LocationR;
        var mph = loco.velocity * 2.23694f;
        var result = new JObject
        {
            ["locomotive"] = loco.id,
            ["cars"] = new JArray(
                cars.Select(c => new JObject
                {
                    ["id"] = c.id,
                    ["type"] = c.DefinitionInfo.Identifier,
                    ["derailed"] = c.IsDerailed,
                })
            ),
            ["front"] = Describe(front),
            ["rear"] = Describe(rear),
            ["speedMph"] = Math.Round(mph, 2),
        };
        if (loco is BaseLocomotive)
        {
            var persistence = new AutoEngineerPersistence(loco.KeyValueObject);
            var orders = persistence.Orders;
            result["autoEngineer"] = new JObject
            {
                ["mode"] = orders.Mode.ToString(),
                ["forward"] = orders.Forward,
                ["maxSpeedMph"] = orders.MaxSpeedMph,
                ["waypoint"] = orders.Waypoint?.LocationString,
                ["plannerStatus"] = persistence.PlannerStatus,
            };
        }
        result["summary"] =
            $"{loco.id} front {(string?)result["front"]?["text"]} rear {(string?)result["rear"]?["text"]} {mph:0.0} mph AE {(string?)result["autoEngineer"]?["mode"]} {(string?)result["autoEngineer"]?["plannerStatus"]}";
        return result;
    }

    // Removes the trains placed here, or one of them. Never touches other cars.
    internal static JObject Remove(JObject q)
    {
        StateManager.AssertIsHost();
        var ids = string.IsNullOrEmpty((string?)q["locomotive"])
            ? placed.Keys.ToList()
            : new List<string> { (string?)q["locomotive"] ?? "" };
        var removed = 0;
        foreach (var id in ids)
        {
            if (!placed.TryGetValue(id, out var cars))
                throw new InvalidDataException(id + " was not placed");
            var present = cars.Where(c => c != null && TrainController.Shared.Cars.Contains(c)).ToList();
            if (present.Count > 0)
                World.removeCars(present);
            removed += present.Count;
            placed.Remove(id);
        }
        return new JObject { ["removed"] = removed, ["line"] = $"removed {removed} cars" };
    }
}

// What cars carry and what structures supply.
static class Loads
{
    static readonly char[] Assign = { '=' };

    // Sets what clicking the structure's handle sets.
    internal static JObject Supply(JObject q)
    {
        StateManager.AssertIsHost();
        var name = Request.Text(q, "target");
        if (!MapObjectManager.Shared.TryGetInstance(name, out var instance) || instance == null)
            throw new InvalidDataException("no map object " + name);
        var loader = instance.GetComponentInChildren<CarLoadTargetLoader>(true)
            ?? throw new InvalidDataException(name + " has no car loader");
        var on = !Request.On(q, "off");
        // The handle's own key; a structure without a handle starts on the loader's key.
        var handle = instance.GetComponentInChildren<KeyValuePickableToggle>(true);
        var key = handle != null ? handle.key : loader.canLoadBoolKey;
        loader.keyValueObject[key] = Value.Bool(on);
        return new JObject { ["line"] = $"{name} supply {(on ? "on" : "off")} (key {key})" };
    }

    // Empties the fuel and water of every locomotive and tender and makes them the player's, so that a supply fills them.
    internal static JObject Empty(JObject q)
    {
        StateManager.AssertIsHost();
        var emptied = 0;
        foreach (var car in TrainController.Shared.Cars.Where(c => c != null && c.Definition.LoadSlots.Count > 0))
            for (var i = 0; i < car.Definition.LoadSlots.Count; i++)
            {
                // Loaders fill the player's own cars only; a placed test train is not owned.
                car.KeyValueObject["owned"] = Value.Bool(true);
                if (car.CarType.IsMaintenanceOfWay)
                    new KeyValueProperties(car.KeyValueObject, "mow")["enabled"] = Value.Bool(true);
                var id = car.Definition.LoadSlots[i].RequiredLoadIdentifier;
                if (string.IsNullOrEmpty(id))
                    continue;
                car.SetLoadInfo(i, new CarLoadInfo(id, 0f));
                emptied++;
            }
        return new JObject { ["line"] = $"emptied {emptied} load slots" };
    }

    // Cars as "<id>" or "<id>=<load>": marks each car as owned, turns work cars on and fills the slot for the load.
    internal static JObject Fill(JObject q)
    {
        StateManager.AssertIsHost();
        var lines = new List<string>();
        foreach (var item in Request.Texts(q, "cars"))
        {
            var parts = item.Split(Assign, 2);
            var id = parts[0];
            var car = TrainController.Shared.Cars.FirstOrDefault(c => c.id == id)
                ?? throw new InvalidDataException("no car " + id);
            car.KeyValueObject["owned"] = Value.Bool(true);
            if (car.CarType.IsMaintenanceOfWay)
                new KeyValueProperties(car.KeyValueObject, "mow")["enabled"] = Value.Bool(true);
            var loadId = parts.Length > 1 ? parts[1] : null;
            if (loadId is { Length: > 0 })
            {
                var load = CarLoadLibrary.GetLoad(loadId) ?? throw new InvalidDataException("no load " + loadId);
                if (!car.Definition.TryGetLoadSlotIndex(load, out var slot))
                    throw new InvalidDataException(id + " cannot carry " + loadId);
                var capacity = car.Definition.LoadSlots[slot].CalculateMaximumCapacity(load, car.Definition);
                car.SetLoadInfo(slot, new CarLoadInfo(loadId, capacity));
                lines.Add($"{id} {loadId} {capacity}");
            }
            else
                lines.Add(id);
        }
        return new JObject { ["line"] = "filled " + string.Join(", ", lines) };
    }
}
