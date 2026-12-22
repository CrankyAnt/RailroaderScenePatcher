// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CameraHelper;

internal sealed class CameraLens
{
    static readonly string[] Names = { "x", "y", "z", "yaw", "pitch", "fieldOfView", "aspect" };
    readonly double[] values;

    CameraLens(double[] values)
    {
        this.values = values;
    }

    public CameraLens(double x, double y, double z, double yaw, double pitch, double fieldOfView, double aspect)
        : this(new[] { x, y, z, yaw, pitch, fieldOfView, aspect }) { }

    public double X => values[0];
    public double Y => values[1];
    public double Z => values[2];
    public double Yaw => values[3];
    public double Pitch => values[4];

    public JObject ToJson() => new JObject(Names.Select((name, i) => new JProperty(name, values[i])));

    public static CameraLens FromJson(JObject lens)
    {
        if (!lens.Properties().Select(p => p.Name).OrderBy(n => n).SequenceEqual(Names.OrderBy(n => n)))
            throw new InvalidDataException("lens must have exactly " + string.Join(", ", Names));
        return new CameraLens(Names.Select(name => JsonFields.Number(lens, name)).ToArray());
    }

    public double[] Direction(double fromLeft, double fromTop)
    {
        double half = Math.Tan(values[5] * Math.PI / 360);
        double across = (2 * fromLeft - 1) * half * values[6],
            upward = (1 - 2 * fromTop) * half;
        double a = Yaw * Math.PI / 180,
            p = Pitch * Math.PI / 180;
        var ray = new[]
        {
            Math.Sin(a) * Math.Cos(p) + Math.Cos(a) * across + Math.Sin(a) * Math.Sin(p) * upward,
            -Math.Sin(p) + Math.Cos(p) * upward,
            Math.Cos(a) * Math.Cos(p) - Math.Sin(a) * across + Math.Cos(a) * Math.Sin(p) * upward,
        };
        var length = Math.Sqrt(ray.Sum(d => d * d));
        return ray.Select(d => d / length).ToArray();
    }
}

internal sealed class SceneHit
{
    public SceneHit(string name, double x, double y, double z, double distance, bool byBox)
    {
        Name = name;
        X = x;
        Y = y;
        Z = z;
        Distance = distance;
        ByBox = byBox;
    }

    public readonly string Name;
    public readonly double X,
        Y,
        Z,
        Distance;
    public readonly bool ByBox;
    public string Whole => Name.Contains("/") ? Name.Substring(0, Name.LastIndexOf('/')) : Name;

    public JObject ToJson() =>
        new JObject
        {
            ["object"] = Name,
            ["byBox"] = ByBox,
            ["x"] = X,
            ["y"] = Y,
            ["z"] = Z,
            ["distance"] = Distance,
        };
}

internal sealed class ScreenPoint
{
    public ScreenPoint(double fromLeft, double fromTop, CameraLens? lens)
    {
        FromLeft = fromLeft;
        FromTop = fromTop;
        Lens = lens;
    }

    public readonly double FromLeft,
        FromTop;
    public readonly CameraLens? Lens;
}

internal sealed class CameraChange
{
    public static readonly string[] Fields =
    {
        "preset",
        "center",
        "x",
        "y",
        "z",
        "yaw",
        "pitch",
        "distance",
        "right",
        "forward",
        "up",
        "turn",
        "orbit",
        "tilt",
        "distanceFactor",
    };

    public string? Preset;
    public ScreenPoint? Center;
    public double? X,
        Y,
        Z,
        Yaw,
        Pitch,
        Distance;
    public double Right,
        Forward,
        Up,
        Turn,
        Orbit,
        Tilt;
    public double DistanceFactor = 1;

    public static CameraChange FromJson(JObject q)
    {
        if (!Fields.Any(name => q[name] != null))
            throw new InvalidDataException("give at least one of " + string.Join(", ", Fields));
        double? Optional(string name) => q[name] == null ? (double?)null : JsonFields.Number(q, name);
        return new CameraChange
        {
            Preset = q["preset"] == null ? null : JsonFields.Text(q, "preset"),
            Center = q["center"] == null ? null : Point(q["center"]),
            X = Optional("x"),
            Y = Optional("y"),
            Z = Optional("z"),
            Yaw = Optional("yaw"),
            Pitch = Optional("pitch"),
            Distance = Optional("distance"),
            Right = Optional("right") ?? 0,
            Forward = Optional("forward") ?? 0,
            Up = Optional("up") ?? 0,
            Turn = Optional("turn") ?? 0,
            Orbit = Optional("orbit") ?? 0,
            Tilt = Optional("tilt") ?? 0,
            DistanceFactor = Optional("distanceFactor") ?? 1,
        };
    }

