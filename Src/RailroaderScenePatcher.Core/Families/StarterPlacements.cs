// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public sealed class StarterCarPlacement
{
    public string Setup { get; }
    public bool SetupActive { get; }
    public int Index { get; }
    public int Count { get; }
    public object Marker { get; }
    public IReadOnlyList<string> Cars { get; }
    public bool Wreck => currentWreck != null ? currentWreck() : wreck;
    readonly bool wreck;
    readonly Func<bool>? currentWreck;
    public object? Handle { get; }

    public StarterCarPlacement(
        string setup,
        bool setupActive,
        int index,
        int count,
        object marker,
        IEnumerable<string>? cars,
        bool wreck,
        object? handle = null,
        Func<bool>? currentWreck = null
    )
    {
        Setup = setup;
        SetupActive = setupActive;
        Index = index;
        Count = count;
        Marker = marker;
        Cars = (cars ?? Enumerable.Empty<string>()).ToArray();
        this.wreck = wreck;
        Handle = handle;
        this.currentWreck = currentWreck;
    }
}

public enum StarterUse
{
    None,
    Used,
    Unused,
}

public sealed class StarterSetups
{
    readonly StarterCarPlacement[] placements;

    public StarterSetups(IEnumerable<StarterCarPlacement>? placements)
    {
        this.placements = (placements ?? Enumerable.Empty<StarterCarPlacement>())
            .Where(p => p != null && p.Marker != null)
            .ToArray();
    }

    public static StarterSetups Unreadable(string? error) =>
        new StarterSetups(null) { Readable = false, Error = String.IsNullOrEmpty(error) ? "unknown error" : error };

    [MemberNotNullWhen(false, nameof(Error))]
    public bool Readable { get; private set; } = true;
    public string? Error { get; private set; }
    public IEnumerable<object> Markers => placements.Select(placement => placement.Marker);

    public StarterReading Reading(object? marker, string markerType, bool crossingPad) =>
        new StarterReading(
            BindingRules.Need(markerType, crossingPad, Use(marker) == StarterUse.Used),
            Readers(marker),
            Readable ? null : StarterPlacements.Unreadable(Error)
        );

    public StarterUse Use(object? marker)
    {
        if (marker == null)
            return StarterUse.None;
        var holding = placements.Where(p => ReferenceEquals(p.Marker, marker)).ToArray();
        return holding.Length == 0 ? StarterUse.None
            : holding.Any(p => p.SetupActive) ? StarterUse.Used
            : StarterUse.Unused;
    }

    public FamilyId Family(object? marker, FamilyId otherwise, bool sharesSetupHolder = false)
    {
        switch (Use(marker))
        {
            case StarterUse.Used:
                return FamilyId.StarterPlacement;
            case StarterUse.Unused:
                return FamilyId.None;
            default:
                return sharesSetupHolder && Readable ? FamilyId.None : otherwise;
        }
    }

    public IReadOnlyList<SetupReader> Readers(object? marker) =>
        Reading(marker).Select(StarterPlacements.Reader).ToArray();

    public IReadOnlyList<StarterCarPlacement> Reading(object? marker) =>
        marker == null
            ? Array.Empty<StarterCarPlacement>()
            : placements.Where(p => p.SetupActive && ReferenceEquals(p.Marker, marker)).ToArray();

    public IReadOnlyList<StarterCarPlacement> Placements(string setup) =>
        placements.Where(p => p.SetupActive && p.Setup == setup).OrderBy(p => p.Index).ToArray();

    public StarterCarPlacement? ReaderRefusal(object? marker, out Refusal refusal)
    {
        if (!Readable)
        {
            refusal = new Refusal(RefusalCode.Setups, StarterPlacements.Unreadable(Error));
            return null;
        }
        var readers = Reading(marker);
        if (readers.Count == 1)
        {
            refusal = Refusal.None;
            return readers[0];
        }
        refusal =
            readers.Count == 0
                ? new Refusal(RefusalCode.NoReader, StarterPlacements.NoReader)
                : new Refusal(
                    RefusalCode.SeveralReaders,
                    StarterPlacements.SeveralReaders(readers.Select(StarterPlacements.CarPlacementLabel).ToArray())
                );
        return null;
    }

