// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PerformanceProbe.Targets;
using Railroader.Modding;
using UnityEngine;
using static PerformanceProbe.SceneReads;
using Debug = UnityEngine.Debug;

namespace PerformanceProbe;

internal sealed class PerformanceObserver : MonoBehaviour
{
    const string Tag = "[GameTest PerformanceProbe] ";
    static readonly int WindowSecondsLimit = int.Parse(
        typeof(PerformanceObserver)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(item => item.Key == "WindowSecondsLimit")
            .Value,
        CultureInfo.InvariantCulture
    );
    const int FrameLimit = 50000,
        CallLimit = 20000,
        TransitionLimit = 100000,
        DepthLimit = 256,
        AudioSampleLimit = 20000;
    const BindingFlags Flags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const string RejectedPredating = "no world loaded, or the request predates the current world load";

    static readonly string[] IdentityAssemblies =
    [
        "Railroader",
        "RailroaderScenePatcher",
        "RailroaderScenePatcher.Core",
    ];
    static readonly string[] ProductAssemblies = ["RailroaderScenePatcher", "RailroaderScenePatcher.Core"];
    static readonly string[] ConfigFields = ["outputDirectory", "sourceCommit"];
    static readonly string[] WindowFields = ["durationSeconds", "id", "issuedUtc", "mode", "phase", "schemaVersion"];
    static readonly string[] OptionalWindowFields = ["counters", "frameLimit"];
    static readonly string[] SamplePoints = ["update", "late"];
    static readonly Regex CommitPattern = new("\\A[a-f0-9]{40}\\z");
    static readonly Regex MarkerIdPattern = new("\\A[A-Za-z0-9_.-]{1,64}\\z");
    static readonly Regex MilePostPrefixPattern = new("\\A[A-Za-z0-9_-]{1,32}\\z");
    static readonly Regex StationIdPattern = new("\\A[A-Za-z0-9_.:-]{1,128}\\z");

    [ThreadStatic]
    static int depth;

    [ThreadStatic]
    static long[]? nested;
    static readonly object Gate = new();
    static PerformanceObserver? active;

    readonly HashSet<MethodBase> uiMethods = [];
    readonly List<string> missingOptional = [];
    readonly List<long[]> frames = [];
    readonly List<Call> calls = [];
    readonly Dictionary<MethodBase, Totals> totals = [];
    readonly List<string> errors = [];
    readonly List<TimedMethod?> resolvedTargets = [];
    readonly long frequency = Stopwatch.Frequency;
    long frameProduct,
        frameUi;
    bool productAbsent;
    int omittedCalls;
    DateTimeOffset lastEndUtc = DateTimeOffset.MinValue,
        loadedUtc;
    DateTimeOffset lastWatchUtc = DateTimeOffset.MinValue,
        lastAudioUtc = DateTimeOffset.MinValue;
    DateTimeOffset lastGeometryUtc = DateTimeOffset.MinValue,
        lastUiStyleUtc = DateTimeOffset.MinValue;
    DateTimeOffset lastHandlersUtc = DateTimeOffset.MinValue,
        lastTrackMarkerUtc = DateTimeOffset.MinValue;
    DateTimeOffset lastMilePostUtc = DateTimeOffset.MinValue,
        lastPassengerStopsUtc = DateTimeOffset.MinValue,
        lastCountersUtc = DateTimeOffset.MinValue;
    string? startUtc,
        dir,
        commit,
        epochId,
        disabledReason;
    long epoch,
        start,
        previous,
        previousGc,
        deadline,
        nextPoll;
    bool loaded,
        unpatchFailed,
        preflightDone;
    JObject? request;
    JObject? initial;
    JArray? bindings;
    ProbeState state = ProbeState.Idle;
    object? harmony;
    FrameMeasurement? measurement;
    FrameCounters? counters;
    int droppedFrames,
        droppedCalls,
        captureErrors;
    IReadOnlyList<ProbeTarget> targets = [];

    static readonly RequestKind WatchRequests = new(
        "Watch",
        "watch",
        "action id issuedUtc path scene schemaVersion",
        "action id issuedUtc schemaVersion"
    );
    static readonly RequestKind AudioRequests = new(
        "Audio",
        "audio",
        "action id intervalSeconds issuedUtc maxSeconds path scene schemaVersion",
        "action id issuedUtc schemaVersion"
    );
    static readonly RequestKind GeometryRequests = new(
        "Geometry",
        "geometry",
        "id issuedUtc path phase scene schemaVersion",
        phase: PhaseRule.Converted
    );
    static readonly RequestKind UiStyleRequests = new(
        "UiStyle",
        "ui style",
        "id issuedUtc phase root schemaVersion",
        phase: PhaseRule.Text
    );
    static readonly RequestKind HandlersRequests = new(
        "Handlers",
        "handlers",
        "id issuedUtc phase schemaVersion targets",
        phase: PhaseRule.Text
    );
    static readonly RequestKind TrackMarkerRequests = new(
        "TrackMarker",
        "track marker",
        "id issuedUtc marker path scene schemaVersion"
    );
    static readonly RequestKind MilePostRequests = new(
        "MilePost",
        "milepost",
        "callOrigin id issuedUtc path prefix scene schemaVersion"
    );
    static readonly RequestKind PassengerStopsRequests = new(
        "PassengerStops",
        "passenger stops",
        "id issuedUtc phase schemaVersion station"
    );
    static readonly RequestKind CountersRequests = new("Counters", "counters", "id issuedUtc schemaVersion");

    Watch? watch;
    AudioCapture? audio;
    long nextWatchPoll,
        nextAudioTicks,
        audioEndTicks;

    sealed class Call
    {
        internal Call(string method, long start, long duration, int frame, int thread, bool? result, string? error)
        {
            this.method = method;
            this.start = start;
            this.duration = duration;
            this.frame = frame;
            this.thread = thread;
            this.result = result;
            this.error = error;
        }

        public readonly string method;
        public readonly string? error;
        public readonly long start,
            duration;
        public readonly int frame,
            thread;
        public readonly bool? result;
    }

    sealed class Totals
    {
        internal Totals(int seconds) => perSecond = new long[seconds][];

        public readonly long[]?[] perSecond;
        public long count,
            total,
            self,
            max,
            maxFrame,
            threw;
    }

    sealed class Watch
    {
        internal Watch(
            string id,
            string? scene,
            string? path,
            GameObject target,
            JObject request,
            Func<JObject> identity
        )
        {
            this.id = id;
            this.scene = scene;
            this.path = path;
            this.target = target;
            self = target.activeSelf;
            hierarchy = target.activeInHierarchy;
            this.request = request;
            startFrame = Time.frameCount;
            startUtc = ProbeFiles.Now();
            initialIdentity = identity();
            initialState = ActiveState(target);
        }

        public readonly string id,
            startUtc;
        public readonly string? scene,
            path;
        public readonly GameObject target;
        public readonly JObject request,
            initialState,
            initialIdentity;
        public readonly int startFrame;
        public readonly JArray transitions = [];
        public readonly List<string> errors = [];
        public bool self,
            hierarchy;
        public long frames;
        public int lastFrame = -1,
            dropped;
    }

    sealed class AudioCapture
    {
        internal AudioCapture(
            string id,
            string? scene,
            string? path,
            GameObject target,
            Component controller,
            double interval,
            double maxSeconds,
            JObject request,
            Func<JObject> identity,
            Func<StreamWriter> open
        )
        {
            this.id = id;
            this.scene = scene;
            this.path = path;
            this.target = target;
            this.controller = controller;
            controllerPath = FullPath(target.transform);
            this.interval = interval;
            this.maxSeconds = maxSeconds;
            samplesFile = "Audio-" + id + ".samples.jsonl";
            startTicks = Stopwatch.GetTimestamp();
            startFrame = Time.frameCount;
            startUtc = ProbeFiles.Now();
            this.request = (JObject)request.DeepClone();
            initialIdentity = identity();
            writer = open();
        }

        public readonly string id,
            controllerPath,
            samplesFile,
            startUtc;
        public readonly string? scene,
            path;
        public readonly GameObject target;
        public readonly Component controller;
        public readonly double interval,
            maxSeconds;
        public readonly int startFrame;
        public readonly long startTicks;
        public readonly JObject request,
            initialIdentity;
        public readonly StreamWriter writer;
        public readonly List<string> errors = [];
        public int samples;
    }

