// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public interface ISceneEvidence
{
    SceneBox? BoxOf(IHierarchyNode node);
    IReadOnlyList<string>? PropTags(IHierarchyNode node);
    IReadOnlyList<SpanEvidence> Spans { get; }
    IReadOnlyList<TrackEvidence> Track { get; }
}

public sealed class SceneBox
{
    public SceneBox(double[] min, double[] max)
    {
        Min = min;
        Max = max;
    }

    public double[] Min { get; }
    public double[] Max { get; }
    public double Foot => Math.Max(Max[0] - Min[0], Max[2] - Min[2]);
    public double Height => Max[1] - Min[1];

    internal bool Holds(double[] p) => p[0] >= Min[0] && p[0] <= Max[0] && p[2] >= Min[2] && p[2] <= Max[2];

    internal double Distance(double[] p) => Distance(p[0], p[0], p[2], p[2]);

    internal double Distance(double x0, double x1, double z0, double z1) =>
        Math.Sqrt(
            Square(Math.Max(Math.Max(Min[0] - x1, 0), x0 - Max[0]))
                + Square(Math.Max(Math.Max(Min[2] - z1, 0), z0 - Max[2]))
        );

    static double Square(double v) => v * v;

    internal static SceneBox? Union(SceneBox? a, SceneBox? b) =>
        a == null ? b
        : b == null ? a
        : new SceneBox(
            new[] { Math.Min(a.Min[0], b.Min[0]), Math.Min(a.Min[1], b.Min[1]), Math.Min(a.Min[2], b.Min[2]) },
            new[] { Math.Max(a.Max[0], b.Max[0]), Math.Max(a.Max[1], b.Max[1]), Math.Max(a.Max[2], b.Max[2]) }
        );
}

public sealed class SpanEvidence
{
    const double Step = 1;
    readonly double x0 = Double.PositiveInfinity,
        x1 = Double.NegativeInfinity,
        z0 = Double.PositiveInfinity,
        z1 = Double.NegativeInfinity;

    public SpanEvidence(string kind, IReadOnlyList<double[]> points)
    {
        Kind = kind;
        var filled = new List<double[]>();
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (i > 0)
            {
                var q = points[i - 1];
                var count = (int)Math.Ceiling(Math.Sqrt(Math.Pow(p[0] - q[0], 2) + Math.Pow(p[2] - q[2], 2)) / Step);
                for (var k = 1; k < count; k++)
                    filled.Add(
                        new[]
                        {
                            q[0] + (p[0] - q[0]) * k / count,
                            q[1] + (p[1] - q[1]) * k / count,
                            q[2] + (p[2] - q[2]) * k / count,
                        }
                    );
            }
            filled.Add(p);
            x0 = Math.Min(x0, p[0]);
            x1 = Math.Max(x1, p[0]);
            z0 = Math.Min(z0, p[2]);
            z1 = Math.Max(z1, p[2]);
        }
        Points = filled;
    }

    public string Kind { get; }
    public IReadOnlyList<double[]> Points { get; }

    internal double Distance(SceneBox box, double reach) =>
        Points.Count == 0 || box.Distance(x0, x1, z0, z1) > reach ? Double.PositiveInfinity : Points.Min(box.Distance);

    internal bool Empty => Points.Count == 0;
    internal double X0 => x0;
    internal double X1 => x1;
    internal double Z0 => z0;
    internal double Z1 => z1;
}

public sealed class TrackEvidence
{
    readonly double x0 = Double.PositiveInfinity,
        x1 = Double.NegativeInfinity,
        z0 = Double.PositiveInfinity,
        z1 = Double.NegativeInfinity;

    public TrackEvidence(IReadOnlyList<double[]> points)
    {
        Points = points;
        foreach (var p in points)
        {
            x0 = Math.Min(x0, p[0]);
            x1 = Math.Max(x1, p[0]);
            z0 = Math.Min(z0, p[2]);
            z1 = Math.Max(z1, p[2]);
        }
    }

    public IReadOnlyList<double[]> Points { get; }

    internal bool Within(SceneBox box, double reach) => Points.Count != 0 && box.Distance(x0, x1, z0, z1) <= reach;