    public StarterCarPlacement? Reader(object? marker, out string? refusal)
    {
        var found = ReaderRefusal(marker, out var detail);
        refusal = detail.Detail;
        return found;
    }
}

public sealed class StarterSetting
{
    public StarterSetting(string? setup, MarkerBinding? track)
        : this(setup, track, null) { }

    public StarterSetting(string? setup, MarkerBinding? track, bool? wreck)
    {
        Setup = setup;
        Track = track;
        Wreck = wreck;
    }

    public string? Setup { get; }
    public MarkerBinding? Track { get; }
    public bool? Wreck { get; }

    internal static StarterSetting? Overlay(StarterSetting? under, StarterSetting? mod) =>
        mod == null ? under
        : under == null ? mod
        : new StarterSetting(mod.Setup ?? under.Setup, mod.Track ?? under.Track, mod.Wreck ?? under.Wreck);

    internal static bool Same(StarterSetting? a, StarterSetting? b) =>
        a == null ? b == null : b != null && MarkerBinding.Same(a.Track, b.Track) && a.Wreck == b.Wreck;
}

public sealed class StarterTrackException : Exception
{
    public StarterTrackException(string reason)
        : this(reason, StarterCutFindingKind.DoesNotFit) { }

    internal StarterTrackException(string reason, StarterCutFindingKind kind)
        : base(reason)
    {
        Kind = kind;
    }

    internal StarterCutFindingKind Kind { get; }
}

public readonly struct StarterCutCheck(string? problem, string? note)
{
    public string? Problem => problem;
    public string? Note => note;
}

internal enum StarterCutFindingKind
{
    DoesNotFit,
    BlocksAnotherCut,
    Unchecked,
}

internal sealed class StarterCutFinding(string text, StarterCutFindingKind kind)
{
    internal string Text => text;
    internal StarterCutFindingKind Kind => kind;
}

public sealed class StarterCut
{
    public StarterCut(StarterCarPlacement placement, TrackLocation? front, double length)
    {
        Placement = placement;
        Front = front;
        Length = length;
    }

    public StarterCarPlacement Placement { get; }
    public TrackLocation? Front { get; }
    public double Length { get; }
}

public static class StarterCutRule
{
    public const double Step = 1.5,
        CarRadius = 0.75,
        CarHalfWidth = 1.0,
        MaxVerticalSeparation = 4.0,
        BodyStep = 0.5;

    public static IReadOnlyList<TrackLocation> SampledTrackLocations(
        IStarterPlacementWorld track,
        TrackLocation front,
        double length
    )
    {
        var found = new List<TrackLocation>();
        var at = front;
        var distance = (float)length;
        var rest = distance - (float)Math.Floor(distance / 1.5f) * 1.5f;
        for (var done = 0f; done < distance; done += 1.5f)
        {
            found.Add(at);
            if (done + 1.5f < distance)
                at = track.Move(at, -1.5f);
        }
        found.Add(track.Move(at, -rest));
        return found;
    }

    public static IReadOnlyList<double[]> Body(
        IStarterPlacementWorld track,
        TrackLocation? front,
        double length,
        out string? error
    )
    {
        var body = Body(track, front, length, out StarterCutFinding? finding);
        error = finding?.Text;
        return body;
    }

    static StarterCutFinding NoTrackPoint =>
        new StarterCutFinding(
            "the patcher can't find a track point for the marker's track location.",
            StarterCutFindingKind.DoesNotFit
        );

    static StarterCutFinding Found(StarterTrackException e) =>
        new StarterCutFinding(PatcherLog.Reason(e) ?? "", e.Kind);