    string Folder => dir ?? throw new InvalidOperationException("probe output directory is not configured");

    public void Init(string path)
    {
        var c = ProbeFiles.Read(Path.Combine(path, "PerformanceProbe.config.json"));
        if (!c.Properties().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(ConfigFields))
            throw new InvalidDataException("probe config fields must be exactly outputDirectory and sourceCommit");
        var output = (string?)c["outputDirectory"];
        var sourceCommit = (string?)c["sourceCommit"];
        commit = sourceCommit;
        if (output == null || !Path.IsPathRooted(output))
            throw new InvalidDataException("absolute outputDirectory required");
        if (!CommitPattern.IsMatch(sourceCommit ?? ""))
            throw new InvalidDataException("sourceCommit must be 40 lowercase hex");
        var full = Path.GetFullPath(output);
        dir = full;
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException("probe output directory missing: " + full);
        Debug.Log(Tag + "configured; output " + full + "; commit " + sourceCommit);
    }

    public void Disable(string reason)
    {
        disabledReason ??= reason;
        try
        {
            StopCapture();
        }
        catch (Exception) { }
        request = null;
        state = ProbeState.Disabled;
        Debug.LogError(
            Tag
                + "DISABLED: "
                + reason
                + ". No performance windows will be recorded; requests are answered with status rejected."
        );
        if (watch != null)
            AbortWatch("probe disabled: " + reason);
        if (audio != null)
            AbortAudio("probe disabled: " + reason, "probe disabled");
    }

    public void Loaded()
    {
        if (watch != null)
            AbortWatch("world loaded during watch");
        if (state == ProbeState.Disabled)
            return;
        if (state != ProbeState.Idle)
            Abort("world loaded during window");
        epoch++;
        epochId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        loadedUtc = DateTimeOffset.UtcNow;
        loaded = true;
        if (!preflightDone)
        {
            preflightDone = true;
            Preflight();
        }
    }

    public void Unloaded()
    {
        loaded = false;
        if (watch != null)
            AbortWatch("world unloaded");
        if (audio != null)
            AbortAudio("world unloaded", "world unloaded");
        if (state != ProbeState.Idle && state != ProbeState.Disabled)
            Abort("world unloaded");
    }

