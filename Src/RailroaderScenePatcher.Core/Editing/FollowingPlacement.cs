// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class FollowAnchor
{
    FollowAnchor(TrackLocation? location, string? node)
    {
        Location = location;
        Node = node;
    }

    public static FollowAnchor At(TrackLocation location) =>
        new FollowAnchor(location ?? throw new ArgumentNullException(nameof(location)), null);

    public static FollowAnchor Endpoint(string node)
    {
        if (String.IsNullOrWhiteSpace(node))
            throw new ArgumentException("A track node needs a node ID", nameof(node));
        return new FollowAnchor(null, node);
    }

    public TrackLocation? Location { get; }
    public string? Node { get; }

    internal static bool Same(FollowAnchor? a, FollowAnchor? b) =>
        a == null ? b == null : b != null && a.Node == b.Node && TrackLocation.Same(a.Location, b.Location);

    public override string ToString() => Node != null ? "node:" + Node : Location?.ToString() ?? "";

    public string Display => Node != null ? "node " + Node : Location?.Display ?? "";
}

public sealed class TrackPose
{
    public TrackPose(double[] position, double[] rotation)
    {
        Position = position;
        Rotation = rotation;
    }

    public double[] Position { get; }
    public double[] Rotation { get; }
}

public sealed class FollowingPlacement
{
    internal static SelectionIdentity? Followed(FollowingPlacement? following) =>
        following?.Anchor.Node is string node ? SelectionIdentity.Graph(SelectionKind.TrackNode, node)
        : following?.Anchor.Location is { } location
            ? SelectionIdentity.Graph(SelectionKind.TrackSegment, location.Segment)
        : null;

    internal const string LastPlaceMember = "lastPlace";

    public FollowingPlacement(FollowAnchor anchor, double[] offset, double[] rotation, Placement? lastPlace = null)
    {
        Anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
        Offset = offset;
        Rotation = rotation;
        if (lastPlace != null)
            LastPlace = new Placement(lastPlace.Position, lastPlace.Rotation) { Following = this };
    }

    public FollowAnchor Anchor { get; }
    public double[] Offset { get; }
    public double[] Rotation { get; }
    public Placement? LastPlace { get; }

    public Placement Evaluate(TrackPose track)
    {
        if (
            track?.Position == null
            || track.Rotation == null
            || track.Position.Length != 3
            || track.Rotation.Length != 4
            || track.Position.Concat(track.Rotation).Any(v => Double.IsNaN(v) || Double.IsInfinity(v))
            || QuaternionMath.Length(track.Rotation) == 0
        )
            throw new InvalidOperationException(
                "Followed track " + Anchor.Display + " has an invalid position or rotation"
            );
        var frame = QuaternionMath.Normalize(track.Rotation);
        var turned = QuaternionMath.Rotate(frame, Offset);
        var position = new[]
        {
            track.Position[0] + turned[0],
            track.Position[1] + turned[1],
            track.Position[2] + turned[2],
        };
        return new Placement(position, QuaternionMath.Normalize(QuaternionMath.Multiply(frame, Rotation)))
        {
            Following = this,
        };
    }

    public static FollowingPlacement Relative(
        FollowAnchor anchor,
        TrackPose track,
        double[] position,
        double[] rotation
    )
    {
        if (track?.Position == null || track.Rotation == null || QuaternionMath.Length(track.Rotation) == 0)
            throw new InvalidOperationException(
                "Followed track " + anchor.Display + " has an invalid position or rotation"
            );
        var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(track.Rotation));
        var offset = QuaternionMath.Rotate(
            inverse,
            new[] { position[0] - track.Position[0], position[1] - track.Position[1], position[2] - track.Position[2] }
        );
        return new FollowingPlacement(
            anchor,
            offset,
            QuaternionMath.Normalize(QuaternionMath.Multiply(inverse, rotation)),
            new Placement(position, rotation)
        );
    }

    internal static bool Same(FollowingPlacement a, FollowingPlacement b) =>
        a == null
            ? b == null
            : b != null
                && FollowAnchor.Same(a.Anchor, b.Anchor)
                && a.Offset.SequenceEqual(b.Offset)
                && a.Rotation.SequenceEqual(b.Rotation);
}

public interface ITrackPoseScene
{
    bool HasTrackGraph { get; }
    IReadOnlyList<double> SegmentLengths(string segment);
    bool HasNode(string node);
    TrackPose TrackPose(FollowAnchor anchor);
    TrackLocation? TrackAt(double[] position);
    SegmentBuild? BuildOf(string segment);
}

public interface INativeObjectScene
{
    IReadOnlyList<(string Name, string Kind)> Linkable { get; }
    string? Selected { get; }
    bool Has(string name);
    bool Lacks(string name);
    object? Find(string name);
}

internal static class QuaternionMath
{
    internal static double Length(IReadOnlyList<double> q) =>
        Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);

    internal static double[] Normalize(IReadOnlyList<double> q)
    {
        var l = Length(q);
        return new[] { q[0] / l, q[1] / l, q[2] / l, q[3] / l };
    }

    internal static double[] Conjugate(IReadOnlyList<double> q) => new[] { -q[0], -q[1], -q[2], q[3] };

    internal static double[] Multiply(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        new[]
        {
            a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
            a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
            a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
            a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
        };

    internal static double[] Rotate(IReadOnlyList<double> q, IReadOnlyList<double> v)
    {
        var r = Multiply(Multiply(q, new[] { v[0], v[1], v[2], 0 }), Conjugate(q));
        return new[] { r[0], r[1], r[2] };
    }
}
