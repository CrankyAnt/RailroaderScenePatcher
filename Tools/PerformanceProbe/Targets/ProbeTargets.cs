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
using RailroaderScenePatcher.Session;

namespace PerformanceProbe.Targets;

internal sealed class ProbeTarget {
    readonly Func<TimedMethod> resolve;

    ProbeTarget(Func<TimedMethod> resolve, string? label, bool required, bool ui) {
        this.resolve = resolve;
        Label = label;
        Required = required;
        Ui = ui;
    }

    internal string? Label { get; }
    internal bool Required { get; }
    internal bool Ui { get; }

    internal TimedMethod Resolve() => resolve();

    internal static ProbeTarget Named(NamedTarget target, Assembly declaring) =>
        new(() => target.Resolve(declaring), target.Label, target.Required, ui: false);

    internal static ProbeTarget Typed(Func<MethodInfo> select, bool required = false) =>
        new(() => TimedMethod.Of(select()), label: null, required, ui: false);

    internal static ProbeTarget Game(string type, string method, int parameters, bool ui = false) =>
        new(() => TimedMethod.Of(GameMethod(type, method, parameters)), $"{type}.{method}/{parameters}", required: false, ui);

    static MethodInfo GameMethod(string typeName, string name, int parameters) {
        var types = AppDomain.CurrentDomain.GetAssemblies().Select(a => {
            try { return a.GetType(typeName, false); } catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException) { return null; }
        }).OfType<Type>().ToArray();
        if (types.Length != 1) throw new InvalidOperationException($"type count {typeName}: {types.Length}");
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var methods = types[0].GetMethods(Any).Where(m => m.Name == name && m.GetParameters().Length == parameters).ToArray();
        return methods.Length == 1 ? methods[0] : throw new MissingMethodException(typeName, name);
    }
}

internal static class ProductTargets {
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IReadOnlyList<ProbeTarget> All() => [
        .. Product(),
        ProbeTarget.Game("UI.Builder.UIPanelBuilder", "AddOutlineView", 6),
        ProbeTarget.Game("UnityEngine.UI.CanvasUpdateRegistry", "PerformUpdate", 0, ui: true),
    ];

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (int Checked, IReadOnlyList<string> Problems) Check() {
        var targets = Product();
        var problems = new List<string>();
        var timed = new Dictionary<RuntimeMethodHandle, string>();
        foreach (var target in targets) {
            TimedMethod method;
            try {
                method = target.Resolve();
            } catch (Exception e) when (e is MemberAccessException or TypeLoadException or InvalidOperationException or IOException or BadImageFormatException) {
                problems.Add($"{target.Label ?? "typed target"}: {e.Message}");
                continue;
            }
            var label = target.Label ?? $"{method.Method.DeclaringType?.FullName}.{method.Method.Name}";
            if (timed.TryGetValue(method.Method.MethodHandle, out var first)) problems.Add($"{label} times the same method as {first}");
            else timed.Add(method.Method.MethodHandle, label);
        }
        return (targets.Length, problems);
    }

    static ProbeTarget[] Product() {
        var mod = typeof(PatcherBehaviour).Assembly;
        var core = typeof(SceneInventory).Assembly;
        return [.. NamedTargets.All.Select(t => ProbeTarget.Named(t, t.Assembly == ProductAssembly.Mod ? mod : core)), .. Typed()];
    }

