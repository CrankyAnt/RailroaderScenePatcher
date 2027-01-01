// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using Game.Diagnostics;
using Game.Mow;
using Game.Progression;
using Game.State;
using Helpers;
using KeyValue.Runtime;
using Model;
using Model.Ops;
using Model.Ops.Definition;
using Newtonsoft.Json.Linq;
using RollingStock;
using RollingStock.Controls;
using Track;
using UI.Diagnostics;
using UnityEngine;

namespace GamePilot;

// Reads the world; changes nothing.
static class Reports
{
    // Without a milestone it lists all of them.
    internal static JObject Report(JObject q)
    {
        var segments = new JArray();
        foreach (
            var id in Request
                .Texts(q, "segment")
                .Concat(Milestones.Segments(new JObject { ["group"] = q["group"] }).Select(s => s.id))
                .Distinct()
        )
        {
            var s = Graph.Shared.GetSegment(id);
            segments.Add(
                s == null
                    ? new JObject { ["id"] = id, ["exists"] = false }
                    : new JObject
                    {
                        ["id"] = id,
                        ["exists"] = true,
                        ["group"] = s.groupId,
                        ["trackThere"] = s.GroupEnabled,
                        ["available"] = s.Available,
                        ["unfinished"] = new JArray(Milestones.Phases(s.ConstructionState)),
                    }
            );
        }
        var wanted = Request.Texts(q, "milestone");
        var milestones = new JArray();
        if (Progression.Shared != null && Progression.Shared.Milestones != null)
            foreach (
                var m in Progression.Shared.Milestones.Where(m => wanted.Count == 0 || wanted.Contains(m.Identifier))
            )
                milestones.Add(
                    new JObject
                    {
                        ["id"] = m.Identifier,
                        ["title"] = m.Title,
                        ["state"] = m.State.ToString(),
                    }
                );
        var names = Request.Texts(q, "object");
        var objects = new JArray();
        if (names.Count > 0)
        {
            var all = Resources
                .FindObjectsOfTypeAll<Transform>()
                .Where(t => t.gameObject.scene.IsValid() && t.gameObject.scene.isLoaded)
                .ToList();
            foreach (var name in names)
                objects.Add(Named(name, all));
        }
        var warnings = new JArray();
        if (MessageCollector.Shared != null)
            foreach (
                var m in MessageCollector.Shared.Messages.Where(m =>
                    !m.IsRemoved && m.Severity >= MessageSeverity.Warning
                )
            )
                warnings.Add(
                    new JObject
                    {
                        ["source"] = m.Source,
                        ["from"] = m.Originator,
                        ["text"] = m.Description,
                    }
                );
        return new JObject
        {
            ["segments"] = segments,
            ["milestones"] = milestones,
            ["objects"] = objects,
            ["warnings"] = warnings,
            ["logShown"] = Railroad.LogWindow().shown,
            ["features"] = Request.Texts(q, "with").Contains("features", StringComparer.OrdinalIgnoreCase)
                ? Features()
                : new JArray(),
            ["cars"] = Request.Texts(q, "with").Contains("cars", StringComparer.OrdinalIgnoreCase)
                ? Cars()
                : new JArray(),
            ["detail"] = Request.Texts(q, "with").Contains("detail", StringComparer.OrdinalIgnoreCase)
                ? Detail()
                : null,
            ["line"] =
                $"{segments.Count} segments, {milestones.Count} milestones, {objects.Count} objects, {warnings.Count} warnings",
        };
    }

