// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.World;

internal sealed class ShownInWorld(
    IReadOnlyList<SceneObservation>? entries,
    Func<SceneObservation, bool> isHidden,
    SpatialCandidate[] otherPlaces
)
{
    readonly int count = entries?.Count ?? 0;
    HashSet<SceneObservation>? hidden;

    internal SpatialCandidate[] OtherPlaces => otherPlaces;

    HashSet<SceneObservation> Hidden =>
        hidden ??= new HashSet<SceneObservation>((entries ?? Array.Empty<SceneObservation>()).Where(isHidden));

    internal bool IsOf(IReadOnlyList<SceneObservation>? current) =>
        ReferenceEquals(entries, current) && count == (current?.Count ?? 0);

    internal bool Hides(SceneObservation entry) => Hidden.Contains(entry);

    internal bool HidesSameAs(ShownInWorld other) => ReferenceEquals(this, other) || Hidden.SetEquals(other.Hidden);
}
