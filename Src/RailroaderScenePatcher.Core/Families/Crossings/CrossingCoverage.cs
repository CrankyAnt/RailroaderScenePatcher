// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class SpanRange
{
    public SpanRange(TrackLocation from, TrackLocation to)
    {
        From = from ?? throw new ArgumentNullException(nameof(from));
        To = to ?? throw new ArgumentNullException(nameof(to));
    }

    public TrackLocation From { get; }
    public TrackLocation To { get; }

    internal SpanRange At(Func<TrackLocation, TrackLocation> place)
    {
        var from = place(From);
        var to = place(To);
        return ReferenceEquals(from, From) && ReferenceEquals(to, To) ? this : new SpanRange(from, to);
    }

    internal static bool Same(SpanRange? a, SpanRange? b) =>
        a == null ? b == null : b != null && TrackLocation.Same(a.From, b.From) && TrackLocation.Same(a.To, b.To);

    public override string ToString() =>
        From.Segment == To.Segment && From.End == To.End
            ? From.Segment
                + " End "
                + From.End.ToUpperInvariant()
                + " "
                + Number(From.Distance)
                + " to "
                + Number(To.Distance)
                + " m"
            : End(From) + " to " + End(To);

    static string End(TrackLocation location) =>
        location.Segment + " End " + location.End.ToUpperInvariant() + " " + Number(location.Distance) + " m";

    static string Number(double value) => DisplayText.Number(value);
}

public enum CircuitKind
{
    Native,
    Tracks,
    Detached,
    Added,
}

