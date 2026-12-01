// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Unity-free core of the GameTest top-bar feasibility probe: overlap and ordering of strip buttons, template choice,
// the component allowlist for clones, and the fade summary. Compiled into the probe DLL and the offline tests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GameTestTopBar {
    // A screen rectangle in pixels (bottom-left origin) of one strip child.
    // Button is false for decorations such as the strip's background Image (LayoutElement.ignoreLayout, no Button):
    // they span the strip by design and never count as covered or covering.
    public struct UiRect {
        public string Name; public double XMin, YMin, XMax, YMax; public bool Active, Probe, Button;
        public UiRect(string name, double xMin, double yMin, double xMax, double yMax, bool active, bool probe, bool button = true) { Name = name; XMin = xMin; YMin = yMin; XMax = xMax; YMax = yMax; Active = active; Probe = probe; Button = button; }
        public double Width => XMax - XMin;
        public double Height => YMax - YMin;
        public JObject ToJson() => new JObject { ["name"] = Name, ["active"] = Active, ["probe"] = Probe, ["button"] = Button, ["rect"] = new JArray(R(XMin), R(YMin), R(XMax), R(YMax)) };
        static double R(double d) => Math.Round(d, 2);
    }

    public static class StripMath {
        public const double MinOverlapArea = 0.5;   // square pixels; touching edges do not count
        public static double OverlapArea(UiRect a, UiRect b) {
            var w = Math.Min(a.XMax, b.XMax) - Math.Max(a.XMin, b.XMin);
            var h = Math.Min(a.YMax, b.YMax) - Math.Max(a.YMin, b.YMin);
            return w > 0 && h > 0 ? w * h : 0;
        }
        // Every overlapping pair of active, non-empty button rectangles (decorations excluded).
        public static JArray Overlaps(IList<UiRect> rects) {
            var result = new JArray();
            var live = rects.Where(r => r.Active && r.Button && r.Width > 0 && r.Height > 0).ToList();
            for (int i = 0; i < live.Count; i++)
                for (int j = i + 1; j < live.Count; j++) {
                    var area = OverlapArea(live[i], live[j]);
                    if (area >= MinOverlapArea) result.Add(new JObject { ["a"] = live[i].Name, ["b"] = live[j].Name, ["areaPx"] = Math.Round(area, 2), ["aProbe"] = live[i].Probe, ["bProbe"] = live[j].Probe });
                }
            return result;
        }
        // Active rectangles ordered left to right, with the horizontal gap to the previous one.
        public static JArray LeftToRight(IList<UiRect> rects) {
            var result = new JArray(); UiRect? previous = null;
            foreach (var r in rects.Where(x => x.Active && x.Button).OrderBy(x => x.XMin).ThenBy(x => x.Name, StringComparer.Ordinal)) {
                var o = r.ToJson(); o["gapPx"] = previous.HasValue ? Math.Round(r.XMin - previous.Value.XMax, 2) : (JToken)null;
                result.Add(o); previous = r;
            }
            return result;
        }
        // The verdict for the question "do added buttons cover native buttons or each other?".
        public static JObject Verdict(IList<UiRect> rects) {
            var overlaps = Overlaps(rects);
            bool probeVsNative = overlaps.Any(o => (bool)o["aProbe"] != (bool)o["bProbe"]);
            bool probeVsProbe = overlaps.Any(o => (bool)o["aProbe"] && (bool)o["bProbe"]);
            bool nativeVsNative = overlaps.Any(o => !(bool)o["aProbe"] && !(bool)o["bProbe"]);
            var probes = rects.Where(r => r.Probe).ToList();
            bool visible = probes.Count > 0 && probes.All(r => r.Active && r.Width > 0 && r.Height > 0);
            return new JObject {
                ["probeButtonsHaveArea"] = visible,
                ["probeButtonsHidden"] = probes.Count > 0 && probes.All(r => !r.Active),
                ["decorations"] = new JArray(rects.Where(r => !r.Button).Select(r => r.Name)),
                ["probeCoversNative"] = probeVsNative,
                ["probeButtonsOverlapEachOther"] = probeVsProbe,
                ["nativeOverlapsAlready"] = nativeVsNative,
                ["ok"] = visible && !probeVsNative && !probeVsProbe,
                ["overlaps"] = overlaps,
            };
        }
        // Picks the button to clone: the first active button in strip order, else the first one.
        public static int ChooseTemplate(IList<(string Name, bool Active)> buttons) {
            if (buttons.Count == 0) return -1;
            for (int i = 0; i < buttons.Count; i++) if (buttons[i].Active) return i;
            return 0;
        }
        // Where to insert an added icon button among the strip's children (sibling order): "icons-end" places it after
        // the last icon button that precedes the first text button (Balance, Clock), so it stays among the native icons;
        // "icons-start" before the first icon button; "append" after everything. Inactive icon buttons count as icons
        // (they keep their sibling slot). Returns the sibling index to pass to SetSiblingIndex.
        public static int ChooseInsertIndex(IList<(string Name, bool Button, bool HasText)> children, string placement) {
            int firstText = -1, firstIcon = -1, lastIconBeforeText = -1;
            for (int i = 0; i < children.Count; i++) {
                var c = children[i];
                if (!c.Button) continue;
                if (c.HasText) { if (firstText < 0) firstText = i; continue; }
                if (firstIcon < 0) firstIcon = i;
                if (firstText < 0) lastIconBeforeText = i;
            }
            switch (placement) {
                case "append": return children.Count;
                case "icons-start": return firstIcon >= 0 ? firstIcon : (firstText >= 0 ? firstText : children.Count);
                case "icons-end": return lastIconBeforeText >= 0 ? lastIconBeforeText + 1 : (firstText >= 0 ? firstText : children.Count);
                default: throw new ArgumentException("placement must be icons-end, icons-start or append");
            }
        }
        // The strip is the parent holding the most Button components (ties: the first seen).
        public static int ChooseStrip(IList<(string Path, int Buttons)> parents) {
            int best = -1, count = 0;
            for (int i = 0; i < parents.Count; i++) if (parents[i].Buttons > count) { best = i; count = parents[i].Buttons; }
            return best;
        }
    }

    // Components a clone may keep. Anything else (native scripts that observe game state or call game code) is removed
    // before the clone becomes active, so the clone cannot open native windows or change game state.
    public static class CloneFilter {
        static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.Ordinal) {
            "UnityEngine.Transform", "UnityEngine.RectTransform", "UnityEngine.CanvasRenderer",
            "UnityEngine.UI.Button", "UnityEngine.UI.Image", "UnityEngine.UI.RawImage",
            "UnityEngine.UI.LayoutElement", "UnityEngine.UI.ContentSizeFitter", "UnityEngine.UI.AspectRatioFitter",
            "UnityEngine.UI.HorizontalLayoutGroup", "UnityEngine.UI.VerticalLayoutGroup",
            "UnityEngine.UI.Outline", "UnityEngine.UI.Shadow", "UnityEngine.UI.Mask", "UnityEngine.UI.RectMask2D",
            "TMPro.TextMeshProUGUI", "UI.Tooltips.UITooltipProvider",
        };
        public static bool Keep(string typeFullName) => typeFullName != null && Allowed.Contains(typeFullName);
    }

    // Samples of the strip's CanvasGroup over time and their summary.
    public sealed class FadeLog {
        public const double FadedAlpha = 0.05;
        readonly List<(double T, double Alpha, bool Interactable, bool Blocks)> samples = new List<(double, double, bool, bool)>();
        public void Add(double seconds, double alpha, bool interactable, bool blocksRaycasts) => samples.Add((seconds, alpha, interactable, blocksRaycasts));
        public int Count => samples.Count;
        public JObject Summary() {
            var faded = samples.Where(s => s.Alpha <= FadedAlpha).ToList();
            return new JObject {
                ["samples"] = samples.Count,
                ["minAlpha"] = samples.Count == 0 ? (JToken)null : Math.Round(samples.Min(s => s.Alpha), 3),
                ["maxAlpha"] = samples.Count == 0 ? (JToken)null : Math.Round(samples.Max(s => s.Alpha), 3),
                ["fadedAfterSeconds"] = faded.Count == 0 ? (JToken)null : Math.Round(faded.First().T, 2),
                // A faded strip whose CanvasGroup still blocks raycasts and is interactable keeps its buttons clickable while invisible.
                ["clickableWhileFaded"] = faded.Count == 0 ? (JToken)null : faded.Any(s => s.Interactable && s.Blocks),
                ["series"] = new JArray(samples.Select(s => new JArray(Math.Round(s.T, 2), Math.Round(s.Alpha, 3), s.Interactable, s.Blocks))),
            };
        }
    }

    // Editor-only visibility from the game's own signals: the session scene mode (GlobalGameManager.GameSceneMode, set
    // when the editor is launched), ActiveMapDefinition.IsEditTarget and the running MapEditorController. The buttons
    // show only when all three say "editor"; any signal that is unavailable counts as "not editor".
    public static class EditorVisibility {
        public static bool Visible(string sceneMode, bool? isEditTarget, bool? controllerActive) =>
            sceneMode == "Editor" && isEditTarget == true && controllerActive == true;
        public static string Describe(string sceneMode, bool? isEditTarget, bool? controllerActive) =>
            "sceneMode=" + (sceneMode ?? "unavailable") + " editTarget=" + B(isEditTarget) + " mapEditorController=" + B(controllerActive);
        static string B(bool? b) => b.HasValue ? (b.Value ? "active" : "inactive") : "unavailable";
    }

    public static class FileNames {
        // A file name from a GameObject name: letters, digits, '-' and '_' only, at most 64 characters.
        public static string Safe(string name) {
            var chars = (name ?? "").Select(c => char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '_' ? c : '-').ToArray();
            var s = new string(chars).Trim('-');
            while (s.Contains("--")) s = s.Replace("--", "-");
            if (s.Length > 64) s = s.Substring(0, 64).TrimEnd('-');
            return s.Length == 0 ? "unnamed" : s;
        }
    }

    public static class Format {
        public static string Num(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);
        public static string Rect(UiRect r) => r.Name + " [" + Num(r.XMin) + "," + Num(r.YMin) + "," + Num(r.XMax) + "," + Num(r.YMax) + "]" + (r.Active ? "" : " inactive");
    }
}