    internal bool Empty => Points.Count == 0;
    internal double X0 => x0;
    internal double X1 => x1;
    internal double Z0 => z0;
    internal double Z1 => z1;
}

sealed class EvidenceGrid
{
    const double Cell = 64;
    const long MostCells = 4096;
    readonly Dictionary<long, List<int>> spans = new Dictionary<long, List<int>>(),
        track = new Dictionary<long, List<int>>();
    readonly List<int> everySpan = new List<int>(),
        everyTrack = new List<int>();
    readonly int spanCount,
        trackCount;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ISceneEvidence, EvidenceGrid> grids =
        new System.Runtime.CompilerServices.ConditionalWeakTable<ISceneEvidence, EvidenceGrid>();

    EvidenceGrid(ISceneEvidence evidence)
    {
        var spanList = evidence.Spans;
        var trackList = evidence.Track;
        spanCount = spanList.Count;
        trackCount = trackList.Count;
        for (var i = 0; i < spanCount; i++)
        {
            var span = spanList[i];
            if (span == null)
                everySpan.Add(i);
            else if (!span.Empty)
                File(spans, everySpan, i, span.X0, span.X1, span.Z0, span.Z1);
        }
        for (var i = 0; i < trackCount; i++)
        {
            var segment = trackList[i];
            if (segment == null)
                everyTrack.Add(i);
            else if (!segment.Empty)
                File(track, everyTrack, i, segment.X0, segment.X1, segment.Z0, segment.Z1);
        }
    }

    internal static EvidenceGrid Of(ISceneEvidence evidence)
    {
        if (
            grids.TryGetValue(evidence, out var grid)
            && grid.spanCount == evidence.Spans.Count
            && grid.trackCount == evidence.Track.Count
        )
            return grid;
        if (grid != null)
            grids.Remove(evidence);
        grid = new EvidenceGrid(evidence);
        grids.Add(evidence, grid);
        return grid;
    }

    internal IReadOnlyList<int> SpansNear(SceneBox box, double reach) => Near(spans, everySpan, spanCount, box, reach);

    internal IReadOnlyList<int> TrackNear(SceneBox box, double reach) =>
        Near(track, everyTrack, trackCount, box, reach);

    static bool Finite(double v) => !Double.IsNaN(v) && !Double.IsInfinity(v);

    static long Key(long x, long z) => (x << 32) ^ (z & 0xFFFFFFFFL);

    static bool Cells(
        double x0,
        double x1,
        double z0,
        double z1,
        out long cx0,
        out long cx1,
        out long cz0,
        out long cz1
    )
    {
        cx0 = cx1 = cz0 = cz1 = 0;
        if (!Finite(x0) || !Finite(x1) || !Finite(z0) || !Finite(z1) || x1 < x0 || z1 < z0)
            return false;
        double fx0 = Math.Floor(x0 / Cell),
            fx1 = Math.Floor(x1 / Cell),
            fz0 = Math.Floor(z0 / Cell),
            fz1 = Math.Floor(z1 / Cell);
        if (
            Math.Abs(fx0) > Int32.MaxValue
            || Math.Abs(fx1) > Int32.MaxValue
            || Math.Abs(fz0) > Int32.MaxValue
            || Math.Abs(fz1) > Int32.MaxValue
        )
            return false;
        cx0 = (long)fx0;
        cx1 = (long)fx1;
        cz0 = (long)fz0;
        cz1 = (long)fz1;
        return (cx1 - cx0 + 1) * (cz1 - cz0 + 1) <= MostCells;
    }

    static void File(
        Dictionary<long, List<int>> cells,
        List<int> every,
        int index,
        double x0,
        double x1,
        double z0,
        double z1
    )
    {
        if (!Cells(x0, x1, z0, z1, out var cx0, out var cx1, out var cz0, out var cz1))
        {
            every.Add(index);
            return;
        }
        for (var x = cx0; x <= cx1; x++)
        for (var z = cz0; z <= cz1; z++)
        {
            var key = Key(x, z);
            if (!cells.TryGetValue(key, out var list))
                cells[key] = list = new List<int>();
            list.Add(index);
        }
    }

