// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // One complex of world selection rows: the objects that move and are chosen together in the world.
    internal sealed class SceneComplex {
        internal SceneComplex(
            GameObject anchor, ComplexKind kind, IReadOnlyList<(SceneObservation, bool, bool)> members, SceneObservation wholeCrossing) {
            Anchor = anchor;
            Kind = kind;
            Members = members;
            WholeCrossing = wholeCrossing;
        }

        internal GameObject Anchor { get; }
        internal ComplexKind Kind { get; }
        internal IReadOnlyList<(SceneObservation Row, bool Stands, bool ChoiceRoot)> Members { get; }
        internal SceneObservation WholeCrossing { get; }
    }
}
