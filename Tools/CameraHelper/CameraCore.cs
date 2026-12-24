// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CameraHelper;

internal struct CameraView
{
    public double X,
        Y,
        Z,
        Yaw,
        Pitch,
        Distance;

    public CameraView(double x, double y, double z, double yaw, double pitch, double distance)
    {
        X = x;
        Y = y;
        Z = z;
        Yaw = yaw;
        Pitch = pitch;
        Distance = distance;
    }

    public JObject ToJson() =>
        new JObject
        {
            ["x"] = X,
            ["y"] = Y,
            ["z"] = Z,
            ["yaw"] = Yaw,
            ["pitch"] = Pitch,
            ["distance"] = Distance,
        };
}

internal sealed class CameraReading
{
    public string Active = "";
    public CameraView Strategy;
    public string? FollowCar;
    public double[]? Eye;
    public double EyeYaw,
        EyePitch;
    public CameraLens? Lens;
}

internal sealed class CameraPicture
{
    public CameraPicture(byte[] jpeg, int width, int height)
    {
        Jpeg = jpeg;
        Width = width;
        Height = height;
    }

    public readonly byte[] Jpeg;
    public readonly int Width,
        Height;
}

internal interface ICameraBridge
{
    CameraReading Read();
    CameraView Shown();
    void Apply(CameraView view);
    bool Focused { get; }
    PointerPlace? Pointer();
    bool MovePointer(double fromLeft, double fromTop);
    SceneHit? Hit(CameraLens lens, double[] direction);
    SceneHit? SolidHit(CameraLens lens, double[] direction);
    void LoadSurroundings();
    string? Loading();
    CameraPicture Capture();
}

internal interface ICameraDriveBridge
{
    void Drive(CameraView hold, double vx, double vz);
    void StopDrive();
}

internal sealed class RoutePoint
{
    public readonly double Seconds;
    public readonly double[] View;
    public readonly (double FromLeft, double FromTop)? Pointer;

    RoutePoint(double seconds, double[] view, (double FromLeft, double FromTop)? pointer)
    {
        Seconds = seconds;
        View = view;
        Pointer = pointer;
    }

    public RoutePoint TurnedFrom(RoutePoint previous)
    {
        var turn = (View[3] - previous.View[3]) % 360;
        if (turn > 180)
            turn -= 360;
        if (turn < -180)
            turn += 360;
        var view = (double[])View.Clone();
        view[3] = previous.View[3] + turn;
        return new RoutePoint(Seconds, view, Pointer);
    }

    public static RoutePoint? Read(double[]? values) =>
        values == null || values.Length != 7 && values.Length != 9 || !CameraMath.Finite(values)
            ? null
            : new RoutePoint(
                values[0],
                values.Skip(1).Take(6).ToArray(),
                values.Length == 9 ? (values[7], values[8]) : null
            );
}

internal sealed class CameraRoute
{
    public const int MaxPoints = 60000;
    public const double MaxSeconds = 600;
    readonly RoutePoint[] points;
    public double Duration => points[points.Length - 1].Seconds;
    public int Count => points.Length;

    public bool Recorded => points[0].Pointer != null;

    public CameraRoute(IReadOnlyList<double[]> rows)
    {
        if (rows == null || rows.Count < 2 || rows.Count > MaxPoints)
            throw new InvalidDataException("a route needs 2 to " + MaxPoints + " points");
        points = new RoutePoint[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            if (
                RoutePoint.Read(rows[i]) is not { } point
                || i > 0 && point.Pointer.HasValue != points[0].Pointer.HasValue
            )
                throw new InvalidDataException(
                    "route point "
                        + i
                        + " must be seconds, x, y, z, yaw, pitch, distance, and in a recording pointer x and y,"
                        + " as finite numbers"
                );
            if (i == 0 ? point.Seconds != 0 : !(point.Seconds > points[i - 1].Seconds))
                throw new InvalidDataException("route seconds must start at 0 and increase (point " + i + ")");
            points[i] = i == 0 ? point : point.TurnedFrom(points[i - 1]);
        }
        if (Duration > MaxSeconds)
            throw new InvalidDataException(
                "a route takes at most " + MaxSeconds.ToString(CultureInfo.InvariantCulture) + " seconds"
            );
    }

    double Tangent(int point, int leg, int k)
    {
        if (points[leg].View.SequenceEqual(points[leg + 1].View))
            return 0;
        int a = Math.Max(0, point - 1),
            b = Math.Min(points.Length - 1, point + 1);
        return (points[b].View[k] - points[a].View[k]) / (points[b].Seconds - points[a].Seconds);
    }

    public CameraView At(double seconds, out double vx, out double vz)
    {
        vx = vz = 0;
        if (!(seconds > 0))
            return View(points[0].View);
        if (seconds >= Duration)
            return View(points[points.Length - 1].View);
        int i = Leg(seconds);
        if (Recorded)
            return View(Between(i, seconds));
        double h = points[i + 1].Seconds - points[i].Seconds,
            u = (seconds - points[i].Seconds) / h,
            u2 = u * u,
            u3 = u2 * u;
        var value = new double[6];
        for (int k = 0; k < 6; k++)
        {
            double p0 = points[i].View[k],
                p1 = points[i + 1].View[k],
                m0 = Tangent(i, i, k) * h,
                m1 = Tangent(i + 1, i, k) * h;
            value[k] = (2 * u3 - 3 * u2 + 1) * p0 + (u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) * p1 + (u3 - u2) * m1;
            if (k == 0 || k == 2)
            {
                var rate =
                    ((6 * u2 - 6 * u) * p0 + (3 * u2 - 4 * u + 1) * m0 + (-6 * u2 + 6 * u) * p1 + (3 * u2 - 2 * u) * m1)
                    / h;
                if (k == 0)
                    vx = rate;
                else
                    vz = rate;
            }
        }
        return View(value);
    }