    static int[] Near(Dictionary<long, List<int>> cells, List<int> every, int count, SceneBox box, double reach)
    {
        if (
            !Cells(
                box.Min[0] - reach,
                box.Max[0] + reach,
                box.Min[2] - reach,
                box.Max[2] + reach,
                out var cx0,
                out var cx1,
                out var cz0,
                out var cz1
            )
        )
            return Enumerable.Range(0, count).ToArray();
        var found = new HashSet<int>(every);
        for (var x = cx0; x <= cx1; x++)
        for (var z = cz0; z <= cz1; z++)
            if (cells.TryGetValue(Key(x, z), out var list))
                found.UnionWith(list);
        var ordered = found.ToArray();
        Array.Sort(ordered);
        return ordered;
    }
}

public sealed class SceneTraits
{
    public SceneBox? Box { get; set; }
    public int Renderers { get; set; }
    public int Lights { get; set; }
    public bool Collider { get; set; }
    public bool Clock { get; set; }
    public bool NameBoard { get; set; }
    public bool StationProp { get; set; }
    public bool SmallProp { get; set; }
    IHierarchyNode? source;
    bool signKindRead;
    string? signKind;
    public string? SignKind
    {
        get
        {
            if (!signKindRead)
            {
                signKind = source == null ? null : SceneObjectRules.WordKind(source);
                signKindRead = true;
            }
            return signKind;
        }
    }
    public Dictionary<string, double> Near { get; } = new Dictionary<string, double>(StringComparer.Ordinal);
    public double CarriedTrack { get; set; }
    public double Track { get; set; } = Double.PositiveInfinity;

    const double SpanReach = 30,
        TrackStep = 2;

    public double Nearest(IEnumerable<string> kinds) =>
        kinds
            .Select(kind => Near.TryGetValue(kind, out var d) ? d : Double.PositiveInfinity)
            .DefaultIfEmpty(Double.PositiveInfinity)
            .Min();

    public static SceneTraits Of(IHierarchyNode node, ISceneEvidence? evidence, bool relations = true)
    {
        var t = new SceneTraits { source = node };
        var boxes = new List<SceneBox>();
        Walk(node, t, evidence, boxes, false);
        if (!relations || evidence == null || t.Box == null)
            return t;
        var grid = EvidenceGrid.Of(evidence);
        var spans = evidence.Spans;
        foreach (var i in grid.SpansNear(t.Box, SpanReach))
        {
            var span = spans[i];
            var d = span.Distance(t.Box, SpanReach);
            if (d <= SpanReach && (!t.Near.TryGetValue(span.Kind, out var known) || d < known))
                t.Near[span.Kind] = d;
        }
        var track = evidence.Track;
        foreach (var i in grid.TrackNear(t.Box, SpanReach))
        {
            var segment = track[i];
            if (!segment.Within(t.Box, SpanReach))
                continue;
            foreach (var p in segment.Points)
            {
                if (t.Box.Holds(p) && boxes.Any(b => b.Holds(p) && b.Max[1] >= p[1] - 0.7 && b.Max[1] <= p[1] + 0.1))
                    t.CarriedTrack += TrackStep;
                var d = t.Box.Distance(p);
                if (d <= SpanReach && d < t.Track)
                    t.Track = d;
            }
        }
        return t;
    }

    static void Walk(
        IHierarchyNode node,
        SceneTraits t,
        ISceneEvidence? evidence,
        List<SceneBox> boxes,
        bool underMarker
    )
    {
        if (!node.Serialized)
            return;
        var own = node.Components;
        underMarker |= own.Contains(SceneObjectRules.Marker);
        if (
            own.Any(type =>
                type != null
                && type.EndsWith("Renderer", StringComparison.Ordinal)
                && type != "UnityEngine.CanvasRenderer"
                && !SceneObjectRules.EffectRenderers.Contains(type)
            )
        )
            t.Renderers++;
        if (own.Contains("UnityEngine.Light"))
            t.Lights++;
        t.Collider |= node.Collider;
        t.Clock |= own.Contains("RollingStock.ClockController");
        t.NameBoard |=
            own.Contains(SceneObjectRules.TextSynchronizer)
            && !own.Contains(SceneObjectRules.Marker)
            && !String.IsNullOrWhiteSpace(node.SynchronizedText)
            && !Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        if (evidence != null)
        {
            var box = underMarker ? null : evidence.BoxOf(node);
            if (box != null)
            {
                boxes.Add(box);
                t.Box = SceneBox.Union(t.Box, box);
            }
            var tags = evidence.PropTags(node);
            if (tags != null)
            {
                t.StationProp |= tags.Contains("station");
                t.SmallProp |= tags.Contains("small");
            }
        }
        foreach (var child in node.Children)
            Walk(child, t, evidence, boxes, underMarker);
    }
}