    static List<double[]> Body(
        IStarterPlacementWorld track,
        TrackLocation? front,
        double length,
        out StarterCutFinding? finding
    )
    {
        var points = new List<double[]>();
        finding = null;
        if (front == null)
        {
            finding = NoTrackPoint;
            return points;
        }
        try
        {
            var at = front;
            points.Add(track.Position(at));
            for (var done = 0.0; done < length; done += BodyStep)
            {
                at = track.Move(at, -Math.Min(BodyStep, length - done));
                points.Add(track.Position(at));
            }
        }
        catch (StarterTrackException e)
        {
            finding = Found(e);
        }
        return points;
    }

    public static IReadOnlyList<double[]> Body(IStarterPlacementWorld track, TrackLocation? front, double length) =>
        Body(track, front, length, out string? _);

    static bool Blocks(IReadOnlyList<double[]> body, double[] point)
    {
        for (var i = 0; i < body.Count; i++)
        {
            var a = body[i];
            if (Math.Abs(point[1] - a[1]) > MaxVerticalSeparation)
                continue;
            if (Horizontal(point, a) <= CarRadius)
                return true;
            if (i + 1 == body.Count)
                continue;
            var b = body[i + 1];
            double dx = b[0] - a[0],
                dz = b[2] - a[2],
                length = dx * dx + dz * dz;
            if (length <= 0)
                continue;
            var t = ((point[0] - a[0]) * dx + (point[2] - a[2]) * dz) / length;
            if (t < 0 || t > 1)
                continue;
            double px = a[0] + t * dx - point[0],
                pz = a[2] + t * dz - point[2];
            if (Math.Sqrt(px * px + pz * pz) <= CarHalfWidth + CarRadius)
                return true;
        }
        return false;
    }

    static double Horizontal(double[] a, double[] b)
    {
        double dx = a[0] - b[0],
            dz = a[2] - b[2];
        return Math.Sqrt(dx * dx + dz * dz);
    }

    static StarterCutFinding? Failure(
        IStarterPlacementWorld track,
        StarterCut cut,
        IReadOnlyList<KeyValuePair<StarterCut, IReadOnlyList<double[]>>> placed,
        out StarterCut? blocker
    )
    {
        blocker = null;
        if (cut.Front is not { } front)
            return NoTrackPoint;
        try
        {
            foreach (var at in SampledTrackLocations(track, front, cut.Length))
            {
                var unplaceable = track.Unplaceable(at);
                if (unplaceable != null)
                    return new StarterCutFinding(unplaceable, StarterCutFindingKind.DoesNotFit);
                var point = track.Position(at);
                foreach (var other in placed)
                    if (Blocks(other.Value, point))
                    {
                        blocker = other.Key;
                        return new StarterCutFinding(
                            "Blocked by the cut for " + StarterPlacements.CarPlacementLabel(other.Key.Placement) + ".",
                            StarterCutFindingKind.DoesNotFit
                        );
                    }
            }
        }
        catch (StarterTrackException e)
        {
            return Found(e);
        }
        return null;
    }

    public static string? Problem(IStarterPlacementWorld track, IReadOnlyList<StarterCut> cuts, object marker) =>
        Finding(track, cuts, marker)?.Text;

