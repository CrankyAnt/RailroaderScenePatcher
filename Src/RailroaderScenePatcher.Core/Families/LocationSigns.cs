// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public sealed class BoardFacts
{
    public BoardFacts(
        string scene,
        string path,
        bool sceneLoaded,
        bool parentsActive,
        bool hasCuller,
        bool cullerEnabled,
        int masks,
        bool maskEnabled,
        string? unexpectedDependency,
        object? parent
    )
    {
        Scene = scene;
        Path = path;
        SceneLoaded = sceneLoaded;
        ParentsActive = parentsActive;
        HasCuller = hasCuller;
        CullerEnabled = cullerEnabled;
        Masks = masks;
        MaskEnabled = maskEnabled;
        UnexpectedDependency = unexpectedDependency;
        Parent = parent;
    }

    public string Scene { get; }
    public string Path { get; }
    public bool SceneLoaded { get; }
    public bool ParentsActive { get; }
    public bool HasCuller { get; }
    public bool CullerEnabled { get; }
    public int Masks { get; }
    public bool MaskEnabled { get; }
    public string? UnexpectedDependency { get; }
    public object? Parent { get; }
}

public sealed class BoardRegistration
{
    public BoardRegistration(
        double[]? cullingCenter,
        IEnumerable<double[]> maskCenters,
        int missingMaskKeys,
        bool maskHeld
    )
    {
        CullingCenter = cullingCenter;
        MaskCenters = Array.AsReadOnly(maskCenters.ToArray());
        MissingMaskKeys = missingMaskKeys;
        MaskHeld = maskHeld;
    }

    public double[]? CullingCenter { get; }
    public IReadOnlyList<double[]> MaskCenters { get; }
    public int MissingMaskKeys { get; }
    public bool MaskHeld { get; }
}

public sealed class BoardObservation
{
    public BoardObservation(ObjectState root, BoardFacts facts, BoardRegistration registration)
    {
        Root = root ?? throw new ArgumentNullException(nameof(root));
        Facts = facts ?? throw new ArgumentNullException(nameof(facts));
        Registration = registration ?? throw new ArgumentNullException(nameof(registration));
    }

    public ObjectState Root { get; }
    public BoardFacts Facts { get; }
    public BoardRegistration Registration { get; }
}

public sealed class LocationSigns : PlacementTargetHandler<BoardObservation>, IDisposable
{
    public const string Structure = "location-sign-v1";
    public const string CullerType = CullerTypes.RendererCuller;
    public const string SylvaScene = "BushnellWhittier-MapManager",
        SylvaPath = "World/Signs/Loc: Sylva Int";
    public const string PatternVersion = "0.5.0";
    const double RegistrationTolerance = 0.1;

    readonly TerrainOutput output;

    public LocationSigns(ITargetWorld<BoardObservation> world, ITerrainWorld? terrain = null)
        : base(world, Capability.Unchecked)
    {
        output = new TerrainOutput(
            terrain
                ?? world as ITerrainWorld
                ?? throw new ArgumentException("Location sign world must implement ITerrainWorld.", nameof(world))
        );
    }

    public override FamilyId FamilyId => FamilyId.LocationSign;

    protected override ObjectState RootOf(BoardObservation observation) => observation.Root;

    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        base.Resolve(identity).Where(o => World.Observe(o).Facts.Masks > 0).ToArray();

    public static Refusal? RefusalDetail(BoardFacts facts)
    {
        if (!facts.SceneLoaded)
            return new Refusal(RefusalCode.Scene, "The board's scene is not loaded");
        if (!facts.HasCuller || !facts.CullerEnabled)
            return new Refusal(RefusalCode.Structure, "The board's renderer culler must be present and enabled");
        if (facts.Masks != 1 || !facts.MaskEnabled)
            return new Refusal(RefusalCode.Structure, "The board must carry exactly one enabled circle map mask");
        if (!facts.ParentsActive)
            return new Refusal(RefusalCode.ParentInactive, "The board's parents must be active");
        if (facts.UnexpectedDependency != null)
            return new Refusal(
                RefusalCode.AttachedOutOfDate,
                "Editing this board would leave an attached object in its old state: " + facts.UnexpectedDependency
            );
        return null;
    }

    public Refusal? RefusalDetail(object target) => RefusalDetail(World.Observe(target).Facts);

    public string? Refusal(object target) => RefusalDetail(target)?.Detail;

    const string MapCoordinatesUnavailable = "The board's map coordinates are unavailable";

