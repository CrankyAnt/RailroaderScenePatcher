// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class EnteredEditValuesTests
{
    static readonly string[] DisplayedPlacementFields = { "1,235", "-2", "3", "10", "20", "30" };
    static readonly string[] TurnedPlacementFields = { "4", "5", "6", "11", "20", "30" };
    static readonly string[] ShortPlacementFields = { "1" };
    static readonly string[] NonfinitePlacementFields = { "NaN", "-2", "3", "10", "20", "30" };
    static readonly string[] PaddedTrackLocationFields = { " segment-42 ", " B ", "12,75" };
    static readonly string[] PointPlacementFields = { "602.54", "-2", "3", "10", "20", "30" };
    static readonly string[] PointTrackLocationFields = { "segment-42", "b", "12.75" };
    static readonly string[] UnknownEndTrackLocationFields = { "s", "c", "1" };
    static readonly string[] InfiniteTrackLocationFields = { "s", "a", "Infinity" };
    static readonly string[] BlankSegmentTrackLocationFields = { " ", "a", "1" };

    internal static void Run()
    {
        TypedTextBecomesTheSavedValue();
    }

    static void TypedTextBecomesTheSavedValue()
    {
        var own = new[] { 1.23456, -2.0, 3.0, 10.0, 20.0, 30.0 };
        var rotation = new[] { 0.1, 0.2, 0.3, 0.9 };
        double[] Turn(double x, double y, double z) =>
            x == 11 && y == 20 && z == 30 ? new[] { 0.5, 0.5, 0.5, 0.5 } : rotation;
        double[] NoTurn(double x, double y, double z) =>
            throw new InvalidOperationException("Unchanged rotation must be preserved");
        bool Entered(string text, double stored, double expected, double? shown = null) =>
            EnteredEditValues.Entered(text, stored, out var value, shown) && value == expected;
        bool Parsed(string text, double expected) =>
            EnteredEditValues.TryParseNumber(text, out var value) && value == expected;
        bool InCulture(string culture, Func<bool> holds)
        {
            var before = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            try
            {
                return holds();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        foreach (
            var (rule, holds) in new (string, Func<bool>)[]
            {
                ("A displayed placement keeps the exact stored position and rotation", () =>
                    EnteredEditValues.Placement(DisplayedPlacementFields, own, rotation, NoTurn) is { } kept
                    && kept.Position.SequenceEqual(new[] { 1.23456, -2.0, 3.0 })
                    && kept.Rotation.SequenceEqual(rotation)
                ),
                ("A changed rotation uses the conversion and the typed position", () =>
                    EnteredEditValues.Placement(TurnedPlacementFields, own, rotation, Turn) is { } turned
                    && turned.Position.SequenceEqual(new[] { 4.0, 5.0, 6.0 })
                    && turned.Rotation.SequenceEqual(new[] { 0.5, 0.5, 0.5, 0.5 })
                ),
                ("Missing placement fields are refused", () =>
                    EnteredEditValues.Placement(null, own, rotation, Turn) == null
                    && EnteredEditValues.Placement(ShortPlacementFields, own, rotation, Turn) == null
                ),
                ("A nonfinite placement is refused", () =>
                    EnteredEditValues.Placement(NonfinitePlacementFields, own, rotation, Turn) == null
                ),
                ("A track location is trimmed and its end lowercased", () =>
                    EnteredEditValues.TrackLocation(PaddedTrackLocationFields) is { } location
                    && location.Segment == "segment-42"
                    && location.End == "b"
                    && location.Distance == 12.75
                ),
                ("Invalid track locations are refused", () =>
                    EnteredEditValues.TrackLocation(null) == null
                    && EnteredEditValues.TrackLocation(UnknownEndTrackLocationFields) == null
                    && EnteredEditValues.TrackLocation(InfiniteTrackLocationFields) == null
                    && EnteredEditValues.TrackLocation(BlankSegmentTrackLocationFields) == null
                ),
                ("Displayed text keeps the stored number", () => Entered("528,405", 528.405334, 528.405334)),
                ("Text shown for a recorded value keeps the stored number", () =>
                    Entered("5598,405", 5598.40552, 5598.40552, shown: 5598.40536)
                ),
                ("Typed text replaces the stored number", () => Entered(" 528,41 ", 528.405334, 528.41)),
                ("A tiny stored number shown as zero is kept", () => Entered("0", 1.13392689E-05, 1.13392689E-05)),
                ("Text that is no number is refused", () =>
                    !EnteredEditValues.Entered("abc", 1, out _) && !EnteredEditValues.Entered("", 1, out _)
                ),
                ("The other separator is refused instead of read as another number", () =>
                    Parsed("602,54", 602.54)
                    && Parsed("-2e3", -2000)
                    && !EnteredEditValues.TryParseNumber("602.54", out _)
                    && !EnteredEditValues.TryParseNumber("1.602,54", out _)
                    && !EnteredEditValues.Entered("528.405", 528.405334, out _)
                    && EnteredEditValues.Placement(PointPlacementFields, own, rotation, Turn) == null
                    && EnteredEditValues.TrackLocation(PointTrackLocationFields) == null
                ),
                ("A computer with a decimal point refuses the comma", () =>
                    InCulture("en-US", () =>
                        Parsed("602.54", 602.54)
                        && Entered("528.405", 528.405334, 528.405334)
                        && !EnteredEditValues.TryParseNumber("602,54", out _)
                        && !EnteredEditValues.TryParseNumber("1,602.54", out _)
                    )
                ),
                ("Keys keep the invariant notation", () =>
                    new TrackLocation("s", "a", 1.5).ToString() == "s|a|1.5"
                    && new TargetIdentity("scene", "path", "component") { MapPosition = new[] { 1.5, -2.25 } }.Label
                        == "scene/path (at 1.5, -2.25) [component]"
                ),
            }
        )
            Check(InCulture("nl-NL", holds), rule);
    }
}
