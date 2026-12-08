// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Performance probe for frame timing and scene observations.
// The probe hashes loaded assemblies at runtime and records their identity in initialChallenge and finalChallenge
// as kind "probe-runtime-identity".
// ProbeHarmony handles patching. If Harmony or a required target is missing, the probe logs the error and disables itself.
// A window records each frame as [ticks, frame, ticks since the previous frame, gen-0 collections since the previous frame,
// ticks in outermost timed product calls since the previous frame, ticks in outermost timed Unity UI rebuilds since the
// previous frame]; the last two are zero in a frames window. A timed window gives each method the frame of its longest
// call (maxFrame).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public sealed class PerformanceEntry : IModEntryPoint, IWorldLifecycle {
    GameObject host; PerformanceObserver observer;
    public void OnModLoad(IModContext context) {
        ProbeHarmony.InstallResolver(context.ModDirectory);
        host = new GameObject("GameTest performance probe"); UnityEngine.Object.DontDestroyOnLoad(host);
        observer = host.AddComponent<PerformanceObserver>();
        try { observer.Init(context.ModDirectory); } catch(Exception e) { observer.Disable("configuration: " + e.Message); }
    }
    public void OnWorldLoad() { observer.Loaded(); }
    public void OnWorldUnload() { observer.Unloaded(); }
    public void OnModUnload() { if (observer != null) observer.Unloaded(); if (host != null) UnityEngine.Object.Destroy(host); }
}

// Every HarmonyLib reference is confined here so a missing 0Harmony cannot break loading of the probe types.
public static class ProbeHarmony {
    static string modDirectory;
    public static void InstallResolver(string directory) {
        modDirectory = directory;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }
    static Assembly Resolve(object sender, ResolveEventArgs e) {
        if (new AssemblyName(e.Name).Name != "0Harmony") return null;
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "0Harmony");
        if (loaded != null) return loaded;
        try {
            var mods = Directory.GetParent(modDirectory);
            if (mods == null) return null;
            foreach (var candidate in Directory.GetFiles(mods.FullName, "0Harmony.dll", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal)) return Assembly.LoadFrom(candidate);
        } catch (Exception) { }
        return null;
    }
    // Throws when the assembly cannot be resolved; the caller turns that into a loud disable.
    public static string Describe() { return typeof(HarmonyLib.Harmony).Assembly.FullName; }
    public static object Create(string id) { return new HarmonyLib.Harmony(id); }
    public static void Patch(object harmony, MethodInfo method, bool iterator) {
        ((HarmonyLib.Harmony)harmony).Patch(method,
            prefix: new HarmonyLib.HarmonyMethod(typeof(PerformanceObserver), nameof(PerformanceObserver.Prefix)),
            finalizer: new HarmonyLib.HarmonyMethod(typeof(PerformanceObserver), iterator ? nameof(PerformanceObserver.IteratorFinalizer) : nameof(PerformanceObserver.Finalizer)));
    }
    public static void UnpatchAll(object harmony) { var h = (HarmonyLib.Harmony)harmony; h.UnpatchAll(h.Id); }
}