    internal static StarterCutFinding? Finding(
        IStarterPlacementWorld track,
        IReadOnlyList<StarterCut> cuts,
        object marker
    )
    {
        var placed = new List<KeyValuePair<StarterCut, IReadOnlyList<double[]>>>();
        foreach (var cut in cuts)
        {
            var failure = Failure(track, cut, placed, out var blocker);
            var reason = failure?.Text;
            if (failure == null)
            {
                var body = Body(track, cut.Front, cut.Length, out failure);
                if (failure == null)
                {
                    placed.Add(new KeyValuePair<StarterCut, IReadOnlyList<double[]>>(cut, body));
                    continue;
                }
                reason =
                    failure.Kind == StarterCutFindingKind.Unchecked
                        ? failure.Text
                        : "the track under the cut cannot be followed: " + failure.Text;
            }
            var ownCut = ReferenceEquals(cut.Placement.Marker, marker);
            if (!ownCut && (blocker == null || !ReferenceEquals(blocker.Placement.Marker, marker)))
                continue;
            var carCut = StarterPlacements.CarPlacementLabel(cut.Placement) + " (" + Cars(cut) + ")";
            var prefix =
                ownCut && failure.Kind == StarterCutFindingKind.Unchecked
                    ? "The patcher can't check whether the whole cut for " + carCut + " fits with its front at "
                : ownCut ? "The cut for " + carCut + " does not fit with its front at "
                : "This cut blocks the cut for " + carCut + ". The setup places that cut later, with its front at ";
            return new StarterCutFinding(
                prefix + cut.Front?.Display + ": " + reason,
                ownCut ? failure.Kind : StarterCutFindingKind.BlocksAnotherCut
            );
        }
        return null;
    }

    static string Cars(StarterCut cut) =>
        (cut.Placement.Cars.Count == 0 ? "no cars" : String.Join(", ", cut.Placement.Cars))
        + ", "
        + DisplayText.Number(cut.Length)
        + " m";
}

public sealed class StarterReading
{
    public BindingNeed Need { get; }
    public IReadOnlyList<SetupReader> Readers { get; }
    public string? Note { get; }

    public StarterReading(BindingNeed need, IReadOnlyList<SetupReader>? readers, string? note)
    {
        Need = need;
        Readers = readers ?? Array.Empty<SetupReader>();
        Note = note;
    }
}

public sealed class SetupReader
{
    public SetupReader(string setup, int index, int count, IEnumerable<string>? cars, bool wreck)
    {
        Setup = setup;
        Index = index;
        Count = count;
        Cars = (cars ?? Enumerable.Empty<string>()).ToArray();
        Wreck = wreck;
    }

    public string Setup { get; }
    public int Index { get; }
    public int Count { get; }
    public IReadOnlyList<string> Cars { get; }
    public bool Wreck { get; }
    public string Description =>
        "setup "
        + Setup
        + ", car placement "
        + (Index + 1)
        + " of "
        + Count
        + ": cars "
        + (Cars.Count == 0 ? "none" : String.Join(", ", Cars))
        + "; wreck: "
        + (Wreck ? "yes" : "no");
    public string Line => "Read by " + Description;

    internal static bool Same(SetupReader a, SetupReader b) =>
        a.Setup == b.Setup
        && a.Index == b.Index
        && a.Count == b.Count
        && a.Wreck == b.Wreck
        && a.Cars.SequenceEqual(b.Cars, StringComparer.Ordinal);
}

public static class StarterPlacements
{
    public static string Unreadable(string? error) => UnreadableReason(error);

    public static string UnreadableReason(string? error) =>
        "The patcher couldn't identify starter placement markers because it couldn't read the new-game setups: "
        + error;

    public const string NoTrackPoint = "the patcher can't find a track point for the marker's track location";
    internal const string UncheckedCut = "The patcher can't check whether the whole cut fits. ";
    internal const string PositionNote = "Only the track location decides where the cars start.";
    internal const string WreckValuesHelp =
        "To remove this mod's value, select the Start derailed setting the cars would have without this mod.";
    internal const string SameWreck = "The car placement already has the selected Start derailed setting.";

    internal static string WreckAction(bool wreck) => wreck ? "Start derailed: Yes" : "Start derailed: No";

    internal static Refusal? WreckRefusal(StarterSetups? setups, IReadOnlyList<SetupReader>? readers)
    {
        if (setups is { Readable: false } unreadable)
            return new Refusal(RefusalCode.Setups, unreadable.Error);
        var count = readers?.Count ?? 0;
        return count == 1 ? null
            : count == 0 ? new Refusal(RefusalCode.NoReader)
            : new Refusal(RefusalCode.SeveralReaders);
    }

