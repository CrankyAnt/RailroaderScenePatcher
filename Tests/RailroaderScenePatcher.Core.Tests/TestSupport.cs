// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
global using static PatchJson;
global using static TestAssert;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class BindingLines
{
    public static ObservedBinding[] Of(params string[] lines) =>
        lines.Select(line => ObservedBinding.Sentence(line)).ToArray();

    public static ObservedBinding[] Of(IEnumerable<string> lines) =>
        lines.Select(line => ObservedBinding.Sentence(line)).ToArray();
}

static class ShownFile
{
    public static string? Version(PatchEditingSession session)
    {
        session.CheckFileVersion();
        return session.ObservedVersion;
    }
}

sealed class TestFailureException : Exception
{
    public TestFailureException() { }

    public TestFailureException(string message)
        : base(message) { }

    public TestFailureException(string message, Exception innerException)
        : base(message, innerException) { }
}

sealed class InjectedFailureException : Exception
{
    public InjectedFailureException() { }

    public InjectedFailureException(string message)
        : base(message) { }

    public InjectedFailureException(string message, Exception innerException)
        : base(message, innerException) { }
}

sealed class GameNullReferenceException : NullReferenceException
{
    public GameNullReferenceException() { }

    public GameNullReferenceException(string message)
        : base(message) { }

    public GameNullReferenceException(string message, Exception innerException)
        : base(message, innerException) { }
}

sealed class MissingValueException : Exception
{
    public MissingValueException()
        : base("Expected a value, found null") { }

    public MissingValueException(string message)
        : base(message) { }

    public MissingValueException(string message, Exception innerException)
        : base(message, innerException) { }
}

static class CoverageValues
{
    public static IReadOnlyList<SpanRange> TrackRanges(this CircuitCoverage? value) =>
        TestAssert.NotNull(TestAssert.NotNull(value).Ranges);

    public static IReadOnlyList<string> SpanIdList(this CircuitCoverage? value) =>
        TestAssert.NotNull(TestAssert.NotNull(value).SpanIds);
}

static class OneObjectGesture
{
    internal static PlacementGesture Begin(
        PatchEngine engine,
        IPlacementEditor editor,
        TargetIdentity target,
        InspectedTarget inspected
    ) => new PlacementGesture(engine, editor, new[] { (target, inspected) });

    internal static Outcome Preview(this PlacementGesture gesture, Placement placement) =>
        gesture.Preview(_ => placement);
}

static class TestInventory
{
    internal static SceneObservation? Reobserved(this SceneInventory inventory, SceneObservation? entry) =>
        entry == null ? null : inventory.ReobserveRelated(new[] { entry }).SingleOrDefault().Now;
}

static class TestAssert
{
    public static void Assert(bool value, string message)
    {
        if (!value)
            throw new TestFailureException(message);
    }

    public static void Check(bool value, string message)
    {
        if (!value)
            throw new TestFailureException(message);
    }

    public static T NotNull<T>(T? value)
        where T : class => value ?? throw new MissingValueException();

    public static T NotNull<T>(T? value)
        where T : struct => value ?? throw new MissingValueException();

    public static ScenePatchFile Readable(string json) =>
        ScenePatchFile.Load(json) as ScenePatchFile ?? throw new MissingValueException();

    public static bool Near(IReadOnlyList<double>? a, IReadOnlyList<double>? b, double tolerance = 0.001) =>
        a != null && b != null && a.Count == b.Count && a.Zip(b, (x, y) => Math.Abs(x - y)).All(d => d <= tolerance);

    public static bool Close(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance = 0.001) =>
        Near(a, b, tolerance);
}

static class PatchJson
{
    public static string Doc(params string[] items) =>
        "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + String.Join(",", items) + "}}";

    public static string DocFor(string map, params string[] items) =>
        "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\""
        + map
        + "\"},\"modifications\":{"
        + String.Join(",", items)
        + "}}";

    public static string DocWith(string items, string extra = "", string version = "1", string map = "map") =>
        "{\"formatVersion\":"
        + version
        + ",\"sourceMap\":{\"mapId\":\""
        + map
        + "\"},"
        + extra
        + "\"modifications\":{"
        + items
        + "}}";

    public static string Vec(IReadOnlyList<double> values) =>
        "[" + String.Join(",", values.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "]";

    public static string FixedPlacement(double[] position, double[]? rotation = null) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":"
        + Vec(position)
        + ",\"rotation\":"
        + Vec(rotation ?? new[] { 0.0, 0, 0, 1 })
        + "}";

    public static string FixedPlacement(double[] position, string rotationJson) =>
        "{\"mode\":\"fixed\",\"position\":" + Vec(position) + ",\"rotation\":" + rotationJson + "}";

    public static string TrackLocationAnchor(string segment, string end = "a", double distance = 10) =>
        "{\"type\":\"track\",\"segment\":\""
        + segment
        + "\",\"end\":\""
        + end
        + "\",\"distance\":"
        + distance.ToString(CultureInfo.InvariantCulture)
        + "}";

    public static string TrackNodeAnchor(string node) => "{\"type\":\"track\",\"node\":\"" + node + "\"}";

    public static string FollowingPlacementJson(
        string anchor,
        string offset = "[0,0,0]",
        string rotation = "[0,0,0,1]"
    ) =>
        "\"placement\":{\"mode\":\"following\",\"anchor\":"
        + anchor
        + ",\"offset\":"
        + offset
        + ",\"rotation\":"
        + rotation
        + "}";

    public static string SceneMod(
        string id,
        string scene,
        string path,
        string component,
        string structure,
        double[]? position = null,
        double[]? rotation = null,
        bool? active = null,
        string extra = "",
        string deps = "[]"
    )
    {
        var parts = new List<string>
        {
            "\"target\":{\"scene\":\""
                + scene
                + "\",\"path\":\""
                + path
                + "\",\"component\":\""
                + component
                + "\",\"structure\":\""
                + structure
                + "\"}",
        };
        if (position != null)
            parts.Add(FixedPlacement(position, rotation));
        if (active != null)
            parts.Add("\"active\":" + (active.Value ? "true" : "false"));
        if (!String.IsNullOrEmpty(extra))
            parts.Add(extra.TrimStart(','));
        parts.Add("\"dependsOn\":" + deps);
        return "\"" + id + "\":{" + String.Join(",", parts) + "}";
    }
}
