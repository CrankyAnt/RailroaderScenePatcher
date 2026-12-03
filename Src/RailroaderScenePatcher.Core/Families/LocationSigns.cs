// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Side-effect-free facts about a board candidate.
    public sealed class BoardFacts {
        public BoardFacts(string scene, string path, bool sceneLoaded, bool parentsActive, bool hasCuller, bool cullerEnabled, int masks, bool maskEnabled, bool flattensHeight, string unexpectedDependency, object parent) {
            Scene = scene; Path = path; SceneLoaded = sceneLoaded; ParentsActive = parentsActive; HasCuller = hasCuller; CullerEnabled = cullerEnabled;
            Masks = masks; MaskEnabled = maskEnabled; FlattensHeight = flattensHeight; UnexpectedDependency = unexpectedDependency; Parent = parent;
        }
        public string Scene { get; }
        public string Path { get; }
        public bool SceneLoaded { get; }
        public bool ParentsActive { get; }
        public bool HasCuller { get; }
        public bool CullerEnabled { get; }
        // Circle map masks on the board root.
        public int Masks { get; }
        public bool MaskEnabled { get; }
        // The mask also sets the terrain height under it.
        public bool FlattensHeight { get; }
        // A component in the board hierarchy whose dependent state this capability does not refresh, or null.
        public string UnexpectedDependency { get; }
        public object Parent { get; }
    }

    // The registrations the board's components currently hold in the game's culling and terrain systems, in map coordinates.
    public sealed class BoardRegistration {
        public BoardRegistration(double[] cullingCenter, IEnumerable<double[]> maskCenters, int missingMaskKeys) {
            CullingCenter = cullingCenter; MaskCenters = Array.AsReadOnly(maskCenters.ToArray()); MissingMaskKeys = missingMaskKeys;
        }
        public double[] CullingCenter { get; }
        public IReadOnlyList<double[]> MaskCenters { get; }
        // Mask keys the component holds that the terrain system no longer stores.
        public int MissingMaskKeys { get; }
    }

    // A location sign as the capability reads it: its map placement and activity, structural facts, and live registrations.
    public sealed class BoardObservation {
        public BoardObservation(ObjectState root, BoardFacts facts, BoardRegistration registration) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            Facts = facts ?? throw new ArgumentNullException(nameof(facts));
            Registration = registration ?? throw new ArgumentNullException(nameof(registration));
        }
        public ObjectState Root { get; }
        public BoardFacts Facts { get; }
        public BoardRegistration Registration { get; }
    }

    // Location signs: scene objects with a renderer culler and a circle map mask and no track relationship.
    // Placement and activity refresh the culling sphere and the mask registration; the game's terrain system
    // then regenerates the output at the old and new positions, which this capability tracks to completion.
    public sealed class LocationSigns : PlacementTargetHandler<BoardObservation>, IInspectionScene, IDisposable {
        public const string Structure = "location-sign-v1";
        public const string CullerType = CullerTypes.RendererCuller;
        public const string SylvaScene = "BushnellWhittier-MapManager", SylvaPath = "World/Signs/Loc: Sylva Int";
        // Pattern-based boards share the delivery minimum; the original Sylva target retains its legacy support.
        public const string PatternVersion = "0.5.0";
        public const double OutputTimeout = TerrainOutput.Timeout;
        const double RegistrationTolerance = 0.1;

        readonly Func<IEnumerable<SceneObservation>> discover;
        readonly TerrainOutput output;

        public LocationSigns(ITargetWorld<BoardObservation> world, Func<IEnumerable<SceneObservation>> discover = null, ITerrainWorld terrain = null)
            : base(world, Capability.Unchecked) {
            this.discover = discover ?? (() => Array.Empty<SceneObservation>());
            output = new TerrainOutput(terrain ?? world as ITerrainWorld ?? throw new ArgumentException("Location sign world must implement ITerrainWorld.", nameof(world)));
        }

        protected override string ComponentType => CullerType;
        protected override string StructureId => Structure;
        protected override ObjectState RootOf(BoardObservation observation) => observation.Root;

        public IEnumerable<SceneObservation> Discover() => discover();
        public IEnumerable<SceneObservation> DiscoverInSteps() => discover();
        public bool CanObserveSingle => false;
        public SceneObservation Observe(object handle, TargetIdentity identity) => null;
        public bool CanObserveRelated => false;
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) => null;
        public bool Present(object handle) => false;
        public IEnumerable<string> CheckedObjects() => Array.Empty<string>();
        public bool SupportsHolders => false;
        public object HolderOf(object handle) => null;

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
            base.Resolve(identity).Where(o => World.Observe(o).Facts.Masks > 0).ToArray();

        // Why the object does not conform to the location sign pattern, or null.
        public static Refusal RefusalDetail(BoardFacts facts) {
            if (!facts.SceneLoaded) return new Refusal(RefusalCode.Scene, "The board's scene is not loaded");
            if (!facts.HasCuller || !facts.CullerEnabled) return new Refusal(RefusalCode.Structure, "The board's renderer culler must be present and enabled");
            if (facts.Masks != 1 || !facts.MaskEnabled) return new Refusal(RefusalCode.Structure, "The board must carry exactly one enabled circle map mask");
            if (!facts.ParentsActive) return new Refusal(RefusalCode.ParentInactive, "The board's parents must be active");
            if (facts.UnexpectedDependency != null) return new Refusal(RefusalCode.AttachedOutOfDate, "Editing this board would leave one of its attached objects out of date: " + facts.UnexpectedDependency);
            return null;
        }

        public Refusal RefusalDetail(object target) => RefusalDetail(World.Observe(target).Facts);
        public string Refusal(object target) => RefusalDetail(target)?.Detail;

        protected override void PreflightObserved(object target, BoardObservation current) {
            var refusal = RefusalDetail(current.Facts);
            if (refusal != null) throw new RefusalException(refusal);
            var pos = current.Root.Placement?.Position;
            if (pos == null || pos.Any(v => Double.IsNaN(v) || Double.IsInfinity(v) || Math.Abs(v) > Single.MaxValue))
                throw new InvalidOperationException("Coordinate exceeds native precision");
        }

        protected override void Write(object target, BoardObservation before, Placement placement, bool active) {
            var wasActive = before.Root.Active == true;
            var currentPosition = before.Root.Placement.Position;
            // Enabling registers the culling sphere and mask at the current placement; placement refreshes afterwards.
            if (active && !wasActive) {
                output.Track(target, currentPosition);
                World.SetActive(target, true);
            }
            if (placement != null) {
                // An inactive board holds no culling sphere or mask; both register at the new placement when enabled.
                if (active || wasActive) {
                    output.Track(target, currentPosition);
                    output.Track(target, placement.Position);
                }
                World.SetPlacement(target, placement);
                currentPosition = placement.Position;
            }
            // Disabling releases the culling sphere and the mask through the components' own lifecycle.
            if (!active && wasActive) {
                output.Track(target, currentPosition);
                World.SetActive(target, false);
            }
        }

        protected override void VerifyAfterApply(object target, BoardObservation before, Placement expectedPlacement, bool expectedActive, BoardObservation after) {
            if (!PlacementMath.SamePlacement(after.Root.Placement, expectedPlacement))
                throw new InvalidOperationException("Applied placement did not verify");
            if (after.Root.Active != expectedActive)
                throw new InvalidOperationException("Applied activity did not verify");
            var registrationProblem = VerifyRegistration(after);
            if (registrationProblem != null) throw new InvalidOperationException(registrationProblem);
        }

        protected override bool CanRestore(BoardObservation current, BoardObservation captured) =>
            ReferenceEquals(current.Facts.Parent, captured.Facts.Parent);

        protected override string VerifyExtra(object target, BoardObservation before, BoardObservation after, bool restoring) =>
            VerifyRegistration(after);

        static string VerifyRegistration(BoardObservation after) {
            var registration = after.Registration;
            if (registration.MissingMaskKeys != 0)
                return "The terrain system no longer stores the board's mask registration";
            if (after.Root.Active != true) {
                if (registration.CullingCenter != null || registration.MaskCenters.Count != 0)
                    return "A disabled board still has culling or mask registrations";
                return null;
            }
            var now = after.Root.Placement.Position;
            if (registration.CullingCenter == null || Distance(registration.CullingCenter, now) > RegistrationTolerance)
                return "The culling sphere did not follow the board";
            if (registration.MaskCenters.Count == 0 || registration.MaskCenters.Any(c => Flat(c, now) > RegistrationTolerance))
                return "The mask registration did not follow the board";
            return null;
        }

        // Dependent terrain output.
        public void Poll() => output.Poll();
        public long TerrainRevision => output.Revision;
        public bool TerrainWorkingSince(long revision) => output.WorkingSince(revision);
        public override DependentOutput Output(object target) => output.Output(target);
        public override void RetryOutput(object target) => output.RetryOutput(target);
        // Boards whose dependent output stopped without completing, with their reports.
        public IEnumerable<KeyValuePair<object, DependentOutput>> Failures => output.Failures;
        public string Status {
            get {
                if (output.Stopped != 0) return "Terrain output stopped without completing for " + output.Stopped + " board(s); retry it from the inspected board";
                var outstanding = output.Outstanding;
                return outstanding == 0 ? "No terrain output outstanding" : "Terrain output outstanding at " + outstanding + " position(s); the game is regenerating it";
            }
        }

        public override string MinimumPatcherVersion(TargetIdentity target) => RequiredVersion(target);
        // The requirement holds for the scene patch file whether or not this capability is available in the current load.
        public static string RequiredVersion(TargetIdentity target) =>
            target != null && target.Component == CullerType && (target.Structure == null || target.Structure == Structure) && (target.Scene != SylvaScene || target.Path != SylvaPath) ? PatternVersion : null;

        public void Dispose() {
            output.Dispose();
            (World as IDisposable)?.Dispose();
        }

        static double Distance(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());
        static double Flat(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2]));
    }
}
