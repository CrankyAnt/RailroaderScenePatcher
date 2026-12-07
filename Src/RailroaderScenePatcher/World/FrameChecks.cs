// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What a frame check gathers while one object is measured and projected.
    internal sealed class FrameCheckNotes {
        // One line per decision, each starting with the name of the box it is about. The core library adds its own.
        internal readonly List<string> Decisions = new List<string>();
        readonly List<string> skipped = new List<string>();

        internal Renderer[] Renderers;
        // The projected frame; null when the projection ended before the object was framed.
        internal ObjectMarkingFrame Frame;

        internal void Decide(int renderer, string decision) => Decisions.Add($"{Name(renderer)}: {decision}");
        internal void Skip(int renderer, string reason) => skipped.Add($"{Name(renderer)}: Not used for the frame because {reason}.");

        internal string DecisionsFor(int renderer) {
            var prefix = Name(renderer) + ":";
            var about = Decisions
                .Concat(skipped)
                .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
                .Select(line => line.Substring(prefix.Length + 1));
            return String.Join(" / ", about);
        }

        static string Name(int renderer) => "#" + renderer;
    }

    // Debug diagnostics of the frames of the objects in focus: the chosen candidate, the hovered objects and list rows,
    // and the inspected object. They run after the drawn pass, once per resting camera and focus set, and log an object
    // again only when its boxes change.
    internal sealed class FrameChecks {
        const double Range = 1500;

        readonly ShapeProjector projector;
        readonly RendererKinds kinds;
        readonly ObservationPace pace = new ObservationPace();
        readonly LogOnChange written = new LogOnChange();
        readonly List<KeyValuePair<SpatialCandidate, double>> focus = new List<KeyValuePair<SpatialCandidate, double>>();
        readonly List<object> focusHandles = new List<object>();
        string writtenCameraLine;

        internal FrameChecks(ShapeProjector projector, RendererKinds kinds) {
            this.projector = projector;
            this.kinds = kinds;
        }

        internal void Run(
            SpatialCandidate[] candidates, IReadOnlyList<int> hovered, PendingSelection pending, SpatialCandidate inspected,
            IReadOnlyList<double> viewKey, PassView view) {
            if (!PatcherLog.DebugEnabled) return;
            focus.Clear();
            focusHandles.Clear();
            for (var i = 0; i < candidates.Length; i++) {
                var choice = candidates[i].Choice;
                var chosenOrHighlighted = ReferenceEquals(choice, pending?.Candidate) || ReferenceEquals(choice, pending?.Highlight);
                var inFocus = hovered.Contains(i) || (pending != null && chosenOrHighlighted);
                if (inFocus) AddFocus(candidates[i], ObjectMarkingGeometry.FrameDistance);
            }
            // The inspected object is drawn at any distance, so its check has no frame distance limit.
            if (inspected != null) AddFocus(inspected, Double.PositiveInfinity);
            if (focus.Count == 0 || !pace.Due(viewKey, focusHandles)) return;
            var cameraLine = CameraLine(view.Camera);
            foreach (var entry in focus) {
                var notes = projector.Check(entry.Key, view, entry.Value);
                if (notes.Frame != null && !(notes.Frame.Distance > Range)) Report(entry.Key, notes, view, cameraLine);
            }
        }

        internal void Clear() {
            written.Clear();
            writtenCameraLine = null;
        }

        void AddFocus(SpatialCandidate candidate, double frameDistance) {
            var handle = candidate.Choice.Handle;
            if (handle == null || focusHandles.Contains(handle)) return;
            focusHandles.Add(handle);
            focus.Add(new KeyValuePair<SpatialCandidate, double>(candidate, frameDistance));
        }

        static string CameraLine(Camera camera) {
            var size = $"{Number(camera.pixelRect.width)}x{Number(camera.pixelRect.height)}";
            return $"Frame check. Camera position: {Text(camera.transform.position)}. View size: {size} pixels. " +
                $"Near view limit: {Number(camera.nearClipPlane)} m. Far view limit: {Number(camera.farClipPlane)} m. " +
                $"Maximum frame distance: {Number(ObjectMarkingGeometry.FrameDistance)} m.";
        }

        // The camera line is written once per camera position, before the first object that changed.
        void Report(SpatialCandidate candidate, FrameCheckNotes notes, PassView view, string cameraLine) {
            var go = (GameObject)candidate.Choice.Handle;
            // An object that moves as a whole changes its box all the time.
            if (NativeSceneObjects.MovesWhileRunning(go.transform)) return;
            // The key includes the instance, because sibling objects such as pads on a shared path share path and label.
            var key = LogOnChange.ObjectKey(SceneHierarchy.PathOf(go.transform), candidate.Choice.Label, go.GetInstanceID());
            if (!written.Changed(key, BoxSignature(notes.Frame, notes.Renderers))) return;
            if (cameraLine != writtenCameraLine) {
                PatcherLog.Debug(cameraLine);
                writtenCameraLine = cameraLine;
            }
            var lods = kinds.LodsOf(go);
            // Every line is built before the first is written, so a failure writes no part of the report.
            var lines = new List<string> { FrameLine(candidate, notes.Frame, view, go.transform) };
            // Each line keeps the renderer's index in the listing, so it matches the decisions even after a renderer is destroyed.
            lines.AddRange(WorldMarkingDiagnostics.RendererLines(
                notes.Renderers, renderer => renderer != null, (renderer, index) => RendererLine(candidate, notes, lods, renderer, index)));
            foreach (var line in lines) {
                PatcherLog.Debug(line);
            }
        }

        static string FrameLine(SpatialCandidate candidate, ObjectMarkingFrame frame, PassView view, Transform transform) {
            var distance = DistanceText(candidate, frame, view);
            var size = SizeText(frame, view.Camera.pixelRect);
            var text = $"Frame check for {candidate.Choice.Label}{distance}{size}";
            if (frame.Box == null) return text;
            var axes = WorldSpace.Basis(transform);
            var boxes = frame.Boxes == 1 ? "box" : "boxes";
            return text + $" The frame combines {frame.Boxes} {boxes}. " +
                $"Object rotation about the vertical axis: {ObjectMarkingGeometry.Yaw(axes.X, axes.Z)}. " +
                $"Frame box rotation about the vertical axis: {ObjectMarkingGeometry.Yaw(frame.Box)}.";
        }

        // Without a usable box the frame has no distance; the distance to the object's position stands in.
        static string DistanceText(SpatialCandidate candidate, ObjectMarkingFrame frame, PassView view) {
            if (!Double.IsNaN(frame.Distance)) return $". Distance: {Number(frame.Distance)} m";
            return $". No usable box was measured. Distance to the object's position: {Number(view.DistanceTo(candidate))} m";
        }

        static string SizeText(ObjectMarkingFrame frame, Rect view) {
            if (!frame.Frame.HasValue) return ". Only the marker is shown.";
            var width = Number(frame.Frame.Value.Width / view.width);
            var height = Number(frame.Frame.Value.Height / view.height);
            return $". Frame width and height as fractions of the view: {width}x{height}.";
        }

        static string RendererLine(
            SpatialCandidate candidate, FrameCheckNotes notes, Dictionary<Renderer, LodLevel> lods, Renderer renderer, int index) {
            var decision = notes.DecisionsFor(index);
            if (decision.Length == 0) decision = "No decision recorded.";
            var hasLod = lods.TryGetValue(renderer, out var level) && level.Group != null;
            var lod = hasLod ? $"{SceneHierarchy.PathOf(level.Group.transform)}, level {level.Level}" : "none";
            var switchedOn = renderer.enabled && renderer.gameObject.activeInHierarchy;
            return $"Frame check for {candidate.Choice.Label}, renderer #{index} {SceneHierarchy.PathOf(renderer.transform)}. " +
                $"Drawing component: {renderer.GetType().Name}. Box width/height/depth in metres: {Text(renderer.bounds.size)}. " +
                $"Drawn together with other scenery: {renderer.isPartOfStaticBatch}. Distance-based detail group and level: {lod}. " +
                $"Drawing component switched on: {switchedOn}. Frame decision: {decision}";
        }

        // Parts that move while the game runs, such as clock hands, stay out of the signature, so they don't write the
        // object again every second.
        static string BoxSignature(ObjectMarkingFrame frame, Renderer[] renderers) {
            var text = new StringBuilder();
            var moving = renderers
                .Where(r => r != null && NativeSceneObjects.MovesWhileRunning(r.transform))
                .ToArray();
            if (moving.Length == 0) {
                if (frame.Box == null) return "no box/" + renderers.Length;
                AppendCorners(text, frame.Box);
                return text.Append(renderers.Length).ToString();
            }
            text.Append("moving parts ").Append(moving.Length).Append('/');
            foreach (var renderer in renderers.Where(r => r != null && !moving.Contains(r))) {
                AppendCorners(text, WorldSpace.BoxCorners(renderer.bounds));
            }
            return text.Append(renderers.Length).ToString();
        }

        static void AppendCorners(StringBuilder text, IEnumerable<WorldPoint> corners) {
            foreach (var corner in corners) {
                text.Append(Rounded(corner.X)).Append(',').Append(Rounded(corner.Y)).Append(',').Append(Rounded(corner.Z)).Append(';');
            }
        }

        static string Rounded(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
        static string Number(double value) => ShownNumber.Text(value);
        static string Text(Vector3 v) => $"{Number(v.x)}/{Number(v.y)}/{Number(v.z)}";
    }
}
