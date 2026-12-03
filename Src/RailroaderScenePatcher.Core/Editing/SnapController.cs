// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    public interface ISnapScene : ISelectionScene {
        IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind);
    }

    public sealed class SnapGeometry {
        public SelectionCandidate Candidate { get; }
        public IReadOnlyList<IReadOnlyList<double>> Points { get; }
        public SnapGeometry(SelectionCandidate candidate, IEnumerable<IEnumerable<double>> points) {
            Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
            Points = Array.AsReadOnly(points.Select(p => (IReadOnlyList<double>)Array.AsReadOnly(p.ToArray())).ToArray());
        }
        internal bool Matches(SnapGeometry other) => other != null && Candidate.Matches(other.Candidate) &&
            Points.Count == other.Points.Count && Points.Select((p, i) => p.SequenceEqual(other.Points[i])).All(x => x);
    }

    public sealed class SnapRequest {
        internal SnapController Owner;
        internal TargetIdentity Target;
        internal InspectedTarget Inspected;
        internal SnapGeometry Geometry;
        internal string[] Maps;
        internal Placement Desired;
        public SelectionIdentity Identity => Geometry.Candidate.Identity;
        public Placement Placement => new Placement((double[])Desired.Position.Clone(), (double[])Desired.Rotation.Clone());
    }

    public sealed class SnapController {
        readonly PatchEditingSession session;
        readonly IScene scene;
        readonly ISnapScene tracks;
        public SnapController(PatchEditingSession session, IScene scene, ISnapScene tracks) {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            this.tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        }
        public SnapRequest Prepare(TargetIdentity target, InspectedTarget inspected, ConfirmedSelection selected, SelectionCandidate confirmedCandidate) {
            if (selected == null || selected.Identity.Kind == SelectionKind.SceneObject)
                throw new InvalidOperationException("No track segment or endpoint is selected for snapping. Select a track segment or endpoint first.");
            if (inspected == null) throw new InvalidOperationException("Snapping failed because no object is inspected. Inspect the object before snapping.");
            var maps = selected.MapIds.ToArray();
            CheckMaps(maps);
            if (selected.Source != null && !selected.Source.Equals(SelectionIdentity.SceneObject(target)))
                throw new InvalidOperationException("The selected snap target belongs to another inspected object");
            var geometry = Resolve(selected.Identity);
            if (confirmedCandidate == null || !confirmedCandidate.Matches(geometry.Candidate))
                throw new InvalidOperationException("Snap target changed after confirmation. " + WindowGuidance.SelectAgain);
            var resolved = scene.Resolve(target);
            if (resolved == null || resolved.Count != 1) throw new InvalidOperationException(resolved == null || resolved.Count == 0 ? PatchEngine.TargetMissing : PatchEngine.TargetAmbiguous);
            inspected.Validate(scene, target, resolved[0]);
            // Snap computes in map coordinates; SceneTargetHandler converts from recorded coordinates.
            var prior = scene.Read(resolved[0]).Placement;
            if (scene is SceneTargetHandler recorded) prior = recorded.InMap(resolved[0], prior);
            PatchEngine.CheckPlacement(prior.Position, prior.Rotation);
            var position = TrackSnapGeometry.Position(geometry, prior.Position);
            PatchEngine.CheckPlacement(position, prior.Rotation);
            CheckMaps(maps);
            return new SnapRequest { Owner = this, Target = target, Inspected = inspected, Geometry = geometry, Maps = maps,
                Desired = new Placement(position, (double[])prior.Rotation.Clone()) };
        }
        public Outcome Apply(SnapRequest request) {
            try {
                if (request == null || !ReferenceEquals(request.Owner, this)) throw new InvalidOperationException("No snap is prepared for this scene patch editing session. Prepare a snap for this scene patch editing session first.");
                Validate(request);
                return session.Edit(request.Target, request.Desired, null, request.Inspected, () => Validate(request));
            } catch (Exception e) { return new Outcome { Error = PatcherLog.Reason(e) }; }
        }
        void Validate(SnapRequest request) {
            CheckMaps(request.Maps);
            if (!request.Geometry.Matches(Resolve(request.Identity))) throw new InvalidOperationException("Snap target changed. " + WindowGuidance.SelectAgain);
            CheckMaps(request.Maps);
        }
        SnapGeometry Resolve(SelectionIdentity identity) {
            var matches = tracks.DiscoverSnapTargets(identity.Kind).Where(g => g.Candidate.Identity.Equals(identity)).Take(2).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException(matches.Length == 0 ? "Snap target is missing. " + WindowGuidance.SelectAgain : "Snap target is ambiguous. Select a unique identity.");
            return matches[0];
        }
        void CheckMaps(string[] maps) {
            if (maps.Length == 0 || !maps.SequenceEqual(scene.MapIds) || !maps.SequenceEqual(tracks.MapIds))
                throw new InvalidOperationException("Snap map context changed. Select the target again.");
        }
    }
}
