// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BezierCurveMesh;
using HarmonyLib;
using Railroader.Modding;
using Track;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CrossingPadTimingReadout {
    public sealed class TimingEntry : IModEntryPoint {
        GameObject host;

        public void OnModLoad(IModContext context) {
            host = new GameObject("Crossing pad timing");
            UnityEngine.Object.DontDestroyOnLoad(host);
            try {
                host.AddComponent<TimingWindow>();
                GenerationTimer.Install();
            } catch {
                OnModUnload();
                throw;
            }
        }

        public void OnModUnload() {
            GenerationTimer.Uninstall();
            if (host != null) UnityEngine.Object.Destroy(host);
        }
    }

    internal static class GenerationTimer {
        static readonly Harmony Patch = new Harmony("crankyant.crossing-pad-timing");
        static readonly FieldInfo Width = AccessTools.DeclaredField(typeof(TrackCurveMeshBuilder), "width");
        static readonly FieldInfo Renderers = AccessTools.DeclaredField(typeof(CurveMeshBuilderBase), "_renderers");
        internal static TimingWindow Capture;

        internal static void Install() {
            if (Width?.FieldType != typeof(float) || Renderers?.FieldType != typeof(Renderer[]))
                throw new InvalidOperationException("The game does not expose the expected crossing pad builder fields");
            var generate = AccessTools.DeclaredMethod(typeof(CurveMeshBuilderBase), nameof(CurveMeshBuilderBase.Generate), Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(CurveMeshBuilderBase), nameof(CurveMeshBuilderBase.Generate));
            Patch.Patch(generate, prefix: new HarmonyMethod(typeof(GenerationTimer), nameof(Before)) { priority = Priority.Last },
                postfix: new HarmonyMethod(typeof(GenerationTimer), nameof(After)) { priority = Priority.First });
        }

        internal static void Uninstall() {
            Capture = null;
            Patch.UnpatchAll(Patch.Id);
        }

        struct Measurement {
            internal TimingWindow Window;
            internal Renderer[] Previous;
            internal float Length;
            internal long Start;
        }

        static void Before(CurveMeshBuilderBase __instance, out Measurement __state) {
            __state = default;
            var window = Capture;
            if (window == null || !ReferenceEquals(window.Pad, __instance)) return;
            // The culling callback generates only when there is no cached renderer. Measure replacements.
            var previous = (Renderer[])Renderers.GetValue(__instance);
            if (previous == null || previous.Length == 0 || previous[0] == null) return;
            __state.Window = window;
            __state.Previous = previous;
            __state.Length = (float)Width.GetValue(__instance);
            __state.Start = Stopwatch.GetTimestamp();
        }

        static void After(CurveMeshBuilderBase __instance, Measurement __state) {
            if (__state.Window == null) return;
            var end = Stopwatch.GetTimestamp();
            var current = (Renderer[])Renderers.GetValue(__instance);
            if (current == null || current.Length == 0 || current[0] == null || ReferenceEquals(current, __state.Previous)) {
                __state.Window.Reject();
                return;
            }
            __state.Window.Record(__state.Length, (end - __state.Start) * 1000.0 / Stopwatch.Frequency);
        }

    }

    internal sealed class TimingWindow : MonoBehaviour {
        const string Prefix = "[Crossing pad timing] ";
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        readonly List<(float Length, double Milliseconds)> samples = new List<(float, double)>();
        Rect window = new Rect(20, 80, 520, 0);
        bool visible = true;
        string pathField = "";
        string summary = "";
        int rejected;

        internal TrackCurveMeshBuilder Pad { get; private set; }

        void Update() {
            if (Input.GetKeyDown(KeyCode.F7)) visible = !visible;
        }

        void OnGUI() {
            if (visible)
                window = GUILayout.Window(0x52FC, window, Draw, "Crossing pad timing (F7 hides)", GUILayout.Width(window.width));
        }

        void Draw(int id) {
            var capturing = GenerationTimer.Capture == this;
            GUILayout.Label("Crossing pad hierarchy path");
            var enabled = GUI.enabled;
            GUI.enabled = enabled && !capturing;
            pathField = GUILayout.TextField(pathField);
            GUI.enabled = enabled && (capturing || !String.IsNullOrWhiteSpace(pathField));
            if (GUILayout.Button(capturing ? "Stop and log" : "Start capture")) {
                if (capturing) Stop();
                else StartCapture();
            }
            GUI.enabled = enabled;
            GUILayout.Label(summary);
            if (rejected != 0) GUILayout.Label($"Calls without a replacement renderer: {rejected}");
            GUI.DragWindow();
        }

        void StartCapture() {
            var path = pathField.Trim();
            var matches = UnityEngine.Object.FindObjectsByType<TrackCurveMeshBuilder>(FindObjectsSortMode.None)
                .Where(pad => pad.isActiveAndEnabled && String.Equals(path, HierarchyPath(pad.transform), StringComparison.Ordinal))
                .ToArray();
            if (matches.Length != 1) {
                summary = $"Expected one active crossing pad at that path. Found {matches.Length}.";
                return;
            }
            Pad = matches[0];
            samples.Clear();
            rejected = 0;
            summary = "Waiting for a rebuild";
            GenerationTimer.Capture = this;
        }

        void Stop() {
            GenerationTimer.Capture = null;
            var rows = samples.Select(sample => FormattableString.Invariant(
                $"length_m={sample.Length:R} elapsed_ms={sample.Milliseconds:R}"));
            Pad = null;
            Debug.Log(Prefix + pathField.Trim() + "\n" + summary + "\n" +
                FormattableString.Invariant($"calls_without_replacement={rejected}\n") + String.Join("\n", rows));
        }

        internal void Reject() => rejected++;

        internal void Record(float length, double milliseconds) {
            samples.Add((length, milliseconds));
            summary = String.Join("\n", samples.GroupBy(sample => sample.Length).OrderBy(group => group.Key).Select(group => {
                var times = group.Select(sample => sample.Milliseconds).OrderBy(time => time).ToArray();
                var median = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2;
                return String.Format(Invariant, "{0:R} m   n={1}   min {2:F3}   median {3:F3}   max {4:F3} ms",
                    group.Key, times.Length, times[0], median, times[times.Length - 1]);
            }));
        }

        static string HierarchyPath(Transform item) {
            var path = item.name;
            for (var parent = item.parent; parent != null; parent = parent.parent)
                path = parent.name + "/" + path;
            return path;
        }
    }
}