    static ScreenPoint Point(JToken? token)
    {
        if (
            !(token is JObject center)
            || center.Properties().Any(p => p.Name != "x" && p.Name != "y" && p.Name != "lens")
        )
            throw new InvalidDataException("center must be an object with x, y and optionally lens");
        double x = JsonFields.Number(center, "x"),
            y = JsonFields.Number(center, "y");
        if (x < 0 || x > 1 || y < 0 || y > 1)
            throw new InvalidDataException("center lies outside the picture: x and y are fractions from 0 to 1");
        return new ScreenPoint(x, y, center["lens"] is JObject lens ? CameraLens.FromJson(lens) : null);
    }

    public CameraView From(CameraView view)
    {
        if (Center != null && (X ?? Y ?? Z) != null)
            throw new InvalidDataException("center already sets the point in the middle: leave out x, y and z");
        if (!(DistanceFactor > 0) || DistanceFactor > 100)
            throw new InvalidDataException("distanceFactor must be greater than 0 and at most 100");
        var v = new CameraView(
            X ?? view.X,
            Y ?? view.Y,
            Z ?? view.Z,
            Yaw ?? view.Yaw,
            Pitch ?? view.Pitch,
            Distance ?? view.Distance
        );
        var a = v.Yaw * Math.PI / 180;
        v.X += Math.Cos(a) * Right + Math.Sin(a) * Forward;
        v.Y += Up;
        v.Z += -Math.Sin(a) * Right + Math.Cos(a) * Forward;
        if (Turn != 0)
        {
            var eye = CameraMath.Eye(v);
            v.Yaw += Turn;
            v = CameraMath.Seen(eye[0], eye[1], eye[2], v.Yaw, v.Pitch, v.Distance);
        }
        v.Yaw += Orbit;
        v.Pitch += Tilt;
        v.Distance *= DistanceFactor;
        return v;
    }
}

internal sealed class StartedView
{
    public StartedView(CameraView requested, CameraView applied, List<string> notes, SceneHit? centered, string? preset)
    {
        Requested = requested;
        Applied = applied;
        Notes = notes;
        Centered = centered;
        Preset = preset;
    }

    public readonly CameraView Requested,
        Applied;
    public readonly List<string> Notes;
    public readonly SceneHit? Centered;
    public readonly string? Preset;

    public IEnumerable<string> Differences(CameraReading now)
    {
        var held = now.Strategy;
        var turned = Math.Abs(CameraMath.NormalizeYaw(held.Yaw - Applied.Yaw + 180) - 180);
        if (
            new[]
            {
                held.X - Applied.X,
                held.Y - Applied.Y,
                held.Z - Applied.Z,
                turned,
                held.Pitch - Applied.Pitch,
                held.Distance - Applied.Distance,
            }.Any(d => Math.Abs(d) > 0.1)
        )
        {
            yield return "something else moves the camera, such as a key or the mouse; asked for "
                + CameraMath.Line(Applied);
            yield break;
        }
        if (now.Lens is { } lens)
        {
            var lifted = lens.Y - CameraMath.Eye(Applied)[1];
            if (lifted > 0.1)
                yield return string.Format(
                    CultureInfo.InvariantCulture,
                    "the ground is in the way: the game lifted the camera {0:0.#} m, so it looks {1:0.#} degrees down "
                        + "instead of {2:0.#}",
                    lifted,
                    lens.Pitch,
                    Applied.Pitch
                );
        }
    }
}

internal static class JsonFields
{
    public static double Number(JObject q, string name)
    {
        var t = q[name];
        if (t == null || (t.Type != JTokenType.Float && t.Type != JTokenType.Integer))
            throw new InvalidDataException(name + " must be a number");
        var d = (double)t;
        if (!CameraMath.Finite(d))
            throw new InvalidDataException(name + " must be finite");
        return d;
    }

    public static string Text(JObject q, string name)
    {
        var t = q[name];
        if (t == null || t.Type != JTokenType.String)
            throw new InvalidDataException(name + " must be a string");
        return (string?)t ?? throw new InvalidDataException(name + " must be a string");
    }

    public static bool Flag(JObject q, string name)
    {
        var t = q[name];
        if (t != null && t.Type != JTokenType.Boolean)
            throw new InvalidDataException(name + " must be true or false");
        return t != null && (bool)t;
    }
}