    public (double FromLeft, double FromTop) PointerAt(double seconds)
    {
        var last = points.Length - 1;
        int leg = !(seconds > 0) ? 0
            : seconds >= Duration ? last
            : Leg(seconds),
            next = Math.Min(last, leg + 1);
        if (points[leg].Pointer is not { } from || points[next].Pointer is not { } to)
            throw new InvalidOperationException("the route has no pointer");
        var u =
            next == leg || !(seconds > 0)
                ? 0
                : (seconds - points[leg].Seconds) / (points[next].Seconds - points[leg].Seconds);
        return (from.FromLeft + u * (to.FromLeft - from.FromLeft), from.FromTop + u * (to.FromTop - from.FromTop));
    }

    int Leg(double seconds)
    {
        int low = 0,
            high = points.Length - 1;
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (points[middle].Seconds <= seconds)
                low = middle;
            else
                high = middle;
        }
        return low;
    }

    double[] Between(int leg, double seconds)
    {
        double u = (seconds - points[leg].Seconds) / (points[leg + 1].Seconds - points[leg].Seconds);
        var value = new double[points[leg].View.Length];
        for (int k = 0; k < value.Length; k++)
            value[k] = points[leg].View[k] + u * (points[leg + 1].View[k] - points[leg].View[k]);
        return value;
    }

    static CameraView View(double[] p) => new CameraView(p[0], p[1], p[2], CameraMath.NormalizeYaw(p[3]), p[4], p[5]);
}

internal static class CameraMath
{
    public const double MinDistance = 1,
        MaxDistance = 500,
        MinPitch = -30,
        MaxPitch = 90;

    public static double NormalizeYaw(double yaw)
    {
        var y = yaw % 360;
        if (y < 0)
            y += 360;
        return y == 360 ? 0 : y;
    }

    public static CameraView Normalize(CameraView v, List<string> adjusted)
    {
        var r = v;
        r.Yaw = NormalizeYaw(v.Yaw);
        r.Pitch = Math.Min(MaxPitch, Math.Max(MinPitch, v.Pitch));
        r.Distance = Math.Min(MaxDistance, Math.Max(MinDistance, v.Distance));
        if (r.Pitch != v.Pitch)
            adjusted.Add("pitch clamped to " + N(MinPitch, "0") + ".." + N(MaxPitch, "0"));
        if (r.Distance != v.Distance)
            adjusted.Add("distance clamped to " + N(MinDistance, "0") + ".." + N(MaxDistance, "0"));
        return r;
    }

    public static CameraView Rotate(CameraView v, double degrees)
    {
        v.Yaw += degrees;
        return v;
    }

    static double[] Look(double yaw, double pitch)
    {
        double a = yaw * Math.PI / 180,
            p = pitch * Math.PI / 180;
        return new[] { Math.Sin(a) * Math.Cos(p), -Math.Sin(p), Math.Cos(a) * Math.Cos(p) };
    }

    public static double[] Eye(CameraView v)
    {
        var look = Look(v.Yaw, v.Pitch);
        return new[] { v.X - look[0] * v.Distance, v.Y - look[1] * v.Distance, v.Z - look[2] * v.Distance };
    }

    public static CameraView Seen(double x, double y, double z, double yaw, double pitch, double distance)
    {
        var look = Look(yaw, pitch);
        return new CameraView(
            x + look[0] * distance,
            y + look[1] * distance,
            z + look[2] * distance,
            yaw,
            pitch,
            distance
        );
    }

    static string N(double d, string format) => d.ToString(format, CultureInfo.InvariantCulture);

    public static string Line(CameraView v) =>
        "camera x="
        + N(v.X, "0.###")
        + " y="
        + N(v.Y, "0.###")
        + " z="
        + N(v.Z, "0.###")
        + " yaw="
        + N(v.Yaw, "0.##")
        + " pitch="
        + N(v.Pitch, "0.##")
        + " distance="
        + N(v.Distance, "0.##");

    public static bool Finite(params double[] values) => values.All(d => !double.IsNaN(d) && !double.IsInfinity(d));

    public static List<CameraView> Path(
        CameraView start,
        double rotateDegrees,
        int rotateSteps,
        double zoomFactor,
        int zoomSteps
    )
    {
        var steps = new List<CameraView>();
        for (int i = 1; i <= rotateSteps; i++)
            steps.Add(Rotate(start, rotateDegrees * i / rotateSteps));
        var turned = Rotate(start, rotateDegrees);
        for (int j = 1; j <= zoomSteps; j++)
        {
            var v = turned;
            v.Distance = start.Distance * Math.Pow(zoomFactor, (double)j / zoomSteps);
            steps.Add(v);
        }
        for (int j = 1; j <= zoomSteps; j++)
        {
            var v = turned;
            v.Distance = start.Distance * Math.Pow(zoomFactor, (double)(zoomSteps - j) / zoomSteps);
            steps.Add(v);
        }
        return steps;
    }
}

internal sealed class PresetStore
{
    static readonly Regex NamePattern = new Regex(@"\A[A-Za-z0-9][A-Za-z0-9 _.\-]{0,63}\z");
    readonly string path;

    public PresetStore(string path)
    {
        this.path = path;
    }

    public string Path => path;

    public static void CheckName(string name)
    {
        if (name == null || !NamePattern.IsMatch(name))
            throw new InvalidDataException(
                "preset name must be 1-64 letters, digits, space, '_', '.' or '-', starting with a letter or digit"
            );
    }

