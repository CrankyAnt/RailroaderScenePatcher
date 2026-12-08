// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One renderer or collider box of a scene object, the unit an object frame is built from.
    public sealed class ObjectMarkingBox {
        public ObjectMarkingBox(string name, WorldPoint center, WorldPoint extents, IReadOnlyList<WorldPoint> oriented = null,
            ObjectMarkingBoxKind kind = ObjectMarkingBoxKind.Mesh, Func<double, double, double?> ground = null) {
            Name = name ?? "";
            Center = center;
            Extents = extents;
            Oriented = oriented;
            Kind = kind;
            Ground = ground;
        }

        // World ground/ballast height at (x, z), or null where unknown.
        public Func<double, double, double?> Ground { get; }
        public string Name { get; }
        public WorldPoint Center { get; }
        public WorldPoint Extents { get; }
        public IReadOnlyList<WorldPoint> Oriented { get; }
        public ObjectMarkingBoxKind Kind { get; }
    }

    // Only Mesh outlines; Effect, ShadowsOnly, and LowerLod are excluded.
    public enum ObjectMarkingBoxKind { Mesh, Effect, ShadowsOnly, LowerLod }
}
