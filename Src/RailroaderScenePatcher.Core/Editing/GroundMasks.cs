// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Editing {
    public sealed class GroundMaskRegistration {
        public GroundMaskRegistration(IEnumerable<double> centre, IEnumerable<double> axis) {
            Centre = centre.ToArray(); Axis = axis?.ToArray();
        }
        public IReadOnlyList<double> Centre { get; }
        public IReadOnlyList<double> Axis { get; }
    }

    public sealed class GroundMaskState {
        public GroundMaskState(
            string id, string holder, bool enabled, bool flattens, IEnumerable<double> centre, IEnumerable<double> axis, int modifiers,
            IEnumerable<GroundMaskRegistration> registrations, int missingKeys, IEnumerable<double> expected = null) {
            Expected = expected?.ToArray();
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Holder = holder; Enabled = enabled; Flattens = flattens; Centre = centre.ToArray(); Axis = axis?.ToArray();
            Modifiers = modifiers;
            Registrations = (registrations ?? Enumerable.Empty<GroundMaskRegistration>()).ToArray();
            MissingKeys = missingKeys;
        }
        public string Id { get; }
        public string Holder { get; }
        public bool Enabled { get; }
        public bool Flattens { get; }
        public IReadOnlyList<double> Centre { get; }
        public IReadOnlyList<double> Axis { get; }
        // Null when unreadable; curved masks center at bounds rather than transform.
        public IReadOnlyList<double> Expected { get; }
        public int Modifiers { get; }
        public IReadOnlyList<GroundMaskRegistration> Registrations { get; }
        public int MissingKeys { get; }
    }

    public interface IGroundMaskWorld : ITerrainWorld {
        IReadOnlyList<GroundMaskState> Masks(object target);
        void Rebuild(object target, string id);
    }

    // Rebuilds Map.Runtime.MaskComponents after placement/activity changes so terrain & vegetation regenerate (Railroader 0.6.3).
    public sealed class GroundMasks : IDisposable {
        const double CentreTolerance = 0.1, AxisToleranceDegrees = 0.1;
        const string CircleMask = "Map.Runtime.MaskComponents.CircleMapMask";
        readonly IGroundMaskWorld world;
        readonly TerrainOutput output;

        public static bool HeldByBoard(IEnumerable<string> components) {
            var types = components?.Where(type => type != null).ToArray();
            return types != null && types.Contains(LocationSigns.CullerType) && types.Contains(CircleMask)
                && !types.Any(type => type.StartsWith("Track.", StringComparison.Ordinal));
        }
        // Board-held masks are rebuilt by the board family when the board itself is the edited target.
        public static bool MovedByEdit(bool heldByTarget, IEnumerable<string> holderComponents) =>
            !(heldByTarget && HeldByBoard(holderComponents));

        public GroundMasks(IGroundMaskWorld world) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            output = new TerrainOutput(world);
        }

        internal IReadOnlyList<GroundMaskState> Observe(object scope) => world.Masks(scope) ?? Array.Empty<GroundMaskState>();

        internal void Follow(object target, object scope, IReadOnlyList<GroundMaskState> before) {
            var changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mask in Observe(scope)) {
                var was = before?.FirstOrDefault(b => b.Id == mask.Id);
                // Catch sub-tolerance drift across steps by checking whether Stale status changed.
                if (was != null && Same(was, mask) && Stale(mask) == Stale(was)) continue;
                changed.Add(mask.Id);
                if (mask.Enabled && Stale(mask) != null) {
                    // Rebuild throws on failure, which skips the tracking below; a failed rebuild changes no registration.
                    world.Rebuild(scope, mask.Id);
                    foreach (var registration in mask.Registrations) output.Track(target, registration.Centre.ToArray());
                    if (mask.Modifiers != 0) output.Track(target, (mask.Expected ?? mask.Centre).ToArray());
                }
                // Activity toggle changed registrations through component lifecycle.
                else if (was != null && (was.Registrations.Count == 0) != (mask.Registrations.Count == 0)) {
                    foreach (var registration in was.Registrations.Concat(mask.Registrations))
                        output.Track(target, registration.Centre.ToArray());
                }
            }
            var difference = changed.Count == 0
                ? null
                : Observe(scope).Where(mask => changed.Contains(mask.Id)).Select(Stale).FirstOrDefault(found => found != null);
            if (difference != null) throw new InvalidOperationException("The ground mask did not follow: " + difference);
        }

        static bool Same(GroundMaskState was, GroundMaskState now) {
            if (was.Enabled != now.Enabled || was.MissingKeys != now.MissingKeys) return false;
            if (was.Registrations.Count != now.Registrations.Count) return false;
            if (Distance(now.Flattens, was.Centre, now.Centre) > CentreTolerance || !SameAxis(was.Axis, now.Axis)) return false;
            for (var i = 0; i < now.Registrations.Count; i++) {
                var before = was.Registrations[i];
                var after = now.Registrations[i];
                if (Distance(now.Flattens, before.Centre, after.Centre) > CentreTolerance) return false;
                if (!SameAxis(before.Axis, after.Axis)) return false;
            }
            return true;
        }

        static bool SameAxis(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if ((a == null) != (b == null)) return false;
            return a == null || Turn(a, b) <= AxisToleranceDegrees;
        }

        static string Stale(GroundMaskState mask) {
            if (mask.MissingKeys != 0) return "the terrain system has lost a registration for the ground mask on " + mask.Holder;
            if (!mask.Enabled) {
                return mask.Registrations.Count == 0 ? null : "the disabled ground mask on " + mask.Holder + " still has a registration";
            }
            if (mask.Registrations.Count != mask.Modifiers) {
                return $"the ground mask on {mask.Holder} has {mask.Registrations.Count} registrations instead of {mask.Modifiers}";
            }
            foreach (var registration in mask.Registrations) {
                // Compare against Expected when available; height only matters for flattening masks.
                if (Flat(registration.Centre, mask.Expected ?? mask.Centre) > CentreTolerance)
                    return $"the ground mask has the wrong center on {mask.Holder}";
                if (mask.Flattens && mask.Expected != null && Math.Abs(registration.Centre[1] - mask.Expected[1]) > CentreTolerance)
                    return $"the ground mask has the wrong height on {mask.Holder}";
                if (!SameAxis(registration.Axis, mask.Axis)) return $"the ground mask has the wrong rotation on {mask.Holder}";
            }
            return null;
        }

        // Height only matters for flattening masks (MapMaskBase.ApplyModifiers / HeightmapModifier).
        static double Distance(bool withHeight, IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (!withHeight) return Flat(a, b);
            return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
        }

        static double Flat(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
            Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2]));

        // Degrees; mask axis is bidirectional so opposite vectors match.
        static double Turn(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            double dot = a[0] * b[0] + a[2] * b[2];
            double la = Math.Sqrt(a[0] * a[0] + a[2] * a[2]);
            double lb = Math.Sqrt(b[0] * b[0] + b[2] * b[2]);
            if (la <= 0 || lb <= 0) return la <= 0 && lb <= 0 ? 0 : 180;
            return Math.Acos(Math.Min(1, Math.Abs(dot) / (la * lb))) * 180 / Math.PI;
        }

        public void Poll() => output.Poll();
        public long TerrainRevision => output.Revision;
        public bool TerrainWorkingSince(long revision) => output.WorkingSince(revision);
        public DependentOutput Output(object target) => output.Output(target);
        public void RetryOutput(object target) => output.RetryOutput(target);
        public IEnumerable<KeyValuePair<object, DependentOutput>> Failures => output.Failures;
        public void Dispose() => output.Dispose();
    }

    internal sealed class MaskFollowing {
        GroundMasks masks;
        internal MaskFollowing(GroundMasks masks) { this.masks = masks; }
        internal void Use(GroundMasks value) { if (masks == null) masks = value; }
        internal void Write(object target, Action change) {
            var before = masks?.Observe(target);
            change();
            masks?.Follow(target, target, before);
        }
        internal bool Restore(object target, Func<bool> restore) {
            var before = masks?.Observe(target);
            if (!restore()) return false;
            try { masks?.Follow(target, target, before); return true; } catch { return false; }
        }
        internal DependentOutput Output(object target) => masks?.Output(target) ?? DependentOutput.None;
        internal void RetryOutput(object target) => masks?.RetryOutput(target);
    }
}