    // A map object key first, else a scene path: the whole path or its last parts.
    static JObject Named(string name, List<Transform> all)
    {
        if (MapObjectManager.Shared != null && MapObjectManager.Shared.Contains(name))
        {
            MapObjectManager.Shared.TryGetInstance(name, out var instance);
            var entry = new JObject
            {
                ["name"] = name,
                ["kind"] = "mapObject",
                ["exists"] = instance != null,
            };
            if (instance != null)
                entry["matches"] = new JArray(Look(instance.transform));
            return entry;
        }
        // "path/*" looks at each child of the matches instead.
        var children = name.EndsWith("/*", StringComparison.Ordinal);
        if (children)
            name = name.Substring(0, name.Length - 2);
        var last = name.Substring(name.LastIndexOf('/') + 1);
        var found = all.Where(t => t.name == last)
            .Where(t =>
            {
                var path = PathOf(t);
                return path == name || path.EndsWith("/" + name, StringComparison.Ordinal);
            })
            .ToList();
        if (children)
            found = found.SelectMany(t => t.Cast<Transform>()).ToList();
        return new JObject
        {
            ["name"] = name,
            ["kind"] = "scenePath",
            ["exists"] = found.Count > 0,
            ["count"] = found.Count,
            ["matches"] = new JArray(found.Take(children ? 100 : 10).Select(Look)),
        };
    }

    static JObject Point(Vector3 world)
    {
        var p = WorldTransformer.WorldToGame(world);
        return new JObject
        {
            ["x"] = Math.Round(p.x, 2),
            ["y"] = Math.Round(p.y, 2),
            ["z"] = Math.Round(p.z, 2),
        };
    }

    // Every car with load slots: what it carries and where each load target is, to line it up with a loader.
    static JArray Cars() =>
        new JArray(
            TrainController
                .Shared.Cars.Where(c => c != null && c.Definition.LoadSlots.Count > 0)
                .Select(car =>
                {
                    var slots = new JArray(
                        car.Definition.LoadSlots.Select(
                            (slot, i) =>
                                new JObject
                                {
                                    ["load"] = slot.RequiredLoadIdentifier,
                                    ["quantity"] = Math.Round(car.GetLoadInfo(i)?.Quantity ?? 0f, 1),
                                    ["max"] = slot.MaximumCapacity,
                                }
                        )
                    );
                    var matrix = car.GetTransformMatrix(TrainController.Shared.Graph.Current);
                    var targets = new JArray(
                        car.GetComponentsInChildren<CarLoadTarget>()
                            .Where(t => t.slotIndex < car.Definition.LoadSlots.Count)
                            .Select(t =>
                            {
                                var p = matrix.MultiplyPoint3x4(
                                    car.transform.InverseTransformPoint(t.transform.position)
                                );
                                return new JObject
                                {
                                    ["load"] = car.Definition.LoadSlots[t.slotIndex].RequiredLoadIdentifier,
                                    ["x"] = Math.Round(p.x, 2),
                                    ["z"] = Math.Round(p.z, 2),
                                    ["radius"] = t.radius,
                                };
                            })
                    );
                    return new JObject
                    {
                        ["id"] = car.id,
                        ["type"] = car.DefinitionInfo.Identifier,
                        ["slots"] = slots,
                        ["targets"] = targets,
                    };
                })
        );

    // Every map feature with the map objects it names, whether the manager lists it, and its state.
    static JArray Features()
    {
        var listed = MapFeatureManager.Shared.AvailableFeatures.ToList();
        return new JArray(
            Resources
                .FindObjectsOfTypeAll<MapFeature>()
                .OrderBy(f => f.identifier)
                .Select(f => new JObject
                {
                    ["id"] = f.identifier,
                    ["listed"] = listed.Contains(f),
                    ["unlocked"] = f.Unlocked,
                    ["inScene"] = f.gameObject.scene.IsValid(),
                    ["mapObjects"] = new JArray(f.mapObjectsEnableOnUnlock ?? Array.Empty<string>()),
                })
        );
    }