    static ProbeTarget[] Typed() => [
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.AdvanceFreshnessCheck(Arg<Func<bool>>())), required: true),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.CancelFreshnessCheck()), required: true),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.CheckFreshness()), required: true),
        ProbeTarget.Typed(() => Instance<PatchEditingSession>(x => x.Outstanding(Arg<bool>())), required: true),
        ProbeTarget.Typed(() => Instance<PlacementGesture>(x => x.Preview(Arg<Placement>())), required: true),
        ProbeTarget.Typed(() => Instance<PlacementGesture>(x => x.Complete()), required: true),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.Refresh()), required: true),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.AdvanceRefresh(Arg<Func<bool>>()))),
        ProbeTarget.Typed(() => Instance<InspectedTarget>(x => x.Validate(Arg<SceneTargetHandler>(), Arg<TargetIdentity>(), Arg<object>()))),
        ProbeTarget.Typed(() => Instance<PatchEditingSession>(x => x.ReconcileFollowingAndPads())),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.PinCompared(Arg<SceneObservation>()))),
        ProbeTarget.Typed(() => Instance<SceneInventory>(x => x.ReobserveRelated(Arg<SceneObservation>()))),
        ProbeTarget.Typed(() => Static(() => HelperMarkers.Mark(Arg<WorldPoint>(), Arg<WorldPoint>(), Arg<IReadOnlyList<ObjectMarkingBox>>(),
            Arg<Func<WorldPoint, ClipPoint>>(), Arg<ScreenRect>(), Arg<double>(), Arg<WorldBasis?>()))),
        ProbeTarget.Typed(() => Static(() => WorldRibbonGeometry.ProjectCurve(Arg<IReadOnlyList<WorldPoint>>(), Arg<double>(),
            Arg<Func<WorldPoint, ClipPoint>>(), Arg<ScreenRect>(), Arg<double>()))),
        ProbeTarget.Typed(() => Static(() => WorldRibbonGeometry.ProjectPath(Arg<IReadOnlyList<WorldPoint>>(), Arg<double>(),
            Arg<Func<WorldPoint, ClipPoint>>(), Arg<ScreenRect>(), Arg<double>()))),
        ProbeTarget.Typed(() => Static(() => ObjectMarkingGeometry.PieceOf(Arg<WorldPoint>(), Arg<IReadOnlyList<ObjectMarkingBox>>(),
            Arg<WorldBasis?>(), Arg<bool>()))),
        ProbeTarget.Typed(() => Static(() => ObjectMarkingGeometry.GroupFrame(Arg<WorldPoint>(), Arg<IReadOnlyList<WorldPoint>>(),
            Arg<IReadOnlyList<ObjectMarkingFrame>>(), Arg<WorldBasis?>(), Arg<Func<double, double, double?>>(),
            Arg<Func<WorldPoint, ClipPoint>>(), Arg<ScreenRect>(), Arg<IReadOnlyList<bool>>()))),
        ProbeTarget.Typed(() => Static(() => WorldPick.Resolve(Arg<double>(), Arg<double>(), Arg<IReadOnlyList<PickTarget>>(),
            Arg<IReadOnlyList<PickGroup>>()))),
        ProbeTarget.Typed(() => Static(() => SceneObjectRules.Classify(Arg<IHierarchyNode>(), Arg<ISceneEvidence>()))),
        ProbeTarget.Typed(() => Static(() => SceneObjectRules.Parts(Arg<IEnumerable<SceneObjectVerdict>>(),
            Arg<Func<IHierarchyNode, IReadOnlyList<double>>>()))),
        ProbeTarget.Typed(() => Static(() => SceneObjectRules.SharedCrossingNames(Arg<IEnumerable<string>>()))),
        ProbeTarget.Typed(() => Instance<ReferenceScan.Walk>(x => x.Finish())),
        ProbeTarget.Typed(() => Static(() => CircuitSpanChecks.Findings(Arg<int>(), Arg<string>(), Arg<IReadOnlyList<DetectionSpan>>(),
            Arg<ISet<string>>(), Arg<IDetectionTrack>(), Arg<string>()))),
        ProbeTarget.Typed(() => Instance<PartTargetHandler>(x => x.Preflight(Arg<object>()))),
        ProbeTarget.Typed(() => Instance<PartTargetHandler>(x => x.Read(Arg<object>()))),
        ProbeTarget.Typed(() => Instance<PartTargetHandler>(x => x.Apply(Arg<object>(), Arg<ObjectState>()))),
        ProbeTarget.Typed(() => Instance<PatchEditingSession>(x => x.BeginSave())),
    ];

    static MethodInfo Instance<T>(Expression<Action<T>> call) {
        var called = ((MethodCallExpression)call.Body).Method;
        var handle = called.GetBaseDefinition().MethodHandle;
        return typeof(T).GetMethods(MethodSignature.Declared).FirstOrDefault(m => m.GetBaseDefinition().MethodHandle == handle)
            ?? throw new MissingMethodException($"{typeof(T).FullName} does not declare {called.Name}; the selector reaches {called.DeclaringType?.FullName}.{called.Name}");
    }

    static MethodInfo Static(Expression<Action> call) => ((MethodCallExpression)call.Body).Method;

    static T Arg<T>() => throw new NotSupportedException("Arg only stands for a parameter inside a target selector.");
}