public static class TraitRules
{
    public const double LampFoot = 3,
        PlatformHeight = 3,
        PlatformFoot = 4,
        BoardFoot = 1,
        BoardLow = 1.5,
        BoardHigh = 3.5,
        PassengerReach = 6,
        RepairReach = 10,
        LoadingReach = 15,
        DockReach = 3,
        TrackReach = 10,
        CarriedLength = 4;
    public const string FlagStops = "Flag stops",
        Depots = "Depots",
        LampPosts = "Lamp posts",
        Spotlights = "Spotlights";
    public static readonly IReadOnlyList<string> LoadingKinds = Array.AsReadOnly(
        new[]
        {
            "IndustryLoader",
            "IndustryUnloader",
            "InterchangedIndustryLoader",
            "FormulaicIndustryComponent",
            "TeleportLoadingIndustry",
            "IndustrySeller",
            "TeamTrack",
        }
    );
    static readonly string[] PassengerKinds =  { "PassengerStop" },
        RepairKinds =  { "RepairTrack" };

    public static SceneClass Lights(SceneTraits t) =>
        SceneClassification.Class(SceneObjectCategories.Lights, t.Renderers == 0 ? Spotlights : LampPosts);

    public static SceneClass? Station(SceneTraits t) =>
        t.StationProp || t.Clock || t.NameBoard
            ? SceneClassification.Class(
                SceneObjectCategories.Stations,
                t.StationProp && t.SmallProp ? FlagStops : Depots
            )
            : null;

    public static (SceneClass? Class, string? Rule) Decide(SceneTraits t)
    {
        var box = t.Box;
        if (t.StationProp)
            return (Station(t), "prop tag station");
        if (Station(t) != null)
            return (Station(t), "station clock or name board");
        if (t.Lights != 0 && (box == null || box.Foot <= LampFoot))
            return (Lights(t), "light on a small footprint");
        if (box == null)
            return (null, null);
        if (
            t.Renderers == 1
            && t.Lights == 0
            && !t.Collider
            && box.Foot <= BoardFoot
            && box.Height >= BoardLow
            && box.Height <= BoardHigh
        )
            return (
                SceneClassification.Class(SceneObjectCategories.Signs, t.SignKind ?? SceneClassification.OtherSigns),
                "single board"
            );
        var loading = t.Nearest(LoadingKinds) <= LoadingReach;
        if (
            t.Collider
            && t.Lights == 0
            && box.Height <= PlatformHeight
            && box.Foot >= PlatformFoot
            && t.CarriedTrack < CarriedLength
        )
            return t.Nearest(LoadingKinds) <= DockReach
                ? (
                    SceneClassification.Class(SceneObjectCategories.LoadingDocks, null),
                    "low walkable collider on a loading span"
                )
                : (SceneClassification.Class(SceneObjectCategories.Platform, null), "low walkable collider");
        if (t.Nearest(PassengerKinds) <= PassengerReach)
            return (SceneClassification.Class(SceneObjectCategories.Stations, Depots), "passenger stop span");
        if (t.Nearest(RepairKinds) <= RepairReach)
            return (SceneClassification.Class(SceneObjectCategories.TracksideProps, null), "repair track span");
        if (loading)
            return (SceneClassification.Class(SceneObjectCategories.IndustryProps, null), "loading span");
        if (t.CarriedTrack >= CarriedLength)
            return (SceneObjectRules.BridgeClass(BridgeKind.Rail), "carries track");
        if (t.Track <= TrackReach)
            return (SceneClassification.Class(SceneObjectCategories.TracksideProps, null), "beside the track");
        return (SceneClassification.Class(SceneObjectCategories.OtherProps, null), "away from the track");
    }
}