    SortedDictionary<string, JObject> Load()
    {
        var result = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return result;
        JObject root;
        try
        {
            using (
                var reader = new JsonTextReader(new StringReader(File.ReadAllText(path, Encoding.UTF8)))
                {
                    DateParseHandling = DateParseHandling.None,
                }
            )
            {
                root = JObject.Load(
                    reader,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }
                );
                while (reader.Read())
                    if (reader.TokenType != JsonToken.Comment)
                        throw new JsonReaderException("trailing content");
            }
        }
        catch (JsonException e)
        {
            throw new InvalidDataException(
                "preset file is not valid JSON and is left untouched: " + path + " (" + e.Message + ")"
            );
        }
        if ((int?)root["schemaVersion"] != 1 || !(root["presets"] is JObject presets))
            throw new InvalidDataException("preset file has an unknown layout and is left untouched: " + path);
        foreach (var p in presets.Properties())
        {
            if (!(p.Value is JObject o))
                throw new InvalidDataException("preset '" + p.Name + "' is not an object: " + path);
            result[p.Name] = o;
        }
        return result;
    }

    public IReadOnlyList<string> Names() => Load().Keys.ToList();

    public CameraView Get(string name)
    {
        CheckName(name);
        var all = Load();
        if (!all.TryGetValue(name, out var o))
            throw new KeyNotFoundException(
                "no preset named '" + name + "'; there is " + (all.Count == 0 ? "none" : string.Join(", ", all.Keys))
            );
        try
        {
            var v = new CameraView(
                Value(o, "x"),
                Value(o, "y"),
                Value(o, "z"),
                Value(o, "yaw"),
                Value(o, "pitch"),
                Value(o, "distance")
            );
            if (!CameraMath.Finite(v.X, v.Y, v.Z, v.Yaw, v.Pitch, v.Distance))
                throw new InvalidDataException("non-finite value");
            return v;
        }
        catch (Exception e)
            when (e is ArgumentException
                || e is InvalidCastException
                || e is NullReferenceException
                || e is InvalidDataException
            )
        {
            throw new InvalidDataException("preset '" + name + "' is incomplete or invalid in " + path);
        }
    }

    static double Value(JObject preset, string key) =>
        (double)(preset[key] ?? throw new InvalidDataException("missing " + key));

    public void Save(string name, CameraView view, DateTime utc)
    {
        CheckName(name);
        var all = Load();
        var entry = view.ToJson();
        entry["savedUtc"] = utc.ToString("o", CultureInfo.InvariantCulture);
        all[name] = entry;
        var presets = new JObject();
        foreach (var kv in all)
            presets[kv.Key] = kv.Value;
        var text =
            new JObject { ["schemaVersion"] = 1, ["presets"] = presets }
                .ToString(Formatting.Indented)
                .Replace("\r\n", "\n") + "\n";
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        ReplaceFile(temp, path);
    }

    static void ReplaceFile(string temp, string target)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(target))
                    File.Replace(temp, target, null, true);
                else
                    File.Move(temp, target);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                System.Threading.Thread.Sleep(50);
            }
            catch (IOException)
            {
                File.Copy(temp, target, true);
                File.Delete(temp);
                return;
            }
        }
    }
}

internal sealed class CameraCommands
{
    const double InFrontMeters = 1.5,
        SamePointMeters = 0.1;
    readonly ICameraBridge bridge;
    readonly PresetStore presets;
    readonly Func<DateTime> clock;

    public CameraCommands(ICameraBridge bridge, PresetStore presets, Func<DateTime> clock)
    {
        this.bridge = bridge;
        this.presets = presets;
        this.clock = clock;
    }

    public PresetStore Presets => presets;

    public CameraReading Read() => bridge.Read();

    public CameraView Shown() => bridge.Shown();

    public bool Focused => bridge.Focused;

    public PointerPlace? Pointer() => bridge.Pointer();

    public bool MovePointer(double fromLeft, double fromTop) => bridge.MovePointer(fromLeft, fromTop);

    public void ApplyNormalized(CameraView v, ICollection<string> adjusted)
    {
        var notes = new List<string>();
        var applied = CameraMath.Normalize(v, notes);
        foreach (var n in notes)
            if (!adjusted.Contains(n))
                adjusted.Add(n);
        bridge.Apply(applied);
    }

    public bool CanDrive => bridge is ICameraDriveBridge;

    public void Drive(CameraView hold, double vx, double vz, ICollection<string> adjusted)
    {
        var notes = new List<string>();
        var held = CameraMath.Normalize(hold, notes);
        foreach (var n in notes)
            if (!adjusted.Contains(n))
                adjusted.Add(n);
        ((ICameraDriveBridge)bridge).Drive(held, vx, vz);
    }

    public void StopDrive() => (bridge as ICameraDriveBridge)?.StopDrive();

    public JObject Get()
    {
        var r = Describe("get", bridge.Read());
        r["focused"] = bridge.Focused;
        return r;
    }

    public JObject Change(CameraChange change) => Finish(Begin(change));

    public StartedView Begin(CameraChange change)
    {
        var reading = bridge.Read();
        var notes = new List<string>();
        var start = change.Preset == null ? Current(reading, notes) : presets.Get(change.Preset);
        SceneHit? hit = null;
        if (change.Center is { } point)
        {
            var lens = point.Lens ?? reading.Lens ?? throw new InvalidOperationException("the game has no main camera");
            hit = bridge.Hit(lens, lens.Direction(point.FromLeft, point.FromTop))
                ?? throw new InvalidOperationException(
                    "center points at nothing: it is sky, or ground that the game hasn't loaded yet"
                );
            start.X = hit.X;
            start.Y = hit.Y;
            start.Z = hit.Z;
        }
        var requested = change.From(start);
        if (
            !CameraMath.Finite(
                requested.X,
                requested.Y,
                requested.Z,
                requested.Yaw,
                requested.Pitch,
                requested.Distance
            )
        )
            throw new InvalidDataException("view values must be finite numbers");
        if (!string.IsNullOrEmpty(reading.FollowCar))
            notes.Add("the camera no longer follows car " + reading.FollowCar);
        var applied = CameraMath.Normalize(requested, notes);
        bridge.Apply(applied);
        return new StartedView(requested, applied, notes, hit, change.Preset);
    }

