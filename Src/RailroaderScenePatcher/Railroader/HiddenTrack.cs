// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class HiddenTrack
{
    const string Id = "crankyant.scene-patcher.hidden-track";
    static readonly HashSet<string> segments = new(StringComparer.Ordinal),
        turntables = new(StringComparer.Ordinal);
    static HarmonyScope? harmony;
    static MethodInfo? redrawTurntables;
    static (GraphView Current, GraphView All)? building;

    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install()
    {
        Remove();
        try
        {
            harmony = HarmonyHost.Install(Id, Patch);
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            harmony = null;
            Installation = HookInstall.Failed(
                "Scene Patcher can't hide track in this version of the game: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    static void Patch(Harmony patcher)
    {
        var game = typeof(Graph).Assembly;
        var builder = game.GetType("Track.TrackDescriptorBuilder", false);
        var models = game.GetType("Track.TurntableModels", false);
        MemberCheck.Require(
            typeof(GraphView).GetConstructor(
                new[]
                {
                    typeof(Graph),
                    typeof(string),
                    typeof(Func<TrackSegment, bool>),
                    typeof(Func<IEnumerable<TrackSegment>>),
                }
            ) != null,
            typeof(GraphView),
            ".ctor"
        );
        HarmonyHost.Method(typeof(GraphView), nameof(GraphView.RebuildConnectionCache));
        HarmonyHost.Method(
            typeof(TrackObjectManager),
            nameof(TrackObjectManager.SegmentStructureDidChange),
            typeof(TrackSegment)
        );
        redrawTurntables = HarmonyHost.Method(typeof(TrackObjectManager), "GraphOnTurntablesDidChange");
        patcher.Patch(
            HarmonyHost.Method(builder, "Build", typeof(IEnumerable<TrackNode>), typeof(IGraphView), typeof(Graph)),
            prefix: new HarmonyMethod(typeof(HiddenTrack), nameof(BeforeBuild)),
            finalizer: new HarmonyMethod(typeof(HiddenTrack), nameof(AfterBuild))
        );
        patcher.Patch(
            HarmonyHost.Method(
                builder,
                "RebuildScope",
                typeof(HashSet<TrackNode>),
                typeof(IGraphView),
                typeof(Graph),
                typeof(IReadOnlyCollection<(TrackNode, TrackNode)>)
            ),
            prefix: new HarmonyMethod(typeof(HiddenTrack), nameof(BeforeScope))
        );
        patcher.Patch(
            HarmonyHost.Method(
                typeof(GraphView),
                nameof(GraphView.NodeIsDeadEnd),
                typeof(TrackNode),
                typeof(Vector3).MakeByRefType()
            ),
            prefix: new HarmonyMethod(typeof(HiddenTrack), nameof(BeforeDeadEnd))
        );
        patcher.Patch(
            HarmonyHost.Method(models, "GroupEnabled", typeof(Graph), typeof(Turntable)),
            postfix: new HarmonyMethod(typeof(HiddenTrack), nameof(AfterGroupEnabled))
        );
    }

    internal static void Remove()
    {
        try
        {
            Hide(Array.Empty<string>(), Array.Empty<string>());
        }
        finally
        {
            harmony?.Dispose();
            harmony = null;
            Installation = Installation.Removed();
        }
    }

    internal static bool IsOnMap(string id) =>
        Graph.Shared is { } graph && (graph.GetSegment(id) != null || graph.GetNode(id) != null);

    internal static void Hide(IEnumerable<string> hiddenSegments, IEnumerable<string> hiddenTurntables)
    {
        var changedSegments = Replace(segments, hiddenSegments);
        var changedTurntables = Replace(turntables, hiddenTurntables);
        if (changedSegments.Count + changedTurntables.Count == 0)
            return;
        var manager = TrackObjectManager.Instance;
        if (Graph.Shared is not { } graph || manager == null || !manager.isActiveAndEnabled)
            return;
        foreach (var id in changedSegments)
        {
            var segment = graph.GetSegment(id);
            if (segment != null)
                manager.SegmentStructureDidChange(segment);
        }
        if (changedTurntables.Count != 0)
            redrawTurntables?.Invoke(manager, null);
    }

    static HashSet<string> Replace(HashSet<string> hidden, IEnumerable<string> by)
    {
        var changed = new HashSet<string>(hidden, StringComparer.Ordinal);
        changed.SymmetricExceptWith(by);
        hidden.SymmetricExceptWith(changed);
        return changed;
    }

    static GraphView ViewOf(Graph graph, Func<IEnumerable<TrackSegment>> source, Func<TrackSegment, bool> shows)
    {
        var view = new GraphView(
            graph,
            "Scene Patcher feature view",
            segment => shows(segment) && !segments.Contains(segment.id),
            source
        );
        view.RebuildConnectionCache();
        return view;
    }

    static GraphView Drawn(Graph graph) => ViewOf(graph, () => graph.EnabledSegments, _ => true);

    static void BeforeBuild(ref IGraphView __1, Graph __2)
    {
        if (segments.Count == 0)
            return;
        __1 = Drawn(__2);
        building = (
            ViewOf(
                __2,
                () => __2.EnabledSegments,
                segment => segment.ConstructionState == TrackConstructionState.Complete
            ),
            ViewOf(__2, () => __2.AllSegments, _ => true)
        );
    }

    static void AfterBuild() => building = null;

    static void BeforeScope(ref IGraphView __1, Graph __2)
    {
        if (segments.Count != 0)
            __1 = Drawn(__2);
    }

    static bool BeforeDeadEnd(GraphView __instance, TrackNode __0, ref Vector3 __1, ref bool __result)
    {
        if (
            building is not { } views
            || ReferenceEquals(__instance, views.Current)
            || ReferenceEquals(__instance, views.All)
        )
            return true;
        var view = ReferenceEquals(__instance, __instance.Graph.Current) ? views.Current : views.All;
        __result = view.NodeIsDeadEnd(__0, out __1);
        return false;
    }

    static void AfterGroupEnabled(Turntable __1, ref bool __result) => __result &= !turntables.Contains(__1.id);
}
