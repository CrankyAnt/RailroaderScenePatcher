// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using RailroaderScenePatcher.Families;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

// Throwaway prototype for issue 304: hides track and map objects on commands from a file.
internal sealed class ViewProbe : MonoBehaviour
{
    const string CommandFile = @"C:\TMP\SP304Proof\cmd.txt";
    static readonly HashSet<string> segments = new();
    static readonly HashSet<string> nodes = new();
    readonly HiddenMembers hidden = new();
    readonly List<GameObject> objects = new();
    float next;

    static bool installed;
    static ViewProbe? shared;
    static readonly HashSet<string> keys = new();

    internal static void Install()
    {
        if (installed)
            return;
        installed = true;
        var host = new GameObject("SP304 view probe");
        DontDestroyOnLoad(host);
        shared = host.AddComponent<ViewProbe>();
        var harmony = new Harmony("crankyant.sp304.view-probe");
        foreach (var name in new[] { "BuildGameObject", "BuildMaskObject" })
            harmony.Patch(
                AccessTools.Method(typeof(TrackObjectManager), name),
                prefix: new HarmonyMethod(typeof(ViewProbe), nameof(SkipBuild))
            );
        harmony.Patch(
            AccessTools.Method(typeof(TrackObjectManager), "BuildClearingMask"),
            prefix: new HarmonyMethod(typeof(ViewProbe), nameof(SkipClearing))
        );
        harmony.Patch(
            AccessTools.Method(typeof(TrackObjectManager), "RefreshModelObject"),
            prefix: new HarmonyMethod(typeof(ViewProbe), nameof(SkipRefresh))
        );
        harmony.Patch(
            AccessTools.Method(typeof(Game.MapObjectSpawner), "SpawnOne"),
            postfix: new HarmonyMethod(typeof(ViewProbe), nameof(Spawned))
        );
        Log("installed");
    }

    static void Spawned(GameObject? __result)
    {
        if (shared == null || __result == null || !keys.Contains(__result.name))
            return;
        shared.hidden.Hide(__result);
        shared.objects.Add(__result);
        Log("hid respawned object " + __result.name);
    }

    static bool Hidden(object descriptor)
    {
        if (segments.Count == 0)
            return false;
        var id = (string)Traverse.Create(descriptor).Property("Identifier").GetValue();
        var parts = id.Split('-');
        if (parts.Length < 2)
            return false;
        if (parts[0] == "segment")
            return segments.Contains(parts[1]);
        return parts.Skip(1).Any(nodes.Contains);
    }

    static bool SkipBuild(object __0, ref GameObject __result, TrackObjectManager __instance)
    {
        if (!Hidden(__0))
            return true;
        __result = new GameObject("SP304 hidden track") { hideFlags = HideFlags.DontSave };
        __result.transform.SetParent(__instance.transform, false);
        __result.tag = "TrackMeshGenerated";
        return false;
    }

    static bool SkipClearing(object __0) => !Hidden(__0);

    static bool SkipRefresh(object __0, GameObject __1, ref GameObject __result)
    {
        if (!Hidden(__0))
            return true;
        __result = __1;
        return false;
    }

    void Update()
    {
        if (Time.realtimeSinceStartup < next)
            return;
        next = Time.realtimeSinceStartup + 0.5f;
        try
        {
            if (objects.Count > 0)
                hidden.Refresh();
            if (!File.Exists(CommandFile))
                return;
            var lines = File.ReadAllLines(CommandFile);
            File.Delete(CommandFile);
            foreach (var line in lines)
                Run(line.Split(' '));
        }
        catch (Exception e)
        {
            Log("failed: " + e);
        }
    }

    static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    static bool Near(Vector3 point, string[] a) =>
        new Vector2(point.x - Number(a[1]), point.z - Number(a[2])).magnitude <= Number(a[3]);

    static IEnumerable<Transform> MapObjects() =>
        Resources
            .FindObjectsOfTypeAll<Transform>()
            .Where(t => t.parent != null && t.parent.name == "Map Objects" && t.gameObject.scene.IsValid());

    void Run(string[] a)
    {
        switch (a[0])
        {
            case "hide-track":
            {
                var graph = Graph.Shared;
                var found = graph.Segments.Where(s => Near(s.Curve.GetPoint(0.5f), a)).ToList();
                foreach (var segment in found)
                {
                    segments.Add(segment.id);
                    nodes.Add(segment.a.id);
                    nodes.Add(segment.b.id);
                }
                Rebuild(found);
                Log("hid " + found.Count + " segments: " + String.Join(",", found.Select(s => s.id).ToArray()));
                break;
            }
            case "show-track":
            {
                var shown = Graph.Shared.Segments.Where(s => segments.Contains(s.id)).ToList();
                segments.Clear();
                nodes.Clear();
                Rebuild(shown);
                Log("showed " + shown.Count + " segments");
                break;
            }
            case "hide-objects":
            {
                var found = MapObjects()
                    .Where(t => Near(Helpers.WorldTransformer.WorldToGame(t.position), a))
                    .Select(t => t.gameObject)
                    .ToList();
                foreach (var go in found)
                {
                    hidden.Hide(go);
                    objects.Add(go);
                    keys.Add(go.name);
                }
                Log("hid " + found.Count + " objects: " + String.Join(",", found.Select(g => g.name).ToArray()));
                break;
            }
            case "show-objects":
                foreach (var go in objects)
                    if (go != null)
                        hidden.Show(go);
                Log("showed " + objects.Count + " objects");
                objects.Clear();
                keys.Clear();
                break;
            case "status":
            {
                var alive = objects.Where(g => g != null).ToList();
                var drawing = alive
                    .Where(g =>
                        g.GetComponentsInChildren<Renderer>().Any(r => r.enabled && !r.forceRenderingOff)
                    )
                    .Select(g => g.name);
                Log(
                    "status: objects hidden "
                        + objects.Count
                        + ", destroyed since "
                        + (objects.Count - alive.Count)
                        + ", drawing again: "
                        + String.Join(",", drawing.ToArray())
                        + "; map objects present "
                        + MapObjects().Count()
                        + "; segments hidden "
                        + segments.Count
                );
                break;
            }
            default:
                Log("unknown command " + a[0]);
                break;
        }
    }

    static void Rebuild(IEnumerable<TrackSegment> changed)
    {
        foreach (var segment in changed)
            TrackObjectManager.Instance.SegmentStructureDidChange(segment);
    }

    static void Log(string text) => Debug.Log("[SP304] view: " + text);
}