    CameraView Current(CameraReading reading, List<string> notes)
    {
        if (reading.Active == "Strategy" || !(reading.Lens is { } lens))
            return reading.Strategy;
        notes.Add("the strategy camera took over from the " + reading.Active + " camera");
        var middle = bridge.Hit(lens, lens.Direction(0.5, 0.5));
        var distance = Math.Min(
            CameraMath.MaxDistance,
            Math.Max(CameraMath.MinDistance, middle?.Distance ?? reading.Strategy.Distance)
        );
        return CameraMath.Seen(lens.X, lens.Y, lens.Z, lens.Yaw, lens.Pitch, distance);
    }

    public JObject Finish(StartedView started)
    {
        var reading = bridge.Read();
        var r = Describe("view", reading);
        r["requested"] = started.Requested.ToJson();
        var notes = started.Notes.Concat(started.Differences(reading)).ToList();
        if (started.Centered is { } point)
        {
            r["centered"] = point.ToJson();
            if (InFront(reading, point) is { } note)
                notes.Add(note);
        }
        r["adjusted"] = new JArray(notes);
        if (started.Preset != null)
            r["preset"] = started.Preset;
        return r;
    }

    string? InFront(CameraReading reading, SceneHit point)
    {
        var middle = reading.Strategy;
        if (
            !(reading.Lens is { } lens)
            || Length(middle.X - point.X, middle.Y - point.Y, middle.Z - point.Z) > SamePointMeters
        )
            return null;
        double x = point.X - lens.X,
            y = point.Y - lens.Y,
            z = point.Z - lens.Z,
            away = Length(x, y, z);
        var first = bridge.SolidHit(lens, new[] { x / away, y / away, z / away });
        if (first == null || first.Distance > away - InFrontMeters || first.Whole == point.Whole)
            return null;
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} is in front of what you pointed at: it is {1:0.#} m from the camera, and the point is {2:0.#} m away",
            first.Name,
            first.Distance,
            away
        );
    }

    static double Length(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

    public void LoadSurroundings() => bridge.LoadSurroundings();

    public string? Loading() => bridge.Loading();

    public CameraPicture Capture() => bridge.Capture();

    public JObject SavePreset(string name)
    {
        PresetStore.CheckName(name);
        var reading = bridge.Read();
        presets.Save(name, reading.Strategy, clock());
        var r = Describe("save-preset", reading);
        r["preset"] = name;
        return r;
    }

    static JObject Describe(string action, CameraReading reading) =>
        new JObject
        {
            ["action"] = action,
            ["camera"] = reading.Active,
            ["followCar"] = reading.FollowCar,
            ["view"] = reading.Strategy.ToJson(),
            ["line"] = CameraMath.Line(reading.Strategy),
            ["eye"] = reading.Eye == null ? null : new JArray(reading.Eye),
            ["eyeYaw"] = reading.EyeYaw,
            ["eyePitch"] = reading.EyePitch,
            ["lens"] = reading.Lens?.ToJson(),
        };
}

