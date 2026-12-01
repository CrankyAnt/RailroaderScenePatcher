// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// GameTest feasibility probe: can a mod add its own button to the native top-right button strip (UI.TopRightArea)?
// Test tooling only. On every world load it:
//  - logs the strip hierarchy and layout, and the format of every native strip icon, exporting each icon sprite as PNG;
//  - inserts two cloned buttons among the native icon buttons (A = "this mod", B = "another mod"), with a generated icon,
//    a native tooltip and its own click handler, and logs order, rectangles and overlaps before and after;
//  - shows the added buttons only while the map editor is active (native signals, polled), logging every switch;
//  - logs when the native tooltip of an added button is shown, and samples the strip's fade.
// Clones never keep native scripts or native click targets. Everything it adds is destroyed on world unload. It never
// touches save data or game state; native objects are only read (sprites are copied through a render texture).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using GameTestTopBar;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class TopBarProbeEntry : IModEntryPoint, IWorldLifecycle {
    GameObject host; TopBarProbeBehaviour behaviour;
    public void OnModLoad(IModContext context) {
        host = new GameObject("GameTest top bar probe"); UnityEngine.Object.DontDestroyOnLoad(host);
        behaviour = host.AddComponent<TopBarProbeBehaviour>();
        behaviour.Init(context.ModDirectory);
    }
    public void OnWorldLoad() { if (behaviour != null) behaviour.WorldLoaded(); }
    public void OnWorldUnload() { if (behaviour != null) behaviour.WorldUnloaded(); }
    public void OnModUnload() { if (behaviour != null) behaviour.WorldUnloaded(); if (host != null) UnityEngine.Object.Destroy(host); }
}

public sealed class TopBarProbeBehaviour : MonoBehaviour {
    const string Tag = "[TopBarProbe] ";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const int NodeLimit = 300, DumpDepth = 6;
    // Placement among the native icons (see StripMath.ChooseInsertIndex) and editor-only visibility.
    const string Placement = "icons-end";
    const bool EditorOnly = true;
    string dir, logPath, reportPath, iconDir; int loads;
    JObject report; readonly List<UnityEngine.Object> created = new List<UnityEngine.Object>();
    Transform strip; CanvasGroup group; Canvas canvas; GameObject label; Button buttonA, buttonB;
    float loadTime, nextVisibilityPoll, nextTooltipPoll; bool? shown; int visibilitySwitches; string lastTooltip;
    readonly FadeLog fade = new FadeLog();

