// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class MarkingReuse
{
    readonly int maxAge,
        incompleteAge;
    double[] view = Array.Empty<double>();
    object?[] inputs = Array.Empty<object?>();
    int frame,
        age;
    bool kept;
    public const double Tolerance = 1e-6;

    public MarkingReuse(int maxAge, int incompleteAge = 0)
    {
        this.maxAge = maxAge > 0 ? maxAge : throw new ArgumentOutOfRangeException(nameof(maxAge));
        this.incompleteAge =
            incompleteAge >= 0 && incompleteAge <= maxAge
                ? incompleteAge
                : throw new ArgumentOutOfRangeException(nameof(incompleteAge));
    }

    public bool Reuses(IReadOnlyList<double> currentView, IReadOnlyList<object?> currentInputs, int currentFrame)
    {
        if (!kept || currentFrame - frame >= age || currentFrame < frame)
            return false;
        if (
            currentView == null
            || currentView.Count != view.Length
            || currentInputs == null
            || currentInputs.Count != inputs.Length
        )
            return false;
        for (var i = 0; i < view.Length; i++)
            if (!(Math.Abs(currentView[i] - view[i]) <= Tolerance * (1 + Math.Abs(view[i]))))
                return false;
        for (var i = 0; i < inputs.Length; i++)
            if (!ReferenceEquals(currentInputs[i], inputs[i]))
                return false;
        return true;
    }

    public void Keep(
        IReadOnlyList<double> currentView,
        IReadOnlyList<object?> currentInputs,
        int currentFrame,
        bool complete
    )
    {
        age = complete ? maxAge : incompleteAge;
        kept = age > 0;
        if (!kept)
            return;
        if (view.Length != currentView.Count)
            view = new double[currentView.Count];
        for (var i = 0; i < view.Length; i++)
            view[i] = currentView[i];
        if (inputs.Length != currentInputs.Count)
            inputs = new object?[currentInputs.Count];
        for (var i = 0; i < inputs.Length; i++)
            inputs[i] = currentInputs[i];
        frame = currentFrame;
    }

    public void Forget()
    {
        kept = false;
    }
}

public sealed class ObservationPace
{
    double[] last = Array.Empty<double>();
    double[]? observed;
    object[] observedSet = Array.Empty<object>();

    public bool Due(IReadOnlyList<double> view, IReadOnlyList<object>? set)
    {
        var still = Same(last, view);
        if (!still)
        {
            if (last.Length != view.Count)
                last = new double[view.Count];
            for (var i = 0; i < last.Length; i++)
                last[i] = view[i];
            return false;
        }
        if (observed != null && SameSet(set) && Same(observed, view))
            return false;
        observed = new double[view.Count];
        for (var i = 0; i < observed.Length; i++)
            observed[i] = view[i];
        observedSet = new object[set?.Count ?? 0];
        if (set != null)
            for (var i = 0; i < observedSet.Length; i++)
                observedSet[i] = set[i];
        return true;
    }

    bool SameSet(IReadOnlyList<object>? set)
    {
        if ((set?.Count ?? 0) != observedSet.Length)
            return false;
        if (set == null)
            return true;
        for (var i = 0; i < observedSet.Length; i++)
            if (!ReferenceEquals(set[i], observedSet[i]))
                return false;
        return true;
    }

    static bool Same(double[] kept, IReadOnlyList<double> view)
    {
        if (view == null || kept.Length != view.Count || kept.Length == 0)
            return false;
        for (var i = 0; i < kept.Length; i++)
            if (!view[i].Equals(kept[i]))
                return false;
        return true;
    }
}

public readonly struct MarkingKey : IEquatable<MarkingKey>
{
    readonly object handle;
    readonly IReadOnlyList<object>? parts,
        uncut;
    readonly string family;

    public MarkingKey(object handle, IReadOnlyList<object>? parts, IReadOnlyList<object>? uncut, string family)
    {
        this.handle = handle;
        this.parts = parts;
        this.uncut = uncut;
        this.family = family;
    }

    public bool Equals(MarkingKey other) =>
        ReferenceEquals(handle, other.handle)
        && string.Equals(family, other.family, StringComparison.Ordinal)
        && Same(parts, other.parts)
        && Same(uncut, other.uncut);

    public override bool Equals(object? obj) => obj is MarkingKey other && Equals(other);

    public static bool operator ==(MarkingKey left, MarkingKey right) => left.Equals(right);

    public static bool operator !=(MarkingKey left, MarkingKey right) => !left.Equals(right);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = handle == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(handle);
            hash = hash * 31 + (family == null ? 0 : StringComparer.Ordinal.GetHashCode(family));
            hash = hash * 31 + (parts?.Count ?? -1);
            return hash * 31 + (uncut?.Count ?? -1);
        }
    }

    public object Handle => handle;

    static bool Same(IReadOnlyList<object>? a, IReadOnlyList<object>? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!ReferenceEquals(a[i], b[i]))
                return false;
        return true;
    }
}

public sealed class KeptGeometry<T>
{
    readonly Dictionary<MarkingKey, T> kept = new Dictionary<MarkingKey, T>();
    readonly int limit;

    public KeptGeometry(int limit)
    {
        this.limit = limit > 0 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));
    }

    public int Count => kept.Count;

    public bool TryGet(MarkingKey key, [MaybeNullWhen(false)] out T value) => kept.TryGetValue(key, out value);

    public void Keep(MarkingKey key, T value)
    {
        if (!kept.ContainsKey(key) && kept.Count >= limit)
            kept.Clear();
        kept[key] = value;
    }

    public void Remove(MarkingKey key)
    {
        kept.Remove(key);
    }

    public void Clear()
    {
        kept.Clear();
    }

    public void RemoveWhere(Func<object, bool> gone)
    {
        var dropped = new List<MarkingKey>();
        foreach (var key in kept.Keys)
            if (gone(key.Handle))
                dropped.Add(key);
        foreach (var key in dropped)
            kept.Remove(key);
    }
}
