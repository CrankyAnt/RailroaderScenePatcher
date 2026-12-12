// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Scene;

/// <summary>What a helper marker's icon shows; the order is the cell order in the icon sheet.</summary>
public enum HelperIcon { Generic, SpawnPoint, CrossingBell, LightOnly }

/// <summary>
/// The patcher's line-drawn helper marker icons: which icon an invisible object gets, the drawings, and where an icon shows.
/// Like the station map icon, each icon is a sheet cell of its own width, shown at a fixed screen height centred on the
/// object's position. The object's square marker sits in the empty middle of every drawing.
/// </summary>
public static class HelperIcons {
    /// <summary>The screen height of every icon; the square marker and its margin fit in the empty middle.</summary>
    public const double Height = 56;
    const double Units = Height;
    const double Clear = ObjectMarkingGeometry.MarkerSize / 2 + ObjectMarkingGeometry.MarkerMargin;
    const double Line = 1.4, Halo = 1.3, HaloAlpha = .8;

    /// <summary>The icon an invisible object shows. Spawn points and crossing bells go by family; a light-only object has a light and no collider that frames it.</summary>
    public static HelperIcon For(string family, bool light, bool framedColliders) =>
        family == SpawnPoints.Family ? HelperIcon.SpawnPoint
        : family == ExistingEquipmentScene.BellFamily ? HelperIcon.CrossingBell
        : light && !framedColliders ? HelperIcon.LightOnly
        : HelperIcon.Generic;

    /// <summary>The icon a family always shows without reading the object, for objects too far away to measure.</summary>
    public static HelperIcon? ForFamily(string family) =>
        family == SpawnPoints.Family ? HelperIcon.SpawnPoint : family == ExistingEquipmentScene.BellFamily ? HelperIcon.CrossingBell : (HelperIcon?)null;

    /// <summary>The width over the height of an icon's drawing.</summary>
    public static double Aspect(HelperIcon icon) => Art(icon).Width / Units;

    /// <summary>The screen rectangle of an icon centred on (x, y), placed like the station map icon.</summary>
    public static ScreenRect Place(HelperIcon icon, double x, double y) => StationMapIconRules.Centered(x, y, Height, Aspect(icon));

    /// <summary>
    /// Draws an RGBA32 sheet of every icon side by side, bottom row first as Unity textures expect, in white lines with a dark halo.
    /// <paramref name="scale"/> is texture pixels per screen pixel at <see cref="Height"/>; <paramref name="cells"/> receives each
    /// icon's u range in the sheet, in <see cref="HelperIcon"/> order.
    /// </summary>
    public static byte[] Sheet(int scale, out int width, out int height, out double[] cells) {
        if (scale < 1) throw new ArgumentOutOfRangeException(nameof(scale));
        const int Pad = 4;
        var icons = (HelperIcon[])Enum.GetValues(typeof(HelperIcon));
        height = (int)Math.Ceiling(Units * scale) + 2 * Pad;
        var lefts = new int[icons.Length];
        width = Pad;
        foreach (var icon in icons) { lefts[(int)icon] = width; width += (int)Math.Ceiling(Art(icon).Width * scale) + 2 * Pad; }
        var pixels = new byte[width * height * 4];
        cells = new double[icons.Length * 2];
        foreach (var icon in icons) {
            var art = Art(icon);
            int left = lefts[(int)icon] + Pad, cellWidth = (int)Math.Ceiling(art.Width * scale), cellHeight = (int)Math.Ceiling(Units * scale);
            cells[2 * (int)icon] = (double)left / width;
            cells[2 * (int)icon + 1] = (double)(left + cellWidth) / width;
            for (var row = 0; row < cellHeight; row++)
                for (var column = 0; column < cellWidth; column++) {
                    double x = (column + .5) / scale - art.Width / 2, y = (row + .5) / scale - Units / 2;
                    var d = Distance(art.Strokes, x, y);
                    double edge = .5 / scale, core = Cover(Line - d, edge), halo = Cover(Line + Halo - d, edge) * HaloAlpha;
                    var alpha = Math.Max(core, halo);
                    if (alpha <= 0) continue;
                    var light = core / alpha;
                    var at = (((height - 1 - (Pad + row)) * width) + left + column) * 4;
                    byte tone = (byte)Math.Round(255 * (light + (1 - light) * .08));
                    pixels[at] = tone; pixels[at + 1] = tone; pixels[at + 2] = tone; pixels[at + 3] = (byte)Math.Round(255 * alpha);
                }
        }
        return pixels;
    }