internal sealed class RequestProcessor
{
    public const double MaxAgeSeconds = 10;
    const double SettleSeconds = 0.3,
        LoadSeconds = 15,
        PictureSeconds = 5;
    static readonly Dictionary<string, string[]> Arguments = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["get"] = Array.Empty<string>(),
        ["view"] = Array.Empty<string>(),
        ["save-preset"] = new[] { "name" },
        ["path"] = new[] { "rotateDegrees", "rotateSteps", "stepSeconds", "zoomFactor", "zoomSteps" },
        ["route"] = new[] { "drive", "points" },
        ["record"] = new[] { "countdownSeconds", "seconds" },
    };
    static readonly Dictionary<string, string[]> OptionalArguments = new Dictionary<string, string[]>(
        StringComparer.Ordinal
    )
    {
        ["get"] = new[] { "picture" },
        ["view"] = CameraChange.Fields.Concat(new[] { "picture" }).ToArray(),
    };
    static readonly string[] CommonFields = { "action", "id", "issuedUtc", "schemaVersion" };

    sealed class ViewRun
    {
        public ViewRun(string id, StartedView? started, bool picture, DateTime ready)
        {
            Id = id;
            Started = started;
            Picture = picture;
            Ready = ready;
        }

        public readonly string Id;
        public readonly StartedView? Started;
        public readonly bool Picture;
        public DateTime Ready;
        public DateTime? LoadUntil,
            GiveUp;
        public string? Loading;
    }

    ViewRun? view;

    public bool PictureDue => view is { Picture: true } v && clock() >= v.Ready;

    public void EndOfFrame()
    {
        if (view is { } v)
            FinishView(v, v.Picture);
    }

    void FinishView(ViewRun v, bool capture)
    {
        view = null;
        Answer(v.Id, () =>
        {
            var result = v.Started == null ? commands.Get() : commands.Finish(v.Started);
            if (!v.Picture)
                return result;
            if (v.Loading != null)
            {
                var notes = result["adjusted"] as JArray ?? new JArray();
                notes.Add(
                    "the game is still loading the "
                        + v.Loading
                        + ", so things may be missing from the picture; take a new one in a few seconds"
                );
                result["adjusted"] = notes;
            }
            try
            {
                if (!capture)
                    throw new InvalidOperationException("the game drew no frame; its window may be minimized");
                var picture = commands.Capture();
                var file = System.IO.Path.Combine(dir, "Camera-" + v.Id + ".jpg");
                File.WriteAllBytes(file, picture.Jpeg);
                result["picture"] = new JObject
                {
                    ["file"] = file,
                    ["width"] = picture.Width,
                    ["height"] = picture.Height,
                };
            }
            catch (Exception e)
            {
                result["pictureError"] = e.Message;
            }
            return result;
        });
    }

    sealed class RouteRun
    {
        public RouteRun(string id, string drive, JObject request, CameraRoute route)
        {
            Id = id;
            Drive = drive;
            Request = request;
            Route = route;
        }

        public readonly string Id,
            Drive;
        public readonly JObject Request;
        public readonly CameraRoute Route;
        public CameraView Start;
        public DateTime T0;
        public double Started,
            Elapsed;
        public CameraView Planned;
        public int Frames;
        public double MaxErrorMeters,
            SumErrorMeters,
            MaxErrorDegrees,
            MaxErrorDistance,
            MaxPointerErrorPixels;
        public readonly JArray Track = new JArray();
        public readonly List<string> Adjusted = new List<string>();
    }

    const double RoutePull = 2;
    RouteRun? route;

    public void LateTick(int frame)
    {
        recorder.LateTick();
        if (!(route is { } r))
            return;
        try
        {
            if (r.Drive == "input")
                DriveRoute(r, frame);
            else
            {
                Measure(r, r.Planned, commands.Shown(), frame);
                if (r.Elapsed >= r.Route.Duration)
                    FinishRoute(r, "ok", null);
            }
        }
        catch (Exception e)
        {
            Abort("route step failed: " + e.Message);
        }
    }

    void DriveRoute(RouteRun r, int frame)
    {
        r.Elapsed = seconds() - r.Started;
        var planned = r.Route.At(r.Elapsed, out var vx, out var vz);
        if (r.Elapsed >= r.Route.Duration)
        {
            commands.StopDrive();
            FinishRoute(r, "ok", null);
            return;
        }
        var actual = commands.Read().Strategy;
        commands.Drive(
            planned,
            vx + RoutePull * (planned.X - actual.X),
            vz + RoutePull * (planned.Z - actual.Z),
            r.Adjusted
        );
        Measure(r, planned, actual, frame);
    }

    void SetRoute(RouteRun r)
    {
        try
        {
            if (r.Route.Recorded && !commands.Focused)
            {
                Abort("the game lost focus");
                return;
            }
            var before = r.Elapsed;
            r.Elapsed = seconds() - r.Started;
            r.Planned = r.Route.At(r.Elapsed, out _, out _);
            commands.ApplyNormalized(r.Planned, r.Adjusted);
            if (r.Route.Recorded)
                PlacePointer(r, before);
        }
        catch (Exception e)
        {
            Abort("route step failed: " + e.Message);
        }
    }

    void PlacePointer(RouteRun r, double? before)
    {
        if (before is { } earlier && commands.Pointer() is { } now)
        {
            var (x, y) = r.Route.PointerAt(earlier);
            double dx = (now.FromLeft - x) * now.Width,
                dy = (now.FromTop - y) * now.Height;
            r.MaxPointerErrorPixels = Math.Max(r.MaxPointerErrorPixels, Math.Sqrt(dx * dx + dy * dy));
        }
        var (fromLeft, fromTop) = r.Route.PointerAt(r.Elapsed);
        if (!commands.MovePointer(fromLeft, fromTop))
            throw new InvalidOperationException("the pointer could not be moved");
    }

    static void Measure(RouteRun r, CameraView planned, CameraView actual, int frame)
    {
        double dx = planned.X - actual.X,
            dy = r.Drive == "input" ? 0 : planned.Y - actual.Y,
            dz = planned.Z - actual.Z,
            error = Math.Sqrt(dx * dx + dy * dy + dz * dz),
            turn = Math.Abs(CameraMath.NormalizeYaw(planned.Yaw) - CameraMath.NormalizeYaw(actual.Yaw));
        r.MaxErrorMeters = Math.Max(r.MaxErrorMeters, error);
        r.SumErrorMeters += error;
        r.MaxErrorDegrees = Math.Max(
            r.MaxErrorDegrees,
            Math.Max(Math.Min(turn, 360 - turn), Math.Abs(planned.Pitch - actual.Pitch))
        );
        r.MaxErrorDistance = Math.Max(r.MaxErrorDistance, Math.Abs(planned.Distance - actual.Distance));
        r.Frames++;
        if (!r.Route.Recorded)
            r.Track.Add(new JArray(Math.Round(r.Elapsed * 1000, 1), frame, Math.Round(error, 2)));
    }

    void FinishRoute(RouteRun r, string status, string? error)
    {
        route = null;
        try
        {
            commands.StopDrive();
        }
        catch (Exception) { }
        var end = clock();
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = status,
            ["id"] = r.Id,
            ["action"] = "route",
            ["drive"] = r.Drive,
            ["request"] = r.Request,
            ["startUtc"] = r.T0.ToString("o", CultureInfo.InvariantCulture),
            ["endUtc"] = end.ToString("o", CultureInfo.InvariantCulture),
            ["plannedSeconds"] = r.Route.Duration,
            ["durationSeconds"] = Math.Round((end - r.T0).TotalSeconds, 4),
            ["points"] = r.Route.Count,
            ["frames"] = r.Frames,
            ["maxErrorMeters"] = Math.Round(r.MaxErrorMeters, 2),
            ["meanErrorMeters"] = r.Frames == 0 ? 0 : Math.Round(r.SumErrorMeters / r.Frames, 2),
            ["startView"] = r.Start.ToJson(),
            ["maxErrorDegrees"] = Math.Round(r.MaxErrorDegrees, 3),
            ["maxErrorDistance"] = Math.Round(r.MaxErrorDistance, 3),
            ["maxPointerErrorPixels"] = r.Route.Recorded ? Math.Round(r.MaxPointerErrorPixels, 1) : null,
            ["endPlanned"] = r.Route.At(r.Route.Duration, out _, out _).ToJson(),
            ["adjusted"] = new JArray(r.Adjusted),
            ["track"] = r.Track,
            ["utc"] = end.ToString("o", CultureInfo.InvariantCulture),
        };
        if (error != null)
            result["error"] = error;
        try
        {
            var read = commands.Read();
            result["camera"] = read.Active;
            result["view"] = read.Strategy.ToJson();
            result["line"] = CameraMath.Line(read.Strategy);
        }
        catch (Exception e)
        {
            result["camera"] = null;
            result["readError"] = e.Message;
        }
        try
        {
            Write(r.Id, result);
        }
        catch (Exception w)
        {
            log("could not write route result " + r.Id + ": " + w.Message);
        }
        log(
            "route "
                + r.Id
                + " "
                + status
                + "; drive "
                + r.Drive
                + ", "
                + r.Frames
                + " frames, max "
                + Math.Round(r.MaxErrorMeters, 1)
                + " m from the route"
                + (error == null ? "" : "; " + error)
        );
    }

    void StartRoute(string id, JObject q)
    {
        var drive = JsonFields.Text(q, "drive");
        if (drive != "set" && drive != "input")
            throw new InvalidDataException("drive must be set or input");
        if (drive == "input" && !commands.CanDrive)
            throw new InvalidOperationException("this camera cannot be driven through the game's movement input");
        if (!(q["points"] is JArray rows))
            throw new InvalidDataException(
                "points must be an array of [seconds, x, y, z, yaw, pitch, distance], in a recording with pointer x and y"
            );
        var points = new List<double[]>();
        foreach (var row in rows)
        {
            if (!(row is JArray values) || values.Any(n => n.Type != JTokenType.Float && n.Type != JTokenType.Integer))
                throw new InvalidDataException("every route point must be an array of numbers");
            points.Add(values.Select(n => (double)n).ToArray());
        }
        var course = new CameraRoute(points);
        if (course.Recorded)
        {
            if (drive != "set")
                throw new InvalidDataException("a recording plays with drive set");
            if (!commands.Focused)
                throw new InvalidOperationException(
                    "the game has no focus; go to it with Alt+Tab or a click on its title bar"
                );
            q.Remove("points");
        }
        var run = new RouteRun(id, drive, (JObject)q.DeepClone(), course);
        run.Start = run.Planned = course.At(0, out _, out _);
        commands.ApplyNormalized(run.Start, run.Adjusted);
        if (course.Recorded)
        {
            PlacePointer(run, null);
            GC.Collect();
        }
        run.T0 = clock();
        run.Started = seconds();
        route = run;
        log(
            "route "
                + id
                + " started: drive "
                + drive
                + ", "
                + run.Route.Count
                + " points over "
                + run.Route.Duration.ToString("0.###", CultureInfo.InvariantCulture)
                + " s from "
                + CameraMath.Line(run.Start)
        );
    }

    sealed class PathRun
    {
        public PathRun(string id, JObject request, List<CameraView> steps)
        {
            Id = id;
            Request = request;
            Steps = steps;
        }

        public readonly string Id;
        public readonly JObject Request;
        public CameraView Start;
        public readonly List<CameraView> Steps;
        public double StepSeconds;
        public DateTime T0;
        public int Next,
            Skipped;
        public double MaxLateMs,
            SumLateMs;
        public int Applied;
        public readonly JArray Schedule = new JArray();
        public readonly List<string> Adjusted = new List<string>();
    }

    PathRun? path;
    public bool Busy => path != null || route != null || view != null || recorder.Running;

    public void Tick(int frame)
    {
        recorder.Tick();
        if (route is { } r && r.Drive != "input")
            SetRoute(r);
        if (view is { } v)
            StepView(v);
        var p = path;
        if (p == null)
            return;
        try
        {
            var now = clock();
            var elapsed = (now - p.T0).TotalSeconds;
            int due = Math.Min(p.Steps.Count, (int)Math.Floor(elapsed / p.StepSeconds + 1e-9));
            if (due <= p.Next)
                return;
            p.Skipped += due - p.Next - 1;
            commands.ApplyNormalized(p.Steps[due - 1], p.Adjusted);
            var lateMs = (elapsed - due * p.StepSeconds) * 1000;
            p.MaxLateMs = Math.Max(p.MaxLateMs, lateMs);
            p.SumLateMs += lateMs;
            p.Applied++;
            p.Schedule.Add(
                new JArray(due, Math.Round(due * p.StepSeconds * 1000, 3), Math.Round(elapsed * 1000, 3), frame)
            );
            p.Next = due;
            if (due == p.Steps.Count)
            {
                commands.ApplyNormalized(p.Start, p.Adjusted);
                FinishPath(p, "ok", null);
            }
        }
        catch (Exception e)
        {
            Abort("path step failed: " + e.Message);
        }
    }

    void StepView(ViewRun v)
    {
        try
        {
            if (v.Picture && v.GiveUp == null)
                AwaitSurroundings(v);
        }
        catch (Exception e)
        {
            Abort("waiting for the surroundings failed: " + e.Message);
            return;
        }
        if (clock() < v.Ready)
            return;
        v.GiveUp ??= clock().AddSeconds(v.Picture ? PictureSeconds : 0);
        if (clock() >= v.GiveUp)
            FinishView(v, false);
    }

    void AwaitSurroundings(ViewRun v)
    {
        if (v.LoadUntil == null)
        {
            commands.LoadSurroundings();
            v.LoadUntil = clock().AddSeconds(LoadSeconds);
        }
        v.Loading = commands.Loading();
        if (v.Loading != null && clock() < v.LoadUntil)
            v.Ready = clock().AddSeconds(SettleSeconds);
    }

    public void Abort(string reason)
    {
        var p = path;
        if (p != null)
            FinishPath(p, "incomplete", reason);
        var r = route;
        if (r != null)
            FinishRoute(r, "incomplete", reason);
        recorder.Abort(reason);
        if (view is { } v)
        {
            view = null;
            Reject(v.Id, reason);
        }
    }

    void FinishPath(PathRun p, string status, string? error)
    {
        path = null;
        var end = clock();
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["status"] = status,
            ["id"] = p.Id,
            ["action"] = "path",
            ["request"] = p.Request,
            ["startUtc"] = p.T0.ToString("o", CultureInfo.InvariantCulture),
            ["endUtc"] = end.ToString("o", CultureInfo.InvariantCulture),
            ["plannedSeconds"] = p.Steps.Count * p.StepSeconds,
            ["durationSeconds"] = Math.Round((end - p.T0).TotalSeconds, 4),
            ["steps"] = p.Steps.Count,
            ["applied"] = p.Applied,
            ["skipped"] = p.Skipped,
            ["maxLateMs"] = Math.Round(p.MaxLateMs, 3),
            ["meanLateMs"] = p.Applied == 0 ? 0 : Math.Round(p.SumLateMs / p.Applied, 3),
            ["startView"] = p.Start.ToJson(),
            ["adjusted"] = new JArray(p.Adjusted),
            ["schedule"] = p.Schedule,
            ["utc"] = end.ToString("o", CultureInfo.InvariantCulture),
        };
        if (error != null)
            result["error"] = error;
        try
        {
            var r = commands.Read();
            result["camera"] = r.Active;
            result["view"] = r.Strategy.ToJson();
            result["line"] = CameraMath.Line(r.Strategy);
        }
        catch (Exception e)
        {
            result["camera"] = null;
            result["readError"] = e.Message;
        }
        try
        {
            Write(p.Id, result);
        }
        catch (Exception w)
        {
            log("could not write path result " + p.Id + ": " + w.Message);
        }
        log(
            "path "
                + p.Id
                + " "
                + status
                + "; "
                + p.Applied
                + "/"
                + p.Steps.Count
                + " steps, "
                + p.Skipped
                + " skipped, max late "
                + Math.Round(p.MaxLateMs, 1)
                + " ms"
                + (error == null ? "" : "; " + error)
        );
    }

    static int Integer(JObject q, string name, int min, int max)
    {
        var t = q[name];
        if (t == null || t.Type != JTokenType.Integer || (long)t < min || (long)t > max)
            throw new InvalidDataException(name + " must be an integer from " + min + " to " + max);
        return (int)(long)t;
    }

    void StartPath(string id, JObject q)
    {
        var degrees = JsonFields.Number(q, "rotateDegrees");
        var steps = Integer(q, "rotateSteps", 1, 720);
        var factor = JsonFields.Number(q, "zoomFactor");
        var zoomSteps = Integer(q, "zoomSteps", 0, 100);
        var stepSeconds = JsonFields.Number(q, "stepSeconds");
        if (Math.Abs(degrees) > 1440)
            throw new InvalidDataException("rotateDegrees must be within -1440..1440");
        if (!(factor > 0) || factor > 100)
            throw new InvalidDataException("zoomFactor must be greater than 0 and at most 100");
        if (stepSeconds < 0.02 || stepSeconds > 5)
            throw new InvalidDataException("stepSeconds must be from 0.02 to 5");
        var start = commands.Read().Strategy;
        var run = new PathRun(id, (JObject)q.DeepClone(), CameraMath.Path(start, degrees, steps, factor, zoomSteps))
        {
            Start = start,
            StepSeconds = stepSeconds,
            T0 = clock(),
        };
        path = run;
        log(
            "path "
                + id
                + " started: "
                + run.Steps.Count
                + " steps every "
                + stepSeconds.ToString(CultureInfo.InvariantCulture)
                + " s from "
                + CameraMath.Line(start)
        );
    }

    readonly string dir;
    readonly CameraCommands commands;
    readonly Func<DateTime> clock;
    readonly Func<double> seconds;
    readonly CameraRecorder recorder;
    readonly Action<string> log;
    readonly string version;
    public bool WorldLoaded;

    public RequestProcessor(
        string directory,
        CameraCommands commands,
        Func<DateTime> clock,
        Func<double> seconds,
        Action<string> log,
        string version
    )
    {
        this.version = version;
        dir = directory;
        this.commands = commands;
        this.clock = clock;
        this.log = log;
        this.seconds = seconds;
        recorder = new CameraRecorder(commands, clock, seconds, (id, r) => Answer(id, () => r), Reject);
    }

    public string? Notice => recorder.Notice;

    public string ResultPath(string id) => System.IO.Path.Combine(dir, "Camera-" + id + ".result.json");

    public int Poll()
    {
        if (view != null || !Directory.Exists(dir))
            return 0;
        var files = Directory
            .GetFiles(dir, "Camera-*.request.json")
            .OrderBy(File.GetCreationTimeUtc)
            .ThenBy(f => f, StringComparer.Ordinal)
            .ToArray();
        foreach (var f in files)
        {
            Handle(f);
            if (view != null)
                break;
        }
        return files.Length;
    }

    void Handle(string file)
    {
        string? id = null;
        try
        {
            JObject q;
            try
            {
                using (
                    var reader = new JsonTextReader(new StreamReader(file, Encoding.UTF8))
                    {
                        DateParseHandling = DateParseHandling.None,
                    }
                )
                {
                    q = JObject.Load(
                        reader,
                        new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }
                    );
                    while (reader.Read())
                        if (reader.TokenType != JsonToken.Comment)
                            throw new InvalidDataException("trailing request content");
                }
                id = q["id"]?.Type == JTokenType.String ? (string?)q["id"] : null;
            }
            finally
            {
                File.Delete(file);
            }
            if (
                id == null
                || !Regex.IsMatch(id, "\\A[a-f0-9]{32}\\z")
                || System.IO.Path.GetFileName(file) != "Camera-" + id + ".request.json"
            )
            {
                id = null;
                throw new InvalidDataException("request id must be 32 lowercase hex digits and match the file name");
            }
            if (File.Exists(ResultPath(id)))
            {
                var replay = id;
                id = null;
                throw new InvalidDataException("replayed request " + replay);
            }
            var action = q["action"]?.Type == JTokenType.String ? (string?)q["action"] : null;
            if (action == null || !Arguments.TryGetValue(action, out var args))
                throw new InvalidDataException("unknown action; use " + string.Join(", ", Arguments.Keys));
            var required = CommonFields.Concat(args).ToArray();
            var optional = OptionalArguments.TryGetValue(action, out var more) ? more : Array.Empty<string>();
            var actual = q.Properties().Select(p => p.Name).ToArray();
            if (required.Except(actual).Any() || actual.Except(required).Except(optional).Any())
                throw new InvalidDataException(
                    "fields for '"
                        + action
                        + "' must be exactly "
                        + string.Join(", ", required)
                        + (optional.Length == 0 ? "" : ", with optionally " + string.Join(", ", optional))
                );
            var schema = q["schemaVersion"];
            if (schema == null || schema.Type != JTokenType.Integer || (int)schema != 1)
                throw new InvalidDataException("schemaVersion must be 1");
            var issuedText = q["issuedUtc"];
            if (
                issuedText == null
                || issuedText.Type != JTokenType.String
                || !DateTime.TryParseExact(
                    (string?)issuedText,
                    "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var issued
                )
            )
                throw new InvalidDataException("issuedUtc must be an ISO 8601 UTC time ending in Z");
            if (Math.Abs((clock() - issued).TotalSeconds) > MaxAgeSeconds)
                throw new InvalidDataException("stale request (issued " + (string?)issuedText + ")");
            if (!WorldLoaded)
                throw new InvalidOperationException("no world is loaded");
            var running = path;
            if (running != null)
                throw new InvalidOperationException("busy: camera path " + running.Id + " is running");
            var routing = route;
            if (routing != null)
                throw new InvalidOperationException("busy: camera route " + routing.Id + " is running");
            if (recorder.Running)
                throw new InvalidOperationException("busy: a camera recording is running");
            if (action == "record")
            {
                recorder.Start(id, q, System.IO.Path.Combine(dir, "Camera-" + id + ".csv"));
                return;
            }
            if (action == "path")
            {
                StartPath(id, q);
                return;
            }
            if (action == "route")
            {
                StartRoute(id, q);
                return;
            }
            var picture = JsonFields.Flag(q, "picture");
            if (action == "view" || picture)
            {
                var started = action == "view" ? commands.Begin(CameraChange.FromJson(q)) : null;
                view = new ViewRun(id, started, picture, clock().AddSeconds(started == null ? 0 : SettleSeconds));
                return;
            }
            Answer(id, () => action == "get" ? commands.Get() : commands.SavePreset(JsonFields.Text(q, "name")));
        }
        catch (Exception e)
        {
            var message =
                e is System.Reflection.TargetInvocationException t && t.InnerException != null
                    ? t.InnerException.Message
                    : e.Message;
            if (id == null)
                log("request " + System.IO.Path.GetFileName(file) + " rejected: " + message);
            else
                Reject(id, message);
        }
    }

    void Answer(string id, Func<JObject> action)
    {
        try
        {
            var result = action();
            result["schemaVersion"] = 1;
            result["status"] = "ok";
            result["id"] = id;
            result["utc"] = clock().ToString("o", CultureInfo.InvariantCulture);
            Write(id, result);
            log("request " + id + " " + (string?)result["action"] + " -> " + (string?)result["line"]);
        }
        catch (Exception e)
        {
            Reject(id, e.Message);
        }
    }

    void Reject(string id, string message)
    {
        log("request " + id + " rejected: " + message);
        if (File.Exists(ResultPath(id)))
            return;
        try
        {
            Write(
                id,
                new JObject
                {
                    ["schemaVersion"] = 1,
                    ["status"] = "rejected",
                    ["id"] = id,
                    ["error"] = message,
                    ["utc"] = clock().ToString("o", CultureInfo.InvariantCulture),
                }
            );
        }
        catch (Exception w)
        {
            log("could not write rejection for " + id + ": " + w.Message);
        }
    }

    void Write(string id, JObject value)
    {
        value["helperVersion"] = version;
        var temp = ResultPath(id) + ".tmp";
        File.WriteAllText(temp, value.ToString(Formatting.None), new UTF8Encoding(false));
        File.Move(temp, ResultPath(id));
    }
}
