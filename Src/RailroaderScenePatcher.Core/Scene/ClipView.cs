// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class ClipView
{
    readonly double xx,
        xy,
        xz,
        xw,
        yx,
        yy,
        yz,
        yw,
        zx,
        zy,
        zz,
        zw,
        wx,
        wy,
        wz,
        ww;
    readonly double[] slopes = new double[WorldRibbonGeometry.Planes];

    public ClipView(IReadOnlyList<double> rows, ScreenRect viewport)
    {
        if (rows == null || rows.Count != 16)
            throw new ArgumentException("A clip matrix has 16 values in rows of four", nameof(rows));
        (xx, xy, xz, xw) = (rows[0], rows[1], rows[2], rows[3]);
        (yx, yy, yz, yw) = (rows[4], rows[5], rows[6], rows[7]);
        (zx, zy, zz, zw) = (rows[8], rows[9], rows[10], rows[11]);
        (wx, wy, wz, ww) = (rows[12], rows[13], rows[14], rows[15]);
        Viewport = viewport;
        ClipPoint x = new ClipPoint(xx, yx, zx, wx),
            y = new ClipPoint(xy, yy, zy, wy),
            z = new ClipPoint(xz, yz, zz, wz);
        for (var plane = 0; plane < slopes.Length; plane++)
        {
            double a = WorldRibbonGeometry.Distance(x, plane),
                b = WorldRibbonGeometry.Distance(y, plane),
                c = WorldRibbonGeometry.Distance(z, plane);
            slopes[plane] = Math.Sqrt(a * a + b * b + c * c);
        }
    }

    public ScreenRect Viewport { get; }

    public ClipPoint Clip(WorldPoint p) =>
        new ClipPoint(
            xx * p.X + xy * p.Y + xz * p.Z + xw,
            yx * p.X + yy * p.Y + yz * p.Z + yw,
            zx * p.X + zy * p.Y + zz * p.Z + zw,
            wx * p.X + wy * p.Y + wz * p.Z + ww
        );

    public bool Outside(WorldPoint center, double radius, double screenMargin)
    {
        var p = Clip(center);
        if (!WorldRibbonGeometry.Valid(p))
            return false;
        var depth = p.W + Math.Sqrt(wx * wx + wy * wy + wz * wz) * radius;
        var margin = Math.Max(depth, 0) * 2 * screenMargin / Math.Min(Viewport.Width, Viewport.Height);
        for (var plane = 0; plane < slopes.Length; plane++)
            if (WorldRibbonGeometry.Distance(p, plane) < -Reach(plane, radius) - margin)
                return true;
        return false;
    }

    internal double Reach(int plane, double distance) => slopes[plane] * distance;
}