    internal static string? WreckReason(StarterSetups? setups, IReadOnlyList<SetupReader>? readers) =>
        WreckRefusal(setups, readers)?.ShortText;

    internal static string? WreckTaskReason(bool starter, StarterSetups? setups, IReadOnlyList<SetupReader>? readers) =>
        starter ? WreckReason(setups, readers) : "This object is not a starter placement marker.";

    public const string Operations =
        "On the Connections tab, set the marker's track location. The start setup places the front of the cut there if all the cars fit. Use Start derailed to start the cut as a wreck. The object's placement and activity don't change where the cars start.";
    public const string OtherRelationships =
        "A starter placement marker's track location is set through starterPlacement, not through relationships";
    public const string NothingSet =
        "Invalid starter placement: starterPlacement contains neither track nor wreck. Set track, wreck or both in starterPlacement.";
    public const string NoDetach =
        "The new-game setup needs this marker's track location to place the cars. Without it, the whole setup stops";
    public const string MarkerCapabilityRefusal =
        "A new-game setup uses this marker. Set its track location on the Connections tab";

    public static string CarPlacementLabel(StarterCarPlacement placement) =>
        "setup " + placement.Setup + ", car placement " + (placement.Index + 1) + " of " + placement.Count;

    public const string NoReader =
        "No new-game car placement in an active setup reads this marker, so it is not a starter placement marker";

    public static string SeveralReaders(IReadOnlyList<string> carPlacements) =>
        carPlacements.Count
        + " new-game car placements read this marker ("
        + String.Join("; ", carPlacements)
        + "). A starter placement can change only one car placement, so you can't use it for this marker";

    public const string NotAStarter =
        "A new-game setup doesn't use this marker to place cars, so you can't set its starter placement";

    public static SetupReader Reader(StarterCarPlacement placement) =>
        new SetupReader(placement.Setup, placement.Index, placement.Count, placement.Cars, placement.Wreck);
}

public interface IStarterPlacementWorld : ITrackMarkerWorld
{
    TrackLocation Move(TrackLocation from, double distance);
    string? Unplaceable(TrackLocation at);
    double[] Position(TrackLocation at);
    StarterSetups Setups();
    object Marker(object target);
    TrackLocation? PlacementLocation(object marker);
    double CutLength(IReadOnlyList<string> cars);
    void SetWreck(StarterCarPlacement placement, bool wreck);
}

public sealed class StarterPlacementScene : MarkerTargetHandler
{
    public const string Structure = "starter-placement-v1",
        RequiredVersion = "0.5.0";
    readonly IStarterPlacementWorld starterWorld;
    Dictionary<object, TrackLocation> planned = new Dictionary<object, TrackLocation>();

    public StarterPlacementScene(IStarterPlacementWorld world, Capability capability)
        : base(world, Structure, null, capability)
    {
        starterWorld = world;
    }

    public override FamilyId FamilyId => FamilyId.StarterPlacement;
    internal override bool UsesPlannedState => true;
    protected override bool GenericMarker => true;