    // Every milestone with what it switches, and every track segment in a group.
    static JObject Detail()
    {
        JArray Names(IEnumerable<string>? items) => new JArray((items ?? Enumerable.Empty<string>()).ToArray());
        JObject Feature(IEnumerable<MapFeature>? list)
        {
            var f = (list ?? Enumerable.Empty<MapFeature>()).Where(x => x != null).ToList();
            return new JObject
            {
                ["features"] = Names(f.Select(x => x.identifier)),
                ["groupsEnabled"] = Names(f.SelectMany(x => x.trackGroupsEnableOnUnlock ?? Array.Empty<string>())),
                ["groupsAvailable"] = Names(f.SelectMany(x => x.trackGroupsAvailableOnUnlock ?? Array.Empty<string>())),
                ["mapObjects"] = Names(f.SelectMany(x => x.mapObjectsEnableOnUnlock ?? Array.Empty<string>())),
                ["gameObjects"] = Names(
                    f.SelectMany(x => x.gameObjectsEnableOnUnlock ?? Array.Empty<GameObject>())
                        .Where(o => o != null)
                        .Select(o => o.name)
                ),
            };
        }
        var milestones = new JArray(
            (Progression.Shared != null ? Progression.Shared.Milestones : Enumerable.Empty<Milestone>()).Select(
                m => new JObject
                {
                    ["id"] = m.Identifier,
                    ["type"] = m.GetType().Name,
                    ["title"] = m.Title,
                    ["prerequisites"] = Names(m.Prerequisites.Select(p => p.Identifier)),
                    ["construct"] = Names(
                        m is TrackConstructionMilestone construction ? construction.constructTrackGroups : null
                    ),
                    ["activate"] = Names(m is TrackActivationMilestone activation ? activation.trackGroups : null),
                    ["onStart"] = Feature(m.enableFeaturesOnStart),
                    ["onComplete"] = Feature(m.enableFeaturesOnComplete),
                }
            )
        );
        var segments = new JArray(
            Graph
                .Shared.AllSegments.Where(s => !string.IsNullOrEmpty(s.groupId))
                .Select(s => new JObject
                {
                    ["id"] = s.id,
                    ["group"] = s.groupId,
                    ["phases"] = new JArray(
                        Milestones.Phases(Game.Mow.TrackConditionController.GetUnconstructedState(s))
                    ),
                    ["length"] = s.GetLength(),
                })
        );
        return new JObject { ["milestones"] = milestones, ["segments"] = segments };
    }