public sealed class PerformanceObserver : MonoBehaviour {
    const string Tag = "[GameTest PerformanceProbe] ";
    // Every call is counted in its method's totals (methods); the first CallLimit calls are also kept one by one
    // (calls), and the rest only counted (omittedCallRecords). A timed window is complete whatever its call count.
    const int FrameLimit=50000, CallLimit=20000;
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    // Patch targets: type, method, parameter count, iterator.
    internal static string[][] Targets = {
        new[]{"RailroaderScenePatcher.Session.NativeInventory","Discover","0",""},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","AdvanceFreshnessCheck","1",""},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","CancelFreshnessCheck","0",""},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","CheckFreshness","0",""},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","PresentationSnapshot","0",""},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","TerrainSnapshot","0",""},
        new[]{"RailroaderScenePatcher.Core.Editing.PatchEditingSession","get_MetadataOutstanding","0",""},
        new[]{"RailroaderScenePatcher.Core.Editing.PatchEditingSession","Outstanding","1",""},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","PatternProblem","1",""},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","Resolve","1",""},
        new[]{"RailroaderScenePatcher.Core.Editing.PlacementGesture","Preview","1",""},
        new[]{"RailroaderScenePatcher.Core.Editing.PlacementGesture","Complete","0",""},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","RequestRefresh","0",""},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","Refresh","0",""},
        // Optional targets (fifth field "optional"): timed and counted when present; a build without them logs them
        // as missing and the probe keeps working. One that cannot be patched is skipped and named in the window errors.
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","AdvanceRefresh","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.InspectedTarget","Validate","3","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","Inspect","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.PatchEditingSession","ReconcileFollowingAndPads","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.LocationSignFamily","MatchesTarget","1","","optional"},
        // Scan is an iterator. The probe times each MoveNext call, including the final one.
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","Step","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","PinCompared","1","","optional"},
        new[]{"RailroaderScenePatcher.Session.NativeInventory","Observe","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","ReobserveRelated","1","","optional"},
        new[]{"RailroaderScenePatcher.World.SpatialSelectionScene","Find","1","","optional"},
        new[]{"RailroaderScenePatcher.World.SpatialSelectionScene","Scan","2","iterator","optional"},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","Referrers","2","","optional"},
        new[]{"RailroaderScenePatcher.Session.SceneHierarchy","LoadedAt","2","","optional"},
        // Measure the per-frame cost of Select in world. Methods called once per
        // candidate, ground place or marker each frame (WorldSelectionOverlay.Project, GroundAt, DrawShape) are left
        // out: the timing of thousands of calls a frame would itself slow the frames it measures.
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","DrawWorldOverlay","0","","optional"},
        // Unity calls LateUpdate directly; it holds DrawWorldOverlay plus the canvas's own end-of-frame work.
        new[]{"RailroaderScenePatcher.World.Overlay.OverlayCanvas","LateUpdate","0","","optional"},
        new[]{"RailroaderScenePatcher.World.SpatialSelection","Draw","8","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Draw","16","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","ProjectAll","7","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Measure","7","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Groups","6","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","OwnFrames","6","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Resolve","6","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","DrawOutlines","2","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","DrawTracks","4","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Observe","9","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Lods","1","","optional"},
        // ProjectAll sub-steps outside Measure: group pieces, colliders for helper markers and track ribbons.
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","TryPlacementPieceOf","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupPlacement","Read","3","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Colliders","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.HelperMarkers","Mark","7","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.WorldRibbonGeometry","ProjectCurve","5","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.WorldRibbonGeometry","ProjectPath","5","","optional"},
        new[]{"RailroaderScenePatcher.Railroader.MapEditorAccess","TrackClickSnapRadius","0","","optional"},
        new[]{"RailroaderScenePatcher.Railroader.RendererBoxes","Own","3","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry","PieceOf","4","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.ObjectMarkingGeometry","GroupFrame","8","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.WorldPick","Resolve","4","","optional"},
        // Lifecycle, per-frame overhead, and input hooks.
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","Update","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","LateUpdate","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","SyncInputRegions","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","CheckFileVersion","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","LogGroupVerdicts","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.PatcherBehaviour","BeginSelection","5","","optional"},
        new[]{"RailroaderScenePatcher.World.InspectionInputBlocker","Update","0","","optional"},
        new[]{"RailroaderScenePatcher.World.InspectionInputBlocker","LateUpdate","0","","optional"},
        // Window open, layout, UI rebuilds, and outliner/inspector cost.
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","Toggle","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","Tick","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","Layout","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","WorldUiBounds","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","CollectVisibleUi","2","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.NativePresentation","PlaceTitleHelp","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.PatcherWindowBase","Refresh","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawWindow","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawInspector","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","InspectedEdits","0","","optional"},
        new[]{"RailroaderScenePatcher.UI.Outliner.OutlinerPanel","Draw","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Outliner.OutlinerPanel","DrawRows","3","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","PrepareWhole","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","Build","5","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","SignGroupsFor","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Outliner.OutlinerScene","ReadUnlisted","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.InventoryPresentationState","Observe","5","","optional"},
        // Discovery, freshness comparison, and fingerprinting internals.
        new[]{"RailroaderScenePatcher.Railroader.SceneryAccess","AddDrivenTransforms","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneObjectRules","Classify","2","","optional"},
        // The classification evidence a stepped scan reads before it classifies (one MoveNext per step).
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","PrepareEvidence","0","iterator","optional"},
        new[]{"RailroaderScenePatcher.Railroader.ClassificationEvidence","Reading","0","iterator","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneObjectRules","Parts","2","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","ReadCrossingMembership","5","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneObjectRules","SharedCrossingNames","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","ListedTransforms","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","ReadStarters","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","SeparateConstruction","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","RefreshPhotoMarkers","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.NativeSceneObjects","Checks","0","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.ReferenceScan+Walk","Finish","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","HandedOver","0","","optional"},
        new[]{"RailroaderScenePatcher.Railroader.TrackGraphAccess","SegmentsLookup","0","","optional"},
        new[]{"RailroaderScenePatcher.Session.NativeInventory","Observe","14","","optional"},
        new[]{"RailroaderScenePatcher.Session.NativeInventory","OrderedReferences","1","","optional"},
        new[]{"RailroaderScenePatcher.Session.SceneHierarchy","EnsureRootCounts","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.SceneObjectFamily","Observe","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.SceneObjectFamily","ObserveHierarchy","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.SceneObjectFamily","InteractiveBindings","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.SceneObjectFamily","PileStorage","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","ProblemRefusal","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","PartProblemRefusal","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","SwitchLists","0","iterator","optional"},
        new[]{"RailroaderScenePatcher.Families.GroundMaskWorld","Holders","2","","optional"},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","Observe","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","RegistrationsOf","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.TrackMarkerWorld","MarkerIds","0","","optional"},
        new[]{"RailroaderScenePatcher.Families.Crossings.CrossingDeviceWorld","HolderOf","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.Crossings.CircuitSpanChecks","Findings","6","","optional"},
        new[]{"RailroaderScenePatcher.Families.BridgeFamily","CheckTarget","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.SpawnPointFamily","Bindings","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneObservation","get_Fingerprint","0","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.SceneInventory","Conclude","2","","optional"},
        // Outliner and UI rebuild sub-phases.
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","Rows","5","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","Shape","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","Prepare","2","","optional"},
        // The outliner a stepped scan builds for its entries before it shows them (one MoveNext per step).
        new[]{"RailroaderScenePatcher.Core.Scene.OutlinerGrouping","Prepared","2","iterator","optional"},
        // Inspector sub-phases of a full window build.
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawRightBand","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","ObjectHeading","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","StateLine","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawObject","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawPlacement","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawConnections","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawChanges","1","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","DrawFooter","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlineTree","ByCategory","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Scene.OutlineTree","ByPlace","2","","optional"},
        new[]{"RailroaderScenePatcher.UI.Window.InspectorLayout","TryPartialRefresh","0","","optional"},
        new[]{"UI.Builder.UIPanelBuilder","AddOutlineView","6","","optional"},
        // World selection start, click resolution, and Draw sub-phases.
        new[]{"RailroaderScenePatcher.World.SpatialSelection","Begin","5","","optional"},
        new[]{"RailroaderScenePatcher.World.SpatialSelection","ResolveInspectionClick","2","","optional"},
        new[]{"RailroaderScenePatcher.World.SpatialSelection","Pick","2","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Pick","9","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Prune","0","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","ObserveFocus","6","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","GroupsOf","1","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Mapped","2","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","Relation","7","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","VisibleWorld","1","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","PlaceLabel","4","","optional"},
        new[]{"RailroaderScenePatcher.World.WorldSelectionOverlay","DrawChoiceList","5","","optional"},
        // Overlay canvas text and choice list, for first-use cost on a cold first open, hover and choice list.
        new[]{"RailroaderScenePatcher.World.Overlay.OverlayCanvas","AddText","3","","optional"},
        new[]{"RailroaderScenePatcher.World.Overlay.OverlayCanvas","TextSize","3","","optional"},
        new[]{"RailroaderScenePatcher.World.Overlay.OverlayCanvas","NativeFont","0","","optional"},
        new[]{"RailroaderScenePatcher.World.Overlay.OverlayChoiceList","Draw","7","","optional"},
        // Gizmo preview sub-phases.
        new[]{"RailroaderScenePatcher.World.GizmoController","Preview","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Runtime.PatchEngine","GuardMutation","5","","optional"},
        new[]{"RailroaderScenePatcher.Core.Runtime.PatchEngine","CheckRelationships","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.OwnPlacement","Recorded","4","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.PartTargetHandler","Preflight","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.PartTargetHandler","Read","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.PartTargetHandler","Apply","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.PartTargetHandler","Refresh","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Families.PartTargetHandler","Verify","5","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","Observe","3","","optional"},
        new[]{"RailroaderScenePatcher.Families.GroupWorld","RefreshCulling","2","","optional"},
        new[]{"RailroaderScenePatcher.Families.Crossings.CrossingDeviceWorld","MastRefusal","1","","optional"},
        new[]{"RailroaderScenePatcher.Families.Crossings.CrossingDeviceWorld","Facts","1","","optional"},
        // Editing, Undo/Redo, and file/definition polling.
        new[]{"RailroaderScenePatcher.Railroader.ModScenePatchFiles","Discover","0","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.SuppliedDefinitions","Read","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.SuppliedDefinitions","Compare","1","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.SuppliedDefinitions","SessionDetails","2","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.PatchEditingSession","Commit","7","","optional"},
        new[]{"RailroaderScenePatcher.Core.Editing.PatchEditingSession","BeginSave","0","","optional"},
        new[]{"RailroaderScenePatcher.Core.Runtime.PatchEngine","Desired","3","","optional"},
        new[]{"RailroaderScenePatcher.Core.Runtime.PatchEngine","Plan","3","","optional"},
        // Unity UI layout and graphic rebuilds of every canvas, the game's included (sixth field "ui"): counted per frame
        // apart from the product's own calls. A patch refusal skips this target and leaves the window complete.
        new[]{"UnityEngine.UI.CanvasUpdateRegistry","PerformUpdate","0","","optional","ui"},
    };
    static bool Optional(string[] t) { return t.Length > 4 && t[4] == "optional"; }
    static bool UiBucket(string[] t) { return t.Length > 5 && t[5] == "ui"; }
    // Outermost timed calls per frame: depth counts nested patched calls on a thread, so only the outermost adds its time.
    [ThreadStatic] static int depth;
    readonly HashSet<MethodBase> uiMethods=new HashSet<MethodBase>(); long frameProduct, frameUi;
    readonly List<string> missingOptional=new List<string>();
    // Assemblies hashed into runtimeBindings besides this probe. Tests replace the list; the game build never does.
    internal static string[] IdentityAssemblies = { "Railroader", "RailroaderScenePatcher", "RailroaderScenePatcher.Core" };
    // The product's assemblies. When none is loaded (a GameTest -Baseline run) the probe runs without Harmony or patch
    // targets: frame windows and read-only requests work, timed windows are rejected, and the product bindings in the
    // identity read "absent". Tests replace the list; the game build never does.
    internal static string[] ProductAssemblies = { "RailroaderScenePatcher", "RailroaderScenePatcher.Core" };
    bool productAbsent;
    public bool ProductAbsent { get { return productAbsent; } }
    static readonly object Gate=new object(); static PerformanceObserver active;
    readonly List<long[]> frames=new List<long[]>(); readonly List<Call> calls=new List<Call>(); readonly Dictionary<MethodBase,Totals> totals=new Dictionary<MethodBase,Totals>(); int omittedCalls; readonly List<string> errors=new List<string>();
    DateTimeOffset lastEndUtc=DateTimeOffset.MinValue, loadedUtc; string startUtc; string dir, commit, epochId, disabledReason; long epoch, start, previous, previousGc, deadline, nextPoll; bool loaded, unpatchFailed, preflightDone; JObject request, initial; JArray bindings; string state="idle"; object harmony; int droppedFrames, droppedCalls, captureErrors; long frequency=Stopwatch.Frequency;
    readonly List<MethodInfo[]> resolvedTargets=new List<MethodInfo[]>();
    sealed class Call { public string method, error; public long start, duration; public int frame, thread; public bool? result; }
    sealed class Totals { public long count, total, max, maxFrame, threw; }
    public string State { get { return state; } }
    public string DisabledReason { get { return disabledReason; } }
    public void Init(string path) {
        var c=Read(Path.Combine(path,"PerformanceProbe.config.json"));
        if(!c.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(new[]{"outputDirectory","sourceCommit"})) throw new InvalidDataException("probe config fields must be exactly outputDirectory and sourceCommit");
        var o=(string)c["outputDirectory"]; commit=(string)c["sourceCommit"];
        if(!Path.IsPathRooted(o ?? "")) throw new InvalidDataException("absolute outputDirectory required");
        if(!Regex.IsMatch(commit ?? "","\\A[a-f0-9]{40}\\z")) throw new InvalidDataException("sourceCommit must be 40 lowercase hex");
        dir=Path.GetFullPath(o); if(!Directory.Exists(dir)) throw new DirectoryNotFoundException("probe output directory missing: " + dir);
        UnityEngine.Debug.Log(Tag + "configured; output " + dir + "; commit " + commit);
    }
    public void Disable(string reason) {
        if(disabledReason==null) disabledReason=reason;
        try { StopPatches(); } catch(Exception) { }
        request=null; state="disabled";
        UnityEngine.Debug.LogError(Tag + "DISABLED: " + reason + ". No performance windows will be recorded; requests are answered with status rejected.");
        if(watch!=null) AbortWatch("probe disabled: " + reason);
        if(audio!=null) AbortAudio("probe disabled: " + reason, "probe disabled");
    }
    public void Loaded() {
        if(watch!=null) AbortWatch("world loaded during watch");
        if(state=="disabled") return;
        if(state!="idle") Abort("world loaded during window");
        epoch++; epochId=Guid.NewGuid().ToString("N"); loadedUtc=DateTimeOffset.UtcNow; loaded=true;
        if(!preflightDone) { preflightDone=true; Preflight(); }
    }
    public void Unloaded() { loaded=false; if(watch!=null) AbortWatch("world unloaded"); if(audio!=null) AbortAudio("world unloaded", "world unloaded"); if(state!="idle" && state!="disabled") Abort("world unloaded"); }
    // Runs once on the first world load, when all mods are loaded: resolves Harmony, every patch target and the product hashes.
    void Preflight() {
        try {
            var loadedNames=new HashSet<string>(AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetName().Name),StringComparer.Ordinal);
            var presentProduct=ProductAssemblies.Where(loadedNames.Contains).ToArray();
            if(ProductAssemblies.Length>0 && presentProduct.Length==0) {
                productAbsent=true; bindings=ObserveBindings();
                UnityEngine.Debug.Log(Tag + "ready; product absent (baseline run): frame windows only, no Harmony patches; identity " + bindings.ToString(Formatting.None));
                return;
            }
            if(presentProduct.Length!=ProductAssemblies.Length) { Disable("product partially loaded: " + string.Join(", ",presentProduct) + " of " + string.Join(", ",ProductAssemblies)); return; }
            string harmonyName;
            try { harmonyName=ProbeHarmony.Describe(); } catch(Exception e) { Disable("0Harmony assembly unavailable (" + e.GetType().Name + ": " + e.Message + ")"); return; }
            resolvedTargets.Clear(); missingOptional.Clear(); var missing=new List<string>();
            foreach(var t in Targets) {
                try { resolvedTargets.Add(new[]{ResolveTarget(t[0],t[1],int.Parse(t[2]),t[3]=="iterator")}); }
                catch(Exception e) { resolvedTargets.Add(null); if(Optional(t)) missingOptional.Add(t[0]+"."+t[1]+"/"+t[2]); else missing.Add(t[0]+"."+t[1]+"/"+t[2]+" ("+e.Message+")"); }
            }
            if(missing.Count!=0) { Disable("Harmony target missing: " + string.Join("; ",missing)); return; }
            bindings=ObserveBindings();
            UnityEngine.Debug.Log(Tag + "ready; Harmony " + harmonyName + "; " + (Targets.Length-missingOptional.Count) + " of " + Targets.Length + " targets resolved" + (missingOptional.Count==0 ? "" : "; optional targets missing in this build: " + string.Join(", ",missingOptional)) + "; product " + bindings.ToString(Formatting.None));
        } catch(Exception e) { Disable("preflight failed: " + e.Message); }
    }
    static string Hash(string file) { using(var h=SHA256.Create()) using(var s=File.OpenRead(file)) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", ""); }
    static Assembly AssemblyNamed(string name) { var found=AppDomain.CurrentDomain.GetAssemblies().Where(a=>a.GetName().Name==name).ToArray(); if(found.Length!=1) throw new InvalidOperationException("assembly count " + name + ": " + found.Length); return found[0]; }
    // Runtime product identity: the loaded product assemblies, the game assembly and this probe, hashed from disk.
    static JArray ObserveBindings() {
        var result=new JArray();
        var names=new List<string>(IdentityAssemblies); names.Add(typeof(PerformanceObserver).Assembly.GetName().Name);
        foreach(var n in names) {
            if(ProductAssemblies.Contains(n) && !AppDomain.CurrentDomain.GetAssemblies().Any(x=>x.GetName().Name==n)) { result.Add(new JObject{["assembly"]=n,["absent"]=true}); continue; }
            var a=AssemblyNamed(n); if(string.IsNullOrEmpty(a.Location)) throw new InvalidDataException("assembly without location: " + n); result.Add(new JObject{["assembly"]=n,["path"]=a.Location,["sha256"]=Hash(a.Location)}); }
        return result;
    }
    void VerifyProduct() {
        if(bindings==null) throw new InvalidOperationException("product identity was not observed");
        var now=ObserveBindings(); if(!JToken.DeepEquals(now,bindings)) throw new InvalidDataException("product identity changed since load: " + now.ToString(Formatting.None));
    }
    JObject Identity() { return new JObject{["schemaVersion"]=1,["kind"]="probe-runtime-identity",["state"]="active",["processId"]=Process.GetCurrentProcess().Id,["loadId"]=epochId,["loadEpoch"]=epoch,["sourceCommit"]=commit,["product"]=productAbsent?"absent":"present",["missingOptionalTargets"]=new JArray(missingOptional),["runtimeBindings"]=bindings==null?null:bindings.DeepClone(),["frame"]=Time.frameCount,["utc"]=DateTime.UtcNow.ToString("o")}; }
    static JObject Read(string path) { return JObject.Parse(File.ReadAllText(path),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}); }
    static JObject ReadRequest(string path) { using(var sr=File.OpenText(path)) using(var reader=new JsonTextReader(sr) { DateParseHandling=DateParseHandling.None }) { var value=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}); while(reader.Read()) if(reader.TokenType!=JsonToken.Comment) throw new InvalidDataException("trailing request content"); return value; } }
    static void WriteNew(string path, JObject obj) { if(File.Exists(path)) throw new IOException("file already exists: " + path); var tmp=path+".tmp"; using(var f=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)) using(var w=new StreamWriter(f,new UTF8Encoding(false))) { w.Write(obj.ToString(Formatting.None)); } File.Move(tmp,path); }
    static bool Id(string s) { return Regex.IsMatch(s ?? "", "\\A[a-f0-9]{32}\\z"); }
    void Update() {
        try {
            if(watch!=null) SampleWatch("update");
            if(audio!=null) SampleAudio();
            long t=Stopwatch.GetTimestamp(); if(t>=nextWatchPoll) { nextWatchPoll=t+frequency/4; CheckWatchRequests(); CheckAudioRequests(); CheckGeometryRequests(); CheckUiStyleRequests(); CheckHandlersRequests(); CheckTrackMarkerRequests(); CheckMilePostRequests(); CheckPassengerStopsRequests(); }
        } catch(Exception e) { AbortWatch(e.ToString()); }
        try {
            long now=Stopwatch.GetTimestamp();
            if(state=="recording") {
                long product, ui; lock(Gate) { product=frameProduct; ui=frameUi; frameProduct=frameUi=0; }
                if(frames.Count<FrameLimit) { long gc=GC.CollectionCount(0); frames.Add(new[]{now,(long)Time.frameCount,previous==0?0:now-previous,previous==0?0:gc-previousGc,previous==0?0:product,previous==0?0:ui}); previousGc=gc; } else droppedFrames++;
                previous=now;
                if(now>=deadline) { StopPatches(); if(!loaded) throw new InvalidOperationException("world absent at window end"); VerifyProduct(); Finish("complete",Identity()); }
                return;
            }
            if(now<nextPoll) return; nextPoll=now+frequency/4;
            if(state=="idle" && loaded) CheckRequest();
            else if(state=="disabled") RejectPending();
        } catch(Exception e) { Abort(e.ToString()); }
    }
    void RejectPending() {
        if(dir==null) return;
        foreach(string f in Directory.GetFiles(dir,"Performance-*.request.json")) {
            string id=null; try { id=(string)ReadRequest(f)["id"]; } catch(Exception) { }
            try { File.Delete(f); } catch(Exception e) { UnityEngine.Debug.LogError(e); }
            if(Id(id) && !File.Exists(ResultPath(id))) { try { WriteNew(ResultPath(id),new JObject{["status"]="rejected",["error"]="probe disabled: " + disabledReason}); } catch(Exception e) { UnityEngine.Debug.LogError(e); } }
        }
    }
    void CheckRequest() {
        var files=Directory.GetFiles(dir,"Performance-*.request.json"); if(files.Length==0) return;
        foreach(string f in files) {
            JObject q=null; string id=null;
            try {
                var created=File.GetCreationTimeUtc(f); q=ReadRequest(f); id=(string)q["id"]; File.Delete(f);
                if(files.Length!=1) throw new InvalidDataException("overlapping requests");
                if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(new[]{"durationSeconds","id","issuedUtc","mode","phase","schemaVersion"})) throw new InvalidDataException("request fields");
                DateTimeOffset issued; int duration=(int)q["durationSeconds"]; string phase=(string)q["phase"],mode=(string)q["mode"];
                if((int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="Performance-"+id+".request.json" || !Regex.IsMatch(phase ?? "","\\A[a-z0-9][a-z0-9-]{0,79}\\z") || (mode!="frames" && mode!="timed") || duration<1 || duration>30 || (q["issuedUtc"]?.Type!=JTokenType.String || !Regex.IsMatch((string)q["issuedUtc"], @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z\z") || !DateTimeOffset.TryParseExact((string)q["issuedUtc"], "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out issued)) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5 || issued<loadedUtc || created<loadedUtc.UtcDateTime || issued<=lastEndUtc || File.Exists(ResultPath(id))) throw new InvalidDataException("invalid, stale, or replayed request");
                if(unpatchFailed) throw new InvalidOperationException("prior unpatch failure; restart required");
                if(mode=="timed" && productAbsent) throw new InvalidOperationException("product absent (baseline run): timed windows patch the product and are unavailable; use mode frames");
                VerifyProduct(); request=q; frames.Clear(); calls.Clear(); totals.Clear(); errors.Clear(); droppedFrames=droppedCalls=captureErrors=omittedCalls=0; initial=null; start=0; startUtc=null;
                BeginWindow(); return;
            } catch(Exception ex) { try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); } if(id!=null && Id(id)) { try { WriteNew(ResultPath(id),new JObject { ["status"]="rejected", ["error"]=ex.ToString() }); } catch(Exception report) { UnityEngine.Debug.LogError(report); } } else UnityEngine.Debug.LogError(ex); request=null; state=state=="disabled"?"disabled":"idle"; }
        }
    }
    string ResultPath(string id) { return Path.Combine(dir,"Performance-"+id+".result.json"); }
    void BeginWindow() {
        if(!loaded) throw new InvalidOperationException("world absent");
        initial=Identity();
        if((string)request["mode"]=="timed") InstallPatches();
        start=Stopwatch.GetTimestamp(); startUtc=DateTime.UtcNow.ToString("o"); previous=0; deadline=start+(long)(int)request["durationSeconds"]*frequency; state="recording";
    }
    static Type FindType(string n) { var found=AppDomain.CurrentDomain.GetAssemblies().Select(a=>{ try { return a.GetType(n,false); } catch(Exception) { return null; } }).Where(t=>t!=null).ToArray(); if(found.Length!=1) throw new InvalidOperationException("type count " + n + ": " + found.Length); return found[0]; }
    internal static MethodInfo ResolveTarget(string type,string name,int args,bool iterator) {
        var t=FindType(type); var methods=t.GetMethods(Flags).Where(m=>m.Name==name && m.GetParameters().Length==args).ToArray(); if(methods.Length!=1) throw new MissingMethodException(type,name);
        MethodInfo method=methods[0];
        if(iterator) { var attr=(System.Runtime.CompilerServices.IteratorStateMachineAttribute)Attribute.GetCustomAttribute(method,typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute)); if(attr==null) throw new InvalidOperationException("iterator attribute missing for " + method); method=attr.StateMachineType.GetMethod("MoveNext",Flags); if(method==null) throw new MissingMethodException("iterator MoveNext"); }
        return method;
    }
    void InstallPatches() {
        if(resolvedTargets.Count!=Targets.Length) throw new InvalidOperationException("patch targets were not resolved");
        harmony=ProbeHarmony.Create("crankyant.gametest.performance.probe"); uiMethods.Clear(); depth=0; lock(Gate) frameProduct=frameUi=0;
        try {
            for(int i=0;i<Targets.Length;i++) if(resolvedTargets[i]!=null) {
                try { ProbeHarmony.Patch(harmony,resolvedTargets[i][0],Targets[i][3]=="iterator"); if(UiBucket(Targets[i])) uiMethods.Add(resolvedTargets[i][0]); }
                catch(Exception e) when(UiBucket(Targets[i]) || (Targets[i].Length > 4 && Targets[i][4] == "optional")) { errors.Add("Patch skipped for " + Targets[i][0] + "." + Targets[i][1] + ": " + e.Message); }
                catch(Exception e) { throw new InvalidOperationException("Patch failed for " + Targets[i][0] + "." + Targets[i][1] + "/" + Targets[i][2] + ": " + e.Message, e); }
            }
            lock(Gate) active=this;
        } catch { StopPatches(); throw; }
    }
    void StopPatches() { lock(Gate) active=null; var current=harmony; harmony=null; if(current!=null) { try { ProbeHarmony.UnpatchAll(current); } catch(Exception e) { unpatchFailed=true; errors.Add("Unpatch failed: " + e); } } }
    public static void Prefix(out long __state) { depth++; __state=Stopwatch.GetTimestamp(); }
    public static Exception Finalizer(Exception __exception, MethodBase __originalMethod, long __state) { Record(__originalMethod,__state,null,__exception); return __exception; }
    public static Exception IteratorFinalizer(Exception __exception, MethodBase __originalMethod, long __state, bool __result) { Record(__originalMethod,__state,__result,__exception); return __exception; }
    static void Record(MethodBase m,long started,bool? result,Exception error) { PerformanceObserver p=null; try { long end=Stopwatch.GetTimestamp(); bool outer=--depth<=0; if(depth<0) depth=0; lock(Gate) { p=active; if(p==null) return; long duration=end-started; if(outer) { if(p.uiMethods.Contains(m)) p.frameUi+=duration; else p.frameProduct+=duration; } if(!p.totals.TryGetValue(m,out var t)) p.totals[m]=t=new Totals(); t.count++; t.total+=duration; if(duration>t.max) { t.max=duration; t.maxFrame=Time.frameCount; } if(error!=null) t.threw++; if(p.calls.Count>=CallLimit) { p.omittedCalls++; return; } p.calls.Add(new Call{method=m.DeclaringType.FullName+"."+m.Name,start=started,duration=end-started,frame=Time.frameCount,thread=System.Threading.Thread.CurrentThread.ManagedThreadId,result=result,error=error==null?null:error.ToString()}); } } catch(Exception) { if(p!=null) System.Threading.Interlocked.Increment(ref p.captureErrors); } }
    void Abort(string error) { StopPatches(); if(request!=null) { errors.Add(error); try { Finish("incomplete",null); } catch(Exception e) { UnityEngine.Debug.LogError(e); request=null; state="idle"; } } else { UnityEngine.Debug.LogError(Tag + error); if(state!="disabled") state="idle"; } }
    void Finish(string status,JObject final) {
        lastEndUtc=DateTimeOffset.UtcNow;
        StopPatches(); if(droppedFrames!=0 || droppedCalls!=0 || captureErrors!=0 || unpatchFailed) status="incomplete"; var fs=new JArray(); foreach(var f in frames) fs.Add(new JArray(f)); var ms=new JArray(); foreach(var t in totals.OrderByDescending(x=>x.Value.count)) ms.Add(new JObject{["method"]=t.Key.DeclaringType.FullName+"."+t.Key.Name,["calls"]=t.Value.count,["totalTicks"]=t.Value.total,["maxTicks"]=t.Value.max,["maxFrame"]=t.Value.maxFrame,["threw"]=t.Value.threw}); var cs=new JArray(); foreach(var c in calls) cs.Add(new JObject{["method"]=c.method,["startTicks"]=c.start,["durationTicks"]=c.duration,["frame"]=c.frame,["thread"]=c.thread,["moveNextResult"]=c.result,["error"]=c.error});
        var result=new JObject{["schemaVersion"]=1,["status"]=status,["request"]=request.DeepClone(),["utc"]=DateTime.UtcNow.ToString("o"),["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["frequency"]=frequency,["startTicks"]=start,["startUtc"]=startUtc,["frames"]=fs,["calls"]=cs,["methods"]=ms,["omittedCallRecords"]=omittedCalls,["droppedFrames"]=droppedFrames,["droppedCalls"]=droppedCalls,["captureErrors"]=captureErrors,["initialChallenge"]=initial,["finalChallenge"]=final,["errors"]=new JArray(errors)};
        WriteNew(ResultPath((string)request["id"]),result); request=null; state="idle";
    }

    // ---- Activity watch ----
    // Watch-<id>.request.json {schemaVersion,id,issuedUtc,action:"start",scene,path} starts watching one scene object;
    // the probe answers Watch-<id>.started.json, or Watch-<id>.result.json with status rejected.
    // Watch-<id>.stop.json {schemaVersion,id,issuedUtc,action:"stop"} ends it; the probe writes Watch-<id>.result.json,
    // or Watch-<id>.stop-rejected.json when the stop itself is invalid. The object is sampled in Update and in LateUpdate
    // of every frame; a change of activeSelf or activeInHierarchy between two samples is one transition. A change that is
    // made and undone between two consecutive samples (for example after this LateUpdate and before the next Update) is
    // not observable by sampling. The watched object is never modified.
    const int TransitionLimit=100000;
    sealed class Watch { public string id, scene, path, startUtc; public GameObject target; public bool self, hierarchy; public long frames; public int lastFrame=-1, startFrame, dropped; public JObject request, initialState, initialIdentity; public readonly JArray transitions=new JArray(); public readonly List<string> errors=new List<string>(); }
    Watch watch; DateTimeOffset lastWatchUtc=DateTimeOffset.MinValue; long nextWatchPoll;
    public bool Watching { get { return watch!=null; } }
    public bool Capturing { get { return audio!=null; } }
    void LateUpdate() { try { if(watch!=null) SampleWatch("late"); } catch(Exception e) { AbortWatch(e.ToString()); } }
    string WatchPath(string id,string suffix) { return Path.Combine(dir,"Watch-"+id+suffix); }
    static bool Issued(JObject q,out DateTimeOffset issued) {
        issued=default(DateTimeOffset);
        return q["issuedUtc"]?.Type==JTokenType.String && Regex.IsMatch((string)q["issuedUtc"], @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z\z") && DateTimeOffset.TryParseExact((string)q["issuedUtc"], "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out issued);
    }
    void CheckWatchRequests() {
        if(dir==null) return;
        var files=Directory.GetFiles(dir,"Watch-*.request.json").Concat(Directory.GetFiles(dir,"Watch-*.stop.json")).OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray();
        foreach(var f in files) HandleWatchFile(f);
    }
    void HandleWatchFile(string f) {
        bool stop=f.EndsWith(".stop.json",StringComparison.Ordinal); string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=stop?new[]{"action","id","issuedUtc","schemaVersion"}:new[]{"action","id","issuedUtc","path","scene","schemaVersion"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("watch request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="Watch-"+id+(stop?".stop.json":".request.json") || (string)q["action"]!=(stop?"stop":"start") || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale watch request");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(stop) {
                if(watch==null || watch.id!=id) throw new InvalidOperationException("no active watch " + id + (watch==null?"":" (active: " + watch.id + ")"));
                FinishWatch(watch.errors.Count==0?"complete":"incomplete"); return;
            }
            if(issued<=lastWatchUtc || File.Exists(WatchPath(id,".started.json")) || File.Exists(WatchPath(id,".result.json"))) throw new InvalidDataException("replayed watch request");
            if(watch!=null) throw new InvalidOperationException("watch " + watch.id + " is already active; stop it first");
            VerifyProduct();
            string scene=(string)q["scene"], path=(string)q["path"];
            var target=ResolveScenePath(scene,path);
            var w=new Watch{id=id,scene=scene,path=path,target=target,self=target.activeSelf,hierarchy=target.activeInHierarchy,request=(JObject)q.DeepClone(),startFrame=Time.frameCount,startUtc=DateTime.UtcNow.ToString("o"),initialIdentity=Identity()};
            w.initialState=ActiveState(target);
            WriteNew(WatchPath(id,".started.json"),new JObject{["schemaVersion"]=1,["status"]="watching",["request"]=w.request.DeepClone(),["scene"]=scene,["path"]=path,["instanceId"]=target.GetInstanceID(),["startFrame"]=w.startFrame,["startUtc"]=w.startUtc,["initialState"]=w.initialState.DeepClone(),["initialIdentity"]=w.initialIdentity.DeepClone()});
            watch=w;
            UnityEngine.Debug.Log(Tag + "watch " + id + " started on " + scene + ":" + path + " " + w.initialState.ToString(Formatting.None));
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "watch request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id)) {
                var target=stop?WatchPath(id,".stop-rejected.json"):WatchPath(id,".result.json");
                if(!File.Exists(target)) { try { WriteNew(target,new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
            }
        }
    }
    static JObject ActiveState(GameObject g) { return new JObject{["activeSelf"]=g.activeSelf,["activeInHierarchy"]=g.activeInHierarchy}; }
    // Resolves "A/B/C" from the roots of exactly one loaded scene, inactive objects included; anything but one match throws.
    internal static GameObject ResolveScenePath(string sceneName,string path) {
        if(string.IsNullOrEmpty(sceneName)) throw new InvalidDataException("scene name required");
        var parts=(path ?? "").Split('/');
        if(parts.Any(string.IsNullOrEmpty)) throw new InvalidDataException("hierarchy path must be non-empty names separated by '/': '" + path + "'");
        var scenes=new List<Scene>();
        for(int i=0;i<SceneManager.sceneCount;i++) { var s=SceneManager.GetSceneAt(i); if(s.isLoaded && s.name==sceneName) scenes.Add(s); }
        if(scenes.Count!=1) throw new InvalidOperationException("loaded scenes named '" + sceneName + "': " + scenes.Count + " (exactly one required)");
        var level=scenes[0].GetRootGameObjects().Where(g=>g.name==parts[0]).Select(g=>g.transform).ToList();
        for(int i=1;i<parts.Length;i++) {
            var next=new List<Transform>();
            foreach(var t in level) for(int c=0;c<t.childCount;c++) { var child=t.GetChild(c); if(child.name==parts[i]) next.Add(child); }
            level=next;
        }
        if(level.Count!=1) throw new InvalidOperationException("path '" + path + "' in scene '" + sceneName + "' resolves to " + level.Count + " objects (exactly one required)");
        return level[0].gameObject;
    }
    void SampleWatch(string phase) {
        var w=watch; int frame=Time.frameCount;
        if(frame!=w.lastFrame) { w.frames++; w.lastFrame=frame; }
        if(w.target==null) { AddTransition(w,phase,frame,null,null); w.errors.Add("watched object destroyed at frame " + frame); FinishWatch("incomplete"); return; }
        bool self=w.target.activeSelf, hierarchy=w.target.activeInHierarchy;
        if(self!=w.self || hierarchy!=w.hierarchy) { AddTransition(w,phase,frame,self,hierarchy); w.self=self; w.hierarchy=hierarchy; }
    }
    static void AddTransition(Watch w,string phase,int frame,bool? self,bool? hierarchy) {
        if(w.transitions.Count>=TransitionLimit) { w.dropped++; return; }
        w.transitions.Add(new JObject{["frame"]=frame,["utc"]=DateTime.UtcNow.ToString("o"),["phase"]=phase,["activeSelf"]=self,["activeInHierarchy"]=hierarchy,["previousActiveSelf"]=w.self,["previousActiveInHierarchy"]=w.hierarchy,["destroyed"]=self==null});
    }
    void AbortWatch(string error) {
        if(watch==null) { UnityEngine.Debug.LogError(Tag + error); return; }
        watch.errors.Add(error);
        try { FinishWatch("incomplete"); } catch(Exception e) { UnityEngine.Debug.LogError(e); watch=null; }
    }
    void FinishWatch(string status) {
        var w=watch; watch=null; lastWatchUtc=DateTimeOffset.UtcNow;
        JObject final=null;
        if(status=="complete") { try { if(!loaded) throw new InvalidOperationException("world absent at watch end"); VerifyProduct(); final=Identity(); } catch(Exception e) { w.errors.Add(e.Message); status="incomplete"; } }
        if(w.dropped!=0) status="incomplete";
        bool alive=w.target!=null;
        var result=new JObject{["schemaVersion"]=1,["status"]=status,["request"]=w.request,["scene"]=w.scene,["path"]=w.path,["utc"]=DateTime.UtcNow.ToString("o"),["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["startFrame"]=w.startFrame,["startUtc"]=w.startUtc,["endFrame"]=Time.frameCount,["framesWatched"]=w.frames,["samplePoints"]=new JArray("update","late"),["initialState"]=w.initialState,["finalState"]=alive?ActiveState(w.target):null,["transitions"]=w.transitions,["droppedTransitions"]=w.dropped,["initialIdentity"]=w.initialIdentity,["finalIdentity"]=final,["errors"]=new JArray(w.errors)};
        WriteNew(WatchPath(w.id,".result.json"),result);
        UnityEngine.Debug.Log(Tag + "watch " + w.id + " " + status + "; " + w.frames + " frames, " + w.transitions.Count + " transitions");
    }

    // ---- Crossing bell audio ----
    // Audio-<id>.request.json {schemaVersion,id,issuedUtc,action:"start",intervalSeconds,maxSeconds,path,scene} captures one
    // grade-crossing controller (Track.Crossings.GradeCrossingController on the object at scene:path). The probe answers
    // Audio-<id>.started.json, or Audio-<id>.result.json with status rejected. Audio-<id>.stop.json {schemaVersion,id,issuedUtc,
    // action:"stop"} ends the capture with Audio-<id>.result.json, or Audio-<id>.stop-rejected.json when none is active.
    // Every intervalSeconds, taken in Update, one line is appended to Audio-<id>.samples.jsonl and flushed:
    //   {"t","utc","frame","signalBell","keyBell","sources":[{"id","path","isPlaying","time","volume","clip","pos"}]}
    // "sources" are the AudioSources at or below the controller object, inactive ones included. "id" is the AudioSource's
    // instance id. signalBell and keyBell are the controller's SignalBell property and KeyBell field, null when unreadable.
    // The capture ends complete on a stop request ("stop request") or at maxSeconds ("max duration"); it ends incomplete
    // on a world unload, a destroyed controller, a failed sample or the sample limit. Read-only: getters, GetComponents
    // and GetComponentsInChildren; no game method is called.
    const int AudioSampleLimit=20000;
    sealed class AudioCapture { public string id, scene, path, controllerPath, samplesFile, startUtc; public GameObject target; public Component controller; public double interval, maxSeconds; public int samples, startFrame; public long startTicks; public JObject request, initialIdentity; public StreamWriter writer; public readonly List<string> errors=new List<string>(); }
    AudioCapture audio; DateTimeOffset lastAudioUtc=DateTimeOffset.MinValue; long nextAudioTicks, audioEndTicks;
    string AudioPath(string id,string suffix) { return Path.Combine(dir,"Audio-"+id+suffix); }
    void CheckAudioRequests() {
        if(dir==null) return;
        var files=Directory.GetFiles(dir,"Audio-*.request.json").Concat(Directory.GetFiles(dir,"Audio-*.stop.json")).OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray();
        foreach(var f in files) HandleAudioFile(f);
    }
    void HandleAudioFile(string f) {
        bool stop=f.EndsWith(".stop.json",StringComparison.Ordinal); string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=(stop?new[]{"action","id","issuedUtc","schemaVersion"}:new[]{"action","id","intervalSeconds","issuedUtc","maxSeconds","path","scene","schemaVersion"}).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("audio request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="Audio-"+id+(stop?".stop.json":".request.json") || (string)q["action"]!=(stop?"stop":"start") || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale audio request");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(stop) {
                if(audio==null || audio.id!=id) throw new InvalidOperationException("no active audio capture " + id + (audio==null?"":" (active: " + audio.id + ")"));
                FinishAudio("complete","stop request"); return;
            }
            if(issued<=lastAudioUtc || File.Exists(AudioPath(id,".started.json")) || File.Exists(AudioPath(id,".result.json"))) throw new InvalidDataException("replayed audio request");
            if(audio!=null) throw new InvalidOperationException("audio capture " + audio.id + " is already active; stop it first");
            VerifyProduct();
            double interval=(double)q["intervalSeconds"], maxSeconds=(double)q["maxSeconds"];
            if(!(interval>=0.05 && interval<=1.0)) throw new InvalidDataException("intervalSeconds must be between 0.05 and 1");
            if(!(maxSeconds>=5 && maxSeconds<=600)) throw new InvalidDataException("maxSeconds must be between 5 and 600");
            string scene=(string)q["scene"], path=(string)q["path"];
            var target=ResolveScenePath(scene,path);
            var controller=target.GetComponents<Component>().FirstOrDefault(c=>c!=null && c.GetType().FullName=="Track.Crossings.GradeCrossingController");
            if(controller==null) throw new InvalidOperationException("'" + path + "' has no Track.Crossings.GradeCrossingController");
            var capture=new AudioCapture{id=id,scene=scene,path=path,target=target,controller=controller,controllerPath=FullPath(target.transform),interval=interval,maxSeconds=maxSeconds,samplesFile="Audio-"+id+".samples.jsonl",startTicks=Stopwatch.GetTimestamp(),startFrame=Time.frameCount,startUtc=DateTime.UtcNow.ToString("o"),request=(JObject)q.DeepClone(),initialIdentity=Identity()};
            capture.writer=new StreamWriter(new FileStream(AudioPath(id,".samples.jsonl"),FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false));
            try {
                WriteNew(AudioPath(id,".started.json"),new JObject{["schemaVersion"]=1,["status"]="capturing",["request"]=capture.request.DeepClone(),["scene"]=scene,["path"]=path,["controllerPath"]=capture.controllerPath,["instanceId"]=target.GetInstanceID(),["startFrame"]=capture.startFrame,["startUtc"]=capture.startUtc,["samplesFile"]=capture.samplesFile,["initialIdentity"]=capture.initialIdentity.DeepClone()});
            } catch(Exception) { capture.writer.Dispose(); try { File.Delete(AudioPath(id,".samples.jsonl")); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); } throw; }
            audio=capture; nextAudioTicks=0; audioEndTicks=capture.startTicks+(long)(maxSeconds*frequency);
            UnityEngine.Debug.Log(Tag + "audio " + id + " capturing " + scene + ":" + path + " every " + interval + " s, max " + maxSeconds + " s");
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "audio request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id)) {
                var target=stop?AudioPath(id,".stop-rejected.json"):AudioPath(id,".result.json");
                if(!File.Exists(target)) { try { WriteNew(target,new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
            }
        }
    }
    void SampleAudio() {
        try {
            var a=audio; long now=Stopwatch.GetTimestamp();
            if(now>=audioEndTicks) { FinishAudio("complete","max duration"); return; }
            if(now<nextAudioTicks) return;
            nextAudioTicks=now+(long)(a.interval*frequency);
            if(a.target==null) { a.errors.Add("controller destroyed at frame " + Time.frameCount); FinishAudio("incomplete","controller destroyed"); return; }
            if(a.samples>=AudioSampleLimit) { a.errors.Add("sample limit " + AudioSampleLimit + " reached"); FinishAudio("incomplete","sample limit"); return; }
            var sources=new JArray();
            foreach(var s in a.target.GetComponentsInChildren<AudioSource>(true)) {
                if(s==null) continue;
                var clip=s.clip;
                sources.Add(new JObject{["id"]=s.GetInstanceID(),["path"]=FullPath(s.transform),["isPlaying"]=s.isPlaying,["time"]=s.time,["volume"]=s.volume,["clip"]=clip==null?null:clip.name,["pos"]=V(s.transform.position)});
            }
            var row=new JObject{["t"]=Math.Round((now-a.startTicks)/(double)frequency,3),["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["signalBell"]=ControllerBool(a.controller),["keyBell"]=ControllerKey(a.controller),["sources"]=sources};
            a.writer.WriteLine(row.ToString(Formatting.None)); a.writer.Flush(); a.samples++;
        } catch(Exception e) { AbortAudio(e.ToString(),"error"); }
    }
    static object ReadMember(Component c,string name) {
        if(c==null) return null;
        var t=c.GetType(); var p=t.GetProperty(name,Flags);
        if(p!=null && p.CanRead && p.GetIndexParameters().Length==0) return p.GetValue(c,null);
        var f=t.GetField(name,Flags);
        return f==null?null:f.GetValue(c);
    }
    static bool? ControllerBool(Component c) { return ReadMember(c,"SignalBell") as bool?; }
    static string ControllerKey(Component c) { return ReadMember(c,"KeyBell") as string; }
    void AbortAudio(string error,string reason) {
        if(audio==null) { UnityEngine.Debug.LogError(Tag + error); return; }
        audio.errors.Add(error);
        try { FinishAudio("incomplete",reason); } catch(Exception e) { UnityEngine.Debug.LogError(e); audio=null; }
    }
    void FinishAudio(string status,string reason) {
        var a=audio; audio=null; lastAudioUtc=DateTimeOffset.UtcNow;
        try { a.writer.Dispose(); } catch(Exception e) { a.errors.Add("samples file: " + e.Message); status="incomplete"; }
        JObject final=null;
        if(status=="complete") { try { if(!loaded) throw new InvalidOperationException("world absent at capture end"); VerifyProduct(); final=Identity(); } catch(Exception e) { a.errors.Add(e.Message); status="incomplete"; } }
        var result=new JObject{["schemaVersion"]=1,["status"]=status,["endReason"]=reason,["request"]=a.request,["scene"]=a.scene,["path"]=a.path,["controllerPath"]=a.controllerPath,["utc"]=DateTime.UtcNow.ToString("o"),["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["startFrame"]=a.startFrame,["startUtc"]=a.startUtc,["endFrame"]=Time.frameCount,["intervalSeconds"]=a.interval,["maxSeconds"]=a.maxSeconds,["samples"]=a.samples,["samplesFile"]=a.samplesFile,["initialIdentity"]=a.initialIdentity,["finalIdentity"]=final,["errors"]=new JArray(a.errors)};
        WriteNew(AudioPath(a.id,".result.json"),result);
        UnityEngine.Debug.Log(Tag + "audio " + a.id + " " + status + " (" + reason + "); " + a.samples + " samples");
    }

    // ---- Geometry snapshot ----
    // Geometry-<id>.request.json {schemaVersion,id,issuedUtc,phase,scene,path} -> Geometry-<id>.result.json, written in the
    // same Update that reads the scene. It reports the object and every descendant (and a builder's mesh container when it
    // lies outside that subtree): child count, active flags, world position, per MeshFilter the shared mesh's vertex count
    // and SHA-256 of its local vertex positions (IEEE-754 single, little-endian, x,y,z per vertex), and per Renderer its
    // world bounds. For each BezierCurveMesh.CurveMeshBuilderBase on the object it reports the builder's
    // _boundsCenterLocal/_boundsRadius and the sphere the native CullingManager holds at _spheres[_cullingToken.Index].
    // Read-only: sharedMesh only (never MeshFilter.mesh, which would instantiate a copy), no setters, no method calls on
    // game types except property getters and HashSet.Contains.
    const int GeometryNodeLimit=5000;
    const string CurveBuilderType="BezierCurveMesh.CurveMeshBuilderBase";
    DateTimeOffset lastGeometryUtc=DateTimeOffset.MinValue;
    void CheckGeometryRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"Geometry-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandleGeometryFile(f);
    }
    void HandleGeometryFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"id","issuedUtc","path","phase","scene","schemaVersion"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("geometry request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="Geometry-"+id+".request.json" || !Regex.IsMatch((string)q["phase"] ?? "","\\A[a-z0-9][a-z0-9-]{0,79}\\z") || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale geometry request");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastGeometryUtc || File.Exists(GeometryPath(id))) throw new InvalidDataException("replayed geometry request");
            lastGeometryUtc=issued;
            VerifyProduct();
            string scene=(string)q["scene"], path=(string)q["path"];
            var target=ResolveScenePath(scene,path);
            var errors=new List<string>();
            var nodes=new JArray(); bool truncated=false;
            var roots=new List<Transform>{target.transform};
            var culling=new JArray();
            foreach(var c in target.GetComponents<Component>()) {
                if(c==null) continue;
                var b=BaseNamed(c.GetType(),CurveBuilderType); if(b==null) continue;
                var info=CullingOf(c,b,errors); culling.Add(info);
                var container=GetField(b,"meshContainer").GetValue(c) as Transform;
                if(container!=null && !IsUnder(container,target.transform) && !roots.Contains(container)) roots.Add(container);
            }
            foreach(var root in roots) Collect(root,nodes,ref truncated);
            if(truncated) errors.Add("node limit " + GeometryNodeLimit + " reached; snapshot truncated");
            var result=new JObject{["schemaVersion"]=1,["status"]=errors.Count==0?"complete":"incomplete",["request"]=q.DeepClone(),["scene"]=scene,["path"]=path,["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["object"]=FullPath(target.transform),["childCount"]=target.transform.childCount,["nodeCount"]=nodes.Count,["truncated"]=truncated,["nodes"]=nodes,["culling"]=culling,["identity"]=Identity(),["errors"]=new JArray(errors)};
            WriteNew(GeometryPath(id),result);
            UnityEngine.Debug.Log(Tag + "geometry " + id + " (" + (string)q["phase"] + ") " + scene + ":" + path + "; " + nodes.Count + " nodes, " + culling.Count + " curve-mesh builders");
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "geometry request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(GeometryPath(id))) { try { WriteNew(GeometryPath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    string GeometryPath(string id) { return Path.Combine(dir,"Geometry-"+id+".result.json"); }
    static Type BaseNamed(Type t,string name) { while(t!=null && t.FullName!=name) t=t.BaseType; return t; }
    static FieldInfo GetField(Type t,string name) {
        for(var x=t;x!=null;x=x.BaseType) { var f=x.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly); if(f!=null) return f; }
        throw new MissingFieldException(t.FullName,name);
    }
    static bool IsUnder(Transform t,Transform root) { for(var x=t;x!=null;x=x.parent) if(x==root) return true; return false; }
    internal static string FullPath(Transform t) { var parts=new List<string>(); for(var x=t;x!=null;x=x.parent) parts.Add(x.name); parts.Reverse(); return string.Join("/",parts); }
    static JArray V(Vector3 v) { return new JArray(v.x,v.y,v.z); }
    void Collect(Transform root,JArray nodes,ref bool truncated) {
        var stack=new Stack<Transform>(); stack.Push(root);
        while(stack.Count>0) {
            var t=stack.Pop();
            if(nodes.Count>=GeometryNodeLimit) { truncated=true; return; }
            var g=t.gameObject;
            var meshes=new JArray(); foreach(var mf in g.GetComponents<MeshFilter>()) if(mf!=null) meshes.Add(MeshInfo(mf));
            var renderers=new JArray(); foreach(var r in g.GetComponents<Renderer>()) if(r!=null) { var b=r.bounds; renderers.Add(new JObject{["component"]=r.GetType().FullName,["enabled"]=r.enabled,["worldBoundsCenter"]=V(b.center),["worldBoundsExtents"]=V(b.extents)}); }
            nodes.Add(new JObject{["path"]=FullPath(t),["instanceId"]=g.GetInstanceID(),["activeSelf"]=g.activeSelf,["activeInHierarchy"]=g.activeInHierarchy,["childCount"]=t.childCount,["worldPosition"]=V(t.position),["meshFilters"]=meshes,["renderers"]=renderers});
            for(int i=t.childCount-1;i>=0;i--) stack.Push(t.GetChild(i));
        }
    }
    internal static JObject MeshInfo(MeshFilter filter) {
        var m=filter.sharedMesh;
        if(m==null) return new JObject{["mesh"]=null};
        var o=new JObject{["mesh"]=m.name,["meshInstanceId"]=m.GetInstanceID(),["vertexCount"]=m.vertexCount,["isReadable"]=m.isReadable,["localBoundsCenter"]=V(m.bounds.center),["localBoundsExtents"]=V(m.bounds.extents)};
        if(!m.isReadable) { o["vertexSha256"]=null; return o; }
        var vs=m.vertices; var bytes=new byte[vs.Length*12];
        for(int i=0;i<vs.Length;i++) { Put(bytes,i*12,vs[i].x); Put(bytes,i*12+4,vs[i].y); Put(bytes,i*12+8,vs[i].z); }
        using(var h=SHA256.Create()) o["vertexSha256"]=BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");
        return o;
    }
    static void Put(byte[] buffer,int offset,float value) { var b=BitConverter.GetBytes(value); if(!BitConverter.IsLittleEndian) Array.Reverse(b); Buffer.BlockCopy(b,0,buffer,offset,4); }
    // The culling sphere as the builder computes it (transform.position + _boundsCenterLocal, _boundsRadius) and as the
    // native CullingManager holds it for the builder's token.
    static JObject CullingOf(Component builder,Type b,List<string> errors) {
        var o=new JObject{["component"]=builder.GetType().FullName,["object"]=FullPath(builder.transform)};
        try {
            var center=(Vector3)GetField(b,"_boundsCenterLocal").GetValue(builder); var radius=(float)GetField(b,"_boundsRadius").GetValue(builder);
            var generated=GetField(b,"_renderers").GetValue(builder) as Renderer[];
            var container=GetField(b,"meshContainer").GetValue(builder) as Transform;
            var expected=builder.transform.position+center;
            o["meshContainer"]=container==null?null:FullPath(container);
            o["generatedRenderers"]=generated==null?null:new JArray(generated.Select(r=>r==null?(JToken)null:FullPath(r.transform)));
            o["boundsCenterLocal"]=V(center); o["boundsRadius"]=radius; o["expectedSphereCenter"]=V(expected);
            var token=GetField(b,"_cullingToken").GetValue(builder);
            if(token==null) { o["token"]=null; return o; }
            var tt=token.GetType();
            var t=new JObject{["isRemoved"]=(bool)tt.GetProperty("IsRemoved").GetValue(token,null),["index"]=(int)tt.GetProperty("Index").GetValue(token,null)};
            o["token"]=t;
            var manager=tt.GetField("Manager").GetValue(token);
            if(manager==null) { t["sphereError"]="token has no manager"; return o; }
            var mt=manager.GetType(); int index=(int)t["index"];
            try { t["manager"]=(string)GetField(mt,"_managerName").GetValue(manager); } catch(MissingFieldException) { t["manager"]=null; }
            var spheres=GetField(mt,"_spheres").GetValue(manager) as BoundingSphere[];
            if(spheres==null || index<0 || index>=spheres.Length) t["sphereError"]="index " + index + " outside _spheres (" + (spheres==null?"null":spheres.Length.ToString()) + ")";
            else {
                var s=spheres[index]; float centerDelta=(s.position-expected).magnitude, radiusDelta=Math.Abs(s.radius-radius);
                t["sphereCenter"]=V(s.position); t["sphereRadius"]=s.radius; t["centerDelta"]=centerDelta; t["radiusDelta"]=radiusDelta; t["aligned"]=centerDelta<=0.01f && radiusDelta<=0.01f;
            }
            var pending=GetField(mt,"_needsUpdate").GetValue(manager);
            if(pending!=null) t["pendingUpdate"]=(bool)pending.GetType().GetMethod("Contains").Invoke(pending,new[]{token});
        } catch(Exception e) { var message=e.GetType().Name + ": " + e.Message; o["error"]=message; errors.Add("culling read failed for " + o["object"] + ": " + message); }
        return o;
    }

    // ---- UI style capture ----
    // UiStyle-<id>.request.json {schemaVersion,id,issuedUtc,phase,root} -> UiStyle-<id>.result.json, written in the same
    // Update that reads the UI. root is a hierarchy path prefix: "A/B" matches A/B and everything below it, not A/BC. It is
    // compared with the full transform path from the scene root, under every active and enabled root Canvas. All such root
    // canvases are listed with their first-level children, so a prefix that matches nothing still shows the paths on offer.
    // Only active-in-hierarchy RectTransforms are captured; an inactive object at or below the prefix is counted in
    // inactiveSkipped and its subtree is not walked.
    // Per node: screenRect in pixels with a bottom-left origin (xMin, yMin, xMax, yMax from GetWorldCorners and
    // RectTransformUtility.WorldToScreenPoint; null on a world-space canvas without a camera), rect size in canvas units,
    // the nearest Canvas; per Graphic its type, RGBA color (an Image's tint), CanvasRenderer inherited alpha and raycast
    // flag; for TMP_Text and Text the text (first 80 characters, rich-text tags included), font asset, size, style and
    // alignment; for Image the sprite and image type; per LayoutGroup padding, child alignment and spacing; per
    // LayoutElement its sizes; per Selectable interactable, IsInteractable(), transition, ColorTint colors, target graphic,
    // the protected Selectable.currentSelectionState (read through reflection) and Toggle.isOn.
    // Read-only: property getters, GetWorldCorners, GetComponents, IsInteractable and CanvasRenderer.GetInheritedAlpha.
    // Graphic.canvasRenderer is not used because its getter adds a CanvasRenderer when none exists.
    const int UiNodeLimit=5000, UiTextLimit=80, UiChildListLimit=200;
    DateTimeOffset lastUiStyleUtc=DateTimeOffset.MinValue;
    static readonly PropertyInfo SelectionStateProperty=typeof(Selectable).GetProperty("currentSelectionState",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
    void CheckUiStyleRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"UiStyle-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandleUiStyleFile(f);
    }
    string UiStylePath(string id) { return Path.Combine(dir,"UiStyle-"+id+".result.json"); }
    void HandleUiStyleFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"id","issuedUtc","phase","root","schemaVersion"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("ui style request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="UiStyle-"+id+".request.json" || q["phase"]?.Type!=JTokenType.String || !Regex.IsMatch((string)q["phase"],"\\A[a-z0-9][a-z0-9-]{0,79}\\z") || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale ui style request");
            string root=q["root"]?.Type==JTokenType.String?(string)q["root"]:null;
            if(string.IsNullOrEmpty(root) || root.Split('/').Any(string.IsNullOrEmpty)) throw new InvalidDataException("root must be non-empty names separated by '/': '" + root + "'");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastUiStyleUtc || File.Exists(UiStylePath(id))) throw new InvalidDataException("replayed ui style request");
            lastUiStyleUtc=issued;
            VerifyProduct();
            var errors=new List<string>();
            var capture=CaptureUi(root,errors);
            var result=new JObject{["schemaVersion"]=1,["status"]=errors.Count==0?"complete":"incomplete",["request"]=q.DeepClone(),["root"]=root,["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId};
            foreach(var p in capture.Properties()) result[p.Name]=p.Value;
            result["identity"]=Identity(); result["errors"]=new JArray(errors);
            WriteNew(UiStylePath(id),result);
            UnityEngine.Debug.Log(Tag + "ui style " + id + " (" + (string)q["phase"] + ") " + root + "; " + (int)capture["nodeCount"] + " nodes");
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "ui style request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(UiStylePath(id))) { try { WriteNew(UiStylePath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    // Returns screen, rootCanvases, nodeCount, inactiveSkipped, truncated and nodes; problems go to errors.
    internal static JObject CaptureUi(string root,List<string> errors) {
        var canvases=UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c=>c!=null && c.isRootCanvas && c.isActiveAndEnabled).Select(c=>new { canvas=c, path=FullPath(c.transform) }).OrderBy(c=>c.path,StringComparer.Ordinal).ThenBy(c=>c.canvas.GetInstanceID()).ToArray();
        var listed=new JArray(); var nodes=new JArray(); int skipped=0; bool truncated=false;
        foreach(var c in canvases) {
            var t=c.canvas.transform; var children=new JArray();
            for(int i=0;i<t.childCount && i<UiChildListLimit;i++) { var child=t.GetChild(i); children.Add(new JObject{["name"]=child.name,["activeInHierarchy"]=child.gameObject.activeInHierarchy}); }
            listed.Add(new JObject{["path"]=c.path,["instanceId"]=c.canvas.GetInstanceID(),["renderMode"]=c.canvas.renderMode.ToString(),["scaleFactor"]=c.canvas.scaleFactor,["referencePixelsPerUnit"]=c.canvas.referencePixelsPerUnit,["sortingOrder"]=c.canvas.sortingOrder,["worldCamera"]=c.canvas.worldCamera==null?null:c.canvas.worldCamera.gameObject.name,["childCount"]=t.childCount,["children"]=children});
            var camera=c.canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:c.canvas.worldCamera;
            bool screenSpace=c.canvas.renderMode==RenderMode.ScreenSpaceOverlay || camera!=null;
            var stack=new Stack<Transform>(); stack.Push(t);
            while(stack.Count>0) {
                var x=stack.Pop(); string path=FullPath(x);
                bool match=path==root || path.StartsWith(root+"/",StringComparison.Ordinal);
                if(!match && !root.StartsWith(path+"/",StringComparison.Ordinal)) continue;
                if(!x.gameObject.activeInHierarchy) { if(match) skipped++; continue; }
                if(match && x is RectTransform rt) {
                    if(nodes.Count>=UiNodeLimit) { truncated=true; break; }
                    nodes.Add(UiNode(rt,path,camera,screenSpace,errors));
                }
                for(int i=x.childCount-1;i>=0;i--) stack.Push(x.GetChild(i));
            }
            if(truncated) break;
        }
        if(truncated) errors.Add("node limit " + UiNodeLimit + " reached; capture truncated");
        if(nodes.Count==0) errors.Add("root '" + root + "' matches no active RectTransform under an active root canvas; see rootCanvases for the paths on offer");
        return new JObject{["screen"]=new JObject{["width"]=Screen.width,["height"]=Screen.height,["dpi"]=Screen.dpi},["rootCanvases"]=listed,["nodeCount"]=nodes.Count,["inactiveSkipped"]=skipped,["truncated"]=truncated,["nodes"]=nodes};
    }
    static JArray Rgba(Color c) { return new JArray(c.r,c.g,c.b,c.a); }
    static JArray V2(Vector2 v) { return new JArray(v.x,v.y); }
    static string NameOf(UnityEngine.Object o) { return o==null?null:o.name; }
    static Canvas NearestCanvas(Transform t) { for(var x=t;x!=null;x=x.parent) { var c=x.GetComponents<Canvas>(); if(c.Length!=0) return c[0]; } return null; }
    static JObject UiNode(RectTransform rt,string path,Camera camera,bool screenSpace,List<string> errors) {
        var g=rt.gameObject;
        var node=new JObject{["path"]=path,["instanceId"]=g.GetInstanceID()};
        try {
            var canvas=NearestCanvas(rt); node["canvas"]=canvas==null?null:FullPath(canvas.transform);
            if(screenSpace) {
                var corners=new Vector3[4]; rt.GetWorldCorners(corners);
                var points=corners.Select(p=>RectTransformUtility.WorldToScreenPoint(camera,p)).ToArray();
                node["screenRect"]=new JArray(points.Min(p=>p.x),points.Min(p=>p.y),points.Max(p=>p.x),points.Max(p=>p.y));
            } else node["screenRect"]=null;
            var r=rt.rect; node["size"]=new JArray(r.width,r.height);
        } catch(Exception e) { Fail(errors,node,path,"bounds",e); }
        var graphics=new JArray();
        foreach(var gr in g.GetComponents<Graphic>()) {
            if(gr==null) continue;
            var o=new JObject{["component"]=gr.GetType().FullName};
            try {
                var cr=g.GetComponent<CanvasRenderer>();
                o["enabled"]=gr.enabled; o["color"]=Rgba(gr.color); o["inheritedAlpha"]=cr==null?null:(JToken)cr.GetInheritedAlpha(); o["raycastTarget"]=gr.raycastTarget;
                if(gr is TMP_Text tmp) {
                    var s=tmp.text ?? ""; o["text"]=s.Length>UiTextLimit?s.Substring(0,UiTextLimit):s; o["textLength"]=s.Length;
                    o["font"]=NameOf(tmp.font); o["fontSize"]=tmp.fontSize; o["autoSize"]=tmp.enableAutoSizing; o["fontStyle"]=tmp.fontStyle.ToString(); o["alignment"]=tmp.alignment.ToString(); o["richText"]=tmp.richText;
                } else if(gr is Text text) {
                    var s=text.text ?? ""; o["text"]=s.Length>UiTextLimit?s.Substring(0,UiTextLimit):s; o["textLength"]=s.Length;
                    o["font"]=NameOf(text.font); o["fontSize"]=text.fontSize; o["autoSize"]=text.resizeTextForBestFit; o["fontStyle"]=text.fontStyle.ToString(); o["alignment"]=text.alignment.ToString(); o["richText"]=text.supportRichText;
                } else if(gr is Image image) {
                    o["sprite"]=NameOf(image.sprite); o["imageType"]=image.type.ToString();
                }
            } catch(Exception e) { Fail(errors,o,path,o["component"]+"",e); }
            graphics.Add(o);
        }
        node["graphics"]=graphics;
        var groups=new JArray();
        foreach(var lg in g.GetComponents<LayoutGroup>()) {
            if(lg==null) continue;
            var o=new JObject{["component"]=lg.GetType().FullName};
            try {
                var p=lg.padding; o["enabled"]=lg.enabled; o["padding"]=p==null?null:new JArray(p.left,p.right,p.top,p.bottom); o["childAlignment"]=lg.childAlignment.ToString();
                if(lg is HorizontalOrVerticalLayoutGroup hv) { o["spacing"]=hv.spacing; o["childControl"]=new JArray(hv.childControlWidth,hv.childControlHeight); o["childForceExpand"]=new JArray(hv.childForceExpandWidth,hv.childForceExpandHeight); }
                else if(lg is GridLayoutGroup grid) { o["spacing"]=V2(grid.spacing); o["cellSize"]=V2(grid.cellSize); o["constraint"]=grid.constraint.ToString(); }
            } catch(Exception e) { Fail(errors,o,path,o["component"]+"",e); }
            groups.Add(o);
        }
        node["layoutGroups"]=groups;
        var elements=new JArray();
        foreach(var le in g.GetComponents<LayoutElement>()) {
            if(le==null) continue;
            var o=new JObject{["component"]=le.GetType().FullName};
            try { o["enabled"]=le.enabled; o["ignoreLayout"]=le.ignoreLayout; o["min"]=new JArray(le.minWidth,le.minHeight); o["preferred"]=new JArray(le.preferredWidth,le.preferredHeight); o["flexible"]=new JArray(le.flexibleWidth,le.flexibleHeight); }
            catch(Exception e) { Fail(errors,o,path,o["component"]+"",e); }
            elements.Add(o);
        }
        node["layoutElements"]=elements;
        var selectables=new JArray();
        foreach(var s in g.GetComponents<Selectable>()) {
            if(s==null) continue;
            var o=new JObject{["component"]=s.GetType().FullName};
            try {
                o["enabled"]=s.enabled; o["interactable"]=s.interactable; o["isInteractable"]=s.IsInteractable(); o["transition"]=s.transition.ToString();
                o["selectionState"]=SelectionStateProperty==null?null:SelectionStateProperty.GetValue(s,null)?.ToString();
                o["targetGraphic"]=s.targetGraphic==null?null:FullPath(s.targetGraphic.transform);
                if(s.transition==Selectable.Transition.ColorTint) { var b=s.colors; o["colors"]=new JObject{["normal"]=Rgba(b.normalColor),["highlighted"]=Rgba(b.highlightedColor),["pressed"]=Rgba(b.pressedColor),["selected"]=Rgba(b.selectedColor),["disabled"]=Rgba(b.disabledColor),["colorMultiplier"]=b.colorMultiplier}; }
                if(s is Toggle toggle) o["isOn"]=toggle.isOn;
            } catch(Exception e) { Fail(errors,o,path,o["component"]+"",e); }
            selectables.Add(o);
        }
        node["selectables"]=selectables;
        return node;
    }
    static void Fail(List<string> errors,JObject o,string path,string what,Exception e) { var m=e.GetType().Name + ": " + e.Message; o["error"]=m; errors.Add("ui read failed for " + path + " " + what + ": " + m); }
    // ---- Event handlers ----
    // Handlers-<id>.request.json {schemaVersion,id,issuedUtc,phase,targets[]} -> Handlers-<id>.result.json, written in the
    // same Update that reads the delegates. Each target (1..32) names where its event source comes from and which member
    // holds the delegate:
    //   {label?, kind:"static", type, path, member, field?}       type is a full type name; path is a dotted chain of
    //                                                              fields or properties, the first static on type, e.g.
    //                                                              "Shared" or "Shared.MapEditor.UndoManager".
    //   {label?, kind:"objects", type, pathContains?, path?, member, field?}
    //                                                              every live scene instance of a UnityEngine.Object type
    //                                                              (Resources.FindObjectsOfTypeAll, assets excluded),
    //                                                              optionally filtered by hierarchy path and followed by
    //                                                              an instance chain.
    //   {label?, kind:"scene", scene, path, component, member, field?}
    //                                                              the single object at a scene hierarchy path, then its
    //                                                              component whose type or base type has that full name.
    //   {label?, kind:"eventBus", type}                            the EventBus (EventBetter.s_entries) subscribers of a
    //                                                              message type, e.g. "Game.Events.WorldDidMoveEvent".
    // The delegate is the field named field, else the field named member (the backing field of a field-like event), found
    // on the source type or a base type, instance or static, any visibility. A custom add/remove event without field, a
    // missing member or a null source is reported as that target's error. Per handler: declaring type, assembly, method,
    // target type and target instance id; a delegate held by a non-patcher closure is unwrapped (depth 3) and counted by its
    // innermost handler. patcherHandlerCount counts handlers whose (innermost) method is in a patcher assembly:
    // RailroaderScenePatcher or any RailroaderScenePatcher.* (RailroaderScenePatcher.Core).
    // Instance ids: GetInstanceID for UnityEngine.Object, else RuntimeHelpers.GetHashCode.
    // Read-only: field reads, property getters along the requested chain, Delegate.GetInvocationList.
    const int HandlerTargetLimit=32, HandlerSourceLimit=200;
    const string PatcherAssembly="RailroaderScenePatcher";
    internal static bool IsPatcherAssembly(string name) { return name!=null && (name==PatcherAssembly || name.StartsWith(PatcherAssembly+".",StringComparison.Ordinal)); }
    DateTimeOffset lastHandlersUtc=DateTimeOffset.MinValue;
    void CheckHandlersRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"Handlers-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandleHandlersFile(f);
    }
    string HandlersPath(string id) { return Path.Combine(dir,"Handlers-"+id+".result.json"); }
    void HandleHandlersFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"id","issuedUtc","phase","schemaVersion","targets"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("handlers request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="Handlers-"+id+".request.json" || q["phase"]?.Type!=JTokenType.String || !Regex.IsMatch((string)q["phase"],"\\A[a-z0-9][a-z0-9-]{0,79}\\z") || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale handlers request");
            var targets=q["targets"] as JArray;
            if(targets==null || targets.Count<1 || targets.Count>HandlerTargetLimit || targets.Any(t=>!(t is JObject))) throw new InvalidDataException("targets must be an array of 1 to " + HandlerTargetLimit + " objects");
            foreach(JObject t in targets) ValidateHandlerTarget(t);
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastHandlersUtc || File.Exists(HandlersPath(id))) throw new InvalidDataException("replayed handlers request");
            lastHandlersUtc=issued;
            VerifyProduct();
            var rows=new JArray(); int failedTargets=0;
            foreach(JObject t in targets) { var row=ReadHandlerTarget(t); if(row["error"]!=null) failedTargets++; rows.Add(row); }
            var result=new JObject{["schemaVersion"]=1,["status"]=failedTargets==0?"complete":"incomplete",["request"]=q.DeepClone(),["phase"]=(string)q["phase"],["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["targets"]=rows,["failedTargets"]=failedTargets,["identity"]=Identity()};
            WriteNew(HandlersPath(id),result);
            UnityEngine.Debug.Log(Tag + "handlers " + id + " (" + (string)q["phase"] + ") " + string.Join("; ",rows.Select(r=>(string)r["label"] + ": " + (r["error"]!=null ? "error" : PatcherCount(r) + " patcher"))));
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "handlers request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(HandlersPath(id))) { try { WriteNew(HandlersPath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    static readonly Dictionary<string,string[]> HandlerTargetFields=new Dictionary<string,string[]>{
        ["static"]=new[]{"field","kind","label","member","path","type"},
        ["objects"]=new[]{"field","kind","label","member","path","pathContains","type"},
        ["scene"]=new[]{"component","field","kind","label","member","path","scene"},
        ["eventBus"]=new[]{"kind","label","type"},
    };
    static readonly Dictionary<string,string[]> HandlerTargetRequired=new Dictionary<string,string[]>{
        ["static"]=new[]{"kind","member","path","type"},
        ["objects"]=new[]{"kind","member","type"},
        ["scene"]=new[]{"component","kind","member","path","scene"},
        ["eventBus"]=new[]{"kind","type"},
    };
    internal static void ValidateHandlerTarget(JObject t) {
        var kind=t["kind"]?.Type==JTokenType.String?(string)t["kind"]:null;
        if(kind==null || !HandlerTargetFields.ContainsKey(kind)) throw new InvalidDataException("target kind must be static, objects, scene or eventBus: " + t.ToString(Formatting.None));
        foreach(var p in t.Properties()) {
            if(!HandlerTargetFields[kind].Contains(p.Name)) throw new InvalidDataException("field '" + p.Name + "' is not allowed for a " + kind + " target");
            if(p.Value.Type!=JTokenType.String || ((string)p.Value).Length==0 || ((string)p.Value).Length>300) throw new InvalidDataException("target field '" + p.Name + "' must be a non-empty string of at most 300 characters");
        }
        foreach(var r in HandlerTargetRequired[kind]) if(t[r]==null) throw new InvalidDataException("a " + kind + " target needs '" + r + "'");
        if(t["path"]!=null && kind!="scene" && ((string)t["path"]).Split('.').Any(string.IsNullOrEmpty)) throw new InvalidDataException("path must be member names separated by '.': '" + (string)t["path"] + "'");
    }
    JObject ReadHandlerTarget(JObject t) {
        var kind=(string)t["kind"];
        var row=new JObject{["label"]=(string)t["label"] ?? Describe(t),["kind"]=kind,["target"]=t.DeepClone()};
        try {
            if(kind=="eventBus") { row["eventBus"]=EventBusSubscribers((string)t["type"]); return row; }
            var sources=new List<object>(); var located=new List<string>();
            if(kind=="static") {
                var type=TypeNamed((string)t["type"]);
                sources.Add(Chain(type,null,(string)t["path"]));
                located.Add((string)t["type"] + "." + (string)t["path"]);
            } else if(kind=="objects") {
                var type=TypeNamed((string)t["type"]);
                if(!typeof(UnityEngine.Object).IsAssignableFrom(type)) throw new InvalidDataException(type.FullName + " is not a UnityEngine.Object type");
                var filter=(string)t["pathContains"];
                foreach(var o in Resources.FindObjectsOfTypeAll(type)) {
                    if(o==null) continue;
                    var go=(o as Component)?.gameObject ?? o as GameObject;
                    if(go!=null && !go.scene.IsValid()) continue;
                    var p=go!=null?FullPath(go.transform):o.name;
                    if(filter!=null && (p==null || p.IndexOf(filter,StringComparison.Ordinal)<0)) continue;
                    if(sources.Count>=HandlerSourceLimit) { row["truncated"]=true; break; }
                    sources.Add(t["path"]==null?o:Chain(o.GetType(),o,(string)t["path"]));
                    located.Add(p);
                }
            } else {
                var go=ResolveScenePath((string)t["scene"],(string)t["path"]);
                var matches=go.GetComponents<Component>().Where(c=>c!=null && BaseNamed(c.GetType(),(string)t["component"])!=null).ToArray();
                if(matches.Length!=1) throw new InvalidOperationException("component " + (string)t["component"] + " on " + (string)t["scene"] + ":" + (string)t["path"] + ": " + matches.Length + " found (exactly one required)");
                sources.Add(matches[0]); located.Add(FullPath(go.transform));
            }
            var list=new JArray();
            for(int i=0;i<sources.Count;i++) list.Add(SourceHandlers(sources[i],located[i],(string)t["member"],(string)t["field"]));
            row["sourceCount"]=list.Count; row["sources"]=list;
        } catch(Exception e) { row["error"]=e.GetType().Name + ": " + e.Message; }
        return row;
    }
    static int PatcherCount(JToken r) { return r["eventBus"]!=null ? (int)r["eventBus"]["patcherHandlerCount"] : r["sources"].Sum(s=>(int)s["patcherHandlerCount"]); }
    static string Describe(JObject t) { return (string)t["kind"] + " " + ((string)t["type"] ?? (string)t["scene"] + ":" + (string)t["path"] + " " + (string)t["component"]) + ((string)t["kind"]=="static" ? "." + (string)t["path"] : "") + (t["member"]!=null ? " " + (string)t["member"] : ""); }
    internal static Type TypeNamed(string name) {
        var found=AppDomain.CurrentDomain.GetAssemblies().Select(a=>{ try { return a.GetType(name,false); } catch { return null; } }).Where(x=>x!=null).Distinct().ToArray();
        if(found.Length!=1) throw new InvalidOperationException("type " + name + ": " + found.Length + " loaded types with that full name (exactly one required)");
        return found[0];
    }
    const BindingFlags AnyMember=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
    // Follows a dotted member chain; the first step is static when instance is null. Fields win over properties.
    internal static object Chain(Type type,object instance,string path) {
        object value=instance; var t=type; var walked=new List<string>();
        foreach(var step in path.Split('.')) {
            bool wantStatic=value==null && walked.Count==0;
            if(!wantStatic && value==null) throw new InvalidOperationException(type.FullName + "." + string.Join(".",walked) + " is null");
            if(!wantStatic) t=value.GetType();
            MemberInfo m=null;
            for(var x=t;x!=null && m==null;x=x.BaseType) {
                m=(MemberInfo)x.GetField(step,AnyMember) ?? x.GetProperty(step,AnyMember);
                if(m is FieldInfo fi && fi.IsStatic!=wantStatic) m=null;
                if(m is PropertyInfo pi && (pi.GetGetMethod(true)==null || pi.GetIndexParameters().Length!=0 || pi.GetGetMethod(true).IsStatic!=wantStatic)) m=null;
            }
            if(m==null) throw new MissingMemberException(t.FullName,(wantStatic?"static ":"") + step);
            value=m is FieldInfo f ? f.GetValue(wantStatic?null:value) : ((PropertyInfo)m).GetValue(wantStatic?null:value,null);
            walked.Add(step);
        }
        if(value==null || (value is UnityEngine.Object u && u==null)) throw new InvalidOperationException(type.FullName + "." + path + " is " + (value==null ? "null" : "a destroyed object"));
        return value;
    }
    static int InstanceId(object o) { return o is UnityEngine.Object u ? u.GetInstanceID() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
    static JObject SourceHandlers(object source,string located,string member,string field) {
        var type=source.GetType();
        var row=new JObject{["sourceType"]=type.FullName,["sourceInstanceId"]=InstanceId(source),["location"]=located,["member"]=member};
        if(source is UnityEngine.Object u) row["sourceAlive"]=u!=null;
        var name=field ?? member; FieldInfo backing=null;
        for(var x=type;x!=null && backing==null;x=x.BaseType) backing=x.GetField(name,AnyMember);
        if(backing==null) {
            EventInfo ev=null; for(var x=type;x!=null && ev==null;x=x.BaseType) ev=x.GetEvent(member,AnyMember);
            if(ev!=null && field==null) throw new MissingFieldException(type.FullName + " event " + member + " has no backing field named " + member + " (custom add/remove); give field");
            throw new MissingFieldException(type.FullName + " has no field " + name + (ev==null ? " and no event " + member : ""));
        }
        if(!typeof(Delegate).IsAssignableFrom(backing.FieldType)) throw new InvalidDataException(backing.DeclaringType.FullName + "." + backing.Name + " is " + backing.FieldType.FullName + ", not a delegate");
        row["field"]=backing.DeclaringType.FullName + "." + backing.Name;
        var d=(Delegate)backing.GetValue(backing.IsStatic?null:source);
        var handlers=new JArray(); int patcher=0;
        foreach(var h in d==null?new Delegate[0]:d.GetInvocationList()) { var j=DescribeHandler(h,0); if(IsPatcherAssembly((string)j["effectiveAssembly"])) patcher++; handlers.Add(j); }
        row["handlerCount"]=handlers.Count; row["patcherHandlerCount"]=patcher; row["handlers"]=handlers;
        return row;
    }
    internal static JObject DescribeHandler(Delegate h,int depth) {
        var m=h.Method; var asm=m.DeclaringType?.Assembly.GetName().Name;
        var j=new JObject{["declaringType"]=m.DeclaringType?.FullName,["assembly"]=asm,["method"]=m.Name,["targetType"]=h.Target?.GetType().FullName,["targetInstanceId"]=h.Target==null?(JToken)null:InstanceId(h.Target)};
        if(h.Target is UnityEngine.Object u) j["targetAlive"]=u!=null;
        string effective=asm;
        if(h.Target!=null && !IsPatcherAssembly(asm) && depth<3) {
            var inner=new JArray();
            foreach(var f in h.Target.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Where(f=>typeof(Delegate).IsAssignableFrom(f.FieldType))) {
                var d=f.GetValue(h.Target) as Delegate; if(d==null) continue;
                foreach(var x in d.GetInvocationList()) inner.Add(DescribeHandler(x,depth+1));
            }
            if(inner.Count==1) effective=(string)inner[0]["effectiveAssembly"];
            if(inner.Count>0) j["wraps"]=inner;
        }
        j["effectiveAssembly"]=effective;
        return j;
    }
    // EventBetter keeps Dictionary<Type, EventEntry> s_entries; an entry holds parallel lists listeners, handlers, flags.
    // A null listener and handler pair is a slot nulled during a raise. A manual (IDisposable) subscription uses the
    // dictionary itself as listener.
    internal static JObject EventBusSubscribers(string messageTypeName) {
        var messageType=TypeNamed(messageTypeName);
        var bus=TypeNamed("EventBetter");
        var entriesField=bus.GetField("s_entries",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public) ?? throw new MissingFieldException("EventBetter","s_entries");
        var entries=entriesField.GetValue(null) as System.Collections.IDictionary;
        var result=new JObject{["store"]="EventBetter.s_entries",["messageType"]=messageType.FullName};
        if(entries==null || !entries.Contains(messageType)) { result["entry"]=false; result["subscriberCount"]=0; result["patcherHandlerCount"]=0; result["listenerTypes"]=new JObject(); result["subscribers"]=new JArray(); return result; }
        var entry=entries[messageType];
        System.Collections.IList Field(string n) { var fi=entry.GetType().GetField(n,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic) ?? throw new MissingFieldException(entry.GetType().FullName,n); return (System.Collections.IList)fi.GetValue(entry); }
        var listeners=Field("listeners"); var handlers=Field("handlers"); var flags=Field("flags");
        var subs=new JArray(); var types=new JObject(); int patcher=0, nulled=0;
        for(int i=0;i<listeners.Count;i++) {
            var l=listeners[i]; var h=i<handlers.Count?handlers[i] as Delegate:null;
            if(l==null && h==null) { nulled++; continue; }
            var s=new JObject{["index"]=i,["flags"]=i<flags.Count?flags[i]?.ToString():null};
            if(ReferenceEquals(l,entries)) s["listener"]="manual";
            else if(l!=null) { s["listenerType"]=l.GetType().FullName; s["listenerInstanceId"]=InstanceId(l); if(l is UnityEngine.Object u) s["listenerAlive"]=u!=null; var key=l.GetType().FullName; types[key]=(int)(types[key] ?? 0)+1; }
            if(h!=null) { var j=DescribeHandler(h,0); s["handler"]=j; if(IsPatcherAssembly((string)j["effectiveAssembly"])) patcher++; }
            subs.Add(s);
        }
        result["entry"]=true; result["subscriberCount"]=subs.Count; result["nulledSlots"]=nulled; result["patcherHandlerCount"]=patcher; result["listenerTypes"]=types; result["subscribers"]=subs;
        return result;
    }

    // ---- Track marker registrations and milepost origin cache (read-only, except the optional MilePost.Origin call) ----
    // TrackMarker-<id>.request.json {schemaVersion,id,issuedUtc,marker,scene,path} -> TrackMarker-<id>.result.json, written in
    // the same Update that reads the graph. Exactly one mode:
    //   marker set, scene and path null     every registration of that marker id in Track.Graph
    //   marker null, scene and path set     the one TrackMarker on that object; its id is read, then that id's registrations
    // Track.Graph keeps _namedLocationsBySegmentId: segment id -> (marker id -> NamedLocation). Registration count is the number
    // of segments that hold the id. Each row: segmentId, id, end (A|B), distance, intValue, objectType, objectAlive,
    // objectInstanceId, objectPath, segmentIdMatches, and sameAsSource in scene mode. Reads: static Shared, field reads.
    static readonly Regex MarkerIdPattern=new Regex("\\A[A-Za-z0-9_.-]{1,64}\\z");
    DateTimeOffset lastTrackMarkerUtc=DateTimeOffset.MinValue;
    void CheckTrackMarkerRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"TrackMarker-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandleTrackMarkerFile(f);
    }
    string TrackMarkerPath(string id) { return Path.Combine(dir,"TrackMarker-"+id+".result.json"); }
    void HandleTrackMarkerFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"id","issuedUtc","marker","path","scene","schemaVersion"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("track marker request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="TrackMarker-"+id+".request.json" || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale track marker request");
            var marker=OptionalString(q,"marker",64); var scene=OptionalString(q,"scene",300); var path=OptionalString(q,"path",300);
            bool byMarker=marker!=null;
            if(byMarker ? (scene!=null || path!=null) : (scene==null || path==null)) throw new InvalidDataException("give either marker, or scene and path");
            if(byMarker && !MarkerIdPattern.IsMatch(marker)) throw new InvalidDataException("marker must be 1 to 64 of A-Z, a-z, 0-9, '_', '.' or '-'");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastTrackMarkerUtc || File.Exists(TrackMarkerPath(id))) throw new InvalidDataException("replayed track marker request");
            lastTrackMarkerUtc=issued;
            VerifyProduct();
            JObject source=null; Component sourceComponent=null; string markerId=marker;
            if(!byMarker) {
                var go=ResolveScenePath(scene,path);
                var markerType=TypeNamed("Track.TrackMarker");
                var found=go.GetComponents<Component>().Where(c=>c!=null && markerType.IsInstanceOfType(c)).ToArray();
                if(found.Length!=1) throw new InvalidOperationException("TrackMarker on " + scene + ":" + path + ": " + found.Length + " found (exactly one required)");
                sourceComponent=found[0];
                markerId=MemberValue(sourceComponent,"id") as string;
                if(markerId==null || !MarkerIdPattern.IsMatch(markerId)) throw new InvalidDataException("TrackMarker.id is not a usable marker id: '" + markerId + "'");
                source=new JObject{["scene"]=scene,["path"]=path,["gameObjectPath"]=FullPath(go.transform),["instanceId"]=sourceComponent.GetInstanceID(),["id"]=markerId};
            }
            var graph=Chain(TypeNamed("Track.Graph"),null,"Shared");
            var table=MemberValue(graph,"_namedLocationsBySegmentId") as System.Collections.IDictionary ?? throw new MissingFieldException("Track.Graph","_namedLocationsBySegmentId");
            var rows=new JArray();
            foreach(System.Collections.DictionaryEntry seg in table) {
                var inner=seg.Value as System.Collections.IDictionary;
                if(inner==null || !inner.Contains(markerId)) continue;
                rows.Add(RegistrationRow((string)seg.Key,inner[markerId],sourceComponent));
            }
            var result=new JObject{["schemaVersion"]=1,["status"]="complete",["request"]=q.DeepClone(),["phase"]=byMarker?"marker":"scene",["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["markerId"]=markerId,["source"]=source,["registrationCount"]=rows.Count,["registrations"]=rows,["identity"]=Identity()};
            WriteNew(TrackMarkerPath(id),result);
            UnityEngine.Debug.Log(Tag + "track marker " + id + " (" + markerId + "): " + rows.Count + " registrations");
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "track marker request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(TrackMarkerPath(id))) { try { WriteNew(TrackMarkerPath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    static JObject RegistrationRow(string segmentKey,object namedLocation,Component source) {
        var loc=MemberValue(namedLocation,"Location");
        var segment=MemberValue(loc,"segment");
        var obj=MemberValue(namedLocation,"ObjectValue");
        var row=new JObject{["segmentId"]=segmentKey,["id"]=(string)MemberValue(namedLocation,"Id"),["end"]=MemberValue(loc,"end").ToString(),["distance"]=(double)(float)MemberValue(loc,"distance"),["intValue"]=(int)MemberValue(namedLocation,"IntValue")};
        row["segmentIdMatches"]=segment!=null && (string)MemberValue(segment,"id")==segmentKey;
        row["objectType"]=obj==null?null:obj.GetType().FullName;
        if(obj is UnityEngine.Object u) {
            bool alive=u!=null;
            row["objectAlive"]=alive;
            if(alive) { row["objectInstanceId"]=u.GetInstanceID(); if(u is Component c) row["objectPath"]=FullPath(c.transform); }
        } else row["objectAlive"]=obj!=null;
        if(source!=null) row["sameAsSource"]=ReferenceEquals(obj,source);
        return row;
    }
    // Reads a field or property by name, instance or static, on the object's type or a base type; a static field is read with a null instance.
    internal static object MemberValue(object o,string name) {
        if(o==null) throw new InvalidOperationException("cannot read " + name + " of null");
        for(var t=o.GetType();t!=null;t=t.BaseType) {
            var f=t.GetField(name,AnyMember);
            if(f!=null) return f.GetValue(f.IsStatic?null:o);
            var p=t.GetProperty(name,AnyMember);
            if(p!=null) { var g=p.GetGetMethod(true); if(g==null) throw new MissingMemberException(t.FullName,name); return p.GetValue(g.IsStatic?null:o,null); }
        }
        throw new MissingMemberException(o.GetType().FullName,name);
    }
    static string OptionalString(JObject q,string name,int max) {
        var t=q[name];
        if(t==null || t.Type==JTokenType.Null) return null;
        if(t.Type!=JTokenType.String || ((string)t).Length==0 || ((string)t).Length>max) throw new InvalidDataException(name + " must be null or a non-empty string of at most " + max + " characters");
        return (string)t;
    }

    // MilePost-<id>.request.json {schemaVersion,id,issuedUtc,prefix,scene,path,callOrigin} -> MilePost-<id>.result.json.
    // Reads Helpers.MilePost's static _originMilePosts (prefix -> cached origin). The cache state is "not cached", "cached null"
    // (Origin looked the origin up and found none) or "cached" with alive false when the cached object was destroyed.
    // scene and path (both or neither) name one MilePost whose prefix must equal prefix; it is reported. callOrigin true (needs
    // scene and path) calls that milepost's private Origin getter, as the game does, and reports the result and the cache after.
    DateTimeOffset lastMilePostUtc=DateTimeOffset.MinValue;
    void CheckMilePostRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"MilePost-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandleMilePostFile(f);
    }
    string MilePostPath(string id) { return Path.Combine(dir,"MilePost-"+id+".result.json"); }
    void HandleMilePostFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"callOrigin","id","issuedUtc","path","prefix","scene","schemaVersion"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("milepost request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="MilePost-"+id+".request.json" || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale milepost request");
            var prefix=OptionalString(q,"prefix",32); var scene=OptionalString(q,"scene",300); var path=OptionalString(q,"path",300);
            if(prefix==null || !Regex.IsMatch(prefix,"\\A[A-Za-z0-9_-]{1,32}\\z")) throw new InvalidDataException("prefix must be 1 to 32 of A-Z, a-z, 0-9, '_' or '-'");
            if((scene==null) != (path==null)) throw new InvalidDataException("scene and path must be given together");
            if(q["callOrigin"]?.Type!=JTokenType.Boolean) throw new InvalidDataException("callOrigin must be true or false");
            bool callOrigin=(bool)q["callOrigin"];
            if(callOrigin && scene==null) throw new InvalidDataException("callOrigin needs scene and path of a MilePost with prefix " + prefix);
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastMilePostUtc || File.Exists(MilePostPath(id))) throw new InvalidDataException("replayed milepost request");
            lastMilePostUtc=issued;
            VerifyProduct();
            var mpType=TypeNamed("Helpers.MilePost");
            var cacheBefore=MilePostCacheEntry(mpType,prefix);
            JObject milepost=null; Component mp=null;
            if(scene!=null) {
                var go=ResolveScenePath(scene,path);
                var found=go.GetComponents<Component>().Where(c=>c!=null && mpType.IsInstanceOfType(c)).ToArray();
                if(found.Length!=1) throw new InvalidOperationException("MilePost on " + scene + ":" + path + ": " + found.Length + " found (exactly one required)");
                mp=found[0];
                var mpPrefix=MemberValue(mp,"prefix") as string;
                if(mpPrefix!=prefix) throw new InvalidDataException("MilePost " + scene + ":" + path + " has prefix '" + mpPrefix + "', not " + prefix);
                milepost=MilePostRow(mp);
            }
            JObject originCall=null, cacheAfter=null;
            if(callOrigin) {
                try {
                    var getter=mpType.GetProperty("Origin",AnyMember);
                    if(getter==null || getter.GetGetMethod(true)==null) throw new MissingMemberException(mpType.FullName,"Origin");
                    var origin=getter.GetValue(mp,null) as Component;
                    originCall=new JObject{["invoked"]=true,["result"]=origin==null?null:MilePostRow(origin)};
                } catch(Exception e) {
                    var inner=e is System.Reflection.TargetInvocationException && e.InnerException!=null ? e.InnerException : e;
                    originCall=new JObject{["invoked"]=true,["result"]=null,["error"]=inner.GetType().Name + ": " + inner.Message};
                }
                cacheAfter=MilePostCacheEntry(mpType,prefix);
            }
            var result=new JObject{["schemaVersion"]=1,["status"]="complete",["request"]=q.DeepClone(),["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["prefix"]=prefix,["cache"]=cacheBefore,["milepost"]=milepost,["originCall"]=originCall,["cacheAfter"]=cacheAfter,["identity"]=Identity()};
            WriteNew(MilePostPath(id),result);
            UnityEngine.Debug.Log(Tag + "milepost " + id + " (prefix " + prefix + "): cache " + (string)cacheBefore["state"]);
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "milepost request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(MilePostPath(id))) { try { WriteNew(MilePostPath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    static JObject MilePostCacheEntry(Type mpType,string prefix) {
        var field=mpType.GetField("_originMilePosts",AnyMember) ?? throw new MissingFieldException(mpType.FullName,"_originMilePosts");
        var cache=field.GetValue(null) as System.Collections.IDictionary ?? throw new MissingFieldException(mpType.FullName,"_originMilePosts");
        if(!cache.Contains(prefix)) return new JObject{["state"]="not cached"};
        var v=cache[prefix];
        if(v==null) return new JObject{["state"]="cached null"};
        if(v is UnityEngine.Object u && u==null) return new JObject{["state"]="cached",["alive"]=false};
        var row=MilePostRow((Component)v);
        row["state"]="cached"; row["alive"]=true;
        return row;
    }
    static JObject MilePostRow(Component mp) {
        return new JObject{["instanceId"]=mp.GetInstanceID(),["gameObjectPath"]=FullPath(mp.transform),["prefix"]=MemberValue(mp,"prefix") as string,["origin"]=(bool)MemberValue(mp,"origin"),["mileage"]=(double)(float)MemberValue(mp,"mileage")};
    }

    // ---- Passenger stops and station agents (read-only) ----
    // PassengerStops-<id>.request.json {schemaVersion,id,issuedUtc,phase,station} -> PassengerStops-<id>.result.json, written in
    // the same Update that reads the stops. station null lists every stop of OpsController.Shared.AllPassengerStops and every
    // StationAgent; a station id limits the stops to that identifier (rejected when there is none) and the agents to that station.
    // Per stop: identifier, name, and per span (TrackSpan): id, length, lower and upper (segment id, end, distance, world position),
    // and the named location "passengerStop:<identifier>:<span id>" that PassengerStop.Initialize registers at the span midpoint
    // (Graph.TryGetNamedLocation; intValue 4). Per station agent: _stationId, _mapObjectId, its PassengerStop, and transform pose.
    // Reads only. The span length is TrackSpan.Length, which may fill the span's own point cache; that is not game state.
    static readonly Regex StationIdPattern=new Regex("\\A[A-Za-z0-9_.:-]{1,128}\\z");
    DateTimeOffset lastPassengerStopsUtc=DateTimeOffset.MinValue;
    void CheckPassengerStopsRequests() {
        if(dir==null) return;
        foreach(var f in Directory.GetFiles(dir,"PassengerStops-*.request.json").OrderBy(x=>File.GetCreationTimeUtc(x)).ThenBy(x=>x,StringComparer.Ordinal).ToArray()) HandlePassengerStopsFile(f);
    }
    string PassengerStopsPath(string id) { return Path.Combine(dir,"PassengerStops-"+id+".result.json"); }
    void HandlePassengerStopsFile(string f) {
        string id=null;
        try {
            var created=File.GetCreationTimeUtc(f); JObject q;
            try { q=ReadRequest(f); id=(string)q["id"]; } finally { File.Delete(f); }
            if(state=="disabled") throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields=new[]{"id","issuedUtc","phase","schemaVersion","station"};
            if(!q.Properties().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(fields)) throw new InvalidDataException("passenger stops request fields must be exactly " + string.Join(", ",fields));
            DateTimeOffset issued;
            if(q["schemaVersion"]?.Type!=JTokenType.Integer || (int)q["schemaVersion"]!=1 || !Id(id) || Path.GetFileName(f)!="PassengerStops-"+id+".request.json" || !Issued(q,out issued) || Math.Abs((DateTimeOffset.UtcNow-issued).TotalSeconds)>5) throw new InvalidDataException("invalid or stale passenger stops request");
            var phase=OptionalString(q,"phase",80);
            if(phase==null || !Regex.IsMatch(phase,"\\A[a-z0-9][a-z0-9-]{0,79}\\z")) throw new InvalidDataException("phase must be 1 to 80 of a-z, 0-9 or '-'");
            var station=OptionalString(q,"station",128);
            if(station!=null && !StationIdPattern.IsMatch(station)) throw new InvalidDataException("station must be 1 to 128 of A-Z, a-z, 0-9, '_', '.', ':' or '-'");
            if(!loaded || issued<loadedUtc || created<loadedUtc.UtcDateTime) throw new InvalidOperationException("no world loaded, or the request predates the current world load");
            if(issued<=lastPassengerStopsUtc || File.Exists(PassengerStopsPath(id))) throw new InvalidDataException("replayed passenger stops request");
            lastPassengerStopsUtc=issued;
            VerifyProduct();
            var agentType=TypeNamed("Model.StationAgent");
            var locationType=TypeNamed("Track.Location");
            var graph=Chain(TypeNamed("Track.Graph"),null,"Shared");
            var getPosition=graph.GetType().GetMethod("GetPosition",new[]{locationType}) ?? throw new MissingMethodException(graph.GetType().FullName,"GetPosition");
            var tryNamed=graph.GetType().GetMethod("TryGetNamedLocation") ?? throw new MissingMethodException(graph.GetType().FullName,"TryGetNamedLocation");
            var ops=Chain(TypeNamed("Model.Ops.OpsController"),null,"Shared");
            var allStops=(System.Collections.IEnumerable)MemberValue(ops,"AllPassengerStops") ?? throw new MissingMemberException("Model.Ops.OpsController","AllPassengerStops");
            var stops=allStops.Cast<object>().Where(s=>s!=null && (station==null || (string)MemberValue(s,"identifier")==station)).ToList();
            if(station!=null && stops.Count==0) throw new InvalidOperationException("no passenger stop with identifier '" + station + "'");
            var stopRows=new JArray();
            foreach(var s in stops) {
                var spanRows=new JArray(); var namedRows=new JArray();
                string ident=(string)MemberValue(s,"identifier");
                var spans=((System.Collections.IEnumerable)MemberValue(s,"Spans") ?? Array.Empty<object>()).Cast<object>().ToList();
                foreach(var sp in spans) {
                    if(sp==null) { spanRows.Add(new JObject{["id"]=null,["note"]="null span entry"}); continue; }
                    string spanId=(string)MemberValue(sp,"id");
                    var comp=sp as Component;
                    spanRows.Add(new JObject{
                        ["id"]=spanId,
                        ["length"]=(double)(float)MemberValue(sp,"Length"),
                        ["lower"]=PassengerLocation(MemberValue(sp,"lower"),graph,getPosition),
                        ["upper"]=PassengerLocation(MemberValue(sp,"upper"),graph,getPosition),
                        ["instanceId"]=comp==null?null:(JToken)comp.GetInstanceID(),
                        ["gameObjectPath"]=comp==null?null:FullPath(comp.transform)});
                    if(spanId!=null) namedRows.Add(PassengerNamedRow("passengerStop:" + ident + ":" + spanId,s,graph,getPosition,tryNamed));
                }
                stopRows.Add(new JObject{["identifier"]=ident,["name"]=(string)MemberValue(s,"name"),["spanCount"]=spanRows.Count,["spans"]=spanRows,["namedLocations"]=namedRows});
            }
            var agentRows=new JArray();
            foreach(var o in UnityEngine.Object.FindObjectsByType(agentType,FindObjectsInactive.Include,FindObjectsSortMode.None)) {
                var c=o as Component;
                if(c==null) continue;
                var agentStation=(string)MemberValue(c,"_stationId");
                if(station!=null && agentStation!=station) continue;
                var t=c.transform; var pass=MemberValue(c,"_passengerStop");
                agentRows.Add(new JObject{
                    ["stationId"]=agentStation,
                    ["mapObjectId"]=(string)MemberValue(c,"_mapObjectId"),
                    ["passengerStop"]=pass==null?null:(string)MemberValue(pass,"identifier"),
                    ["instanceId"]=c.GetInstanceID(),
                    ["gameObjectPath"]=FullPath(t),
                    ["activeInHierarchy"]=c.gameObject.activeInHierarchy,
                    ["position"]=V(t.position),
                    ["rotation"]=new JArray(t.rotation.x,t.rotation.y,t.rotation.z,t.rotation.w),
                    ["eulerAngles"]=V(t.eulerAngles)});
            }
            var result=new JObject{["schemaVersion"]=1,["status"]="complete",["request"]=q.DeepClone(),["phase"]=phase,["utc"]=DateTime.UtcNow.ToString("o"),["frame"]=Time.frameCount,["processId"]=Process.GetCurrentProcess().Id,["observerEpoch"]=epoch,["observerLoadId"]=epochId,["station"]=station,["stopCount"]=stopRows.Count,["stops"]=stopRows,["stationAgentCount"]=agentRows.Count,["stationAgents"]=agentRows,["identity"]=Identity()};
            WriteNew(PassengerStopsPath(id),result);
            UnityEngine.Debug.Log(Tag + "passenger stops " + id + " (" + phase + "): " + stopRows.Count + " stops, " + agentRows.Count + " station agents");
        } catch(Exception ex) {
            try { if(File.Exists(f)) File.Delete(f); } catch(Exception cleanup) { UnityEngine.Debug.LogError(cleanup); }
            UnityEngine.Debug.LogError(Tag + "passenger stops request " + (id ?? Path.GetFileName(f)) + " rejected: " + ex.Message);
            if(id!=null && Id(id) && !File.Exists(PassengerStopsPath(id))) { try { WriteNew(PassengerStopsPath(id),new JObject{["schemaVersion"]=1,["status"]="rejected",["error"]=ex.Message}); } catch(Exception report) { UnityEngine.Debug.LogError(report); } }
        }
    }
    // A span end or a named location's Location: segment id, end (A|B), distance, world position. Null in, null out.
    static JObject PassengerLocation(object loc,object graph,MethodInfo getPosition) {
        if(loc==null) return null;
        var segment=MemberValue(loc,"segment");
        return new JObject{
            ["segmentId"]=segment==null?null:(string)MemberValue(segment,"id"),
            ["end"]=MemberValue(loc,"end").ToString(),
            ["distance"]=(double)(float)MemberValue(loc,"distance"),
            ["position"]=V((Vector3)getPosition.Invoke(graph,new[]{loc}))};
    }
    static JObject PassengerNamedRow(string name,object stop,object graph,MethodInfo getPosition,MethodInfo tryNamed) {
        var args=new object[]{name,null};
        if(!(bool)tryNamed.Invoke(graph,args)) return new JObject{["id"]=name,["registered"]=false};
        var named=args[1];
        var row=PassengerLocation(MemberValue(named,"Location"),graph,getPosition);
        row["id"]=name; row["registered"]=true;
        row["intValue"]=(int)MemberValue(named,"IntValue");
        var value=MemberValue(named,"ObjectValue");
        row["objectIsThisStop"]=value!=null && ReferenceEquals(value,stop);
        return row;
    }
}
