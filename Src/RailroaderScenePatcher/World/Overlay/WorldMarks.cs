// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.World.Overlay;

internal static class WorldMarks {
    internal enum WorldMark { Inspected, Marker, CandidateHover, CandidateSelected, Relation, RelationHover, Broken }

    internal const float WorldFill = .22f;
    internal const double TrackMarkerDistance = 500;

    internal static float[] WorldColor(WorldMark mark) {
        switch (mark) {
            case WorldMark.Inspected: return new[] { 1f, .8f, 0f };
            case WorldMark.CandidateHover: return new[] { .1f, .6f, 1f };
            case WorldMark.CandidateSelected: return new[] { .3f, .8f, 1f };
            case WorldMark.Relation: return new[] { .498f, .722f, .42f };
            case WorldMark.RelationHover: return new[] { .3f, .78f, .2f };
            case WorldMark.Broken: return new[] { 1f, .502f, .502f };
            default: return new[] { .8156863f, .7950737f, .746353f };
        }
    }

    internal static WorldMark CandidateMark(bool clicked, bool hovered) =>
        clicked ? WorldMark.CandidateSelected : hovered ? WorldMark.CandidateHover : WorldMark.Marker;
    internal static WorldMark RelationMark(bool hovered) => hovered ? WorldMark.RelationHover : WorldMark.Relation;
    internal static bool ShowsMarker(bool track, double distance, bool hoveredOrClicked) => hoveredOrClicked || !track || distance <= TrackMarkerDistance;
    internal static int DrawRank(bool detailed, bool strong) => strong ? 2 : detailed ? 1 : 0;
}