    void Preflight()
    {
        try
        {
            var loadedNames = new HashSet<string>(
                AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name),
                StringComparer.Ordinal
            );
            var presentProduct = ProductAssemblies.Where(loadedNames.Contains).ToArray();
            if (ProductAssemblies.Length > 0 && presentProduct.Length == 0)
            {
                productAbsent = true;
                var absent = ObserveBindings();
                bindings = absent;
                Debug.Log(
                    Tag
                        + "ready; product absent (baseline run): frame windows only, no Harmony patches; identity "
                        + absent.ToString(Formatting.None)
                );
                return;
            }
            if (presentProduct.Length != ProductAssemblies.Length)
            {
                Disable(
                    "product partially loaded: "
                        + string.Join(", ", presentProduct)
                        + " of "
                        + string.Join(", ", ProductAssemblies)
                );
                return;
            }
            string harmonyName;
            try
            {
                harmonyName = ProbeHarmony.Describe();
            }
            catch (Exception e)
            {
                Disable("0Harmony assembly unavailable (" + e.GetType().Name + ": " + e.Message + ")");
                return;
            }
            targets = ProductTargets.All();
            resolvedTargets.Clear();
            missingOptional.Clear();
            var missing = new List<string>();
            foreach (var t in targets)
            {
                try
                {
                    resolvedTargets.Add(t.Resolve());
                }
                catch (Exception e)
                {
                    resolvedTargets.Add(null);
                    if (!t.Required)
                        missingOptional.Add(t.Label);
                    else
                        missing.Add(t.Label + " (" + e.Message + ")");
                }
            }
            if (missing.Count != 0)
            {
                Disable("Harmony target missing: " + string.Join("; ", missing));
                return;
            }
            var present = ObserveBindings();
            bindings = present;
            Debug.Log(
                Tag
                    + "ready; Harmony "
                    + harmonyName
                    + "; "
                    + (targets.Count - missingOptional.Count)
                    + " of "
                    + targets.Count
                    + " targets resolved"
                    + (
                        missingOptional.Count == 0
                            ? ""
                            : "; optional targets missing in this build: " + string.Join(", ", missingOptional)
                    )
                    + "; product "
                    + present.ToString(Formatting.None)
            );
        }
        catch (Exception e)
        {
            Disable("preflight failed: " + e.Message);
        }
    }

    static string Hash(string file)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(file);
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    static Assembly AssemblyNamed(string name)
    {
        var found = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == name).ToArray();
        if (found.Length != 1)
            throw new InvalidOperationException("assembly count " + name + ": " + found.Length);
        return found[0];
    }

    static JArray ObserveBindings()
    {
        var result = new JArray();
        var names = new List<string>(IdentityAssemblies) { typeof(PerformanceObserver).Assembly.GetName().Name };
        foreach (var n in names)
        {
            if (
                ProductAssemblies.Contains(n)
                && !AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == n)
            )
            {
                result.Add(new JObject { ["assembly"] = n, ["absent"] = true });
                continue;
            }
            var a = AssemblyNamed(n);
            if (string.IsNullOrEmpty(a.Location))
                throw new InvalidDataException("assembly without location: " + n);
            result.Add(
                new JObject
                {
                    ["assembly"] = n,
                    ["path"] = a.Location,
                    ["sha256"] = Hash(a.Location),
                }
            );
        }
        return result;
    }

    void VerifyProduct()
    {
        if (bindings == null)
            throw new InvalidOperationException("product identity was not observed");
        var now = ObserveBindings();
        if (!JToken.DeepEquals(now, bindings))
            throw new InvalidDataException("product identity changed since load: " + now.ToString(Formatting.None));
    }

    JObject Identity() =>
        new()
        {
            ["schemaVersion"] = 1,
            ["kind"] = "probe-runtime-identity",
            ["state"] = "active",
            ["processId"] = Process.GetCurrentProcess().Id,
            ["loadId"] = epochId,
            ["loadEpoch"] = epoch,
            ["sourceCommit"] = commit,
            ["product"] = productAbsent ? "absent" : "present",
            ["missingOptionalTargets"] = new JArray(missingOptional),
            ["runtimeBindings"] = bindings?.DeepClone(),
            ["frame"] = Time.frameCount,
            ["utc"] = ProbeFiles.Now(),
        };

    void Update()
    {
        try
        {
            if (watch != null)
                SampleWatch("update");
            if (audio != null)
                SampleAudio();
            long t = Stopwatch.GetTimestamp();
            if (t >= nextWatchPoll)
            {
                nextWatchPoll = t + frequency / 4;
                ServeRequests();
            }
        }
        catch (Exception e)
        {
            AbortWatch(e.ToString());
        }
        try
        {
            long now = Stopwatch.GetTimestamp();
            if (state == ProbeState.Recording)
            {
                long product,
                    ui;
                lock (Gate)
                {
                    product = frameProduct;
                    ui = frameUi;
                    frameProduct = frameUi = 0;
                }
                if (frames.Count < FrameLimit)
                {
                    long gc = GC.CollectionCount(0);
                    bool first = previous == 0;
                    frames.Add([
                        now,
                        Time.frameCount,
                        first ? 0 : now - previous,
                        first ? 0 : gc - previousGc,
                        first ? 0 : product,
                        first ? 0 : ui,
                    ]);
                    measurement?.TakeFrame();
                    counters?.TakeFrame();
                    previousGc = gc;
                }
                else
                {
                    droppedFrames++;
                }
                previous = now;
                if (now >= deadline)
                {
                    StopCapture();
                    if (!loaded)
                        throw new InvalidOperationException("world absent at window end");
                    VerifyProduct();
                    Finish(Outcome.Complete, Identity());
                }
                return;
            }
            if (now < nextPoll)
                return;
            nextPoll = now + frequency / 4;
            if (state == ProbeState.Idle && loaded)
                CheckRequest();
            else if (state == ProbeState.Disabled)
                RejectPending();
        }
        catch (Exception e)
        {
            Abort(e.ToString());
        }
    }

    void OnDestroy() => StopCapture();

    void LateUpdate()
    {
        try
        {
            if (watch != null)
                SampleWatch("late");
        }
        catch (Exception e)
        {
            AbortWatch(e.ToString());
        }
    }

    void ServeRequests()
    {
        Serve(WatchRequests, ref lastWatchUtc, HandleWatch);
        Serve(AudioRequests, ref lastAudioUtc, HandleAudio);
        Serve(GeometryRequests, ref lastGeometryUtc, HandleGeometry);
        Serve(UiStyleRequests, ref lastUiStyleUtc, UiStyleRoot, HandleUiStyle);
        Serve(HandlersRequests, ref lastHandlersUtc, EventHandlers.Targets, HandleHandlers);
        Serve(TrackMarkerRequests, ref lastTrackMarkerUtc, TrackMarkerQuery, HandleTrackMarker);
        Serve(MilePostRequests, ref lastMilePostUtc, MilePostQuery, HandleMilePost);
        Serve(PassengerStopsRequests, ref lastPassengerStopsUtc, PassengerStopsQuery, HandlePassengerStops);
        Serve(CountersRequests, ref lastCountersUtc, HandleCounters);
    }

    void Serve(RequestKind kind, ref DateTimeOffset last, Action<ProbeRequest> handle) =>
        Serve(kind, ref last, _ => true, (r, _) => handle(r));

    void Serve<T>(RequestKind kind, ref DateTimeOffset last, Func<JObject, T> parse, Action<ProbeRequest, T> handle)
    {
        if (dir is not { } folder)
            return;
        IEnumerable<string> files = Directory.GetFiles(folder, kind.Prefix + "-*.request.json");
        if (kind.StopFields != null)
            files = files.Concat(Directory.GetFiles(folder, kind.Prefix + "-*.stop.json"));
        foreach (
            var f in files.OrderBy(x => File.GetCreationTimeUtc(x)).ThenBy(x => x, StringComparer.Ordinal).ToArray()
        )
        {
            ServeFile(kind, ref last, folder, f, parse, handle);
        }
    }

    void ServeFile<T>(
        RequestKind kind,
        ref DateTimeOffset last,
        string folder,
        string file,
        Func<JObject, T> parse,
        Action<ProbeRequest, T> handle
    )
    {
        bool stop = kind.StopFields != null && file.EndsWith(".stop.json", StringComparison.Ordinal);
        string? id = null;
        try
        {
            var created = File.GetCreationTimeUtc(file);
            JObject q;
            try
            {
                q = ProbeFiles.ReadRequest(file);
                id = (string?)q["id"];
            }
            finally
            {
                File.Delete(file);
            }
            if (state == ProbeState.Disabled)
                throw new InvalidOperationException("probe disabled: " + disabledReason);
            var fields = stop && kind.StopFields is { } stopFields ? stopFields : kind.Fields;
            if (!q.Properties().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(fields))
                throw new InvalidDataException(
                    kind.Noun + " request fields must be exactly " + string.Join(", ", fields)
                );
            var valid = ProbeFiles.ValidId(id);
            if (
                q["schemaVersion"] is not { Type: JTokenType.Integer } version
                || (int)version != 1
                || valid == null
                || Path.GetFileName(file) != kind.Prefix + "-" + valid + (stop ? ".stop.json" : ".request.json")
                || (kind.StopFields != null && (string?)q["action"] != (stop ? "stop" : "start"))
                || !kind.PhaseValid(q)
                || !ProbeFiles.Issued(q, out var issued)
                || Math.Abs((DateTimeOffset.UtcNow - issued).TotalSeconds) > 5
            )
                throw new InvalidDataException("invalid or stale " + kind.Noun + " request");
            var body = parse(q);
            if (!loaded || issued < loadedUtc || created < loadedUtc.UtcDateTime)
                throw new InvalidOperationException(RejectedPredating);
            if (!stop)
            {
                if (
                    issued <= last
                    || (kind.StopFields != null && File.Exists(kind.PathOf(folder, valid, ".started.json")))
                    || File.Exists(kind.ResultPath(folder, valid))
                )
                    throw new InvalidDataException("replayed " + kind.Noun + " request");
                if (kind.StopFields == null)
                    last = issued;
            }
            handle(new ProbeRequest(valid, q, stop), body);
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch (Exception cleanup)
            {
                Debug.LogError(cleanup);
            }
            Debug.LogError(Tag + kind.Noun + " request " + (id ?? Path.GetFileName(file)) + " rejected: " + ex.Message);
            if (ProbeFiles.ValidId(id) is { } rejected)
            {
                var answer = kind.PathOf(folder, rejected, stop ? ".stop-rejected.json" : ".result.json");
                if (!File.Exists(answer))
                {
                    try
                    {
                        ProbeFiles.WriteNew(
                            answer,
                            new JObject
                            {
                                ["schemaVersion"] = 1,
                                ["status"] = "rejected",
                                ["error"] = ex.Message,
                            }
                        );
                    }
                    catch (Exception report)
                    {
                        Debug.LogError(report);
                    }
                }
            }
        }
    }

    void RejectPending()
    {
        if (dir is not { } folder)
            return;
        foreach (string f in Directory.GetFiles(folder, "Performance-*.request.json"))
        {
            string? id = null;
            try
            {
                id = (string?)ProbeFiles.ReadRequest(f)["id"];
            }
            catch (Exception) { }
            try
            {
                File.Delete(f);
            }
            catch (Exception e)
            {
                Debug.LogError(e);
            }
            if (ProbeFiles.ValidId(id) is { } valid && !File.Exists(ResultPath(folder, valid)))
            {
                try
                {
                    ProbeFiles.WriteNew(
                        ResultPath(folder, valid),
                        new JObject { ["status"] = "rejected", ["error"] = "probe disabled: " + disabledReason }
                    );
                }
                catch (Exception e)
                {
                    Debug.LogError(e);
                }
            }
        }
    }

    void CheckRequest()
    {
        var folder = Folder;
        var files = Directory.GetFiles(folder, "Performance-*.request.json");
        if (files.Length == 0)
            return;
        foreach (string f in files)
        {
            string? id = null;
            try
            {
                var created = File.GetCreationTimeUtc(f);
                var q = ProbeFiles.ReadRequest(f);
                id = (string?)q["id"];
                File.Delete(f);
                if (files.Length != 1)
                    throw new InvalidDataException("overlapping requests");
                bool limitOff = q.ContainsKey("frameLimit");
                if (
                    !q.Properties()
                        .Select(x => x.Name)
                        .Except(OptionalWindowFields)
                        .OrderBy(x => x, StringComparer.Ordinal)
                        .SequenceEqual(WindowFields)
                )
                    throw new InvalidDataException("request fields");
                if (limitOff && (string?)q["frameLimit"] != "off")
                    throw new InvalidDataException("frameLimit must be off, or absent to keep the game's limit");
                var counterNames = FrameCounters.Names(q);
                int duration = (int)ProbeFiles.Required(q, "durationSeconds");
                string? phase = (string?)q["phase"],
                    mode = (string?)q["mode"];
                var valid = ProbeFiles.ValidId(id);
                if (
                    (int)ProbeFiles.Required(q, "schemaVersion") != 1
                    || valid == null
                    || Path.GetFileName(f) != "Performance-" + valid + ".request.json"
                    || !ProbeFiles.PhasePattern.IsMatch(phase ?? "")
                    || (mode != "frames" && mode != "timed")
                    || duration < 1
                    || duration > WindowSecondsLimit
                    || !ProbeFiles.Issued(q, out var issued)
                    || Math.Abs((DateTimeOffset.UtcNow - issued).TotalSeconds) > 5
                    || issued < loadedUtc
                    || created < loadedUtc.UtcDateTime
                    || issued <= lastEndUtc
                    || File.Exists(ResultPath(folder, valid))
                )
                    throw new InvalidDataException("invalid, stale, or replayed request");
                if (unpatchFailed)
                    throw new InvalidOperationException("prior unpatch failure; restart required");
                bool timed = mode == "timed";
                if (timed && productAbsent)
                {
                    throw new InvalidOperationException(
                        "product absent (baseline run): timed windows patch the product and are unavailable; use mode frames"
                    );
                }
                VerifyProduct();
                request = q;
                frames.Clear();
                calls.Clear();
                totals.Clear();
                errors.Clear();
                droppedFrames = droppedCalls = captureErrors = omittedCalls = 0;
                initial = null;
                start = 0;
                startUtc = null;
                BeginWindow(timed, duration, limitOff, counterNames);
                return;
            }
            catch (Exception ex)
            {
                try
                {
                    if (File.Exists(f))
                        File.Delete(f);
                }
                catch (Exception cleanup)
                {
                    Debug.LogError(cleanup);
                }
                if (ProbeFiles.ValidId(id) is { } rejected)
                {
                    try
                    {
                        ProbeFiles.WriteNew(
                            ResultPath(folder, rejected),
                            new JObject { ["status"] = "rejected", ["error"] = ex.ToString() }
                        );
                    }
                    catch (Exception report)
                    {
                        Debug.LogError(report);
                    }
                }
                else
                {
                    Debug.LogError(ex);
                }
                request = null;
                state = state == ProbeState.Disabled ? ProbeState.Disabled : ProbeState.Idle;
            }
        }
    }

    static string ResultPath(string folder, string id) => Path.Combine(folder, "Performance-" + id + ".result.json");

    void BeginWindow(bool timed, int durationSeconds, bool limitOff, IReadOnlyList<string>? counterNames)
    {
        if (!loaded)
            throw new InvalidOperationException("world absent");
        initial = Identity();
        measurement = null;
        counters = null;
        try
        {
            if (limitOff)
                measurement = FrameMeasurement.Start(FrameLimit);
            if (counterNames != null)
                counters = FrameCounters.Start(counterNames, durationSeconds, FrameLimit);
            if (timed)
                InstallPatches();
        }
        catch
        {
            StopCapture();
            throw;
        }
        start = Stopwatch.GetTimestamp();
        startUtc = ProbeFiles.Now();
        previous = 0;
        deadline = start + (long)durationSeconds * frequency;
        state = ProbeState.Recording;
    }

    void InstallPatches()
    {
        if (resolvedTargets.Count != targets.Count)
            throw new InvalidOperationException("patch targets were not resolved");
        var created = ProbeHarmony.Create("crankyant.gametest.performance.probe");
        harmony = created;
        uiMethods.Clear();
        depth = 0;
        lock (Gate)
            frameProduct = frameUi = 0;
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (resolvedTargets[i] is not { } m)
                    continue;
                var t = targets[i];
                try
                {
                    ProbeHarmony.Patch(created, m.Method, m.Iterator);
                    if (t.Ui)
                        uiMethods.Add(m.Method);
                }
                catch (Exception e) when (t.Ui || !t.Required)
                {
                    errors.Add("Patch skipped for " + t.Label + ": " + e.Message);
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException("Patch failed for " + t.Label + ": " + e.Message, e);
                }
            }
            lock (Gate)
                active = this;
        }
        catch
        {
            StopPatches();
            throw;
        }
    }

    void StopCapture()
    {
        StopPatches();
        try
        {
            measurement?.Stop();
        }
        catch (Exception e)
        {
            captureErrors++;
            errors.Add("Frame limit not restored: " + e);
        }
        try
        {
            counters?.Stop();
        }
        catch (Exception e)
        {
            captureErrors++;
            errors.Add("Frame loop not restored: " + e);
        }
    }

    void StopPatches()
    {
        lock (Gate)
            active = null;
        var current = harmony;
        harmony = null;
        if (current == null)
            return;
        try
        {
            ProbeHarmony.UnpatchAll(current);
        }
        catch (Exception e)
        {
            unpatchFailed = true;
            errors.Add("Unpatch failed: " + e);
        }
    }

    internal static void Prefix(out long __state)
    {
        if (++depth < DepthLimit)
            (nested ??= new long[DepthLimit])[depth] = 0;
        __state = Stopwatch.GetTimestamp();
    }

    internal static Exception? Finalizer(Exception? __exception, MethodBase __originalMethod, long __state)
    {
        Record(__originalMethod, __state, null, __exception);
        return __exception;
    }

    internal static Exception? IteratorFinalizer(
        Exception? __exception,
        MethodBase __originalMethod,
        long __state,
        bool __result
    )
    {
        Record(__originalMethod, __state, __result, __exception);
        return __exception;
    }

    static void Record(MethodBase m, long started, bool? result, Exception? error)
    {
        PerformanceObserver? p = null;
        try
        {
            long end = Stopwatch.GetTimestamp();
            long self = end - started;
            if (nested is { } inner && depth > 0 && depth < DepthLimit)
            {
                self -= inner[depth];
                inner[depth - 1] += end - started;
            }
            bool outer = --depth <= 0;
            if (depth < 0)
                depth = 0;
            lock (Gate)
            {
                p = active;
                if (p == null)
                    return;
                long duration = end - started;
                if (outer)
                {
                    if (p.uiMethods.Contains(m))
                        p.frameUi += duration;
                    else
                        p.frameProduct += duration;
                }
                if (!p.totals.TryGetValue(m, out var t))
                    p.totals[m] = t = new Totals(WindowSecondsLimit + 1);
                t.count++;
                t.total += duration;
                t.self += self;
                long second = Math.Max(0, Math.Min(WindowSecondsLimit, (started - p.start) / p.frequency));
                var row = t.perSecond[second] ??= new long[3];
                row[0]++;
                row[1] += duration;
                row[2] += self;
                if (duration > t.max)
                {
                    t.max = duration;
                    t.maxFrame = Time.frameCount;
                }
                if (error != null)
                    t.threw++;
                if (p.calls.Count >= CallLimit)
                {
                    p.omittedCalls++;
                    return;
                }
                p.calls.Add(
                    new Call(
                        m.DeclaringType.FullName + "." + m.Name,
                        started,
                        end - started,
                        Time.frameCount,
                        Environment.CurrentManagedThreadId,
                        result,
                        error?.ToString()
                    )
                );
            }
        }
        catch (Exception)
        {
            if (p != null)
                System.Threading.Interlocked.Increment(ref p.captureErrors);
        }
    }

    void Abort(string error)
    {
        StopCapture();
        if (request != null)
        {
            errors.Add(error);
            try
            {
                Finish(Outcome.Incomplete, null);
            }
            catch (Exception e)
            {
                Debug.LogError(e);
                request = null;
                state = ProbeState.Idle;
            }
        }
        else
        {
            Debug.LogError(Tag + error);
            if (state != ProbeState.Disabled)
                state = ProbeState.Idle;
        }
    }

    void Finish(Outcome status, JObject? final)
    {
        var finished = request ?? throw new InvalidOperationException("no window is recording");
        lastEndUtc = DateTimeOffset.UtcNow;
        StopCapture();
        if (droppedFrames != 0 || droppedCalls != 0 || captureErrors != 0 || unpatchFailed)
            status = Outcome.Incomplete;
        var fs = new JArray();
        foreach (var f in frames)
            fs.Add(new JArray(f));
        var ms = new JArray();
        foreach (var t in totals.OrderByDescending(x => x.Value.count))
        {
            ms.Add(
                new JObject
                {
                    ["method"] = t.Key.DeclaringType.FullName + "." + t.Key.Name,
                    ["calls"] = t.Value.count,
                    ["totalTicks"] = t.Value.total,
                    ["selfTicks"] = t.Value.self,
                    ["maxTicks"] = t.Value.max,
                    ["maxFrame"] = t.Value.maxFrame,
                    ["threw"] = t.Value.threw,
                    ["perSecondColumns"] = new JArray("second", "calls", "totalTicks", "selfTicks"),
                    ["perSecond"] = new JArray(
                        t.Value.perSecond.Select((row, second) => (row, second))
                            .Where(x => x.row != null)
                            .Select(x => new JArray(new long[] { x.second }.Concat(x.row ?? [])))
                    ),
                }
            );
        }
        var cs = new JArray();
        foreach (var c in calls)
        {
            cs.Add(
                new JObject
                {
                    ["method"] = c.method,
                    ["startTicks"] = c.start,
                    ["durationTicks"] = c.duration,
                    ["frame"] = c.frame,
                    ["thread"] = c.thread,
                    ["moveNextResult"] = c.result,
                    ["error"] = c.error,
                }
            );
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = status.Text(),
            ["request"] = finished.DeepClone(),
            ["utc"] = ProbeFiles.Now(),
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["frequency"] = frequency,
            ["startTicks"] = start,
            ["startUtc"] = startUtc,
            ["frames"] = fs,
            ["calls"] = cs,
            ["methods"] = ms,
            ["omittedCallRecords"] = omittedCalls,
            ["droppedFrames"] = droppedFrames,
            ["droppedCalls"] = droppedCalls,
            ["captureErrors"] = captureErrors,
            ["initialChallenge"] = initial,
            ["finalChallenge"] = final,
            ["errors"] = new JArray(errors),
        };
        if (measurement != null)
            result["measurement"] = measurement.ToJson();
        if (counters != null)
            result["counters"] = counters.ToJson();
        var id = ProbeFiles.ValidId((string?)finished["id"])
            ?? throw new InvalidDataException("the window request has no valid id");
        ProbeFiles.WriteNew(ResultPath(Folder, id), result);
        measurement = null;
        counters = null;
        request = null;
        state = ProbeState.Idle;
    }

    void HandleCounters(ProbeRequest r) =>
        ProbeFiles.WriteNew(
            CountersRequests.ResultPath(Folder, r.Id),
            new JObject
            {
                ["schemaVersion"] = 1,
                ["status"] = Outcome.Complete.Text(),
                ["utc"] = ProbeFiles.Now(),
                ["counters"] = FrameCounters.Available(),
            }
        );

    void HandleWatch(ProbeRequest r)
    {
        if (r.Stop)
        {
            var current = watch;
            if (current == null || current.id != r.Id)
                throw new InvalidOperationException(
                    "no active watch " + r.Id + (current == null ? "" : " (active: " + current.id + ")")
                );
            FinishWatch(Outcomes.When(current.errors.Count == 0));
            return;
        }
        if (watch != null)
            throw new InvalidOperationException("watch " + watch.id + " is already active; stop it first");
        VerifyProduct();
        string? scene = (string?)r.Body["scene"],
            path = (string?)r.Body["path"];
        var target = ResolveScenePath(scene, path);
        var w = new Watch(r.Id, scene, path, target, (JObject)r.Body.DeepClone(), Identity);
        ProbeFiles.WriteNew(
            WatchRequests.PathOf(Folder, r.Id, ".started.json"),
            new JObject
            {
                ["schemaVersion"] = 1,
                ["status"] = "watching",
                ["request"] = w.request.DeepClone(),
                ["scene"] = scene,
                ["path"] = path,
                ["instanceId"] = target.GetInstanceID(),
                ["startFrame"] = w.startFrame,
                ["startUtc"] = w.startUtc,
                ["initialState"] = w.initialState.DeepClone(),
                ["initialIdentity"] = w.initialIdentity.DeepClone(),
            }
        );
        watch = w;
        Debug.Log(
            Tag + "watch " + r.Id + " started on " + scene + ":" + path + " " + w.initialState.ToString(Formatting.None)
        );
    }

    static JObject ActiveState(GameObject g) =>
        new() { ["activeSelf"] = g.activeSelf, ["activeInHierarchy"] = g.activeInHierarchy };

    void SampleWatch(string phase)
    {
        var w = watch;
        if (w == null)
            return;
        int frame = Time.frameCount;
        if (frame != w.lastFrame)
        {
            w.frames++;
            w.lastFrame = frame;
        }
        var target = w.target;
        if (target == null)
        {
            AddTransition(w, phase, frame, null, null);
            w.errors.Add("watched object destroyed at frame " + frame);
            FinishWatch(Outcome.Incomplete);
            return;
        }
        bool self = target.activeSelf,
            hierarchy = target.activeInHierarchy;
        if (self != w.self || hierarchy != w.hierarchy)
        {
            AddTransition(w, phase, frame, self, hierarchy);
            w.self = self;
            w.hierarchy = hierarchy;
        }
    }

    static void AddTransition(Watch w, string phase, int frame, bool? self, bool? hierarchy)
    {
        if (w.transitions.Count >= TransitionLimit)
        {
            w.dropped++;
            return;
        }
        w.transitions.Add(
            new JObject
            {
                ["frame"] = frame,
                ["utc"] = ProbeFiles.Now(),
                ["phase"] = phase,
                ["activeSelf"] = self,
                ["activeInHierarchy"] = hierarchy,
                ["previousActiveSelf"] = w.self,
                ["previousActiveInHierarchy"] = w.hierarchy,
                ["destroyed"] = self == null,
            }
        );
    }

    void AbortWatch(string error)
    {
        var current = watch;
        if (current == null)
        {
            Debug.LogError(Tag + error);
            return;
        }
        current.errors.Add(error);
        try
        {
            FinishWatch(Outcome.Incomplete);
        }
        catch (Exception e)
        {
            Debug.LogError(e);
            watch = null;
        }
    }

    void FinishWatch(Outcome status)
    {
        var w = watch;
        if (w == null)
            return;
        watch = null;
        lastWatchUtc = DateTimeOffset.UtcNow;
        JObject? final = null;
        if (status == Outcome.Complete)
        {
            try
            {
                if (!loaded)
                    throw new InvalidOperationException("world absent at watch end");
                VerifyProduct();
                final = Identity();
            }
            catch (Exception e)
            {
                w.errors.Add(e.Message);
                status = Outcome.Incomplete;
            }
        }
        if (w.dropped != 0)
            status = Outcome.Incomplete;
        var target = w.target;
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = status.Text(),
            ["request"] = w.request,
            ["scene"] = w.scene,
            ["path"] = w.path,
            ["utc"] = ProbeFiles.Now(),
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["startFrame"] = w.startFrame,
            ["startUtc"] = w.startUtc,
            ["endFrame"] = Time.frameCount,
            ["framesWatched"] = w.frames,
            ["samplePoints"] = new JArray(SamplePoints),
            ["initialState"] = w.initialState,
            ["finalState"] = target != null ? ActiveState(target) : null,
            ["transitions"] = w.transitions,
            ["droppedTransitions"] = w.dropped,
            ["initialIdentity"] = w.initialIdentity,
            ["finalIdentity"] = final,
            ["errors"] = new JArray(w.errors),
        };
        ProbeFiles.WriteNew(WatchRequests.ResultPath(Folder, w.id), result);
        Debug.Log(
            Tag
                + "watch "
                + w.id
                + " "
                + status.Text()
                + "; "
                + w.frames
                + " frames, "
                + w.transitions.Count
                + " transitions"
        );
    }

    void HandleAudio(ProbeRequest r)
    {
        if (r.Stop)
        {
            if (audio == null || audio.id != r.Id)
            {
                throw new InvalidOperationException(
                    "no active audio capture " + r.Id + (audio == null ? "" : " (active: " + audio.id + ")")
                );
            }
            FinishAudio(Outcome.Complete, "stop request");
            return;
        }
        if (audio != null)
            throw new InvalidOperationException("audio capture " + audio.id + " is already active; stop it first");
        VerifyProduct();
        double interval = (double)ProbeFiles.Required(r.Body, "intervalSeconds");
        double maxSeconds = (double)ProbeFiles.Required(r.Body, "maxSeconds");
        if (!(interval >= 0.05 && interval <= 1.0))
            throw new InvalidDataException("intervalSeconds must be between 0.05 and 1");
        if (!(maxSeconds >= 5 && maxSeconds <= 600))
            throw new InvalidDataException("maxSeconds must be between 5 and 600");
        string? scene = (string?)r.Body["scene"],
            path = (string?)r.Body["path"];
        var target = ResolveScenePath(scene, path);
        var controller = target
            .GetComponents<Component>()
            .FirstOrDefault(c => c != null && c.GetType().FullName == "Track.Crossings.GradeCrossingController");
        if (controller == null)
            throw new InvalidOperationException("'" + path + "' has no Track.Crossings.GradeCrossingController");
        var folder = Folder;
        var samplesPath = AudioRequests.PathOf(folder, r.Id, ".samples.jsonl");
        var capture = new AudioCapture(
            r.Id,
            scene,
            path,
            target,
            controller,
            interval,
            maxSeconds,
            r.Body,
            Identity,
            () =>
                new StreamWriter(
                    new FileStream(samplesPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                    new UTF8Encoding(false)
                )
        );
        try
        {
            ProbeFiles.WriteNew(
                AudioRequests.PathOf(folder, r.Id, ".started.json"),
                new JObject
                {
                    ["schemaVersion"] = 1,
                    ["status"] = "capturing",
                    ["request"] = capture.request.DeepClone(),
                    ["scene"] = scene,
                    ["path"] = path,
                    ["controllerPath"] = capture.controllerPath,
                    ["instanceId"] = target.GetInstanceID(),
                    ["startFrame"] = capture.startFrame,
                    ["startUtc"] = capture.startUtc,
                    ["samplesFile"] = capture.samplesFile,
                    ["initialIdentity"] = capture.initialIdentity.DeepClone(),
                }
            );
        }
        catch (Exception)
        {
            capture.writer.Dispose();
            try
            {
                File.Delete(samplesPath);
            }
            catch (Exception cleanup)
            {
                Debug.LogError(cleanup);
            }
            throw;
        }
        audio = capture;
        nextAudioTicks = 0;
        audioEndTicks = capture.startTicks + (long)(maxSeconds * frequency);
        Debug.Log(
            Tag
                + "audio "
                + r.Id
                + " capturing "
                + scene
                + ":"
                + path
                + " every "
                + interval
                + " s, max "
                + maxSeconds
                + " s"
        );
    }

    void SampleAudio()
    {
        try
        {
            var a = audio;
            if (a == null)
                return;
            long now = Stopwatch.GetTimestamp();
            if (now >= audioEndTicks)
            {
                FinishAudio(Outcome.Complete, "max duration");
                return;
            }
            if (now < nextAudioTicks)
                return;
            nextAudioTicks = now + (long)(a.interval * frequency);
            var target = a.target;
            if (target == null)
            {
                a.errors.Add("controller destroyed at frame " + Time.frameCount);
                FinishAudio(Outcome.Incomplete, "controller destroyed");
                return;
            }
            if (a.samples >= AudioSampleLimit)
            {
                a.errors.Add("sample limit " + AudioSampleLimit + " reached");
                FinishAudio(Outcome.Incomplete, "sample limit");
                return;
            }
            var sources = new JArray();
            foreach (var s in target.GetComponentsInChildren<AudioSource>(true))
            {
                if (s == null)
                    continue;
                var clip = s.clip;
                sources.Add(
                    new JObject
                    {
                        ["id"] = s.GetInstanceID(),
                        ["path"] = FullPath(s.transform),
                        ["isPlaying"] = s.isPlaying,
                        ["time"] = s.time,
                        ["volume"] = s.volume,
                        ["clip"] = clip == null ? null : clip.name,
                        ["pos"] = V(s.transform.position),
                    }
                );
            }
            var row = new JObject
            {
                ["t"] = Math.Round((now - a.startTicks) / (double)frequency, 3),
                ["utc"] = ProbeFiles.Now(),
                ["frame"] = Time.frameCount,
                ["signalBell"] = ReadMember(a.controller, "SignalBell") as bool?,
                ["keyBell"] = ReadMember(a.controller, "KeyBell") as string,
                ["sources"] = sources,
            };
            a.writer.WriteLine(row.ToString(Formatting.None));
            a.writer.Flush();
            a.samples++;
        }
        catch (Exception e)
        {
            AbortAudio(e.ToString(), "error");
        }
    }

    static object? ReadMember(Component c, string name)
    {
        if (c == null)
            return null;
        var t = c.GetType();
        var p = t.GetProperty(name, Flags);
        if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
            return p.GetValue(c, null);
        var f = t.GetField(name, Flags);
        return f?.GetValue(c);
    }

    void AbortAudio(string error, string reason)
    {
        var current = audio;
        if (current == null)
        {
            Debug.LogError(Tag + error);
            return;
        }
        current.errors.Add(error);
        try
        {
            FinishAudio(Outcome.Incomplete, reason);
        }
        catch (Exception e)
        {
            Debug.LogError(e);
            audio = null;
        }
    }

    void FinishAudio(Outcome status, string reason)
    {
        var a = audio;
        if (a == null)
            return;
        audio = null;
        lastAudioUtc = DateTimeOffset.UtcNow;
        try
        {
            a.writer.Dispose();
        }
        catch (Exception e)
        {
            a.errors.Add("samples file: " + e.Message);
            status = Outcome.Incomplete;
        }
        JObject? final = null;
        if (status == Outcome.Complete)
        {
            try
            {
                if (!loaded)
                    throw new InvalidOperationException("world absent at capture end");
                VerifyProduct();
                final = Identity();
            }
            catch (Exception e)
            {
                a.errors.Add(e.Message);
                status = Outcome.Incomplete;
            }
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = status.Text(),
            ["endReason"] = reason,
            ["request"] = a.request,
            ["scene"] = a.scene,
            ["path"] = a.path,
            ["controllerPath"] = a.controllerPath,
            ["utc"] = ProbeFiles.Now(),
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["startFrame"] = a.startFrame,
            ["startUtc"] = a.startUtc,
            ["endFrame"] = Time.frameCount,
            ["intervalSeconds"] = a.interval,
            ["maxSeconds"] = a.maxSeconds,
            ["samples"] = a.samples,
            ["samplesFile"] = a.samplesFile,
            ["initialIdentity"] = a.initialIdentity,
            ["finalIdentity"] = final,
            ["errors"] = new JArray(a.errors),
        };
        ProbeFiles.WriteNew(AudioRequests.ResultPath(Folder, a.id), result);
        Debug.Log(Tag + "audio " + a.id + " " + status.Text() + " (" + reason + "); " + a.samples + " samples");
    }

    void HandleGeometry(ProbeRequest r)
    {
        VerifyProduct();
        var q = r.Body;
        string? scene = (string?)q["scene"],
            path = (string?)q["path"];
        var target = ResolveScenePath(scene, path);
        var problems = new List<string>();
        var nodes = new JArray();
        bool truncated = false;
        var roots = new List<Transform> { target.transform };
        var culling = new JArray();
        foreach (var c in target.GetComponents<Component>())
        {
            if (c == null)
                continue;
            var builder = SceneReads.BaseNamed(c.GetType(), GeometryCapture.CurveBuilderType);
            if (builder == null)
                continue;
            culling.Add(GeometryCapture.CullingOf(c, builder, problems));
            var container = GetField(builder, "meshContainer").GetValue(c) as Transform;
            if (container != null && !IsUnder(container, target.transform) && !roots.Contains(container))
                roots.Add(container);
        }
        foreach (var root in roots)
            GeometryCapture.Collect(root, nodes, ref truncated);
        if (truncated)
            problems.Add("node limit " + GeometryCapture.NodeLimit + " reached; snapshot truncated");
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcomes.When(problems.Count == 0).Text(),
            ["request"] = q.DeepClone(),
            ["scene"] = scene,
            ["path"] = path,
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["object"] = FullPath(target.transform),
            ["childCount"] = target.transform.childCount,
            ["nodeCount"] = nodes.Count,
            ["truncated"] = truncated,
            ["nodes"] = nodes,
            ["culling"] = culling,
            ["identity"] = Identity(),
            ["errors"] = new JArray(problems),
        };
        ProbeFiles.WriteNew(GeometryRequests.ResultPath(Folder, r.Id), result);
        Debug.Log(
            Tag
                + "geometry "
                + r.Id
                + " ("
                + (string?)q["phase"]
                + ") "
                + scene
                + ":"
                + path
                + "; "
                + nodes.Count
                + " nodes, "
                + culling.Count
                + " curve-mesh builders"
        );
    }

    static string UiStyleRoot(JObject q)
    {
        var root = q["root"]?.Type == JTokenType.String ? (string?)q["root"] : null;
        if (root == null || root.Length == 0 || root.Split('/').Any(string.IsNullOrEmpty))
            throw new InvalidDataException("root must be non-empty names separated by '/': '" + root + "'");
        return root;
    }

    void HandleUiStyle(ProbeRequest r, string root)
    {
        VerifyProduct();
        var problems = new List<string>();
        var (capture, nodeCount) = UiStyleCapture.Capture(root, problems);
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcomes.When(problems.Count == 0).Text(),
            ["request"] = r.Body.DeepClone(),
            ["root"] = root,
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
        };
        foreach (var p in capture.Properties())
            result[p.Name] = p.Value;
        result["identity"] = Identity();
        result["errors"] = new JArray(problems);
        ProbeFiles.WriteNew(UiStyleRequests.ResultPath(Folder, r.Id), result);
        Debug.Log(
            Tag + "ui style " + r.Id + " (" + (string?)r.Body["phase"] + ") " + root + "; " + nodeCount + " nodes"
        );
    }

    void HandleHandlers(ProbeRequest r, IReadOnlyList<HandlerTarget> handlerTargets)
    {
        VerifyProduct();
        var rows = new JArray();
        int failedTargets = 0;
        foreach (var t in handlerTargets)
        {
            var row = EventHandlers.Read(t);
            if (row["error"] != null)
                failedTargets++;
            rows.Add(row);
        }
        var phase = (string?)r.Body["phase"];
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcomes.When(failedTargets == 0).Text(),
            ["request"] = r.Body.DeepClone(),
            ["phase"] = phase,
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["targets"] = rows,
            ["failedTargets"] = failedTargets,
            ["identity"] = Identity(),
        };
        ProbeFiles.WriteNew(HandlersRequests.ResultPath(Folder, r.Id), result);
        var summary = rows.Select(row =>
            (string?)row["label"]
            + ": "
            + (row["error"] != null ? "error" : EventHandlers.PatcherCount(row) + " patcher")
        );
        Debug.Log(Tag + "handlers " + r.Id + " (" + phase + ") " + string.Join("; ", summary));
    }

    static (string? Marker, string? Scene, string? Path) TrackMarkerQuery(JObject q)
    {
        var marker = ProbeFiles.OptionalString(q, "marker", 64);
        var scene = ProbeFiles.OptionalString(q, "scene", 300);
        var path = ProbeFiles.OptionalString(q, "path", 300);
        if (marker != null ? (scene != null || path != null) : (scene == null || path == null))
            throw new InvalidDataException("give either marker, or scene and path");
        if (marker != null && !MarkerIdPattern.IsMatch(marker))
            throw new InvalidDataException("marker must be 1 to 64 of A-Z, a-z, 0-9, '_', '.' or '-'");
        return (marker, scene, path);
    }

    void HandleTrackMarker(ProbeRequest r, (string? Marker, string? Scene, string? Path) query)
    {
        VerifyProduct();
        JObject? source = null;
        Component? sourceComponent = null;
        string markerId;
        if (query.Marker is { } given)
        {
            markerId = given;
        }
        else
        {
            var go = ResolveScenePath(query.Scene, query.Path);
            var markerType = TypeNamed("Track.TrackMarker");
            var found = go.GetComponents<Component>().Where(c => c != null && markerType.IsInstanceOfType(c)).ToArray();
            if (found.Length != 1)
            {
                throw new InvalidOperationException(
                    "TrackMarker on "
                        + query.Scene
                        + ":"
                        + query.Path
                        + ": "
                        + found.Length
                        + " found (exactly one required)"
                );
            }
            var component = found[0];
            sourceComponent = component;
            var read = MemberValue(component, "id") as string;
            if (read == null || !MarkerIdPattern.IsMatch(read))
                throw new InvalidDataException("TrackMarker.id is not a usable marker id: '" + read + "'");
            markerId = read;
            source = new JObject
            {
                ["scene"] = query.Scene,
                ["path"] = query.Path,
                ["gameObjectPath"] = FullPath(go.transform),
                ["instanceId"] = component.GetInstanceID(),
                ["id"] = markerId,
            };
        }
        var graph = Chain(TypeNamed("Track.Graph"), null, "Shared");
        var table =
            MemberValue(graph, "_namedLocationsBySegmentId") as IDictionary
            ?? throw new MissingFieldException("Track.Graph", "_namedLocationsBySegmentId");
        var rows = new JArray();
        foreach (DictionaryEntry segment in table)
        {
            if (segment.Value is not IDictionary inner || !inner.Contains(markerId))
                continue;
            rows.Add(RegistrationRow((string)segment.Key, inner[markerId], sourceComponent));
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcome.Complete.Text(),
            ["request"] = r.Body.DeepClone(),
            ["phase"] = query.Marker != null ? "marker" : "scene",
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["markerId"] = markerId,
            ["source"] = source,
            ["registrationCount"] = rows.Count,
            ["registrations"] = rows,
            ["identity"] = Identity(),
        };
        ProbeFiles.WriteNew(TrackMarkerRequests.ResultPath(Folder, r.Id), result);
        Debug.Log(Tag + "track marker " + r.Id + " (" + markerId + "): " + rows.Count + " registrations");
    }

    static JObject RegistrationRow(string segmentKey, object? namedLocation, Component? source)
    {
        var loc = MemberValue(namedLocation, "Location");
        var segment = MemberValue(loc, "segment");
        var obj = MemberValue(namedLocation, "ObjectValue");
        var row = new JObject
        {
            ["segmentId"] = segmentKey,
            ["id"] = (string?)MemberValue(namedLocation, "Id"),
            ["end"] = Value(loc, "end").ToString(),
            ["distance"] = (double)(float)Value(loc, "distance"),
            ["intValue"] = (int)Value(namedLocation, "IntValue"),
        };
        row["segmentIdMatches"] = segment != null && (string?)MemberValue(segment, "id") == segmentKey;
        row["objectType"] = obj?.GetType().FullName;
        if (obj is UnityEngine.Object u)
        {
            row["objectAlive"] = u != null;
            if (u != null)
            {
                row["objectInstanceId"] = u.GetInstanceID();
                if (u is Component c)
                    row["objectPath"] = FullPath(c.transform);
            }
        }
        else
        {
            row["objectAlive"] = obj != null;
        }
        if (source != null)
            row["sameAsSource"] = ReferenceEquals(obj, source);
        return row;
    }

    static (string Prefix, string? Scene, string? Path, bool CallOrigin) MilePostQuery(JObject q)
    {
        var prefix = ProbeFiles.OptionalString(q, "prefix", 32);
        var scene = ProbeFiles.OptionalString(q, "scene", 300);
        var path = ProbeFiles.OptionalString(q, "path", 300);
        if (prefix == null || !MilePostPrefixPattern.IsMatch(prefix))
            throw new InvalidDataException("prefix must be 1 to 32 of A-Z, a-z, 0-9, '_' or '-'");
        if ((scene == null) != (path == null))
            throw new InvalidDataException("scene and path must be given together");
        if (q["callOrigin"] is not { Type: JTokenType.Boolean } callToken)
            throw new InvalidDataException("callOrigin must be true or false");
        bool callOrigin = (bool)callToken;
        if (callOrigin && scene == null)
            throw new InvalidDataException("callOrigin needs scene and path of a MilePost with prefix " + prefix);
        return (prefix, scene, path, callOrigin);
    }

    void HandleMilePost(ProbeRequest r, (string Prefix, string? Scene, string? Path, bool CallOrigin) query)
    {
        VerifyProduct();
        var prefix = query.Prefix;
        var mpType = TypeNamed("Helpers.MilePost");
        var cacheBefore = MilePostCacheEntry(mpType, prefix);
        JObject? milepost = null;
        Component? mp = null;
        if (query.Scene != null)
        {
            var go = ResolveScenePath(query.Scene, query.Path);
            var found = go.GetComponents<Component>().Where(c => c != null && mpType.IsInstanceOfType(c)).ToArray();
            if (found.Length != 1)
            {
                throw new InvalidOperationException(
                    "MilePost on "
                        + query.Scene
                        + ":"
                        + query.Path
                        + ": "
                        + found.Length
                        + " found (exactly one required)"
                );
            }
            var post = found[0];
            mp = post;
            var mpPrefix = MemberValue(post, "prefix") as string;
            if (mpPrefix != prefix)
            {
                throw new InvalidDataException(
                    "MilePost " + query.Scene + ":" + query.Path + " has prefix '" + mpPrefix + "', not " + prefix
                );
            }
            milepost = MilePostRow(post);
        }
        JObject? originCall = null,
            cacheAfter = null;
        if (query.CallOrigin)
        {
            try
            {
                var getter = mpType.GetProperty("Origin", AnyMember);
                if (getter == null || getter.GetGetMethod(true) == null)
                    throw new MissingMemberException(mpType.FullName, "Origin");
                var origin = getter.GetValue(mp, null) as Component;
                originCall = new JObject
                {
                    ["invoked"] = true,
                    ["result"] = origin == null ? null : MilePostRow(origin),
                };
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException { InnerException: { } cause } ? cause : e;
                originCall = new JObject
                {
                    ["invoked"] = true,
                    ["result"] = null,
                    ["error"] = inner.GetType().Name + ": " + inner.Message,
                };
            }
            cacheAfter = MilePostCacheEntry(mpType, prefix);
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcome.Complete.Text(),
            ["request"] = r.Body.DeepClone(),
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["prefix"] = prefix,
            ["cache"] = cacheBefore,
            ["milepost"] = milepost,
            ["originCall"] = originCall,
            ["cacheAfter"] = cacheAfter,
            ["identity"] = Identity(),
        };
        ProbeFiles.WriteNew(MilePostRequests.ResultPath(Folder, r.Id), result);
        Debug.Log(Tag + "milepost " + r.Id + " (prefix " + prefix + "): cache " + (string?)cacheBefore["state"]);
    }

    static JObject MilePostCacheEntry(Type mpType, string prefix)
    {
        var field = mpType.GetField("_originMilePosts", AnyMember)
            ?? throw new MissingFieldException(mpType.FullName, "_originMilePosts");
        var cache =
            field.GetValue(null) as IDictionary ?? throw new MissingFieldException(mpType.FullName, "_originMilePosts");
        if (!cache.Contains(prefix))
            return new JObject { ["state"] = "not cached" };
        var v = cache[prefix];
        if (v == null)
            return new JObject { ["state"] = "cached null" };
        if (v is UnityEngine.Object u && u == null)
            return new JObject { ["state"] = "cached", ["alive"] = false };
        var row = MilePostRow((Component)v);
        row["state"] = "cached";
        row["alive"] = true;
        return row;
    }

    static JObject MilePostRow(Component mp) =>
        new()
        {
            ["instanceId"] = mp.GetInstanceID(),
            ["gameObjectPath"] = FullPath(mp.transform),
            ["prefix"] = MemberValue(mp, "prefix") as string,
            ["origin"] = (bool)Value(mp, "origin"),
            ["mileage"] = (double)(float)Value(mp, "mileage"),
        };

    static (string Phase, string? Station) PassengerStopsQuery(JObject q)
    {
        var phase = ProbeFiles.OptionalString(q, "phase", 80);
        if (phase == null || !ProbeFiles.PhasePattern.IsMatch(phase))
            throw new InvalidDataException("phase must be 1 to 80 of a-z, 0-9 or '-'");
        var station = ProbeFiles.OptionalString(q, "station", 128);
        if (station != null && !StationIdPattern.IsMatch(station))
            throw new InvalidDataException("station must be 1 to 128 of A-Z, a-z, 0-9, '_', '.', ':' or '-'");
        return (phase, station);
    }

    void HandlePassengerStops(ProbeRequest r, (string Phase, string? Station) query)
    {
        VerifyProduct();
        var station = query.Station;
        var agentType = TypeNamed("Model.StationAgent");
        var locationType = TypeNamed("Track.Location");
        var graph = Chain(TypeNamed("Track.Graph"), null, "Shared");
        var getPosition = graph.GetType().GetMethod("GetPosition", [locationType])
            ?? throw new MissingMethodException(graph.GetType().FullName, "GetPosition");
        var tryNamed = graph.GetType().GetMethod("TryGetNamedLocation")
            ?? throw new MissingMethodException(graph.GetType().FullName, "TryGetNamedLocation");
        var ops = Chain(TypeNamed("Model.Ops.OpsController"), null, "Shared");
        var allStops = (IEnumerable?)MemberValue(ops, "AllPassengerStops")
            ?? throw new MissingMemberException("Model.Ops.OpsController", "AllPassengerStops");
        var stops = allStops
            .Cast<object>()
            .Where(s => s != null && (station == null || (string?)MemberValue(s, "identifier") == station))
            .ToList();
        if (station != null && stops.Count == 0)
            throw new InvalidOperationException("no passenger stop with identifier '" + station + "'");
        var stopRows = new JArray();
        foreach (var s in stops)
        {
            var spanRows = new JArray();
            var namedRows = new JArray();
            string? ident = (string?)MemberValue(s, "identifier");
            var spans = ((IEnumerable?)MemberValue(s, "Spans") ?? Array.Empty<object>()).Cast<object>().ToList();
            foreach (var sp in spans)
            {
                if (sp == null)
                {
                    spanRows.Add(new JObject { ["id"] = null, ["note"] = "null span entry" });
                    continue;
                }
                if (sp is UnityEngine.Object spanObject && spanObject == null)
                {
                    spanRows.Add(new JObject { ["id"] = null, ["note"] = "destroyed span entry" });
                    continue;
                }
                string? spanId = (string?)MemberValue(sp, "id");
                var comp = sp as Component;
                spanRows.Add(
                    new JObject
                    {
                        ["id"] = spanId,
                        ["length"] = (double)(float)Value(sp, "Length"),
                        ["lower"] = PassengerLocation(MemberValue(sp, "lower"), graph, getPosition),
                        ["upper"] = PassengerLocation(MemberValue(sp, "upper"), graph, getPosition),
                        ["instanceId"] = comp == null ? null : (JToken)comp.GetInstanceID(),
                        ["gameObjectPath"] = comp == null ? null : FullPath(comp.transform),
                    }
                );
                if (spanId != null)
                    namedRows.Add(
                        PassengerNamedRow("passengerStop:" + ident + ":" + spanId, s, graph, getPosition, tryNamed)
                    );
            }
            stopRows.Add(
                new JObject
                {
                    ["identifier"] = ident,
                    ["name"] = (string?)MemberValue(s, "name"),
                    ["spanCount"] = spanRows.Count,
                    ["spans"] = spanRows,
                    ["namedLocations"] = namedRows,
                }
            );
        }
        var agentRows = new JArray();
        foreach (
            var o in UnityEngine.Object.FindObjectsByType(
                agentType,
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            var c = o as Component;
            if (c == null)
                continue;
            var agentStation = (string?)MemberValue(c, "_stationId");
            if (station != null && agentStation != station)
                continue;
            var t = c.transform;
            var pass = MemberValue(c, "_passengerStop");
            agentRows.Add(
                new JObject
                {
                    ["stationId"] = agentStation,
                    ["mapObjectId"] = (string?)MemberValue(c, "_mapObjectId"),
                    ["passengerStop"] = pass == null ? null : (string?)MemberValue(pass, "identifier"),
                    ["instanceId"] = c.GetInstanceID(),
                    ["gameObjectPath"] = FullPath(t),
                    ["activeInHierarchy"] = c.gameObject.activeInHierarchy,
                    ["position"] = V(t.position),
                    ["rotation"] = new JArray(t.rotation.x, t.rotation.y, t.rotation.z, t.rotation.w),
                    ["eulerAngles"] = V(t.eulerAngles),
                }
            );
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = Outcome.Complete.Text(),
            ["request"] = r.Body.DeepClone(),
            ["phase"] = query.Phase,
            ["utc"] = ProbeFiles.Now(),
            ["frame"] = Time.frameCount,
            ["processId"] = Process.GetCurrentProcess().Id,
            ["observerEpoch"] = epoch,
            ["observerLoadId"] = epochId,
            ["station"] = station,
            ["stopCount"] = stopRows.Count,
            ["stops"] = stopRows,
            ["stationAgentCount"] = agentRows.Count,
            ["stationAgents"] = agentRows,
            ["identity"] = Identity(),
        };
        ProbeFiles.WriteNew(PassengerStopsRequests.ResultPath(Folder, r.Id), result);
        Debug.Log(
            Tag
                + "passenger stops "
                + r.Id
                + " ("
                + query.Phase
                + "): "
                + stopRows.Count
                + " stops, "
                + agentRows.Count
                + " station agents"
        );
    }

    static JObject? PassengerLocation(object? loc, object graph, MethodInfo getPosition)
    {
        if (loc == null)
            return null;
        var segment = MemberValue(loc, "segment");
        return new JObject
        {
            ["segmentId"] = segment == null ? null : (string?)MemberValue(segment, "id"),
            ["end"] = Value(loc, "end").ToString(),
            ["distance"] = (double)(float)Value(loc, "distance"),
            ["position"] = V((Vector3)getPosition.Invoke(graph, [loc])),
        };
    }

    static JObject PassengerNamedRow(
        string name,
        object stop,
        object graph,
        MethodInfo getPosition,
        MethodInfo tryNamed
    )
    {
        var args = new object?[] { name, null };
        if (tryNamed.Invoke(graph, args) is not true)
            return new JObject { ["id"] = name, ["registered"] = false };
        var named = args[1];
        var row = PassengerLocation(MemberValue(named, "Location"), graph, getPosition)
            ?? throw new InvalidOperationException("named location " + name + " has no location");
        row["id"] = name;
        row["registered"] = true;
        row["intValue"] = (int)Value(named, "IntValue");
        var value = MemberValue(named, "ObjectValue");
        row["objectIsThisStop"] = value != null && ReferenceEquals(value, stop);
        return row;
    }
}
