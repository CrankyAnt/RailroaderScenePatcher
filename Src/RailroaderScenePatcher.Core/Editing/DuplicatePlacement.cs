// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class DuplicatePlacement
{
    static readonly double[] Forward = { 0, 0, 1 };

    sealed class ReferencePad
    {
        internal ReferencePad(
            ITrackPoseScene tracks,
            ModObjectHost pads,
            object holder,
            object pad,
            double heading,
            double[] fromTrack
        )
        {
            Tracks = tracks;
            Pads = pads;
            Holder = holder;
            Pad = pad;
            Heading = heading;
            FromTrack = fromTrack;
        }

        internal ITrackPoseScene Tracks { get; }
        internal ModObjectHost Pads { get; }
        internal object Holder { get; }
        internal object Pad { get; }
        internal double Heading { get; }
        internal double[] FromTrack { get; }
    }

    readonly double[] rotation;
    readonly ReferencePad? reference;

    DuplicatePlacement(double[] rotation, ReferencePad? reference)
    {
        this.rotation = rotation;
        this.reference = reference;
    }

    internal static DuplicatePlacement Kept(IReadOnlyList<double> rotation) =>
        new DuplicatePlacement(rotation.ToArray(), null);

    internal static DuplicatePlacement For(PatchEngine engine, TargetIdentity source, Placement sourcePlacement)
    {
        var kept = Kept(sourcePlacement.Rotation);
        var scene = engine.Scene;
        if (
            !ModObjects.HasCrossingPads(source.Structure)
            || sourcePlacement.Position.Length != 3
            || sourcePlacement.Rotation.Length != 4
            || (scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks) is not { } tracks
            || ModObjects.PadScene(scene) is not { } pads
        )
            return kept;
        object holder;
        IReadOnlyList<object> parts;
        CrossingCopyPads standing;
        try
        {
            holder = engine.ResolveUnique(source);
            parts = pads.PartMarkers(holder);
            standing = CrossingCopyPads.At(pads, holder, parts, sourcePlacement);
        }
        catch (InvalidOperationException)
        {
            return kept;
        }
        if (standing.Reference is not { } index || TrackAt(tracks, standing.Positions[index]) is not { } track)
            return kept;
        return new DuplicatePlacement(
            kept.rotation,
            new ReferencePad(
                tracks,
                pads,
                holder,
                parts[index],
                track.Heading,
                Minus(standing.Positions[index], track.Position)
            )
        );
    }

    public Placement At(double[] point)
    {
        if (reference == null || point.Length != 3 || TrackAt(reference.Tracks, point) is not { } track)
            return new Placement(point.ToArray(), rotation.ToArray());
        var half = SmallerTurn(track.Heading - reference.Heading) / 2;
        var turn = new[] { 0, Math.Sin(half), 0, Math.Cos(half) };
        var turned = QuaternionMath.Normalize(QuaternionMath.Multiply(turn, rotation));
        var pad = Plus(track.Position, QuaternionMath.Rotate(turn, reference.FromTrack));
        double[] fromRoot;
        try
        {
            fromRoot = reference.Pads.PlacedPadPosition(
                reference.Holder,
                reference.Pad,
                new Placement(new double[3], turned)
            );
        }
        catch (InvalidOperationException)
        {
            return new Placement(point.ToArray(), rotation.ToArray());
        }
        return new Placement(Minus(pad, fromRoot), turned);
    }

    static (double[] Position, double Heading)? TrackAt(ITrackPoseScene tracks, double[] point)
    {
        TrackPose pose;
        try
        {
            if (tracks.TrackAt(point) is not { } location)
                return null;
            pose = tracks.TrackPose(FollowAnchor.At(location));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        if (
            pose.Position is not { Length: 3 } position
            || pose.Rotation is not { Length: 4 } turn
            || QuaternionMath.Length(turn) == 0
        )
            return null;
        var along = QuaternionMath.Rotate(QuaternionMath.Normalize(turn), Forward);
        return Math.Abs(along[0]) + Math.Abs(along[2]) == 0 ? null : (position, Math.Atan2(along[0], along[2]));
    }

    static double SmallerTurn(double angle)
    {
        angle = Math.IEEERemainder(angle, 2 * Math.PI);
        if (angle > Math.PI / 2)
            return angle - Math.PI;
        if (angle <= -Math.PI / 2)
            return angle + Math.PI;
        return angle;
    }

    static double[] Plus(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };

    static double[] Minus(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
}