    public void Init(string modDirectory) {
        dir = modDirectory; logPath = Path.Combine(dir, "TopBarProbe.log"); iconDir = Path.Combine(dir, "icons");
        Log("loaded; placement " + Placement + ", editor only " + EditorOnly + "; waiting for a world");
    }
    void Log(string m) { Debug.Log(Tag + m); Append(m); }
    void Warn(string m) { Debug.LogWarning(Tag + m); Append("WARNING " + m); }
    void Append(string m) { try { File.AppendAllText(logPath, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + m + "\n"); } catch (Exception) { } }
    void Save() {
        if (report == null || reportPath == null) return;
        try { report["fade"] = fade.Summary(); File.WriteAllText(reportPath, report.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n"); }
        catch (Exception e) { Warn("report write failed: " + e.Message); }
    }
    double Since() => Math.Round(Time.realtimeSinceStartup - loadTime, 2);
    string Utc() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    internal void WorldLoaded() {
        Cleanup("new world load");
        loads++; loadTime = Time.realtimeSinceStartup; shown = null; visibilitySwitches = 0; lastTooltip = null;
        reportPath = Path.Combine(dir, "TopBarProbe-" + loads.ToString(CultureInfo.InvariantCulture) + ".json");
        report = new JObject { ["schemaVersion"] = 2, ["worldLoad"] = loads, ["startUtc"] = Utc(), ["placement"] = Placement, ["editorOnly"] = EditorOnly, ["visibility"] = new JArray(), ["tooltips"] = new JArray(), ["clicks"] = new JArray(), ["errors"] = new JArray() };
        Log("world load #" + loads);
        StartCoroutine(Run());
    }
    internal void WorldUnloaded() { Cleanup("world unload"); }

    // Removes everything this probe added; safe to call repeatedly.
    void Cleanup(string reason) {
        StopAllCoroutines();
        int n = 0;
        foreach (var o in created) if (o != null) { Destroy(o); n++; }
        created.Clear(); strip = null; group = null; label = null; buttonA = buttonB = null;
        if (report != null) { report["removedUtc"] = Utc(); report["removedObjects"] = n; report["removedReason"] = reason; Save(); report = null; }
        if (n > 0) Log("removed " + n + " added objects (" + reason + ")");
    }
    void Error(string m) { Warn(m); if (report != null) { ((JArray)report["errors"]).Add(m); Save(); } }

    IEnumerator Run() {
        UI.TopRightArea area = null;
        for (int i = 0; i < 120 && area == null; i++) {
            var all = UnityEngine.Object.FindObjectsByType<UI.TopRightArea>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            report["topRightAreaCount"] = all.Length;
            area = all.FirstOrDefault(a => a != null && a.gameObject.activeInHierarchy) ?? all.FirstOrDefault();
            if (area == null) yield return new WaitForSecondsRealtime(0.5f);
        }
        if (area == null) { Error("no UI.TopRightArea found within 60 s of world load"); yield break; }
        yield return null; yield return null;
        try { Inspect(area); } catch (Exception e) { Error("inspection failed: " + e); yield break; }
        Canvas.ForceUpdateCanvases();
        yield return null;
        try { Measure("afterAdd"); } catch (Exception e) { Error("measure failed: " + e); }
        for (int i = 0; i <= 30; i++) {
            Sample();
            if (i == 2) { try { Measure("afterLayoutSettled"); } catch (Exception e) { Error("measure failed: " + e); } }
            yield return new WaitForSecondsRealtime(0.5f);
        }
        var summary = fade.Summary();
        Log("fade: faded after " + (summary["fadedAfterSeconds"].Type == JTokenType.Null ? "never" : summary["fadedAfterSeconds"] + " s") + ", min alpha " + summary["minAlpha"] + ", clickable while faded " + summary["clickableWhileFaded"] + ", clock always shown " + report["showClockAlways"] + "; added buttons share the strip CanvasGroup: " + report["addedButtonsInheritStripAlpha"]);
        Save();
    }

    void Update() {
        if (report == null || strip == null) return;
        var now = Time.realtimeSinceStartup;
        if (now >= nextVisibilityPoll) { nextVisibilityPoll = now + 0.5f; try { UpdateVisibility(); } catch (Exception e) { Error("visibility update failed: " + e.Message); } }
        if (now >= nextTooltipPoll) { nextTooltipPoll = now + 0.2f; try { CheckTooltip(); } catch (Exception e) { Error("tooltip check failed: " + e.Message); nextTooltipPoll = float.MaxValue; } }
    }

    void Inspect(UI.TopRightArea area) {
        report["topRightArea"] = PathOf(area.transform);
        report["showClockAlways"] = SafeShowAlways();
        group = typeof(UI.TopRightArea).GetField("canvasGroup", Any)?.GetValue(area) as CanvasGroup;
        report["canvasGroup"] = group == null ? null : PathOf(group.transform);
        canvas = area.GetComponentInParent<Canvas>()?.rootCanvas;
        report["canvas"] = canvas == null ? null : new JObject { ["path"] = PathOf(canvas.transform), ["renderMode"] = canvas.renderMode.ToString(), ["scaleFactor"] = canvas.scaleFactor, ["screen"] = new JArray(Screen.width, Screen.height) };
        var nodes = new JArray(); Dump(area.transform, 0, nodes);
        report["hierarchy"] = nodes;
        Log("TopRightArea " + PathOf(area.transform) + ": " + nodes.Count + " nodes logged in " + Path.GetFileName(reportPath));
        var buttons = area.GetComponentsInChildren<Button>(true);
        var parents = buttons.Where(b => b.transform.parent != null).GroupBy(b => b.transform.parent).Select(g => (Parent: g.Key, Count: g.Count())).ToList();
        int pick = StripMath.ChooseStrip(parents.Select(p => (PathOf(p.Parent), p.Count)).ToList());
        if (pick < 0) { Error("no buttons under TopRightArea"); return; }
        strip = parents[pick].Parent;
        var layout = strip.GetComponent<LayoutGroup>();
        report["strip"] = new JObject { ["path"] = PathOf(strip), ["buttons"] = parents[pick].Count, ["layoutGroup"] = layout == null ? null : layout.GetType().FullName, ["autoLayout"] = layout != null && layout.enabled, ["node"] = Node(strip) };
        Log("strip " + PathOf(strip) + ": " + parents[pick].Count + " buttons, layout group " + (layout == null ? "none (children keep their own positions)" : layout.GetType().Name + (layout.enabled ? "" : " (disabled)")));
        // 3. Native icon format and PNG export.
        report["nativeIcons"] = NativeIcons();
        // 1. Placement among the native icons.
        var nativeClicksBefore = NativeClickTargets();
        Measure("before");
        var stripButtons = Enumerable.Range(0, strip.childCount).Select(i => strip.GetChild(i).GetComponent<Button>()).Where(b => b != null && !HasText(b.transform)).ToList();
        int t = StripMath.ChooseTemplate(stripButtons.Select(b => (b.name, b.gameObject.activeInHierarchy)).ToList());
        if (t < 0) { Error("no icon button to clone in the strip"); return; }
        var template = stripButtons[t];
        report["template"] = PathOf(template.transform);
        buttonA = Clone(template, "GameTest TopBarProbe A", new Color(0.2f, 0.85f, 0.35f), "A");
        buttonB = Clone(template, "GameTest TopBarProbe B", new Color(1f, 0.55f, 0.1f), "B");
        var nativeClicksAfter = NativeClickTargets();
        bool intact = JToken.DeepEquals(nativeClicksBefore, nativeClicksAfter);
        report["nativeClickTargets"] = new JObject { ["intact"] = intact, ["before"] = nativeClicksBefore, ["after"] = nativeClicksAfter };
        Log("native buttons keep their click targets: " + intact);
        report["addedButtonsInheritStripAlpha"] = group != null && buttonA != null && buttonA.transform.IsChildOf(group.transform) && !HasIgnoringGroup(buttonA.transform, group.transform);
        label = MakeLabel(area);
        if (layout != null) LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)strip);
        // 2. Editor-only visibility, applied right away and then polled.
        UpdateVisibility();
    }

