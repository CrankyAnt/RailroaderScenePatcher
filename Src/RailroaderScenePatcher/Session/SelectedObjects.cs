// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Session;

internal sealed class SelectedObjects(
    Func<SceneInventory?> inventory,
    Action<ObjectSelection, Action> take,
    (
        Action<Action> LeaveCircuitEditor,
        Action ClearCrossingNode,
        Action Clear,
        Action Selecting,
        Action Selected
    ) window
)
{
    internal ObjectSelection Current { get; private set; } = ObjectSelection.None;

    internal SceneObservation? Now(SceneObservation? entry) =>
        InventoryPresentationState.CurrentSelection(inventory(), entry);

    internal void Set(ObjectSelection next)
    {
        var entries = inventory()?.Entries;
        take(next, () =>
            Current = ReferenceEquals(entries, inventory()?.Entries) ? next : next.Updated(entry => Now(entry) ?? entry)
        );
    }

    internal void Select(ObjectSelection next)
    {
        window.Selecting();
        Set(next.Updated(Now));
        window.Selected();
    }

    internal void Change(Func<ObjectSelection, ObjectSelection> change, Action? selected = null)
    {
        if (change(Current).IsSame(Current))
            return;
        window.LeaveCircuitEditor(() =>
        {
            window.ClearCrossingNode();
            var next = change(Current);
            if (!next.Any)
            {
                window.Clear();
                return;
            }
            Select(next);
            selected?.Invoke();
        });
    }

    internal void Follow(IReadOnlyList<(SceneObservation Before, SceneObservation Now)> updated)
    {
        if (!Current.Any || updated.Count == 0)
            return;
        var now = updated.ToDictionary(pair => pair.Before, pair => pair.Now);
        HashSet<SceneObservation>? listed = null;
        bool Listed(SceneObservation entry) =>
            (listed ??= new(inventory()?.Entries ?? Enumerable.Empty<SceneObservation>())).Contains(entry);
        var kept = Current.Updated(entry =>
            now.TryGetValue(entry, out var current) ? current
            : Listed(entry) ? entry
            : Now(entry)
        );
        if (!kept.IsSame(Current))
            Set(kept);
    }

    internal void FollowInventory()
    {
        if (Current.Any)
            Set(Current.Updated(Now));
    }
}
