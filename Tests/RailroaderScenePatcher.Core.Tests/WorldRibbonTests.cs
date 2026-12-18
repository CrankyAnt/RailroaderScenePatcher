// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

static class WorldRibbonTests {
    internal static void Run() {
        ObliqueViewsKeepTheRibbonOnTheTrack();
        Console.WriteLine("PASS: route strokes and track ribbons cover the track and stay on it in oblique views, "
            + "also with track behind the camera");
    }

    const double Width = 2560, Height = 1440, FieldOfView = 60, Pitch = 35, Distance = 60, Near = 0.3, Far = 5000;
    const double Stroke = 3, Ribbon = 1.5, Minimum = 2;

    static void ObliqueViewsKeepTheRibbonOnTheTrack() {
        foreach (var yaw in new[] { 45.0, 135.0, 225.0, 315.0 })
            foreach (var across in new[] { 0.0, 20.0 })
                foreach (var ribbon in new[] { false, true }) {
                    var name = (ribbon ? "ribbon" : "stroke") + ", camera yaw " + yaw + ", track " + across + " degrees from the view";
                    var camera = new ObliqueCamera(yaw);
                    var track = camera.Track(across);
                    var drawn = ribbon ? WorldRibbonGeometry.ProjectPath(track, Ribbon, camera.Project, camera.Viewport, Minimum).Ribbon
                        : WorldRibbonGeometry.ProjectPathStroke(track, camera.Project, camera.Viewport, Stroke);
                    var expected = camera.Expected(track, ribbon);
                    var onScreen = drawn.SelectMany(t => new[] { t.A, t.B, t.C })
                        .Where(v => v.X >= 0 && v.X <= Width && v.Y >= 0 && v.Y <= Height).ToArray();
                    var worst = onScreen.Max(v => expected.Min(e => Length(e.X - v.X, e.Y - v.Y) - e.Reach));
                    Assert(onScreen.Length > 0 && worst <= 1, name + ": every drawn point lies on the projected track, worst excess "
                        + worst.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " px");
                    var shown = new ProjectedWorldRibbonProbe(drawn);
                    var missed = expected.Count(e => e.X >= 2 && e.X <= Width - 2 && e.Y >= 2 && e.Y <= Height - 2
                        && !shown.Contains(e.X, e.Y));
                    Assert(missed == 0, name + ": the drawing covers the visible track, missed points " + missed);
                }
    }

    static double Length(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    sealed class ProjectedWorldRibbonProbe(IReadOnlyList<ScreenTriangle> triangles) {
        internal bool Contains(double x, double y) => triangles.Any(t => {
            double a = Side(t.A, t.B, x, y), b = Side(t.B, t.C, x, y), c = Side(t.C, t.A, x, y);
            return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);
        });
        static double Side(ScreenPoint a, ScreenPoint b, double x, double y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
    }

    sealed class ObliqueCamera {
        readonly double[] eye, forward, right, up, target = { 5000.0, 10, -3000 };
        readonly double focal = 1 / Math.Tan(FieldOfView * Math.PI / 360);
        readonly float[,] toClip = new float[4, 4];
        internal ScreenRect Viewport { get; } = ScreenRect.FromEdges(0, 0, (float)Width, (float)Height);

        internal ObliqueCamera(double yaw) {
            double y = yaw * Math.PI / 180, p = Pitch * Math.PI / 180;
            forward = new[] { Math.Sin(y) * Math.Cos(p), -Math.Sin(p), Math.Cos(y) * Math.Cos(p) };
            eye = Enumerable.Range(0, 3).Select(i => target[i] - forward[i] * Distance).ToArray();
            right = Normal(Cross(new[] { 0.0, 1, 0 }, forward));
            up = Cross(forward, right);
            double[,] view = {
                { right[0], right[1], right[2], -Dot(right, eye) }, { up[0], up[1], up[2], -Dot(up, eye) },
                { -forward[0], -forward[1], -forward[2], Dot(forward, eye) }, { 0, 0, 0, 1 } };
            double[,] projection = {
                { focal * Height / Width, 0, 0, 0 }, { 0, focal, 0, 0 },
                { 0, 0, (Far + Near) / (Near - Far), 2 * Far * Near / (Near - Far) }, { 0, 0, -1, 0 } };
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++) toClip[i, j] = (float)Enumerable.Range(0, 4).Sum(k => projection[i, k] * view[k, j]);
        }

        internal ClipPoint Project(WorldPoint point) {
            float x = (float)point.X, y = (float)point.Y, z = (float)point.Z;
            float Row(int r) => toClip[r, 0] * x + toClip[r, 1] * y + toClip[r, 2] * z + toClip[r, 3];
            return new ClipPoint(Row(0), Row(1), Row(2), Row(3));
        }

        internal WorldPoint[] Track(double across) {
            var level = Normal(new[] { forward[0], 0, forward[2] });
            var a = across * Math.PI / 180;
            double dx = level[0] * Math.Cos(a) - level[2] * Math.Sin(a), dz = level[0] * Math.Sin(a) + level[2] * Math.Cos(a);
            return Enumerable.Range(0, 81).Select(i => -200.0 + 10 * i)
                .Select(s => new WorldPoint(target[0] + dx * s, target[1], target[2] + dz * s)).ToArray();
        }

        internal List<(double X, double Y, double Reach)> Expected(WorldPoint[] track, bool ribbon) {
            var expected = new List<(double, double, double)>();
            for (var i = 0; i + 1 < track.Length; i++)
                for (var t = 0.0; t < 1; t += 0.025) {
                    double[] p = {
                        track[i].X + (track[i + 1].X - track[i].X) * t, track[i].Y, track[i].Z + (track[i + 1].Z - track[i].Z) * t };
                    var offset = new[] { p[0] - eye[0], p[1] - eye[1], p[2] - eye[2] };
                    var depth = Dot(offset, forward);
                    if (depth <= Near) continue;
                    var x = Width / 2 + Dot(offset, right) / depth * focal * Height / 2;
                    var y = Height / 2 - Dot(offset, up) / depth * focal * Height / 2;
                    var reach = (ribbon ? 2 * Ribbon * focal * Height / 2 / depth + Minimum : Stroke) * Math.Sqrt(2);
                    expected.Add((x, y, reach));
                }
            return expected;
        }

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        static double[] Normal(double[] a) {
            var length = Math.Sqrt(Dot(a, a));
            return new[] { a[0] / length, a[1] / length, a[2] / length };
        }
    }
}
