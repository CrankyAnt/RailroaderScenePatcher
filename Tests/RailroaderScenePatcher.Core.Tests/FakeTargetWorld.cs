// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core;

// Reusable test double for ITargetWorld<TObservation>: holds map IDs, scene-path lookup,
// floating-origin offset, preflight/disable refusals, mutation counting, and optional hooks
// so family tests only specify family-specific state and observation projection.
class FakeTargetWorld<TObservation> : ITargetWorld<TObservation> {
    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public double Origin = 100;
    public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public string RequiredScene;
    public string Refused;
    public string DisableRefused;
    public int Mutations;

    readonly Func<object, TObservation> observe;
    readonly Action<object, bool> setActive;
    readonly Action<object, Placement> setPlacement;

    protected FakeTargetWorld() { }

    public FakeTargetWorld(
        Func<object, TObservation> observe,
        Action<object, bool> setActive,
        Action<object, Placement> setPlacement) {
        this.observe = observe ?? throw new ArgumentNullException(nameof(observe));
        this.setActive = setActive ?? throw new ArgumentNullException(nameof(setActive));
        this.setPlacement = setPlacement ?? throw new ArgumentNullException(nameof(setPlacement));
    }

    public Action<object> BeforePreflight { get; set; }
    public Action<object, Placement> AfterSetPlacement { get; set; }
    public Func<object, Placement, bool> InterceptSetPlacement { get; set; }

    public double[] ToMap(double[] scenePosition) => new[] { scenePosition[0] + Origin, scenePosition[1], scenePosition[2] };
    public double[] ToScene(double[] mapPosition) => new[] { mapPosition[0] - Origin, mapPosition[1], mapPosition[2] };

    public void Add(string path, params object[] targets) {
        Objects[path] = new List<object>(targets);
    }

    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) {
        if (identity == null) return Array.Empty<object>();
        if (RequiredScene != null && identity.Scene != RequiredScene) return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found : new List<object>();
    }

    public virtual void Preflight(object target) {
        BeforePreflight?.Invoke(target);
        if (Refused != null) throw new InvalidOperationException(Refused);
    }

    public virtual string DisableRefusal(object target) => DisableRefused;

    public virtual TObservation Observe(object target) => observe(target);

    public virtual void SetActive(object target, bool active) {
        Mutations++;
        setActive(target, active);
    }

    public virtual void SetPlacement(object target, Placement placement) {
        Mutations++;
        if (InterceptSetPlacement != null && InterceptSetPlacement(target, placement)) return;
        setPlacement(target, placement);
        AfterSetPlacement?.Invoke(target, placement);
    }
}