    protected override void PreflightObserved(object target, BoardObservation current)
    {
        var refusal = RefusalDetail(current.Facts);
        if (refusal != null)
            throw new RefusalException(refusal);
        var pos = current.Root.Placement?.Position;
        if (pos == null || pos.Any(v => Double.IsNaN(v) || Double.IsInfinity(v) || Math.Abs(v) > Single.MaxValue))
            throw new InvalidOperationException("A coordinate is too large for the game");
    }

    protected override void Write(object target, BoardObservation before, Placement? placement, bool active)
    {
        var wasActive = before.Root.Active == true;
        var currentPosition = before.Root.Placement?.Position
            ?? throw new InvalidOperationException(MapCoordinatesUnavailable);
        if (active && !wasActive)
        {
            Track(currentPosition);
            World.SetActive(target, true);
        }
        if (placement != null)
        {
            if (active || wasActive)
            {
                Track(currentPosition);
                Track(placement.Position);
            }
            World.SetPlacement(target, placement);
            currentPosition = placement.Position;
        }
        if (!active && wasActive)
        {
            Track(currentPosition);
            World.SetActive(target, false);
        }

        void Track(double[] position)
        {
            if (!before.Registration.MaskHeld)
                output.Track(target, position);
        }
    }

    protected override void VerifyAfterApply(
        object target,
        BoardObservation before,
        Placement? expectedPlacement,
        bool expectedActive,
        BoardObservation after
    )
    {
        if (!PlacementMath.SamePlacement(after.Root.Placement, expectedPlacement))
            throw new InvalidOperationException("The board's placement didn't match the edit");
        if (after.Root.Active != expectedActive)
            throw new InvalidOperationException("The board's activity didn't match the edit");
        var registrationProblem = VerifyRegistration(after);
        if (registrationProblem != null)
            throw new InvalidOperationException(registrationProblem);
    }

    protected override bool CanRestore(BoardObservation current, BoardObservation captured) =>
        ReferenceEquals(current.Facts.Parent, captured.Facts.Parent);

    protected override string? VerifyExtra(
        object target,
        BoardObservation before,
        BoardObservation after,
        bool restoring
    ) => VerifyRegistration(after);

    static string? VerifyRegistration(BoardObservation after)
    {
        var registration = after.Registration;
        if (registration.MissingMaskKeys != 0)
            return "The terrain system no longer has the board's mask";
        if (after.Root.Active != true)
        {
            if (registration.CullingCenter != null || registration.MaskCenters.Count != 0)
                return "A disabled board still has culling or mask registrations";
            return null;
        }
        var now = after.Root.Placement?.Position;
        if (now == null)
            return MapCoordinatesUnavailable;
        if (registration.CullingCenter == null || Distance(registration.CullingCenter, now) > RegistrationTolerance)
            return "The culling sphere did not follow the board";
        if (
            (registration.MaskCenters.Count == 0 && !registration.MaskHeld)
            || registration.MaskCenters.Any(c => Flat(c, now) > RegistrationTolerance)
        )
            return "The mask registration did not follow the board";
        return null;
    }

    public void Poll() => output.Poll();

    public long TerrainRevision => output.Revision;

    public bool TerrainWorkingSince(long revision) => output.WorkingSince(revision);

    public override DependentOutput Output(object target) => output.Output(target);

    public override void RetryOutput(object target) => output.RetryOutput(target);

    public IEnumerable<KeyValuePair<object, DependentOutput>> Failures => output.Failures;
    public string Status
    {
        get
        {
            if (output.Stopped != 0)
                return "Terrain output stopped before it finished. Affected boards: "
                    + output.Stopped
                    + ". Select a board and click Retry on its terrain message";
            var outstanding = output.Outstanding;
            return outstanding == 0
                ? "Location signs: no ground or vegetation is waiting to be rebuilt"
                : "Location signs: the game is still rebuilding the ground and vegetation at "
                    + outstanding
                    + (outstanding == 1 ? " position" : " positions");
        }
    }

    public override string? MinimumPatcherVersion(TargetIdentity target) => RequiredVersion(target);

    public static string? RequiredVersion(TargetIdentity? target) =>
        target != null
        && target.Component == CullerType
        && (target.Structure == null || target.Structure == Structure)
        && (target.Scene != SylvaScene || target.Path != SylvaPath)
            ? PatternVersion
            : null;

    public void Dispose()
    {
        output.Dispose();
        (World as IDisposable)?.Dispose();
    }

    static double Distance(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());

    static double Flat(double[] a, double[] b) =>
        Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2]));
}
