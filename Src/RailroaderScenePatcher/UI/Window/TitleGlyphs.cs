// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Draws the title bar's Reset layout, Session details and window mode glyphs.
    internal static class TitleGlyphs {
        const int Size = 56;
        const int Samples = 3;

        const float ArcRadius = 22f;
        const float ArcHalfStroke = 4f;
        const float ArcFromDegrees = 70f;
        const float ArcToDegrees = 330f;
        static readonly Vector2 ArcCentre = new Vector2(27, 28);

        // An open circular arrow.
        internal static Sprite Reset(out Texture2D texture) {
            var end = ArcToDegrees * Mathf.Deg2Rad;
            var normal = new Vector2(Mathf.Cos(end), Mathf.Sin(end));
            var tangent = new Vector2(-normal.y, normal.x);
            var arcEnd = ArcCentre + normal * ArcRadius;
            var tip = arcEnd + tangent * 15f;
            var outer = arcEnd + normal * 10f;
            var inner = arcEnd - normal * 12f;
            bool Covers(Vector2 point) => OnArc(point) || InTriangle(point, tip, outer, inner);
            return GlyphRenderer.DrawSquare("CrankyAnt Scene Patcher reset glyph", Size, Samples, Covers, out texture);
        }

        // A framed sheet with two lines of text.
        internal static Sprite Details(out Texture2D texture) =>
            GlyphRenderer.DrawSquare("CrankyAnt Scene Patcher details glyph", Size, Samples, OnDetailsSheet, out texture);

        // Four corner brackets: they point inwards for the switch to the compact window, outwards for the way back.
        internal static Sprite Mode(bool toCompact, out Texture2D texture) {
            const float stroke = 8;
            const float outwardArm = 22;
            const float inwardElbow = 24;
            bool Covers(Vector2 point) {
                var u = Mathf.Min(point.x, Size - point.x);
                var v = Mathf.Min(point.y, Size - point.y);
                if (!toCompact) return (u <= stroke && v <= outwardArm) || (v <= stroke && u <= outwardArm);
                var onUpright = u >= inwardElbow - stroke && u <= inwardElbow && v <= inwardElbow;
                var onLevel = v >= inwardElbow - stroke && v <= inwardElbow && u <= inwardElbow;
                return onUpright || onLevel;
            }
            var name = toCompact ? "CrankyAnt Scene Patcher compact glyph" : "CrankyAnt Scene Patcher full window glyph";
            return GlyphRenderer.DrawSquare(name, Size, Samples, Covers, out texture);
        }

        static bool OnArc(Vector2 point) {
            var offset = point - ArcCentre;
            var angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
            if (angle < 0) angle += 360f;
            var onStroke = Mathf.Abs(offset.magnitude - ArcRadius) <= ArcHalfStroke;
            return onStroke && angle >= ArcFromDegrees && angle <= ArcToDegrees;
        }

        static bool InTriangle(Vector2 point, Vector2 a, Vector2 b, Vector2 c) {
            var side1 = Side(point, a, b);
            var side2 = Side(point, b, c);
            var side3 = Side(point, c, a);
            var anyNegative = side1 < 0 || side2 < 0 || side3 < 0;
            var anyPositive = side1 > 0 || side2 > 0 || side3 > 0;
            return !(anyNegative && anyPositive);
        }

        // Positive on one side of the line through q and r, negative on the other.
        static float Side(Vector2 p, Vector2 q, Vector2 r) => (p.x - r.x) * (q.y - r.y) - (q.x - r.x) * (p.y - r.y);

        static bool OnDetailsSheet(Vector2 point) {
            var x = point.x;
            var y = point.y;
            var inside = x >= 1 && x <= 55 && y >= 0 && y <= 56;
            var hollow = x >= 9 && x <= 47 && y >= 8 && y <= 48;
            if (inside && !hollow) return true;
            var onFirstLine = y >= 16 && y <= 23;
            var onSecondLine = y >= 33 && y <= 40;
            return x >= 16 && x <= 40 && (onFirstLine || onSecondLine);
        }
    }
}