    // What the named segments still need per build phase, the cars that can carry it, the work cars and each work car's status.
    internal static JObject Materials(JObject q)
    {
        var controller = TrackConditionController.Shared;
        var profile = Milestones.Profile();
        var difficulty = (ConstructionDifficulty)(
            typeof(TrackConditionController)
                .GetProperty("ConstructionDifficulty", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(controller)
            ?? throw new MissingMemberException("TrackConditionController.ConstructionDifficulty")
        );
        var segments = new JArray();
        var loads = new Dictionary<string, Load>();
        foreach (var segment in Milestones.Segments(q))
        {
            var phases = new JArray();
            foreach (var r in profile.constructionRequirements)
            {
                if ((segment.ConstructionState & r.constructionState) == 0)
                    continue;
                var needs = new JArray();
                foreach (var need in r.GetLoadRequirements(difficulty, 3))
                {
                    loads[need.load.id] = need.load;
                    needs.Add(
                        new JObject
                        {
                            ["load"] = need.load.id,
                            ["amount"] = need.amount * controller.requirementsScale * segment.GetLength() / 1000f,
                        }
                    );
                }
                phases.Add(
                    new JObject
                    {
                        ["phase"] = r.constructionState.ToString(),
                        ["metersPerSecond"] = r.metersPerSecond,
                        ["needs"] = needs,
                    }
                );
            }
            segments.Add(
                new JObject
                {
                    ["id"] = segment.id,
                    ["length"] = segment.GetLength(),
                    ["a"] = segment.a.id,
                    ["b"] = segment.b.id,
                    ["phases"] = phases,
                    ["ends"] = new JArray(
                        new[] { segment.a, segment.b }.Select(n => new JArray(n.Position.x, n.Position.y, n.Position.z))
                    ),
                    ["connected"] = new JArray(
                        new[] { segment.a, segment.b }.SelectMany(n =>
                            Graph
                                .Shared.SegmentsConnectedTo(n)
                                .Where(x => x != segment)
                                .Select(x => new JObject
                                {
                                    ["node"] = n.id,
                                    ["id"] = x.id,
                                    ["end"] = x.a == n ? "a" : "b",
                                    ["length"] = x.GetLength(),
                                    ["group"] = x.groupId,
                                    ["there"] = x.GroupEnabled,
                                })
                        )
                    ),
                }
            );
        }
        var cars = TrainController.Shared.ContentLibrary.AllCarDefinitionInfos;
        var carriers = new JObject();
        foreach (var load in loads.Values)
        {
            var list = new JArray();
            foreach (
                var c in cars.Where(c =>
                    c.Definition.CarType.IsFreight && load.carTypeFilter.Matches(c.Definition.CarType)
                )
            )
                if (c.Definition.TryGetLoadSlotIndex(load, out var slot))
                {
                    var capacity = c.Definition.LoadSlots[slot].CalculateMaximumCapacity(load, c.Definition);
                    if (capacity > 0)
                        list.Add(new JObject { ["car"] = c.Identifier, ["capacity"] = capacity });
                }
            carriers[load.id] = list;
        }
        var work = new JArray(cars.Where(c => c.Definition.CarType.IsMaintenanceOfWay).Select(c => c.Identifier));
        var status = new JArray(
            TrainController
                .Shared.Cars.Where(c => c.CarType.IsMaintenanceOfWay)
                .Select(c => new JObject
                {
                    ["id"] = c.id,
                    ["status"] = new KeyValueProperties(c.KeyValueObject, "mow")["status"].StringValue,
                    ["stopped"] = c.IsStopped(1f),
                })
        );
        return new JObject
        {
            ["segments"] = segments,
            ["carriers"] = carriers,
            ["workCars"] = work,
            ["crews"] = status,
            ["waiting"] = StateManager.Shared.IsWaiting,
        };
    }

    static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

    static JObject Look(Transform t)
    {
        var renderers = t.GetComponentsInChildren<Renderer>(true);
        var drawn = renderers.Count(r => r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff);
        var p = WorldTransformer.WorldToGame(t.position);
        var loader = t.GetComponentInChildren<CarLoadTargetLoader>(true);
        var supply = loader == null ? null : Point(loader.transform.position);
        if (loader != null && supply != null)
        {
            supply["load"] = loader.loadId;
            supply["on"] = loader.keyValueObject != null && loader.keyValueObject[loader.canLoadBoolKey].BoolValue;
            supply["loading"] =
                loader.keyValueObject != null
                && !string.IsNullOrEmpty(loader.isLoadingBoolKey)
                && loader.keyValueObject[loader.isLoadingBoolKey].BoolValue;
        }
        return new JObject
        {
            ["loader"] = supply,
            ["togglesOn"] = t.GetComponentsInChildren<KeyValuePickableToggle>(true)
                .Count(c => c.enabled && c.gameObject.activeInHierarchy),
            ["path"] = PathOf(t),
            ["scene"] = t.gameObject.scene.name,
            ["active"] = t.gameObject.activeInHierarchy,
            ["drawn"] = drawn > 0,
            ["renderersDrawn"] = drawn,
            ["renderers"] = renderers.Length,
            ["renderersForcedOff"] = renderers.Count(r => r.forceRenderingOff),
            ["canvasesOn"] = t.GetComponentsInChildren<Canvas>(true)
                .Count(c => c.enabled && c.gameObject.activeInHierarchy),
            ["collidersEnabled"] = t.GetComponentsInChildren<Collider>(true)
                .Count(c => c.enabled && c.gameObject.activeInHierarchy),
            ["lightsOn"] = t.GetComponentsInChildren<Light>(true)
                .Count(l =>
                    l.enabled && l.gameObject.activeInHierarchy && l.intensity > 0f && l.color.maxColorComponent > 0f
                ),
            ["x"] = Math.Round(p.x, 1),
            ["y"] = Math.Round(p.y, 1),
            ["z"] = Math.Round(p.z, 1),
        };
    }
}