    static JToken SafeShowAlways() { try { return Game.Preferences.ShowClockAlways; } catch (Exception e) { return "unavailable: " + e.GetType().Name; } }
    static bool HasIgnoringGroup(Transform t, Transform stop) {
        for (var x = t; x != null && x != stop; x = x.parent) { var g = x.GetComponent<CanvasGroup>(); if (g != null && g.ignoreParentGroups) return true; }
        return false;
    }
    static bool HasText(Transform t) => t.GetComponentsInChildren<TMP_Text>(true).Length > 0;
    static bool IsProbe(Transform t) => t.name.StartsWith("GameTest TopBarProbe", StringComparison.Ordinal);

    // ---- 1. Placement ----
    Button Clone(Button template, string name, Color color, string tag) {
        // Instantiate under an inactive holder: no Awake/OnEnable of native scripts runs on the clone.
        var holder = new GameObject("GameTest TopBarProbe holder"); holder.SetActive(false); holder.transform.SetParent(transform, false);
        var go = Instantiate(template.gameObject, holder.transform, false); go.name = name;
        var removed = StripComponents(go);
        var left = go.GetComponentsInChildren<Component>(true).Where(c => c != null && !CloneFilter.Keep(c.GetType().FullName)).Select(c => c.GetType().FullName).ToList();
        if (left.Count > 0) { Destroy(holder); Destroy(go); Error("clone " + tag + " not added: native components could not be removed: " + string.Join(", ", left)); return null; }
        var button = go.GetComponent<Button>();
        int nativeTargets = button.onClick.GetPersistentEventCount();
        button.onClick = new Button.ButtonClickedEvent();   // drops the prefab's persistent native click targets
        button.onClick.AddListener(() => Clicked(tag));
        button.interactable = true;
        // 4. Tooltip through the native mechanism: UITooltipProvider.TooltipInfo, read by UITooltipController.
        var tips = go.GetComponentsInChildren<UI.Tooltips.UITooltipProvider>(true);
        var tip = tips.FirstOrDefault() ?? go.AddComponent<UI.Tooltips.UITooltipProvider>();
        tip.DynamicTooltipInfo = null;
        tip.TooltipInfo = new TooltipInfo("TopBarProbe " + tag, "GameTest feasibility button " + tag + "; logs a click");
        var icon = MakeIcon(color);
        var images = go.GetComponentsInChildren<Image>(true);
        var iconImages = images.Where(i => i != button.targetGraphic).ToList(); if (iconImages.Count == 0) iconImages = images.ToList();
        foreach (var img in iconImages) { img.sprite = icon; img.color = Color.white; }
        var order = new List<(string, bool, bool)>();
        for (int i = 0; i < strip.childCount; i++) { var c = strip.GetChild(i); var b = c.GetComponent<Button>(); order.Add((c.name, b != null && !IgnoresLayout(c), b != null && HasText(c))); }
        int index = StripMath.ChooseInsertIndex(order, Placement);
        go.transform.SetParent(strip, false);
        go.transform.SetSiblingIndex(Math.Min(index, strip.childCount - 1));
        Destroy(holder);
        go.SetActive(true);
        created.Add(go);
        report["clone" + tag] = new JObject { ["path"] = PathOf(go.transform), ["siblingIndex"] = go.transform.GetSiblingIndex(), ["removedComponents"] = new JArray(removed), ["nativeClickTargetsDropped"] = nativeTargets, ["iconImages"] = iconImages.Count, ["tooltip"] = new JObject { ["provider"] = tips.Length > 0 ? "kept from template" : "added", ["title"] = tip.TooltipInfo.Title, ["text"] = tip.TooltipInfo.Text } };
        Log("added " + name + " at sibling index " + go.transform.GetSiblingIndex() + " (" + Placement + "; removed " + removed.Count + " native components, dropped " + nativeTargets + " native click targets, tooltip '" + tip.TooltipInfo.Title + "')");
        return button;
    }
    static bool IgnoresLayout(Transform t) { var e = t.GetComponent<LayoutElement>(); return e != null && e.ignoreLayout; }
    JArray NativeClickTargets() {
        var result = new JArray();
        for (int i = 0; i < strip.childCount; i++) {
            var c = strip.GetChild(i); if (IsProbe(c)) continue;
            var b = c.GetComponent<Button>(); if (b == null) continue;
            var targets = new JArray(); for (int k = 0; k < b.onClick.GetPersistentEventCount(); k++) targets.Add((b.onClick.GetPersistentTarget(k) == null ? "null" : b.onClick.GetPersistentTarget(k).GetType().Name) + "." + b.onClick.GetPersistentMethodName(k));
            result.Add(new JObject { ["button"] = c.name, ["interactable"] = b.interactable, ["targets"] = targets });
        }
        return result;
    }
    List<string> StripComponents(GameObject go) {
        var removed = new List<string>();
        for (int pass = 0; pass < 4; pass++) {
            bool any = false;
            foreach (var c in go.GetComponentsInChildren<Component>(true)) {
                if (c == null || CloneFilter.Keep(c.GetType().FullName)) continue;
                var name = PathOf(c.transform, go.transform) + ":" + c.GetType().FullName;
                try { DestroyImmediate(c); } catch (Exception) { continue; }
                if (c == null) { removed.Add(name); any = true; }
            }
            if (!any) break;
        }
        return removed;
    }
    Sprite MakeIcon(Color color) {
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "GameTest TopBarProbe icon", hideFlags = HideFlags.DontSave };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
            bool border = x < 3 || y < 3 || x >= size - 3 || y >= size - 3, cross = Math.Abs(x - y) < 2 || Math.Abs(x - (size - 1 - y)) < 2;
            pixels[y * size + x] = border || cross ? (Color32)color : new Color32(0, 0, 0, 0);
        }
        tex.SetPixels32(pixels); tex.Apply(false, true);
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = tex.name; sprite.hideFlags = HideFlags.DontSave;
        created.Add(sprite); created.Add(tex);
        return sprite;
    }
    GameObject MakeLabel(UI.TopRightArea area) {
        var clock = typeof(UI.TopRightArea).GetField("clockText", Any)?.GetValue(area) as TMP_Text;
        if (clock == null || canvas == null) { Error("test label unavailable (no clock text or canvas to clone from)"); return null; }
        var holder = new GameObject("GameTest TopBarProbe holder"); holder.SetActive(false); holder.transform.SetParent(transform, false);
        var go = Instantiate(clock.gameObject, holder.transform, false); go.name = "GameTest TopBarProbe label";
        for (int i = go.transform.childCount - 1; i >= 0; i--) DestroyImmediate(go.transform.GetChild(i).gameObject);
        StripComponents(go);
        if (go.GetComponents<Component>().Any(c => c != null && !CloneFilter.Keep(c.GetType().FullName))) { Destroy(holder); Destroy(go); Error("test label unavailable: native components could not be removed from the clock clone"); return null; }
        var text = go.GetComponent<TMP_Text>(); if (text != null) text.text = "TopBarProbe label";
        var rt = (RectTransform)go.transform;
        go.transform.SetParent(canvas.transform, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 1); rt.anchoredPosition = new Vector2(-24, -120); rt.sizeDelta = new Vector2(320, 40);
        Destroy(holder);
        go.SetActive(false);
        created.Add(go);
        return go;
    }
    void Clicked(string tag) {
        bool labelShown = false;
        if (label != null) { label.SetActive(!label.activeSelf); labelShown = label.activeSelf; var t = label.GetComponent<TMP_Text>(); if (t != null) t.text = "TopBarProbe label (" + tag + ")"; }
        var alpha = group == null ? -1 : group.alpha;
        Log("clicked " + tag + " at strip alpha " + Format.Num(alpha) + "; label " + (labelShown ? "shown" : "hidden"));
        if (report != null) { ((JArray)report["clicks"]).Add(new JObject { ["button"] = tag, ["utc"] = Utc(), ["secondsAfterLoad"] = Since(), ["stripAlpha"] = Math.Round(alpha, 3), ["whileFaded"] = alpha >= 0 && alpha <= FadeLog.FadedAlpha, ["labelShown"] = labelShown }); Save(); }
    }

    // ---- 2. Editor-only visibility ----
    static string SceneMode() { try { return Game.State.StateManager.Shared == null ? null : Game.State.StateManager.Shared.GameSceneMode.ToString(); } catch (Exception) { return null; } }
    static bool? EditTarget() { try { return Game.ActiveMapDefinition.IsEditTarget; } catch (Exception) { return null; } }
    static bool? ControllerActive() { try { var c = Game.MapEditor.MapEditorController.Shared; return c != null && c.isActiveAndEnabled; } catch (Exception) { return null; } }
    void UpdateVisibility() {
        if (buttonA == null && buttonB == null) return;
        string mode = SceneMode(); var target = EditTarget(); var controller = ControllerActive();
        bool want = !EditorOnly || EditorVisibility.Visible(mode, target, controller);
        if (shown == want) return;
        shown = want; visibilitySwitches++;
        foreach (var b in new[] { buttonA, buttonB }) if (b != null) b.gameObject.SetActive(want);
        if (!want && label != null) label.SetActive(false);
        var signals = EditorVisibility.Describe(mode, target, controller);
        Log("visibility: added buttons " + (want ? "shown" : "hidden") + " (" + signals + ")");
        ((JArray)report["visibility"]).Add(new JObject { ["utc"] = Utc(), ["secondsAfterLoad"] = Since(), ["shown"] = want, ["sceneMode"] = mode, ["editTarget"] = target, ["mapEditorController"] = controller });
        StartCoroutine(MeasureNextFrame("afterVisibility" + visibilitySwitches));
    }
    IEnumerator MeasureNextFrame(string stage) { yield return null; try { Measure(stage); } catch (Exception e) { Error("measure failed: " + e.Message); } }

    // ---- 4. Tooltip shown? ----
    void CheckTooltip() {
        var controller = UI.Tooltips.UITooltipController.Shared; if (controller == null) return;
        var type = typeof(UI.Tooltips.UITooltipController);
        var visible = type.GetField("_isVisible", Any)?.GetValue(controller) as bool?;
        var info = type.GetField("_lastShownTooltip", Any)?.GetValue(controller);
        if (visible == null || info == null) { Error("tooltip state not readable (UITooltipController._isVisible/_lastShownTooltip)"); nextTooltipPoll = float.MaxValue; return; }
        var t = (TooltipInfo)info;
        string current = visible.Value && !t.IsEmpty && (t.Title ?? "").StartsWith("TopBarProbe", StringComparison.Ordinal) ? t.Title : null;
        if (current == lastTooltip) return;
        lastTooltip = current;
        if (current == null) return;
        Log("tooltip shown: '" + t.Title + "' / '" + t.Text + "'");
        ((JArray)report["tooltips"]).Add(new JObject { ["utc"] = Utc(), ["secondsAfterLoad"] = Since(), ["title"] = t.Title, ["text"] = t.Text });
        Save();
    }

    // ---- 3. Native icon format ----
    JArray NativeIcons() {
        var result = new JArray(); int exported = 0;
        try { Directory.CreateDirectory(iconDir); } catch (Exception e) { Error("icon folder unavailable: " + e.Message); }
        for (int i = 0; i < strip.childCount; i++) {
            var c = strip.GetChild(i); if (IsProbe(c)) continue;
            var b = c.GetComponent<Button>(); if (b == null) continue;
            var rt = (RectTransform)c;
            var o = new JObject { ["button"] = c.name, ["active"] = c.gameObject.activeInHierarchy, ["sizeDelta"] = V(rt.sizeDelta), ["rectSize"] = V(rt.rect.size) };
            var images = new JArray();
            foreach (var img in c.GetComponentsInChildren<Image>(true)) {
                var j = ImageInfo(img);
                if (img.sprite != null) { var png = ExportSprite(img.sprite, c.name + (img.transform == c ? "" : "-" + img.name)); j["png"] = png; if (png["file"] != null && png["file"].Type != JTokenType.Null) exported++; }
                images.Add(j);
            }
            o["images"] = images;
            o["texts"] = new JArray(c.GetComponentsInChildren<TMP_Text>(true).Select(t => new JObject { ["path"] = PathOf(t.transform, c), ["fontSize"] = t.fontSize, ["font"] = t.font == null ? null : t.font.name }));
            var tip = c.GetComponent<UI.Tooltips.UITooltipProvider>();
            if (tip == null) o["tooltip"] = new JObject { ["mechanism"] = "none" };
            else if (tip.DynamicTooltipInfo != null) o["tooltip"] = new JObject { ["mechanism"] = "UITooltipProvider (dynamic delegate; text not read)" };
            else { var info = tip.TooltipInfo; o["tooltip"] = new JObject { ["mechanism"] = "UITooltipProvider", ["title"] = info.Title, ["text"] = info.Text }; }
            result.Add(o);
        }
        Log("native icon format logged for " + result.Count + " strip buttons; " + exported + " sprites exported to " + iconDir);
        return result;
    }
    static JObject ImageInfo(Image img) {
        var j = new JObject { ["path"] = img.name, ["type"] = img.type.ToString(), ["preserveAspect"] = img.preserveAspect, ["color"] = new JArray(R(img.color.r), R(img.color.g), R(img.color.b), R(img.color.a)), ["material"] = img.material == null ? null : img.material.name, ["raycastTarget"] = img.raycastTarget };
        var s = img.sprite;
        if (s == null) { j["sprite"] = null; return j; }
        j["sprite"] = s.name; j["pixelsPerUnit"] = s.pixelsPerUnit; j["spriteRect"] = new JArray(R(s.rect.x), R(s.rect.y), R(s.rect.width), R(s.rect.height));
        j["border"] = new JArray(R(s.border.x), R(s.border.y), R(s.border.z), R(s.border.w)); j["packed"] = s.packed;
        var tex = s.texture;
        if (tex != null) { j["texture"] = tex.name; j["textureSize"] = new JArray(tex.width, tex.height); j["textureReadable"] = tex.isReadable; j["textureFormat"] = tex is Texture2D t2 ? t2.format.ToString() : tex.GetType().Name; }
        return j;
    }
    // Writes the sprite's pixels to icons/<name>.png once per sprite. A non-readable texture is copied through a
    // temporary render texture (read-only for the native texture).
    JObject ExportSprite(Sprite s, string name) {
        var file = Path.Combine(iconDir, FileNames.Safe(name) + ".png");
        var o = new JObject { ["file"] = null };
        try {
            if (s.packed && s.packingMode == SpritePackingMode.Tight) { o["skipped"] = "tight-packed sprite: no rectangular region to copy"; return o; }
            var tex = s.texture; if (tex == null) { o["skipped"] = "no texture"; return o; }
            var r = s.textureRect; int x = (int)r.x, y = (int)r.y, w = (int)r.width, h = (int)r.height;
            if (w <= 0 || h <= 0 || w > 4096 || h > 4096) { o["skipped"] = "unusable size " + w + "x" + h; return o; }
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try {
                if (tex.isReadable) { copy.SetPixels(tex.GetPixels(x, y, w, h)); copy.Apply(); o["method"] = "readable texture"; }
                else {
                    var rtex = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    var previous = RenderTexture.active;
                    try { Graphics.Blit(tex, rtex); RenderTexture.active = rtex; copy.ReadPixels(new Rect(x, y, w, h), 0, 0); copy.Apply(); }
                    finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rtex); }
                    o["method"] = "render texture copy";
                }
                File.WriteAllBytes(file, copy.EncodeToPNG());
                o["file"] = "icons/" + Path.GetFileName(file); o["size"] = new JArray(w, h);
            } finally { Destroy(copy); }
        } catch (Exception e) { o["skipped"] = e.GetType().Name + ": " + e.Message; }
        return o;
    }

    // ---- Measurements ----
    void Sample() { if (group != null) fade.Add(Time.realtimeSinceStartup - loadTime, group.alpha, group.interactable, group.blocksRaycasts); }
    void Measure(string stage) {
        if (strip == null || report == null) return;
        var rects = new List<UiRect>();
        for (int i = 0; i < strip.childCount; i++) {
            var c = strip.GetChild(i) as RectTransform; if (c == null) continue;
            var r = ScreenRect(c);
            rects.Add(new UiRect(c.name, r.xMin, r.yMin, r.xMax, r.yMax, c.gameObject.activeInHierarchy, IsProbe(c), c.GetComponent<Button>() != null && !IgnoresLayout(c)));
        }
        var verdict = StripMath.Verdict(rects);
        var order = StripMath.LeftToRight(rects);
        report[stage] = new JObject { ["siblingOrder"] = new JArray(Enumerable.Range(0, strip.childCount).Select(i => strip.GetChild(i).name)), ["leftToRight"] = order, ["all"] = new JArray(rects.Select(r => r.ToJson())), ["verdict"] = verdict };
        Log(stage + ": " + string.Join("; ", rects.Where(r => r.Active && r.Button).OrderBy(r => r.XMin).Select(Format.Rect)) + " | probe covers native " + verdict["probeCoversNative"] + ", probe buttons overlap " + verdict["probeButtonsOverlapEachOther"] + ", probes hidden " + verdict["probeButtonsHidden"] + ", ok " + verdict["ok"]);
        Save();
    }
    Rect ScreenRect(RectTransform t) {
        var corners = new Vector3[4]; t.GetWorldCorners(corners);
        var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]); var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        return Rect.MinMaxRect(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Max(a.x, b.x), Math.Max(a.y, b.y));
    }
    void Dump(Transform t, int depth, JArray nodes) {
        if (nodes.Count >= NodeLimit) return;
        nodes.Add(Node(t));
        if (depth >= DumpDepth) return;
        for (int i = 0; i < t.childCount; i++) Dump(t.GetChild(i), depth + 1, nodes);
    }
    JObject Node(Transform t) {
        var o = new JObject { ["path"] = PathOf(t), ["active"] = t.gameObject.activeSelf, ["activeInHierarchy"] = t.gameObject.activeInHierarchy, ["children"] = t.childCount, ["components"] = new JArray(t.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().FullName)) };
        if (t is RectTransform rt) {
            var s = ScreenRect(rt);
            o["screenRect"] = new JArray(R(s.xMin), R(s.yMin), R(s.xMax), R(s.yMax));
            o["sizeDelta"] = V(rt.sizeDelta); o["anchoredPosition"] = V(rt.anchoredPosition); o["anchorMin"] = V(rt.anchorMin); o["anchorMax"] = V(rt.anchorMax); o["pivot"] = V(rt.pivot);
        }
        if (t.GetComponent<HorizontalOrVerticalLayoutGroup>() is HorizontalOrVerticalLayoutGroup h)
            o["layout"] = new JObject { ["type"] = h.GetType().Name, ["enabled"] = h.enabled, ["spacing"] = h.spacing, ["padding"] = new JArray(h.padding.left, h.padding.right, h.padding.top, h.padding.bottom), ["childAlignment"] = h.childAlignment.ToString(), ["childControlWidth"] = h.childControlWidth, ["childControlHeight"] = h.childControlHeight, ["childForceExpandWidth"] = h.childForceExpandWidth, ["childForceExpandHeight"] = h.childForceExpandHeight, ["reverseArrangement"] = h.reverseArrangement };
        else if (t.GetComponent<GridLayoutGroup>() is GridLayoutGroup g)
            o["layout"] = new JObject { ["type"] = "GridLayoutGroup", ["enabled"] = g.enabled, ["cellSize"] = V(g.cellSize), ["spacing"] = V(g.spacing), ["childAlignment"] = g.childAlignment.ToString(), ["constraint"] = g.constraint.ToString() };
        if (t.GetComponent<LayoutElement>() is LayoutElement e) o["layoutElement"] = new JObject { ["ignoreLayout"] = e.ignoreLayout, ["minWidth"] = e.minWidth, ["preferredWidth"] = e.preferredWidth, ["flexibleWidth"] = e.flexibleWidth, ["minHeight"] = e.minHeight, ["preferredHeight"] = e.preferredHeight };
        if (t.GetComponent<ContentSizeFitter>() is ContentSizeFitter f) o["contentSizeFitter"] = new JObject { ["horizontal"] = f.horizontalFit.ToString(), ["vertical"] = f.verticalFit.ToString() };
        if (t.GetComponent<CanvasGroup>() is CanvasGroup cg) o["canvasGroup"] = new JObject { ["alpha"] = cg.alpha, ["interactable"] = cg.interactable, ["blocksRaycasts"] = cg.blocksRaycasts, ["ignoreParentGroups"] = cg.ignoreParentGroups };
        if (t.GetComponent<Button>() is Button b) {
            var targets = new JArray(); for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++) targets.Add((b.onClick.GetPersistentTarget(i) == null ? "null" : b.onClick.GetPersistentTarget(i).GetType().Name) + "." + b.onClick.GetPersistentMethodName(i));
            o["button"] = new JObject { ["interactable"] = b.interactable, ["persistentClicks"] = targets };
        }
        if (t.GetComponent<Image>() is Image img) o["image"] = new JObject { ["sprite"] = img.sprite == null ? null : img.sprite.name, ["raycastTarget"] = img.raycastTarget };
        return o;
    }
    static string PathOf(Transform t, Transform stop = null) { var parts = new List<string>(); for (var x = t; x != null && x != stop; x = x.parent) parts.Add(x.name); parts.Reverse(); return string.Join("/", parts); }
    static JArray V(Vector2 v) => new JArray(R(v.x), R(v.y));
    static double R(float f) => Math.Round(f, 3);
    void OnDestroy() { foreach (var o in created) if (o != null) Destroy(o); created.Clear(); }
}