public readonly struct CircuitKey : IEquatable<CircuitKey>
{
    const string AdditionPrefix = "addition:";
    readonly string? id;

    CircuitKey(string? owner, string id)
    {
        Owner = owner;
        this.id = id ?? throw new ArgumentNullException(nameof(id));
    }

    public static CircuitKey Native(string islandSpanId) => new CircuitKey(null, islandSpanId);

    public static CircuitKey Addition(string owner, string id) =>
        new CircuitKey(owner ?? throw new ArgumentNullException(nameof(owner)), id);

    public static CircuitKey? Of(string? islandSpanId, CircuitKey? addition)
    {
        if (addition != null)
            return addition;
        if (islandSpanId is not { } island || String.IsNullOrWhiteSpace(island))
            return null;
        if (!island.StartsWith(CrossingCoverageScene.OwnedPrefix, StringComparison.Ordinal))
            return Native(island);
        var key = island.Substring(CrossingCoverageScene.OwnedPrefix.Length);
        var dot = key.LastIndexOf('.');
        if (dot > 0 && dot < key.Length - 1 && key.Skip(dot + 1).All(Char.IsDigit))
            key = key.Substring(0, dot);
        const string role = ".island";
        return Native(key.EndsWith(role, StringComparison.Ordinal) ? key.Substring(0, key.Length - role.Length) : key);
    }

    public string Id => id ?? "";

    internal static bool ReadsAsAddition(string text)
    {
        if (!text.StartsWith(AdditionPrefix, StringComparison.Ordinal))
            return false;
        var colon = text.IndexOf(':', AdditionPrefix.Length);
        return colon >= 0
            && Int32.TryParse(
                text.Substring(AdditionPrefix.Length, colon - AdditionPrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var length
            )
            && (length > Int32.MaxValue - colon - 1 || text.Length - colon - 1 > length);
    }

    public string? Owner { get; }

    [MemberNotNullWhen(true, nameof(Owner))]
    public bool IsAddition => Owner != null;
    internal string Name => IsAddition ? "Added detection " + Id : "Circuit " + Id;
    internal string SpanStem => Owner == null ? Id : "added." + (Owner.Length == 0 ? "" : Owner + ".") + Id;

    public bool Equals(CircuitKey other) =>
        String.Equals(Owner, other.Owner, StringComparison.Ordinal)
        && String.Equals(id, other.id, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is CircuitKey other && Equals(other);

    public override int GetHashCode() =>
        (Owner == null ? 0 : StringComparer.Ordinal.GetHashCode(Owner) * 397) ^ StringComparer.Ordinal.GetHashCode(Id);

    public static bool operator ==(CircuitKey left, CircuitKey right) => left.Equals(right);

    public static bool operator !=(CircuitKey left, CircuitKey right) => !left.Equals(right);

    public override string ToString() =>
        Owner == null ? Id : AdditionPrefix + Owner.Length.ToString(CultureInfo.InvariantCulture) + ":" + Owner + Id;
}

public static class CircuitSpanProblems
{
    internal static string Title(CircuitKey? circuit, string? name, int index) =>
        circuit is { IsAddition: true } addition
            ? ReferenceReadout.Circuit(addition)
            : name ?? "Circuit " + (index + 1).ToString(CultureInfo.InvariantCulture);

    internal static string Recovery(CircuitKey? circuit, string title, bool lastDetecting) =>
        circuit is { IsAddition: true } addition
            ? RecoveryStart
                + "Detection addition "
                + addition.Id
                + " to open its editor. Select other tracks for this addition"
                + (lastDetecting ? "." : " or delete it.")
            : RecoveryStart
                + title
                + " to open its editor. Select tracks for this circuit"
                + (lastDetecting ? "." : " or detach it.");

    const string RecoveryStart = "On the controller's Connections tab, click ";
    public const string NoDetection =
        "Trains can't trigger this crossing until you add detection. On the controller's Connections tab, click Add detection.";

    internal static string NoDetectionFor(string modFeatures) =>
        $"Trains can't trigger this crossing at the position tied to {modFeatures} until you add detection. Select {modFeatures} in the Mod feature list. Open the controller's Connections tab. Click Add detection.";

    public static InspectionProblem NoDetectionProblem() =>
        new InspectionProblem(NoDetection, InspectionProblemKind.CrossingDetection);

    internal static string[] MissingTrack(string lower, string upper, ISet<string>? segments) =>
        new[] { lower, upper }
            .Where(id => String.IsNullOrWhiteSpace(id) || segments?.Contains(id) == false)
            .Distinct(StringComparer.Ordinal)
            .Select(id => String.IsNullOrWhiteSpace(id) ? "a span end has no segment" : "segment " + id + " is missing")
            .ToArray();

    internal static string ShortTrack(string segment, double length) =>
        "segment " + segment + " is too short (" + ReferenceReadout.Metres(length) + ")";

    internal static string LostTrack(string title, IReadOnlyList<string> roles, IEnumerable<string> causes) =>
        title
        + " can't detect trains on its "
        + DisplayText.List(roles.Select(role => Lower(CircuitCoverage.RoleCaption(role))))
        + (roles.Count == 1 ? " span" : " spans")
        + " because "
        + DisplayText.List(causes)
        + ".";

    internal static string NoRoute(string title, string role) =>
        Sentence(SpanName(title, role))
        + " has no connected track between its ends. The game treats this span as zero length, so it can't detect trains.";

    public static string MissingSpan(CircuitKey? circuit, string? name, int index, string role) =>
        Title(circuit, name, index) + " has no " + Lower(CircuitCoverage.RoleCaption(role)) + " span.";

    internal static string SpanName(string title, string role) =>
        "the " + Lower(CircuitCoverage.RoleCaption(role)) + " span of " + title;

    internal static string Sentence(string text) =>
        text.Length == 0 ? text : Char.ToUpperInvariant(text[0]) + text.Substring(1);

    static string Lower(string caption) =>
        caption.Length == 0 ? caption : Char.ToLowerInvariant(caption[0]) + caption.Substring(1);

    public static string Unknown(string? graphError) =>
        "The patcher couldn't check whether the circuit spans are valid because it couldn't read the track: "
        + graphError;
}

public enum CircuitRole
{
    ApproachA = 0,
    Island = 1,
    ApproachB = 2,
}

public sealed class CircuitCoverage
{
    public static readonly IReadOnlyList<string> Roles = Array.AsReadOnly(
        ((CircuitRole[])Enum.GetValues(typeof(CircuitRole))).Select(Key).ToArray()
    );

    public static string Key(CircuitRole role) =>
        role switch
        {
            CircuitRole.ApproachA => "approachA",
            CircuitRole.Island => "island",
            CircuitRole.ApproachB => "approachB",
            _ => throw new ArgumentOutOfRangeException(nameof(role)),
        };

    public static string RoleCaption(string role) =>
        role == "approachA" ? "Approach A"
        : role == "approachB" ? "Approach B"
        : role == "island" ? "Island"
        : role;

    public static readonly CircuitCoverage Detached = new CircuitCoverage(CircuitKind.Detached, null, null);

    CircuitCoverage(CircuitKind kind, SpanRange[]? ranges, string[]? spans)
    {
        Kind = kind;
        this.ranges = ranges;
        this.spans = spans;
    }

    readonly SpanRange[]? ranges;
    readonly string[]? spans;
    public CircuitKind Kind { get; }

    public static CircuitCoverage Tracks(SpanRange approachA, SpanRange island, SpanRange approachB) =>
        new CircuitCoverage(
            CircuitKind.Tracks,
            new[]
            {
                approachA ?? throw new ArgumentNullException(nameof(approachA)),
                island ?? throw new ArgumentNullException(nameof(island)),
                approachB ?? throw new ArgumentNullException(nameof(approachB)),
            },
            null
        );

    public static CircuitCoverage Added(SpanRange approachA, SpanRange island, SpanRange approachB) =>
        new CircuitCoverage(
            CircuitKind.Added,
            new[]
            {
                approachA ?? throw new ArgumentNullException(nameof(approachA)),
                island ?? throw new ArgumentNullException(nameof(island)),
                approachB ?? throw new ArgumentNullException(nameof(approachB)),
            },
            null
        );

    public static CircuitCoverage Native(IReadOnlyList<string> spanIds, IReadOnlyList<SpanRange>? spanRanges = null)
    {
        if (spanIds == null || spanIds.Count != 3)
            throw new ArgumentException("A circuit has three spans", nameof(spanIds));
        if (spanRanges != null && (spanRanges.Count != 3 || spanRanges.Any(r => r == null)))
            throw new ArgumentException("A circuit has three spans", nameof(spanRanges));
        return new CircuitCoverage(CircuitKind.Native, null, spanIds.ToArray())
        {
            nativeRanges = spanRanges?.ToArray(),
        };
    }

    internal static CircuitCoverage DetachedFrom(IReadOnlyList<SpanRange>? spanRanges) =>
        spanRanges == null
            ? Detached
            : new CircuitCoverage(CircuitKind.Detached, null, null) { nativeRanges = spanRanges.ToArray() };

    internal CircuitCoverage At(Func<TrackLocation, TrackLocation> place)
    {
        if (ranges == null)
            return this;
        var placed = ranges.Select(range => range.At(place)).ToArray();
        return placed.Zip(ranges, ReferenceEquals).All(same => same) ? this : new CircuitCoverage(Kind, placed, null);
    }

    SpanRange[]? nativeRanges;
    public IReadOnlyList<SpanRange>? Ranges => ranges;
    public IReadOnlyList<string>? SpanIds => spans;
    public IReadOnlyList<SpanRange>? SpanRanges => nativeRanges;
    public IReadOnlyList<SpanRange>? CurrentRanges => Kind == CircuitKind.Detached ? null : ranges ?? nativeRanges;

    internal static bool CoversNativeTrack(CircuitCoverage? selected, CircuitCoverage? native) =>
        selected?.Kind == CircuitKind.Tracks
        && native?.Kind == CircuitKind.Native
        && selected.ranges != null
        && native.nativeRanges != null
        && selected.ranges.Zip(native.nativeRanges, SpanRange.Same).All(x => x);

    internal static bool Same(CircuitCoverage? a, CircuitCoverage? b)
    {
        if (a == null || b == null)
            return a == b;
        if (a.Kind != b.Kind)
            return false;
        if (a.ranges != null)
            return b.ranges != null && a.ranges.Zip(b.ranges, SpanRange.Same).All(x => x);
        if (a.Kind == CircuitKind.Native)
            return a.spans != null && b.spans != null && a.spans.SequenceEqual(b.spans, StringComparer.Ordinal);
        return true;
    }

    public override string ToString()
    {
        if (spans != null)
            return "the map's own detection spans: approach A "
                + spans[0]
                + ", island "
                + spans[1]
                + ", approach B "
                + spans[2];
        if (ranges != null)
            return (
                    Kind == CircuitKind.Added
                        ? "added for the following tracks: approach A "
                        : "selected tracks: approach A "
                )
                + ranges[0]
                + "; island "
                + ranges[1]
                + "; approach B "
                + ranges[2];
        return "detached and can't trigger the crossing";
    }
}

public sealed class CrossingCoverage
{
    readonly List<KeyValuePair<CircuitKey, CircuitCoverage>> circuits;

    public CrossingCoverage(IEnumerable<KeyValuePair<CircuitKey, CircuitCoverage>> circuits)
        : this(circuits, null) { }

    internal CrossingCoverage(
        IEnumerable<KeyValuePair<CircuitKey, CircuitCoverage>> circuits,
        IEnumerable<string>? residue,
        IEnumerable<CircuitKey>? lostTrack = null
    )
    {
        Residue = (residue ?? Enumerable.Empty<string>()).ToArray();
        LostTrack = (lostTrack ?? Enumerable.Empty<CircuitKey>()).ToArray();
        this.circuits = (circuits ?? throw new ArgumentNullException(nameof(circuits))).ToList();
        if (this.circuits.Any(c => String.IsNullOrWhiteSpace(c.Key.Id) || c.Value == null))
            throw new ArgumentException("Every circuit needs a name and coverage");
        if (this.circuits.Select(c => c.Key).Distinct().Count() != this.circuits.Count)
            throw new ArgumentException("Circuit names must be unique");
        if (this.circuits.Any(c => (c.Value.Kind == CircuitKind.Added) != c.Key.IsAddition))
            throw new ArgumentException("Every addition must use its addition key. No other circuit can use one");
    }

    internal bool Complete { get; private set; }
    internal bool MayLackDetection { get; private set; }

    internal CrossingCoverage At(Func<TrackLocation, TrackLocation> place)
    {
        var changed = circuits
            .Select(circuit => new KeyValuePair<CircuitKey, CircuitCoverage>(circuit.Key, circuit.Value.At(place)))
            .ToArray();
        return changed.Zip(circuits, (now, before) => ReferenceEquals(now.Value, before.Value)).All(same => same)
            ? this
            : new CrossingCoverage(changed, Residue, LostTrack)
            {
                Complete = Complete,
                MayLackDetection = MayLackDetection,
            };
    }

    internal CrossingCoverage Where(Func<TrackLocation, bool> holds) =>
        new CrossingCoverage(
            circuits.Where(circuit =>
                (circuit.Value.Ranges ?? circuit.Value.SpanRanges)?.All(range => holds(range.From) && holds(range.To))
                != false
            ),
            Residue,
            LostTrack
        )
        {
            Complete = Complete,
            MayLackDetection = MayLackDetection,
        };

    const string Member = "crossingCoverage";

    internal static JToken? In(JObject item) => (item["relationships"] as JObject)?[Member];

    internal static void Write(JObject item, JObject? coverage)
    {
        var relationships = item["relationships"] as JObject ?? new JObject();
        if (coverage == null)
            relationships.Remove(Member);
        else
            relationships[Member] = coverage;
        if (relationships.Count == 0)
            item.Remove("relationships");
        else
            item["relationships"] = relationships;
    }

    internal CrossingCoverage AllowingNoDetection()
    {
        MayLackDetection = true;
        return this;
    }

    internal CrossingCoverage AsComplete()
    {
        Complete = true;
        return this;
    }

    public IReadOnlyList<KeyValuePair<CircuitKey, CircuitCoverage>> Circuits => circuits;
    public IReadOnlyList<string> Residue { get; }
    public IReadOnlyList<CircuitKey> LostTrack { get; }
    public CircuitCoverage? this[CircuitKey circuit] => circuits.FirstOrDefault(c => c.Key == circuit).Value;

    internal static CrossingCoverage? Overlay(CrossingCoverage? observed, CrossingCoverage? modCoverage)
    {
        if (modCoverage == null)
            return observed;
        if (observed == null)
            return modCoverage;
        var result = observed
            .circuits.Select(c => new KeyValuePair<CircuitKey, CircuitCoverage>(c.Key, modCoverage[c.Key] ?? c.Value))
            .ToList();
        result.AddRange(modCoverage.circuits.Where(c => observed[c.Key] == null));
        return new CrossingCoverage(result)
        {
            Complete = observed.Complete,
            MayLackDetection = modCoverage.MayLackDetection,
        };
    }

    public static bool LastDetecting(CrossingCoverage? coverage, CircuitKey? circuit) =>
        coverage != null
        && circuit is { } key
        && coverage.Attached(key)
        && (!coverage.circuits.Any(c => c.Key != key && coverage.Attached(c.Key)) || coverage.OthersLostTrack(key));

    internal bool Attached(CircuitKey circuit) => this[circuit] is { Kind: not CircuitKind.Detached };

    internal bool OthersLostTrack(CircuitKey circuit)
    {
        var others = circuits.Select(c => c.Key).Where(key => key != circuit && Attached(key)).ToArray();
        return Attached(circuit)
            && !LostTrack.Contains(circuit)
            && others.Length != 0
            && others.All(LostTrack.Contains);
    }

    internal static IReadOnlyList<string> Describe(CrossingCoverage current, CrossingCoverage desired)
    {
        if (current == null || desired == null)
            throw new InvalidOperationException("This object has no crossing coverage");
        var lines = new List<string>();
        string Before(CircuitCoverage? value) =>
            ReferenceReadout.Coverage(value, _ => ReferenceStatus.Unverified, _ => ReferenceStatus.Unverified);
        string Proposed(CircuitCoverage value) =>
            ReferenceReadout.Coverage(value, _ => ReferenceStatus.Observed, _ => ReferenceStatus.Unverified);
        foreach (var circuit in desired.circuits)
        {
            var now = current[circuit.Key];
            var next = circuit.Value;
            var name = ReferenceReadout.Circuit(circuit.Key);
            if (CircuitCoverage.Same(now, next))
            {
                lines.Add(name + ": retained, " + Proposed(next) + ".");
                continue;
            }
            if (next.Kind == CircuitKind.Added)
            {
                lines.Add(
                    name
                        + ": "
                        + (
                            now == null
                                ? "new, "
                                    + Proposed(next)
                                    + ". The patcher adds three detection spans for the new circuit. The map's own circuits stay in place."
                                : Before(now)
                                    + " -> "
                                    + Proposed(next)
                                    + ". When you click Apply, the patcher removes only the owned spans the new setting no longer uses."
                        )
                );
                continue;
            }
            var line = name + ": " + Before(now) + " -> " + Proposed(next) + ".";
            if (now?.Kind == CircuitKind.Native && now.SpanIds is { } spanIds)
                line +=
                    " The map's own detection spans "
                    + String.Join(
                        ", ",
                        spanIds.Select(id => ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Unverified))
                    )
                    + " stay registered, but stop triggering this crossing.";
            if (now?.Kind == CircuitKind.Tracks)
                line +=
                    " When you click Apply, the patcher removes only the owned spans the new setting no longer uses.";
            lines.Add(line);
        }
        foreach (
            var circuit in current.circuits.Where(c => c.Value.Kind == CircuitKind.Added && desired[c.Key] == null)
        )
            lines.Add(
                ReferenceReadout.Circuit(circuit.Key)
                    + ": "
                    + Before(circuit.Value)
                    + " -> deleted. The patcher removes the circuit and its detection spans."
            );
        return lines;
    }

    internal static bool Same(CrossingCoverage? a, CrossingCoverage? b)
    {
        if (a == null || b == null)
            return a == b;
        return a.circuits.Count == b.circuits.Count
            && a.circuits.All(c => CircuitCoverage.Same(c.Value, b[c.Key]))
            && a.Residue.SequenceEqual(b.Residue, StringComparer.Ordinal);
    }
}

public interface ICrossingCoverageWorld
{
    IEnumerable<string> MapIds { get; }
    IReadOnlyList<object> Resolve(TargetIdentity identity);
    string? PatternProblem(object controller);
    bool Unsettled(object controller);
    IReadOnlyList<object> Circuits(object controller);
    IReadOnlyList<object?> Spans(object circuit);
    string SpanId(object span);
    SpanRange Range(object span);
    IReadOnlyList<string> SegmentIds(object span);
    bool Registered(object span);
    bool IdRegistered(string id);
    bool Covers(object span);
    bool Connected(SpanRange range);
    IReadOnlyList<double> SegmentLengths(string segment);
    object CreateSpan(object controller, string id, SpanRange range);
    void DestroySpan(object span);
    object CreateCircuit(object controller, CircuitKey key);
    CircuitKey? AdditionKey(object circuit);
    void SetSpans(object circuit, object approachA, object island, object approachB);
    void SetCircuits(object controller, IReadOnlyList<object> circuits);
    double[] Position(object controller);
    double[] Rotation(object controller);
    bool Active(object controller);
    bool IsModObject(object controller);
}

public sealed class CrossingCoverageScene : SceneTargetHandler, IDisposable
{
    public const string Structure = "crossing-coverage-v1",
        RequiredVersion = VersionRequirement.Delivery,
        ComponentType = "Track.Crossings.GradeCrossingController";
    internal const string OwnedPrefix = "CrankyAnt.ScenePatcher.";

    sealed class Circuit
    {
        internal Circuit(CircuitKey key, object? set, object[]? original)
        {
            Key = key;
            Set = set;
            Original = original;
        }

        internal CircuitKey Key { get; }
        internal object? Set { get; set; }
        internal object[]? Original { get; }
    }

    sealed class Baseline
    {
        internal List<Circuit> Circuits { get; } = new List<Circuit>();
        internal List<Circuit> Added { get; } = new List<Circuit>();
        internal List<object> Owned { get; } = new List<object>();
        readonly List<SpanRange> placed = new List<SpanRange>();

        internal bool Placed(SpanRange range) => placed.Any(known => SpanRange.Same(known, range));

        internal void Place(SpanRange range)
        {
            if (!Placed(range))
                placed.Add(range);
        }
    }

    sealed class Snapshot
    {
        internal Snapshot(CrossingCoverage coverage, object? setup, string? bell)
        {
            Coverage = coverage;
            Setup = setup;
            Bell = bell;
        }

        internal CrossingCoverage Coverage { get; }
        internal object? Setup { get; }
        internal string? Bell { get; }
    }

    readonly ICrossingCoverageWorld world;
    readonly Dictionary<object, Baseline> baselines = new Dictionary<object, Baseline>(ByIdentity.Instance);
    readonly ICrossingBellChoiceWorld? bellChoice;
    readonly WholeMove? setup;

    public CrossingCoverageScene(
        ICrossingCoverageWorld world,
        Capability capability,
        WholeMove? setup = null,
        ICrossingBellChoiceWorld? bellChoice = null
    )
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        Capability = capability;
        this.setup = setup;
        this.bellChoice = bellChoice;
    }

    public override bool SupportsCrossingBellChoice => true;

    public override IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
        bellChoice?.BellOptions(target) ?? Array.Empty<CrossingBellOption>();

    public override DependentOutput Output(object target) => setup?.Output(target) ?? DependentOutput.None;

    public override void RetryOutput(object target) => setup?.RetryOutput(target);

    public const string NoActivity =
        "A crossing controller can't be enabled or disabled. Disabling it during a crossing cycle can leave the gates down";
    public bool MovesSetup => setup != null;
    public override IEnumerable<string> MapIds => world.MapIds;
    public override Capability Capability { get; }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (identity.Structure != null && identity.Structure != Structure)
            return Array.Empty<object>();
        return world.Resolve(identity) ?? Array.Empty<object>();
    }

    public override FamilyId FamilyId => FamilyId.CrossingController;

    public IReadOnlyList<string> CoveredSegments(object target, CircuitKey? circuit = null)
    {
        var spans = circuit is not { } key ? world.Circuits(target).SelectMany(world.Spans) : CircuitSpans(target, key);
        return spans
            .OfType<object>()
            .SelectMany(world.SegmentIds)
            .Where(id => !String.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<object?> CircuitSpans(object target, CircuitKey circuit)
    {
        foreach (var set in world.Circuits(target))
        {
            var spans = world.Spans(set);
            var island = spans.ElementAtOrDefault(1);
            var key = CircuitKey.Of(island == null ? null : world.SpanId(island), world.AdditionKey(set));
            if (key == circuit)
                return spans;
        }
        return Array.Empty<object?>();
    }

    public IReadOnlyList<(object? Handle, string? Id)> CircuitSpanReferences(
        object target,
        CircuitKey circuit,
        bool map
    )
    {
        IReadOnlyList<object?>? spans = map
            ? BaselineOf(target).Circuits.FirstOrDefault(value => value.Key == circuit)?.Original
            : CircuitSpans(target, circuit);
        return (spans ?? Array.Empty<object?>())
            .Select(span => (span, span == null ? null : world.SpanId(span)))
            .ToArray();
    }

    public bool LacksDetection(object target) =>
        world.PatternProblem(target) == null && world.Circuits(target).Count == 0;

    public IReadOnlyList<(CircuitKey Key, object? Island)>? MapIslands(object target) =>
        baselines.TryGetValue(target, out var known)
            ? known.Circuits.Select(circuit => (circuit.Key, circuit.Original?[1])).ToArray()
            : null;

    public const string NoCircuits = "The crossing has no circuits";

    bool IsModObject(object target) => world.IsModObject(target);

    bool BuiltAt(object target, Placement placement) =>
        IsModObject(target)
        && placement.Following == null
        && Placements.Same(placement, new Placement(world.Position(target), world.Rotation(target)));

    Baseline BaselineOf(object target)
    {
        if (baselines.TryGetValue(target, out var known))
            return known;
        var problem = world.PatternProblem(target);
        if (problem != null)
            throw new InvalidOperationException(problem);
        var baseline = new Baseline();
        foreach (var set in world.Circuits(target) ?? Array.Empty<object>())
        {
            var read = set == null ? Array.Empty<object?>() : world.Spans(set) ?? Array.Empty<object?>();
            var spans = read.OfType<object>().ToArray();
            if (set == null || read.Count != 3)
                throw new InvalidOperationException(
                    "Detection span count for this circuit: "
                        + read.Count.ToString(CultureInfo.InvariantCulture)
                        + ". A circuit needs three: approach A, the island span, and approach B"
                );
            if (spans.Length != 3)
                throw new InvalidOperationException("A circuit at this crossing is missing a detection span");
            var addition = world.AdditionKey(set);
            if (addition is { } added)
            {
                if (!added.IsAddition || baseline.Added.Any(c => c.Key == added))
                    throw new RefusalKindException(
                        RefusalKind.ReloadRequired,
                        "The patcher can't identify an added circuit on this crossing. "
                            + WindowGuidance.ReloadBeforeEditing
                    );
                baseline.Added.Add(new Circuit(added, set, null));
                baseline.Owned.AddRange(spans.Where(s => !baseline.Owned.Any(o => ReferenceEquals(o, s))));
                foreach (var span in spans.Where(world.Covers))
                    baseline.Place(world.Range(span));
                continue;
            }
            if (spans.Any(s => !world.Registered(s)))
                throw new RefusalKindException(
                    RefusalKind.ReloadRequired,
                    "A span of this crossing is not registered in the track graph under its ID. "
                        + WindowGuidance.ReloadBeforeEditing
                );
            if (spans.Any(s => (world.SpanId(s) ?? "").StartsWith(OwnedPrefix, StringComparison.Ordinal)))
                throw new RefusalKindException(
                    RefusalKind.ReloadRequired,
                    "An earlier edit created the spans for this circuit, so the map's own coverage is unknown. "
                        + WindowGuidance.ReloadBeforeEditing
                );
            var island = world.SpanId(spans[1]);
            if (String.IsNullOrWhiteSpace(island))
                throw new InvalidOperationException("The patcher can't identify a circuit whose island span has no ID");
            var key = CircuitKey.Native(island);
            if (baseline.Circuits.Any(c => c.Key == key || ReferenceEquals(c.Set, set)))
                throw new InvalidOperationException(
                    "Two circuits of this crossing share island span "
                        + island
                        + ", so the patcher can't tell them apart"
                );
            baseline.Circuits.Add(new Circuit(key, set, spans));
        }
        if (baseline.Circuits.Count == 0 && !IsModObject(target))
            throw new InvalidOperationException(NoCircuits);
        baselines.Add(target, baseline);
        return baseline;
    }

    public override void Release(object target)
    {
        if (!baselines.TryGetValue(target, out var baseline))
            return;
        string? problem = null;
        foreach (var span in baseline.Owned.ToList())
        {
            try
            {
                Retire(baseline, span);
            }
            catch (Exception e)
            {
                problem = problem ?? PatcherLog.Reason(e);
            }
        }
        if (baseline.Owned.Count > 0)
            throw new InvalidOperationException(
                "Owned span IDs still registered: "
                    + String.Join(", ", baseline.Owned.Select(world.SpanId))
                    + (problem == null ? "" : ". " + problem)
            );
        bellChoice?.SetBellDefinition(target, null);
        baselines.Remove(target);
    }

    public override bool Unsettled(object target) => world.Unsettled(target);

    public void Dispose()
    {
        foreach (var entry in baselines.ToArray())
        {
            var target = entry.Key;
            var baseline = entry.Value;
            try
            {
                if (world.PatternProblem(target) == null)
                {
                    var native = baseline.Circuits.Select(c => new KeyValuePair<CircuitKey, CircuitCoverage>(
                        c.Key,
                        CircuitCoverage.Native(NativeIds(c))
                    ));
                    Write(target, baseline, new CrossingCoverage(native).AsComplete());
                }
            }
            catch { }
            foreach (var span in baseline.Owned.ToList())
            {
                try
                {
                    Retire(baseline, span);
                }
                catch { }
            }
            try
            {
                bellChoice?.SetBellDefinition(target, null);
            }
            catch { }
        }
        baselines.Clear();
    }

    public override void Preflight(object target)
    {
        var problem = world.PatternProblem(target);
        if (problem != null)
            throw new InvalidOperationException(problem);
        var baseline = BaselineOf(target);
        var difference = Coherence(target, baseline, false);
        if (difference != null)
            throw new RefusalKindException(
                RefusalKind.ReloadRequired,
                "The crossing's circuits differ from their native or patched coverage: "
                    + difference
                    + ". "
                    + WindowGuidance.ReloadBeforeEditing
            );
    }

    public override void CheckRelationships(object target, ObjectState state)
    {
        if (state == null)
            return;
        if (state.CrossingBell != null)
        {
            if (bellChoice == null)
                throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
            bellChoice.CheckBellDefinition(target, state.CrossingBell);
        }
        if (setup == null)
        {
            if (
                state.Following != null
                || (state.Placement != null && !BuiltAt(target, state.Placement))
                || state.Active != null
            )
                throw new InvalidOperationException(
                    "This controller supports crossing relationships only. The game controls its placement and activity."
                );
        }
        else
        {
            if (state.Active != null)
                throw new RefusalException(RefusalCode.CrossingNoActivity, NoActivity);
            var refusal = state.HasPlacement ? setup.Refusal(target) : null;
            if (refusal != null)
                throw new RefusalException(refusal);
        }
        if (state.Marker != null)
            throw new InvalidOperationException("This object doesn't support a track-marker relationship");
        if (state.Starter != null)
            throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
        if (state.Coverage == null)
            return;
        Validate(target, BaselineOf(target), state.Coverage, state.Coverage.Complete);
    }

    internal override void CheckLoadedCoverage(object target, CrossingCoverage coverage) =>
        Validate(target, BaselineOf(target), coverage, coverage.Complete, LostRanges(coverage));

    void Validate(
        object target,
        Baseline baseline,
        CrossingCoverage coverage,
        bool allowNative,
        IReadOnlyList<SpanRange>? lostTrack = null
    )
    {
        foreach (var circuit in coverage.Circuits)
        {
            var own = baseline.Circuits.FirstOrDefault(c => c.Key == circuit.Key);
            if (circuit.Value.Kind != CircuitKind.Added && own == null)
                throw new InvalidOperationException(
                    "Circuit "
                        + circuit.Key
                        + " doesn't belong to this crossing. It may have changed or belong to another map"
                );
            if (
                circuit.Value.Kind == CircuitKind.Native
                && (
                    !allowNative
                    || own == null
                    || circuit.Value.SpanIds is not { } spanIds
                    || !spanIds.SequenceEqual(NativeIds(own), StringComparer.Ordinal)
                )
            )
                throw new InvalidOperationException(
                    "Select tracks for circuit " + circuit.Key + " or explicitly detach it"
                );
            if (circuit.Value.Ranges is not { } ranges)
                continue;
            for (var i = 0; i < 3; i++)
            {
                if (!baseline.Placed(ranges[i]) && lostTrack?.Any(range => SpanRange.Same(range, ranges[i])) != true)
                    RequireTrack(circuit.Key, i, ranges[i]);
            }
        }
        if (coverage.MayLackDetection)
            return;
        var effective = Effective(target, baseline, coverage);
        if (effective.Circuits.Count != 0 && effective.Circuits.All(c => c.Value.Kind == CircuitKind.Detached))
            throw new InvalidOperationException(
                "Detaching every circuit would leave the crossing without detection. Keep or select coverage for at least one circuit."
            );
        if (allowNative || lostTrack is { Count: > 0 })
            return;
        var observed = Observed(target, baseline);
        if (
            observed.Circuits.Any(c => observed.Attached(c.Key) && !observed.LostTrack.Contains(c.Key))
            && !effective.Circuits.Any(c => HasTrack(baseline, c.Key, c.Value))
        )
            throw new InvalidOperationException(
                "This change would leave the crossing unable to detect trains. Keep a working circuit or select tracks for another circuit first."
            );
    }

    bool HasTrack(Baseline baseline, CircuitKey circuit, CircuitCoverage coverage) =>
        coverage.Kind switch
        {
            CircuitKind.Detached => false,
            CircuitKind.Native => baseline
                .Circuits.First(c => c.Key == circuit)
                .Original?.OfType<object>()
                .All(world.Covers) == true,
            _ => coverage.Ranges?.All(range => Unresolved(range) == null && world.Connected(range)) == true,
        };

    CrossingCoverage Effective(object target, Baseline baseline, CrossingCoverage coverage) =>
        coverage.Complete ? coverage : CrossingCoverage.Overlay(Observed(target, baseline), coverage) ?? coverage;

    internal override void CheckNewCoverage(object target, CircuitKey circuit, CircuitCoverage? coverage)
    {
        var observed = Observed(target, BaselineOf(target));
        var takenAway = coverage == null ? circuit.IsAddition : coverage.Kind == CircuitKind.Detached;
        if (takenAway && observed.OthersLostTrack(circuit))
            throw new InvalidOperationException(
                "Detaching or deleting this circuit would leave the crossing without detection. Set up detection on another circuit first."
            );
        if (coverage?.Ranges is not { } ranges)
            return;
        for (var i = 0; i < 3; i++)
        {
            RequireTrack(circuit, i, ranges[i]);
            if (!world.Connected(ranges[i]))
                throw new InvalidOperationException(Crossings.CircuitSpans.NotConnected(CircuitCoverage.Roles[i]).Text);
        }
    }

    internal override void KeepLostCircuits(object target, CrossingCoverage coverage)
    {
        var baseline = BaselineOf(target);
        foreach (var range in LostRanges(coverage))
            baseline.Place(range);
    }

    internal override bool LostCircuits(object target, CrossingCoverage coverage)
    {
        var baseline = BaselineOf(target);
        return coverage.Circuits.Any(circuit =>
                circuit.Value.Kind != CircuitKind.Detached && !HasTrack(baseline, circuit.Key, circuit.Value)
            )
            || baseline.Circuits.Any(circuit =>
                coverage[circuit.Key] == null
                && !HasTrack(baseline, circuit.Key, CircuitCoverage.Native(NativeIds(circuit)))
            );
    }

    SpanRange[] LostRanges(CrossingCoverage coverage) =>
        coverage
            .Circuits.SelectMany(circuit => circuit.Value.Ranges ?? Array.Empty<SpanRange>())
            .Where(range =>
                OffTrack(range) != null || !TrackLocation.Same(range.From, range.To) && !world.Connected(range)
            )
            .ToArray();

    void RequireTrack(CircuitKey circuit, int role, SpanRange range)
    {
        var problem = Unresolved(range);
        if (problem != null)
            throw new InvalidOperationException(
                circuit.Name + " " + CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + ": " + problem
            );
    }

    string? OffTrack(SpanRange range) =>
        TrackLocationRule.Problem(range.From, world.SegmentLengths(range.From.Segment))
        ?? TrackLocationRule.Problem(range.To, world.SegmentLengths(range.To.Segment));

    string? Unresolved(SpanRange range) =>
        OffTrack(range) ?? (TrackLocation.Same(range.From, range.To) ? "The span has zero length" : null);

    internal override IReadOnlyList<double>? SegmentLengths(object target, string segment) =>
        world.SegmentLengths(segment);

    public override object Capture(object target)
    {
        var baseline = BaselineOf(target);
        return new Snapshot(Observed(target, baseline), setup?.Capture(target), bellChoice?.BellDefinition(target));
    }

    public override ObjectState Read(object target)
    {
        var baseline = BaselineOf(target);
        return new ObjectState(
            new Placement(world.Position(target), world.Rotation(target)),
            world.Active(target),
            null,
            Observed(target, baseline),
            null,
            bellChoice?.BellDefinition(target)
        );
    }

    CrossingCoverage Observed(object target, Baseline baseline)
    {
        var members = world.Circuits(target) ?? Array.Empty<object>();
        var circuits = baseline
            .Circuits.Select(c => new KeyValuePair<CircuitKey, CircuitCoverage>(c.Key, Classify(c, members, baseline)))
            .ToList();
        foreach (var added in baseline.Added.Where(c => members.Any(m => ReferenceEquals(m, c.Set))))
            circuits.Add(new KeyValuePair<CircuitKey, CircuitCoverage>(added.Key, Classify(added, members, baseline)));
        var inUse = baseline
            .Circuits.Concat(baseline.Added)
            .Where(c => members.Any(m => ReferenceEquals(m, c.Set)))
            .SelectMany(SpansOf)
            .ToList();
        return new CrossingCoverage(
            circuits,
            baseline
                .Owned.Where(o => !inUse.Any(u => ReferenceEquals(u, o)) && world.Registered(o))
                .Select(world.SpanId),
            baseline
                .Circuits.Concat(baseline.Added)
                .Where(c =>
                    members.Any(m => ReferenceEquals(m, c.Set))
                    && SpansOf(c).OfType<object>().Any(s => !world.Covers(s))
                )
                .Select(c => c.Key)
        ).AsComplete();
    }

    CircuitCoverage Classify(Circuit circuit, IReadOnlyList<object> members, Baseline baseline)
    {
        if (!members.Any(m => ReferenceEquals(m, circuit.Set)))
            return circuit.Original == null
                ? CircuitCoverage.Detached
                : CircuitCoverage.DetachedFrom(NativeRanges(circuit.Original));
        var spans = SpansOf(circuit).ToArray();
        var present = spans.OfType<object>().ToArray();
        var owned =
            spans.Length == 3
            && present.Length == 3
            && present.All(s => baseline.Owned.Any(o => ReferenceEquals(o, s)));
        if (circuit.Original == null)
            return owned
                ? CircuitCoverage.Added(world.Range(present[0]), world.Range(present[1]), world.Range(present[2]))
                : throw new InvalidOperationException(circuit.Key.Name + " uses spans this patcher does not own");
        if (spans.Length == 3 && spans.Zip(circuit.Original, ReferenceEquals).All(x => x))
            return CircuitCoverage.Native(NativeIds(circuit), NativeRanges(circuit.Original));
        if (owned)
            return CircuitCoverage.Tracks(world.Range(present[0]), world.Range(present[1]), world.Range(present[2]));
        throw new InvalidOperationException(
            "Circuit " + circuit.Key + " uses spans other than the map's own detection spans or spans this patcher owns"
        );
    }

    IReadOnlyList<object?> SpansOf(Circuit circuit) =>
        circuit.Set == null ? Array.Empty<object?>() : world.Spans(circuit.Set) ?? Array.Empty<object?>();

    string[] NativeIds(Circuit circuit) => (circuit.Original ?? Array.Empty<object>()).Select(world.SpanId).ToArray();

    SpanRange[]? NativeRanges(object[] spans)
    {
        try
        {
            var read = spans.Select(world.Range).ToArray();
            return read.Any(r => r == null) ? null : read;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public override void Apply(object target, ObjectState state)
    {
        if (state.Marker != null)
            throw new InvalidOperationException("This object doesn't support a track-marker relationship");
        if (
            setup == null
            && state.Placement != null
            && !Placements.Same(state.Placement, new Placement(world.Position(target), world.Rotation(target)))
        )
            throw new InvalidOperationException("Crossing coverage does not move the crossing");
        if (state.Active != null && state.Active.Value != world.Active(target))
            throw new InvalidOperationException("Crossing coverage does not change the crossing's activity");
        var baseline = BaselineOf(target);
        if (setup != null && state.Placement != null && !setup.At(target, state.Placement))
            setup.Move(target, state.Placement);
        if (state.Coverage != null)
        {
            var desired = Effective(target, baseline, state.Coverage);
            Validate(target, baseline, state.Coverage, true);
            Write(target, baseline, desired);
            var difference = Verify(target, baseline, desired);
            if (difference != null)
                throw new InvalidOperationException(
                    "The crossing's coverage didn't match the new setting: " + difference
                );
        }
        if (state.CrossingBell != null && state.CrossingBell != bellChoice?.BellDefinition(target))
        {
            if (bellChoice == null)
                throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
            bellChoice.SetBellDefinition(target, state.CrossingBell);
        }
    }

    public override bool Restore(object target, object snapshot)
    {
        try
        {
            var baseline = BaselineOf(target);
            var captured = (Snapshot)snapshot;
            var restored = setup == null || captured.Setup == null || setup.Restore(target, captured.Setup);
            if (captured.Bell != null && bellChoice != null && captured.Bell != bellChoice.BellDefinition(target))
            {
                try
                {
                    bellChoice.SetBellDefinition(target, captured.Bell);
                }
                catch
                {
                    restored = false;
                }
            }
            Write(target, baseline, captured.Coverage);
            var coverageRestored = Verify(target, baseline, captured.Coverage) == null;
            return coverageRestored && restored;
        }
        catch
        {
            return false;
        }
    }

    void Write(object target, Baseline baseline, CrossingCoverage coverage)
    {
        var used = new List<object>();
        var created = new List<object>();
        var assignment = new Dictionary<Circuit, object[]>();
        var additions = new List<Circuit>();
        try
        {
            foreach (
                var entry in coverage
                    .Circuits.Where(c => c.Value.Kind == CircuitKind.Added)
                    .OrderBy(c => c.Key.ToString(), StringComparer.Ordinal)
            )
                additions.Add(
                    baseline.Added.FirstOrDefault(c => c.Key == entry.Key) ?? new Circuit(entry.Key, null, null)
                );
            foreach (var circuit in baseline.Circuits.Concat(additions))
            {
                var wanted = coverage[circuit.Key]
                    ?? throw new InvalidOperationException("Circuit " + circuit.Key + " has no coverage to apply");
                if (wanted.Ranges is not { } ranges)
                {
                    assignment[circuit] = circuit.Original
                        ?? throw new InvalidOperationException(circuit.Key.Name + " has no spans to keep");
                    continue;
                }
                var current = SpansOf(circuit).ToArray();
                var spans = new object[3];
                for (var i = 0; i < 3; i++)
                {
                    var range = ranges[i];
                    bool Fits(object? s) =>
                        s != null
                        && baseline.Owned.Any(o => ReferenceEquals(o, s))
                        && !used.Any(u => ReferenceEquals(u, s))
                        && world.Registered(s)
                        && SpanRange.Same(world.Range(s), range);
                    var reuse =
                        current.Length == 3 && Fits(current[i]) ? current[i] : baseline.Owned.FirstOrDefault(Fits);
                    if (reuse == null)
                    {
                        reuse = world.CreateSpan(target, NewId(circuit.Key.SpanStem, CircuitCoverage.Roles[i]), range)
                            ?? throw new InvalidOperationException("The owned span was not created");
                        created.Add(reuse);
                        baseline.Owned.Add(reuse);
                    }
                    used.Add(reuse);
                    spans[i] = reuse;
                }
                assignment[circuit] = spans;
            }
            foreach (var span in created)
            {
                var range = world.Range(span);
                var covers = world.Covers(span);
                if (!world.Registered(span) || (!covers && !baseline.Placed(range)))
                    throw new InvalidOperationException(
                        "The owned span " + world.SpanId(span) + " either failed to register or covers no track"
                    );
                if (covers)
                    baseline.Place(range);
            }
#if SCENE_PATCHER_FAULTS
            if (created.Count > 0 && additions.Any(a => a.Set == null))
                FaultInjection.TripBetweenAdditionSteps();
#endif
            foreach (var addition in additions.Where(a => a.Set == null))
                addition.Set = world.CreateCircuit(target, addition.Key)
                    ?? throw new InvalidOperationException("The patcher couldn't create the added circuit");
#if SCENE_PATCHER_FAULTS
        }
        catch (Exception e) when (!FaultInjection.IsInterruption(e))
        {
#else
        }
        catch
        {
#endif
            foreach (var span in created)
            {
                try
                {
                    Retire(baseline, span);
                }
                catch { }
            }
            throw;
        }
        foreach (var addition in additions.Where(a => !baseline.Added.Contains(a)))
            baseline.Added.Add(addition);
        foreach (var circuit in baseline.Circuits.Concat(additions))
        {
            var spans = assignment[circuit];
            var set = SetOf(circuit);
            var current = (world.Spans(set) ?? Array.Empty<object?>()).ToArray();
            if (current.Length != 3 || !current.Zip(spans, ReferenceEquals).All(x => x))
                world.SetSpans(set, spans[0], spans[1], spans[2]);
        }
        var members = baseline
            .Circuits.Where(c => coverage[c.Key]?.Kind != CircuitKind.Detached)
            .Concat(additions)
            .Select(SetOf)
            .ToList();
        var now = world.Circuits(target) ?? Array.Empty<object>();
        if (now.Count != members.Count || !now.Zip(members, ReferenceEquals).All(x => x))
            world.SetCircuits(target, members);
        baseline.Added.RemoveAll(c => !additions.Contains(c));
        foreach (var span in baseline.Owned.Where(o => !used.Any(u => ReferenceEquals(u, o))).ToList())
        {
            Retire(baseline, span);
        }
    }

    static object SetOf(Circuit circuit) =>
        circuit.Set ?? throw new InvalidOperationException(circuit.Key.Name + " has no circuit set");

    void Retire(Baseline baseline, object span)
    {
        world.DestroySpan(span);
        if (!world.Registered(span))
            baseline.Owned.Remove(span);
    }

    string NewId(string key, string role)
    {
        var stem = OwnedPrefix + key + "." + role;
        var id = stem;
        for (var n = 2; world.IdRegistered(id); n++)
            id = stem + "." + n;
        return id;
    }

    string? Verify(object target, Baseline baseline, CrossingCoverage coverage)
    {
        CrossingCoverage observed;
        try
        {
            observed = Observed(target, baseline);
        }
        catch (InvalidOperationException e)
        {
            return PatcherLog.Reason(e);
        }
        foreach (var circuit in coverage.Circuits)
        {
            var actual = observed[circuit.Key];
            if (!CircuitCoverage.Same(actual, circuit.Value))
                return circuit.Key.Name
                    + ". Actual coverage: "
                    + (actual?.ToString() ?? "absent")
                    + ". Expected coverage: "
                    + circuit.Value;
        }
        if (
            observed.Circuits.Where(c => coverage[c.Key] == null).Select(c => (CircuitKey?)c.Key).FirstOrDefault() is
            { } left
        )
            return left.Name + " remains on the crossing";
        return Coherence(target, baseline, true);
    }

    string? Coherence(object target, Baseline baseline, bool residue)
    {
        var members = world.Circuits(target) ?? Array.Empty<object>();
        if (members.Any(m => !baseline.Circuits.Concat(baseline.Added).Any(c => ReferenceEquals(c.Set, m))))
            return "the crossing evaluates a circuit the patcher doesn't recognize";
        if (members.Distinct(ByIdentity.Instance).Count() != members.Count)
            return "the crossing evaluates the same circuit twice";
        var order = baseline
            .Circuits.Concat(baseline.Added.OrderBy(c => c.Key.ToString(), StringComparer.Ordinal))
            .Where(c => members.Any(m => ReferenceEquals(m, c.Set)))
            .Select(SetOf);
        if (!order.SequenceEqual(members, ByIdentity.Instance))
            return "the circuits are out of order. Native circuits must come first, followed by detection additions in sorted order";
        var inUse = new List<object>();
        foreach (var circuit in baseline.Circuits.Concat(baseline.Added))
        {
            var member = members.Any(m => ReferenceEquals(m, circuit.Set));
            if (circuit.Original == null && !member)
                continue;
            try
            {
                Classify(circuit, members, baseline);
            }
            catch (InvalidOperationException e)
            {
                return PatcherLog.Reason(e);
            }
            if (member)
                inUse.AddRange(
                    SpansOf(circuit).OfType<object>().Where(s => baseline.Owned.Any(o => ReferenceEquals(o, s)))
                );
            var lost = circuit.Original?.FirstOrDefault(s => !world.Registered(s));
            if (lost != null)
                return "map span " + world.SpanId(lost) + " is not registered";
        }
        foreach (var span in baseline.Owned)
        {
            if (!inUse.Any(u => ReferenceEquals(u, span)))
            {
                if (!residue)
                    continue;
                return "owned span " + world.SpanId(span) + " remains without a circuit";
            }
            if (!world.Registered(span))
                return "owned span " + world.SpanId(span) + " is not registered";
            if (!baseline.Placed(world.Range(span)) && !world.Covers(span))
                return "something else moved the ends of owned span " + world.SpanId(span) + ", and it covers no track";
        }
        return null;
    }
}

internal static class Placements
{
    internal static bool Same(Placement? a, Placement? b)
    {
        if (
            a == null
            || b == null
            || a.Position == null
            || b.Position == null
            || a.Rotation == null
            || b.Rotation == null
        )
            return false;
        for (var i = 0; i < 3; i++)
            if (Math.Abs(a.Position[i] - b.Position[i]) > 0.01)
                return false;
        double dot = 0,
            la = 0,
            lb = 0;
        for (var i = 0; i < 4; i++)
        {
            dot += a.Rotation[i] * b.Rotation[i];
            la += a.Rotation[i] * a.Rotation[i];
            lb += b.Rotation[i] * b.Rotation[i];
        }
        return la > 0 && lb > 0 && Math.Abs(dot) / Math.Sqrt(la * lb) > 0.99999;
    }
}