    public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) =>
        CutPath(target, location);

    public override bool RewritesRegistration(object target, ObjectState state) =>
        base.RewritesRegistration(target, state) || state?.Starter?.Track != null;

    public override void Plan(IReadOnlyDictionary<object, ObjectState>? desired)
    {
        var next = new Dictionary<object, TrackLocation>();
        if (desired != null)
            foreach (var pair in desired)
            {
                if (pair.Value?.Starter?.Track?.Location is not { } location)
                    continue;
                try
                {
                    next[starterWorld.Marker(pair.Key)] = location;
                }
                catch (Exception) { }
            }
        planned = next;
    }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        identity.Structure == Structure ? StateEditor.Resolve(identity) : Array.Empty<object>();

    public override bool StillIdentifies(object target, TargetIdentity identity) =>
        identity.Structure == Structure && StateEditor.StillIdentifies(target, identity);

    sealed class Snapshot
    {
        internal Snapshot(object marker, bool? wreck)
        {
            Marker = marker;
            Wreck = wreck;
        }

        internal object Marker { get; }
        internal bool? Wreck { get; }
    }

    public override object Capture(object target)
    {
        bool? wreck = null;
        try
        {
            wreck = starterWorld.Setups().Reader(starterWorld.Marker(target), out _)?.Wreck;
        }
        catch (Exception) { }
        return new Snapshot(StateEditor.Capture(target), wreck);
    }

    public override bool Restore(object target, object snapshot)
    {
        var captured = (Snapshot)snapshot;
        var wreck = true;
        if (captured.Wreck != null)
        {
            try
            {
                var marker = starterWorld.Marker(target);
                planned.Remove(marker);
                var reader = starterWorld.Setups().Reader(marker, out _);
                if (reader != null && reader.Wreck != captured.Wreck.Value)
                    starterWorld.SetWreck(reader, captured.Wreck.Value);
                wreck = starterWorld.Setups().Reader(marker, out _)?.Wreck == captured.Wreck.Value;
            }
            catch (Exception)
            {
                wreck = false;
            }
        }
        var restored = StateEditor.Restore(target, captured.Marker);
        return wreck && restored;
    }

    public override ObjectState Read(object target)
    {
        var setups = starterWorld.Setups();
        var reader = setups.Reader(starterWorld.Marker(target), out _);
        return new ObjectState(
            new Placement(starterWorld.Position(target), starterWorld.Rotation(target)),
            starterWorld.Active(target),
            null,
            null,
            new StarterSetting(reader?.Setup, MarkerBinding.Of(starterWorld.Location(target)), reader?.Wreck)
        ).WithMarkerId(StateEditor.MarkerId(target));
    }

    public override void Apply(object target, ObjectState state)
    {
        var starter = state?.Starter;
        var track = starter?.Track;
        if (track != null && track.IsDetached)
            throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
        if (
            starter == null
            || track != null
            || state?.MarkerId != null
            || state?.Placement != null
            || state?.Active != null
        )
            StateEditor.Apply(target, Own(state, track));
        if (starter?.Wreck != null)
        {
            var reader = starterWorld.Setups().ReaderRefusal(starterWorld.Marker(target), out var refusal)
                ?? throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
            if (reader.Wreck != starter.Wreck.Value)
                starterWorld.SetWreck(reader, starter.Wreck.Value);
        }
    }

    static ObjectState Own(ObjectState? state, MarkerBinding? track) =>
        new ObjectState(null, state?.Active, track).WithPlacementOf(state).WithMarkerId(state?.MarkerId);

    public override void ApplyFollowUpdate(object target, ObjectState state) =>
        StateEditor.Apply(target, Own(state, null), true);

    public override void CheckRelationships(object target, ObjectState state)
    {
        if (state == null)
            return;
        if (state.Marker != null || state.Coverage != null)
            throw new InvalidPatchDefinitionException(StarterPlacements.OtherRelationships);
        var starter = state.Starter;
        if (starter == null)
        {
            StateEditor.CheckRelationships(target, Own(state, null));
            return;
        }
        CheckStarter(starterWorld.Marker(target), starter, starter.Track?.Location);
        if (starter.Track != null || state.MarkerId != null || state.HasPlacement || state.Active != null)
            StateEditor.CheckRelationships(target, Own(state, starter.Track));
    }

    void CheckStarter(object marker, StarterSetting starter, TrackLocation? location)
    {
        var setups = starterWorld.Setups();
        var reader = setups.ReaderRefusal(marker, out var refusal);
        if (reader == null)
            throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
        if (starter.Setup != reader.Setup)
            throw new InvalidPatchDefinitionException(
                "The starter placement names setup "
                    + starter.Setup
                    + ", but the car placement that reads this marker is "
                    + StarterPlacements.CarPlacementLabel(reader)
            );
        if (starter.Track == null)
            return;
        if (location == null)
            throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
        if (CutProblem(setups, reader, marker, location) is { } problem)
            throw new InvalidPatchDefinitionException(problem);
    }

    string? CutProblem(StarterSetups setups, StarterCarPlacement reader, object marker, TrackLocation location) =>
        StateEditor.Unresolved(location) ?? Finding(setups, reader, marker, location)?.Text;

    internal override string? StarterCutProblem(object target, TrackLocation location)
    {
        var marker = starterWorld.Marker(target);
        var setups = starterWorld.Setups();
        return setups.ReaderRefusal(marker, out _) is { } reader ? CutProblem(setups, reader, marker, location) : null;
    }

    public StarterCutCheck CheckCut(object target)
    {
        try
        {
            var marker = starterWorld.Marker(target);
            var setups = starterWorld.Setups();
            if (starterWorld.Location(target) is not { } location)
                return default;
            string? note = null;
            foreach (var reader in setups.Reading(marker))
            {
                var finding = Checked(setups, reader, marker, location);
                if (finding?.Kind == StarterCutFindingKind.DoesNotFit)
                    return new StarterCutCheck(finding.Text, note);
                if (finding?.Kind == StarterCutFindingKind.Unchecked)
                    note ??= finding.Text;
            }
            return new StarterCutCheck(null, note);
        }
        catch (Exception e)
        {
            return new StarterCutCheck(null, Unchecked(e).Text);
        }
    }

    static StarterCutFinding Unchecked(Exception e) =>
        new StarterCutFinding(
            StarterPlacements.UncheckedCut + PatcherLog.Reason(e, useBaseException: true),
            StarterCutFindingKind.Unchecked
        );

    StarterCutFinding? Checked(StarterSetups setups, StarterCarPlacement reader, object marker, TrackLocation location)
    {
        try
        {
            return Finding(setups, reader, marker, location);
        }
        catch (Exception e)
        {
            return Unchecked(e);
        }
    }

    StarterCutFinding? Finding(StarterSetups setups, StarterCarPlacement reader, object marker, TrackLocation location)
    {
        var cuts = new List<StarterCut>();
        foreach (var placement in setups.Placements(reader.Setup))
        {
            var own = ReferenceEquals(placement.Marker, marker);
            double length;
            try
            {
                length = starterWorld.CutLength(placement.Cars);
            }
            catch (Exception e)
            {
                if (!own)
                    continue;
                return new StarterCutFinding(
                    StarterPlacements.UncheckedCut
                        + "It couldn't read the cut length for "
                        + StarterPlacements.CarPlacementLabel(placement)
                        + ": "
                        + PatcherLog.Reason(e, useBaseException: true),
                    StarterCutFindingKind.Unchecked
                );
            }
            TrackLocation? front;
            try
            {
                front =
                    own ? location
                    : planned.TryGetValue(placement.Marker, out var set) ? set
                    : starterWorld.PlacementLocation(placement.Marker);
            }
            catch (Exception)
            {
                front = null;
            }
            cuts.Add(new StarterCut(placement, front, length));
        }
        return StarterCutRule.Finding(starterWorld, cuts, marker);
    }

    public IReadOnlyList<double[]> CutPath(object target, TrackLocation location)
    {
        if (location == null)
            return Array.Empty<double[]>();
        var reader = starterWorld.Setups().Reader(starterWorld.Marker(target), out _);
        if (reader == null)
            return Array.Empty<double[]>();
        return StarterCutRule.Body(starterWorld, location, starterWorld.CutLength(reader.Cars));
    }
}
