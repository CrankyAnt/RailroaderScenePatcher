// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class ShownInWorld(
    IReadOnlyList<SceneObservation>? entries,
    Func<GameObject?, bool> isHidden,
    SpatialCandidate[] otherPlaces
)
{
    readonly int count = entries?.Count ?? 0;
    readonly HashSet<SceneObservation> hidden = new(
        (entries ?? Array.Empty<SceneObservation>()).Where(entry => isHidden(entry.Handle as GameObject))
    );

    internal IReadOnlyList<SceneObservation>? Entries => entries;
    internal SpatialCandidate[] OtherPlaces => otherPlaces;

    internal bool IsOf(IReadOnlyList<SceneObservation>? current) =>
        ReferenceEquals(Entries, current) && count == (current?.Count ?? 0);

    internal bool Hides(SceneObservation entry) => hidden.Contains(entry);

    internal bool HidesAPartOf(SceneObservation whole) =>
        !Hides(whole)
        && whole.Handle is GameObject root
        && root != null
        && hidden.Any(part => part.Handle is GameObject go && go != null && go.transform.IsChildOf(root.transform));

    internal bool HidesPartOf(SceneObservation whole, GameObject part) =>
        hidden.Count != 0 && !Hides(whole) && isHidden(part);

    internal bool HidesSameAs(ShownInWorld other) => ReferenceEquals(this, other) || hidden.SetEquals(other.hidden);

    internal bool IsSameAs(ShownInWorld other) =>
        HidesSameAs(other) && ReferenceEquals(Entries, other.Entries) && count == other.count;
}
