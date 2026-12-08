// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Scene {
    // What a helper marker's icon shows. Order is the cell order in the icon sheet.
    public enum HelperIcon { Generic, SpawnPoint, CrossingBell, LightOnly }

    // The patcher's own line-drawn helper marker icons: which icon an invisible object gets, the icon sheet, and where an icon shows.
    // Like the station map icon, each icon is a sheet cell of its own width, shown at a fixed screen height centred on the
    // object's position. The object's square marker sits in the empty middle of every drawing and stands for the object
    // itself, so both stay readable.
    public static class HelperIcons {
        // Screen height of every icon; the square marker plus its margin fits in the empty middle.
        public const double Height = 56;
        // Drawing units per icon height; one unit is one screen pixel at Height.
        const double Units = Height;
        const double Line = 1.4, Halo = 1.3, HaloAlpha = .8;
        // Empty texture pixels around every cell.
        const int Pad = 4;

        // The icon an invisible object shows, or the generic icon. Spawn points and crossing bells go by family;
        // a light-only object is one with a light and no collider that frames it.
        public static HelperIcon For(string family, bool light, bool framedColliders) {
            var byFamily = ForFamily(family);
            if (byFamily.HasValue) return byFamily.Value;
            return light && !framedColliders ? HelperIcon.LightOnly : HelperIcon.Generic;
        }

        // The icon a family always shows without reading the object, for objects too far away to measure.
        public static HelperIcon? ForFamily(string family) {
            if (family == SpawnPoints.Family) return HelperIcon.SpawnPoint;
            if (family == ExistingEquipmentScene.BellFamily) return HelperIcon.CrossingBell;
            return null;
        }

        // Width over height of an icon's drawing.
        public static double Aspect(HelperIcon icon) => HelperIconArt.Of(icon).Width / Units;

        // Screen rectangle of an icon centred on (x, y), the same placement as the station map icon.
        public static ScreenRect Place(HelperIcon icon, double x, double y) => StationMapIconRules.Centered(x, y, Height, Aspect(icon));

        // RGBA32 sheet of every icon side by side, bottom row first as Unity textures expect; white lines with a dark halo,
        // like the station map icon. scale is texture pixels per screen pixel at Height. cells receives each icon's u range
        // in the sheet, by HelperIcon order.
        public static byte[] Sheet(int scale, out int width, out int height, out double[] cells) {
            if (scale < 1) throw new ArgumentOutOfRangeException(nameof(scale));
            var icons = (HelperIcon[])Enum.GetValues(typeof(HelperIcon));
            height = (int)Math.Ceiling(Units * scale) + 2 * Pad;
            var lefts = new int[icons.Length];
            width = Pad;
            foreach (var icon in icons) {
                lefts[(int)icon] = width;
                width += (int)Math.Ceiling(HelperIconArt.Of(icon).Width * scale) + 2 * Pad;
            }
            var canvas = new Canvas(new byte[width * height * 4], width, height, scale);
            cells = new double[icons.Length * 2];
            foreach (var icon in icons) {
                var art = HelperIconArt.Of(icon);
                var left = lefts[(int)icon] + Pad;
                var cellWidth = (int)Math.Ceiling(art.Width * scale);
                cells[2 * (int)icon] = (double)left / width;
                cells[2 * (int)icon + 1] = (double)(left + cellWidth) / width;
                DrawCell(canvas, art, left, cellWidth);
            }
            return canvas.Pixels;
        }

        static void DrawCell(Canvas canvas, HelperIconArt art, int left, int cellWidth) {
            var scale = canvas.Scale;
            var cellHeight = (int)Math.Ceiling(Units * scale);
            for (var row = 0; row < cellHeight; row++) {
                for (var column = 0; column < cellWidth; column++) {
                    // Drawing units with the origin at the cell centre and y down.
                    var x = (column + .5) / scale - art.Width / 2;
                    var y = (row + .5) / scale - Units / 2;
                    canvas.Paint(left + column, Pad + row, art.Distance(x, y));
                }
            }
        }

        // How much of a pixel lies inside, from its signed distance inside an edge and the half pixel size.
        static double Cover(double inside, double edge) => Math.Max(0, Math.Min(1, (inside + edge) / (2 * edge)));

        // The sheet's pixels with their size and scale.
        readonly struct Canvas {
            internal Canvas(byte[] pixels, int width, int height, int scale) {
                Pixels = pixels;
                Width = width;
                Height = height;
                Scale = scale;
            }

            internal byte[] Pixels { get; }
            internal int Width { get; }
            internal int Height { get; }
            internal int Scale { get; }

            // Paints the pixel at column x and row y from the top, distance d in drawing units from the nearest line.
            internal void Paint(int x, int y, double d) {
                var edge = .5 / Scale;
                var core = Cover(Line - d, edge);
                var halo = Cover(Line + Halo - d, edge) * HaloAlpha;
                var alpha = Math.Max(core, halo);
                if (alpha <= 0) return;
                var light = core / alpha;
                var at = ((Height - 1 - y) * Width + x) * 4;
                var tone = (byte)Math.Round(255 * (light + (1 - light) * .08));
                Pixels[at] = tone;
                Pixels[at + 1] = tone;
                Pixels[at + 2] = tone;
                Pixels[at + 3] = (byte)Math.Round(255 * alpha);
            }
        }
    }

    // One helper icon's line drawing, in units around the icon centre (y down), inside its cell with its halo;
    // no line crosses the square marker.
    internal sealed class HelperIconArt {
        // Half the empty middle each drawing keeps around the square marker (marker 24 px, margin 4 px).
        const double Clear = MarkerShapes.MarkerSize / 2 + MarkerShapes.MarkerMargin;

        // Spawn point: a standing figure whose body is the square marker, with its head, shoulders and arms around it and its legs below.
        static readonly HelperIconArt SpawnPoint = new HelperIconArt(40,
            Circle(0, -21, 3.8, 20),
            Path(P(-17, 2), P(-17, -11), P(-13, -15.5), P(13, -15.5), P(17, -11), P(17, 2)),
            Path(P(-6, 15), P(-10, 24.5)),
            Path(P(6, 15), P(10, 24.5)));

        // Crossing bell: a dome bell with its crown on top, its rim below the marker and its clapper under the rim.
        static readonly HelperIconArt CrossingBell = new HelperIconArt(52,
            Path(P(-3, -20.5), P(-3, -24), P(3, -24), P(3, -20.5)),
            Path(P(-21, 14.5), P(-19, 11), P(-18, 5), P(-17.5, -5), P(-15, -12.5), P(-9, -18.5), P(0, -20.5),
                P(9, -18.5), P(15, -12.5), P(17.5, -5), P(18, 5), P(19, 11), P(21, 14.5)),
            Path(P(-23, 14.5), P(23, 14.5)),
            Circle(0, 21, 3, 16));

        // Light-only object: eight rays around the square marker, as a lamp that shines.
        static readonly HelperIconArt LightOnly = new HelperIconArt(56, Rays(8, Clear + 3, 25.3));

        // Generic: four corner brackets, as a viewfinder around something you can't see.
        static readonly HelperIconArt Generic = new HelperIconArt(48, Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1));

        HelperIconArt(double width, params ScreenPoint[][] strokes) {
            Width = width;
            Strokes = strokes;
        }

        internal double Width { get; }
        internal IReadOnlyList<ScreenPoint[]> Strokes { get; }

        internal static HelperIconArt Of(HelperIcon icon) => icon switch {
            HelperIcon.SpawnPoint => SpawnPoint,
            HelperIcon.CrossingBell => CrossingBell,
            HelperIcon.LightOnly => LightOnly,
            _ => Generic,
        };

        // Distance from (x, y) to the nearest line of the drawing.
        internal double Distance(double x, double y) {
            var best = Double.PositiveInfinity;
            foreach (var stroke in Strokes) {
                for (var i = 1; i < stroke.Length; i++) best = Math.Min(best, SegmentDistance(stroke[i - 1], stroke[i], x, y));
            }
            return best;
        }

        static double SegmentDistance(ScreenPoint a, ScreenPoint b, double x, double y) {
            double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
            var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / length));
            double px = a.X + t * dx - x, py = a.Y + t * dy - y;
            return Math.Sqrt(px * px + py * py);
        }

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
}
