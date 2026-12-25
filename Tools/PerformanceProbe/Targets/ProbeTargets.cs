// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine.UI;

namespace PerformanceProbe.Targets;

internal sealed class ProbeTarget
{
    readonly Func<TimedMethod> resolve;

    ProbeTarget(Func<TimedMethod> resolve, string label, bool required, bool ui)
    {
        this.resolve = resolve;
        Label = label;
        Required = required;
        Ui = ui;
    }

    internal string Label { get; }
    internal bool Required { get; }
    internal bool Ui { get; }

    internal TimedMethod Resolve() => resolve();

    internal static ProbeTarget Named(NamedTarget target, Assembly declaring) =>
        new(() => target.Resolve(declaring), target.Label, target.Required, ui: false);

    internal static ProbeTarget Typed(string label, Func<MethodInfo> select, bool required = false) =>
        new(() => TimedMethod.Of(select()), label, required, ui: false);

    internal static ProbeTarget Game(string type, string method, int parameters) =>
        new(
            () => TimedMethod.Of(GameMethod(type, method, parameters)),
            $"{type}.{method}/{parameters}",
            required: false,
            ui: false
        );

    internal static ProbeTarget Unity(Type type, string method, int parameters, bool ui) =>
        new(
            () => TimedMethod.Of(DeclaredMethod(type, method, parameters)),
            $"{type.FullName}.{method}/{parameters}",
            required: false,
            ui
        );

    static MethodInfo GameMethod(string typeName, string name, int parameters)
    {
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .Select(a =>
            {
                try
                {
                    return a.GetType(typeName, false);
                }
                catch (Exception e) when (e is TypeLoadException or IOException or BadImageFormatException)
                {
                    return null;
                }
            })
            .OfType<Type>()
            .ToArray();
        if (types.Length != 1)
            throw new InvalidOperationException($"type count {typeName}: {types.Length}");
        return DeclaredMethod(types[0], name, parameters);
    }

    static MethodInfo DeclaredMethod(Type type, string name, int parameters)
    {
        const BindingFlags Any =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var methods = type.GetMethods(Any)
            .Where(m => m.Name == name && m.GetParameters().Length == parameters)
            .ToArray();
        return methods.Length == 1 ? methods[0] : throw new MissingMethodException(type.FullName, name);
    }
}

