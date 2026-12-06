// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

// Reusable test double base for ITargetWorld<TObservation>: owns map IDs, scene-path lookup,
// floating-origin conversion, preflight/disable refusals, mutation counting, and placement fault
// hooks so family test worlds only implement state observation and mutation.
abstract class FakeTargetWorld<TObservation> : ITargetWorld<TObservation> {
    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public double Origin = 100;
    public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public string RequiredScene;
    public string Refused;
    public string DisableRefused;
    public bool ThrowAfterPlacement;
    public int Mutations;

    public Func<object, Placement, bool> InterceptSetPlacement { get; set; }

    public double[] ToMap(double[] scenePosition) => new[] { scenePosition[0] + Origin, scenePosition[1], scenePosition[2] };
    public double[] ToScene(double[] mapPosition) => new[] { mapPosition[0] - Origin, mapPosition[1], mapPosition[2] };

    public void Add(string path, params object[] targets) => Objects[path] = new List<object>(targets);

    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) {
        if (identity == null) return Array.Empty<object>();
        if (RequiredScene != null && identity.Scene != RequiredScene) return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found : new List<object>();
    }

    public virtual void Preflight(object target) {
        if (Refused != null) throw new InvalidOperationException(Refused);
    }

    public virtual string DisableRefusal(object target) => DisableRefused;

    public abstract TObservation Observe(object target);
    protected abstract void ApplyActive(object target, bool active);
    protected abstract void ApplyPlacement(object target, Placement placement);

    public void SetActive(object target, bool active) {
        Mutations++;
        ApplyActive(target, active);
    }

    public void SetPlacement(object target, Placement placement) {
        Mutations++;
        if (InterceptSetPlacement != null && InterceptSetPlacement(target, placement)) return;
        ApplyPlacement(target, placement);
        if (ThrowAfterPlacement) {
            ThrowAfterPlacement = false;
            throw new InvalidOperationException("injected failure after placement");
        }
    }
}