    static double Cover(double inside, double edge) => Math.Max(0, Math.Min(1, (inside + edge) / (2 * edge)));

    static double Distance(IReadOnlyList<ScreenPoint[]> strokes, double x, double y) {
        var best = Double.PositiveInfinity;
        foreach (var stroke in strokes)
            for (var i = 1; i < stroke.Length; i++) best = Math.Min(best, SegmentDistance(stroke[i - 1], stroke[i], x, y));
        return best;
    }

    static double SegmentDistance(ScreenPoint a, ScreenPoint b, double x, double y) {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / length));
        double px = a.X + t * dx - x, py = a.Y + t * dy - y;
        return Math.Sqrt(px * px + py * py);
    }

    sealed class Drawing {
        internal Drawing(double width, params ScreenPoint[][] strokes) { Width = width; Strokes = strokes; }
        internal double Width { get; }
        internal IReadOnlyList<ScreenPoint[]> Strokes { get; }
    }

    static Drawing Art(HelperIcon icon) {
        switch (icon) {
            case HelperIcon.SpawnPoint: return SpawnPointArt;
            case HelperIcon.CrossingBell: return CrossingBellArt;
            case HelperIcon.LightOnly: return LightOnlyArt;
            default: return GenericArt;
        }
    }

    static readonly Drawing SpawnPointArt = new Drawing(40,
        Circle(0, -21, 3.8, 20),
        Path(P(-17, 2), P(-17, -11), P(-13, -15.5), P(13, -15.5), P(17, -11), P(17, 2)),
        Path(P(-6, 15), P(-10, 24.5)),
        Path(P(6, 15), P(10, 24.5)));
    static readonly Drawing CrossingBellArt = new Drawing(52,
        Path(P(-3, -20.5), P(-3, -24), P(3, -24), P(3, -20.5)),
        Path(P(-21, 14.5), P(-19, 11), P(-18, 5), P(-17.5, -5), P(-15, -12.5), P(-9, -18.5), P(0, -20.5), P(9, -18.5), P(15, -12.5), P(17.5, -5), P(18, 5), P(19, 11), P(21, 14.5)),
        Path(P(-23, 14.5), P(23, 14.5)),
        Circle(0, 21, 3, 16));
    static readonly Drawing LightOnlyArt = new Drawing(56, Rays(8, Clear + 3, 25.3));
    static readonly Drawing GenericArt = new Drawing(48, Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1));

    static ScreenPoint P(double x, double y) => new ScreenPoint(x, y);
    static ScreenPoint[] Path(params ScreenPoint[] points) => points;
    static ScreenPoint[] Circle(double x, double y, double radius, int segments) {
        var points = new ScreenPoint[segments + 1];
        for (var i = 0; i <= segments; i++) {
            var angle = 2 * Math.PI * i / segments;
            points[i] = new ScreenPoint(x + radius * Math.Cos(angle), y + radius * Math.Sin(angle));
        }
        return points;
    }
    static ScreenPoint[][] Rays(int count, double inner, double outer) {
        var strokes = new ScreenPoint[count][];
        for (var i = 0; i < count; i++) {
            var angle = 2 * Math.PI * i / count;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            strokes[i] = new[] { new ScreenPoint(inner * cos, inner * sin), new ScreenPoint(outer * cos, outer * sin) };
        }
        return strokes;
    }
    static ScreenPoint[] Corner(int sx, int sy) {
        const double Edge = 21, Arm = 9;
        return new[] { P(sx * Edge, sy * (Edge - Arm)), P(sx * Edge, sy * Edge), P(sx * (Edge - Arm), sy * Edge) };
    }
}