internal static class ProductTargets
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IReadOnlyList<ProbeTarget> All() =>
        [
            .. Product(),
            ProbeTarget.Game("UI.Builder.UIPanelBuilder", "AddOutlineView", 6),
            ProbeTarget.Unity(typeof(CanvasUpdateRegistry), "PerformUpdate", 0, ui: true),
        ];

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (int Checked, int Resolved, IReadOnlyList<string> Problems) Check()
    {
        var targets = Product();
        var problems = new List<string>();
        var timed = new Dictionary<RuntimeMethodHandle, string>();
        var resolved = 0;
        foreach (var target in targets)
        {
            TimedMethod method;
            try
            {
                method = target.Resolve();
            }
            catch (Exception e)
                when (e is MemberAccessException or TypeLoadException or InvalidOperationException or IOException)
            {
                problems.Add($"{target.Label}: {e.Message}");
                continue;
            }
            var declared =
                $"{method.Declared.DeclaringType?.FullName}.{method.Declared.Name}/{method.Declared.GetParameters().Length}";
            var named = declared == target.Label;
            if (!named)
                problems.Add($"{target.Label} resolves to {declared}");
            if (timed.TryGetValue(method.Method.MethodHandle, out var first))
            {
                problems.Add($"{target.Label} times the same method as {first}");
                continue;
            }
            timed.Add(method.Method.MethodHandle, target.Label);
            if (named)
                resolved++;
        }
        return (targets.Length, resolved, problems);
    }

    static ProbeTarget[] Product()
    {
        var mod = typeof(RailroaderScenePatcher.EntryPoint).Assembly;
        var core = typeof(SceneInventory).Assembly;
        return
        [
            .. NamedTargets.All.Select(t => ProbeTarget.Named(t, t.Assembly == ProductAssembly.Mod ? mod : core)),
            .. Typed(),
        ];
    }

    static ProbeTarget[] Typed() =>
        [
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Scene.SceneInventory.AdvanceFreshnessCheck/1",
                () => Instance<SceneInventory>(x => x.AdvanceFreshnessCheck(Arg<Func<bool>>())),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Scene.SceneInventory.CancelFreshnessCheck/0",
                () => Instance<SceneInventory>(x => x.CancelFreshnessCheck()),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Scene.SceneInventory.CheckFreshness/0",
                () => Instance<SceneInventory>(x => x.CheckFreshness()),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Editing.PatchEditingSession.Outstanding/1",
                () => Instance<PatchEditingSession>(x => x.Outstanding(Arg<bool>())),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Editing.PlacementGesture.Preview/1",
                () => Instance<PlacementGesture>(x => x.Preview(Arg<Placement>())),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Editing.PlacementGesture.Complete/0",
                () => Instance<PlacementGesture>(x => x.Complete()),
                required: true
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Scene.SceneInventory.Refresh/0",
                () => Instance<SceneInventory>(x => x.Refresh()),
                required: true
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneInventory.AdvanceRefresh/1", () =>
                Instance<SceneInventory>(x => x.AdvanceRefresh(Arg<Func<bool>>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.InspectedTarget.Validate/3", () =>
                Instance<InspectedTarget>(x =>
                    x.Validate(Arg<SceneTargetHandler>(), Arg<TargetIdentity>(), Arg<object>())
                )
            ),
            ProbeTarget.Typed(
                "RailroaderScenePatcher.Core.Editing.PatchEditingSession.ReconcileFollowingAndPads/0",
                () => Instance<PatchEditingSession>(x => x.ReconcileFollowingAndPads())
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Editing.PatchEditingSession.EditorToolsActed/1", () =>
                Instance<PatchEditingSession>(x => x.EditorToolsActed(Arg<EditorToolsKind>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneInventory.PinCompared/1", () =>
                Instance<SceneInventory>(x => x.PinCompared(Arg<SceneObservation>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneInventory.ReobserveRelated/1", () =>
                Instance<SceneInventory>(x => x.ReobserveRelated(Arg<SceneObservation>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.HelperMarkers.Mark/7", () =>
                Static(() =>
                    HelperMarkers.Mark(
                        Arg<WorldPoint>(),
                        Arg<WorldPoint>(),
                        Arg<IReadOnlyList<ObjectMarkingBox>>(),
                        Arg<Func<WorldPoint, ClipPoint>>(),
                        Arg<ScreenRect>(),
                        Arg<double>(),
                        Arg<WorldBasis?>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.WorldRibbonGeometry.ProjectCurve/5", () =>
                Static(() =>
                    WorldRibbonGeometry.ProjectCurve(
                        Arg<IReadOnlyList<WorldPoint>>(),
                        Arg<double>(),
                        Arg<Func<WorldPoint, ClipPoint>>(),
                        Arg<ScreenRect>(),
                        Arg<double>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.WorldRibbonGeometry.ProjectPath/5", () =>
                Static(() =>
                    WorldRibbonGeometry.ProjectPath(
                        Arg<IReadOnlyList<WorldPoint>>(),
                        Arg<double>(),
                        Arg<Func<WorldPoint, ClipPoint>>(),
                        Arg<ScreenRect>(),
                        Arg<double>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry.PieceOf/4", () =>
                Static(() =>
                    ObjectMarkingGeometry.PieceOf(
                        Arg<WorldPoint>(),
                        Arg<IReadOnlyList<ObjectMarkingBox>>(),
                        Arg<WorldBasis?>(),
                        Arg<bool>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry.GroupFrame/8", () =>
                Static(() =>
                    ObjectMarkingGeometry.GroupFrame(
                        Arg<WorldPoint>(),
                        Arg<IReadOnlyList<WorldPoint>>(),
                        Arg<IReadOnlyList<ObjectMarkingFrame>>(),
                        Arg<WorldBasis?>(),
                        Arg<Func<double, double, double?>>(),
                        Arg<Func<WorldPoint, ClipPoint>>(),
                        Arg<ScreenRect>(),
                        Arg<IReadOnlyList<bool>>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.WorldPick.Resolve/4", () =>
                Static(() =>
                    WorldPick.Resolve(
                        Arg<double>(),
                        Arg<double>(),
                        Arg<IReadOnlyList<PickTarget>>(),
                        Arg<IReadOnlyList<PickGroup>>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneObjectRules.Classify/2", () =>
                Static(() => SceneObjectRules.Classify(Arg<IHierarchyNode>(), Arg<ISceneEvidence>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneObjectRules.Parts/2", () =>
                Static(() =>
                    SceneObjectRules.Parts(
                        Arg<IEnumerable<SceneObjectVerdict>>(),
                        Arg<Func<IHierarchyNode, IReadOnlyList<double>>>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Scene.SceneObjectRules.SharedCrossingNames/1", () =>
                Static(() => SceneObjectRules.SharedCrossingNames(Arg<IEnumerable<string>>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Editing.ReferenceScan+Walk.Finish/0", () =>
                Instance<ReferenceScan.Walk>(x => x.Finish())
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Families.Crossings.CircuitSpanChecks.Findings/8", () =>
                Static(() =>
                    CircuitSpanChecks.Findings(
                        Arg<int>(),
                        Arg<CircuitKey?>(),
                        Arg<IReadOnlyList<DetectionSpan>>(),
                        Arg<ISet<string>>(),
                        Arg<IDetectionTrack>(),
                        Arg<Refusal>(),
                        Arg<bool>(),
                        Arg<string>()
                    )
                )
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Families.PartTargetHandler.Preflight/1", () =>
                Instance<PartTargetHandler>(x => x.Preflight(Arg<object>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Families.PartTargetHandler.Read/1", () =>
                Instance<PartTargetHandler>(x => x.Read(Arg<object>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Families.PartTargetHandler.Apply/2", () =>
                Instance<PartTargetHandler>(x => x.Apply(Arg<object>(), Arg<ObjectState>()))
            ),
            ProbeTarget.Typed("RailroaderScenePatcher.Core.Editing.PatchEditingSession.BeginSave/0", () =>
                Instance<PatchEditingSession>(x => x.BeginSave())
            ),
        ];

    static MethodInfo Instance<T>(Expression<Action<T>> call)
    {
        var called = ((MethodCallExpression)call.Body).Method;
        var handle = called.GetBaseDefinition().MethodHandle;
        return typeof(T)
            .GetMethods(MethodShape.Declared)
            .FirstOrDefault(m => m.GetBaseDefinition().MethodHandle == handle)
            ?? throw new MissingMethodException(
                $"{typeof(T).FullName} does not declare {called.Name}; "
                    + $"the selector reaches {called.DeclaringType?.FullName}.{called.Name}"
            );
    }

    static MethodInfo Static(Expression<Action> call) => ((MethodCallExpression)call.Body).Method;

    static T Arg<T>() => throw new NotSupportedException("Arg only stands for a parameter inside a target selector.");
}
