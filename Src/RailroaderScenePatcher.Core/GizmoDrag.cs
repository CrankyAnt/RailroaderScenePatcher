// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core {
    // The placement a gizmo drag asks for, from the drag's totals. The gizmo stands in local space, as the native map
    // editor's does: its handles follow the object's own rotation. It still reports a move as a translation in world
    // axes, along the handle's axis as it stands in the world, and a turn as a rotation about that axis in the world.
    // A translation is the same in map and world coordinates, which differ by the floating origin only.
    public static class GizmoDrag {
        public static Placement Moved(Placement start, double[] translation) =>
            new Placement(new[] { start.Position[0] + translation[0], start.Position[1] + translation[1], start.Position[2] + translation[2] }, (double[])start.Rotation.Clone());
        // A world rotation applies before the object's own rotation, which is the same as a turn about the object's own
        // axis when the gizmo's axis is that axis.
        public static Placement Turned(Placement start, double[] rotation, WorldPoint? middle = null) {
            var turn = QuaternionMath.Normalize(rotation);
            var position = (double[])start.Position.Clone();
            if (middle is WorldPoint c) {
                var offset = QuaternionMath.Rotate(turn, new[] { position[0] - c.X, position[1] - c.Y, position[2] - c.Z });
                position = new[] { c.X + offset[0], c.Y + offset[1], c.Z + offset[2] };
            }
            return new Placement(position, QuaternionMath.Normalize(QuaternionMath.Multiply(turn, start.Rotation)));
        }

        public static Placement AtMiddle(Placement root, WorldPoint middle) =>
            Offset(root, middle, 1);
        public static Placement AtRoot(Placement placement, WorldPoint middle) =>
            Offset(placement, middle, -1);
        static Placement Offset(Placement placement, WorldPoint middle, int direction) {
            var offset = QuaternionMath.Rotate(QuaternionMath.Normalize(placement.Rotation), new[] { middle.X, middle.Y, middle.Z });
            return new Placement(new[] { placement.Position[0] + direction * offset[0], placement.Position[1] + direction * offset[1], placement.Position[2] + direction * offset[2] },
                placement.Rotation);
        }
    }
}
