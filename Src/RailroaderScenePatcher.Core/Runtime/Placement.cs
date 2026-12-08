// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class Placement {
        internal const string SeparatePartMember = "separatePart";

        internal Placement() { }

        public Placement(double[] position, double[] rotation) {
            Position = position;
            Rotation = rotation;
        }

        public double[] Position { get; internal set; }
        public double[] Rotation { get; internal set; }
        // For following placements, Position/Rotation hold the follow anchor evaluation (null until evaluated).
        public FollowingPlacement Following { get; internal set; }
        // Captures the moving frame's map placement at read time so reapplying returns the child to its place in that frame.
        public Placement Frame { get; internal set; }
        internal bool? SeparatePart { get; set; }
        internal bool SerializedPart { get; set; }

        // Reject non-finite coordinates and zero quaternions before reaching Unity transforms.
        internal static Placement Checked(double[] position, double[] rotation) {
            var shaped = position != null && rotation != null && position.Length == 3 && rotation.Length == 4;
            if (!shaped) throw new InvalidOperationException("Invalid placement coordinates");
            var finite = position.Concat(rotation).All(PlacementMath.IsFinite);
            if (!finite) throw new InvalidOperationException("Placement coordinates must be finite numbers");
            if (rotation.All(x => x == 0)) throw new InvalidOperationException("Zero rotation quaternion");
            return new Placement { Position = position, Rotation = rotation };
        }

        // This placement, read while the frame stood at Frame, carried along to where the frame stands now.
        internal Placement InFrame(Placement now) {
            if (Frame == null || now?.Position == null || now.Rotation == null) return this;
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(Frame.Rotation));
            var offset = new[] { Position[0] - Frame.Position[0], Position[1] - Frame.Position[1], Position[2] - Frame.Position[2] };
            var local = QuaternionMath.Rotate(inverse, offset);
            var turn = QuaternionMath.Normalize(now.Rotation);
            var moved = QuaternionMath.Rotate(turn, local);
            var position = new[] { now.Position[0] + moved[0], now.Position[1] + moved[1], now.Position[2] + moved[2] };
            var rotation = QuaternionMath.Normalize(QuaternionMath.Multiply(turn, QuaternionMath.Multiply(inverse, Rotation)));
            return new Placement(position, rotation) {
                Frame = new Placement((double[])now.Position.Clone(), (double[])now.Rotation.Clone()),
                SeparatePart = SeparatePart,
                SerializedPart = SerializedPart
            };
        }
    }
}
