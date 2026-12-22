// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CameraMcp;

internal sealed class CameraTools
{
    const string PictureHelp =
        "Set to true to also get a picture of the game window, with its menus and windows. After a jump to a far place it "
        + "waits up to 15 seconds for the surroundings; a note tells when something is still loading.";
    const string GameHelp =
        "Only needed when more than one game runs: the test home folder or the process id of the game.";
    static readonly string[] Compass =
    [
        "north",
        "north-east",
        "east",
        "south-east",
        "south",
        "south-west",
        "west",
        "north-west",
    ];

    readonly ConcurrentDictionary<int, SeenPicture> pictures = new();

    sealed record SeenPicture(int Width, int Height, JsonNode Lens);

    [McpServerTool(
        Name = "get_camera_view",
        Title = "Get the camera view",
        ReadOnly = true,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Tells where the camera of the running Railroader game is and, if asked, shows a picture of the game window. "
            + "Changes nothing.\n"
            + "A view is the point in the middle (x runs from west to east, z from south to north, y is the height, in "
            + "metres), the heading in which the camera looks (yaw: 0 north, 90 east), how steeply it looks down (pitch: "
            + "0 level, 90 straight down) and its distance to that point in metres."
    )]
    public Task<CallToolResult> GetCameraView(
        [Description(PictureHelp)] bool picture = false,
        [Description(GameHelp)] string? game = null,
        CancellationToken cancel = default
    ) => Run(game, _ => new JsonObject { ["action"] = "get", ["picture"] = picture }, cancel);

    [McpServerTool(
        Name = "move_camera",
        Title = "Move the camera",
        ReadOnly = false,
        Destructive = false,
        OpenWorld = false
    )]
    [Description(
        "Moves the camera of the running Railroader game and returns the new view. It starts from where the camera is now, "
            + "and everything you leave out stays as it is. Combine as many values as you like in one call. It only moves the "
            + "camera: it selects, changes and saves nothing in the world.\n"
            + "The values apply in this order: centerX with centerY, or x, y, z; yaw, pitch, distance; right, forward, up; "
            + "turn; orbit; tilt; distanceFactor. yaw, pitch, orbit and tilt swing the camera around the point in the middle; "
            + "only turn keeps the camera in its place. Notes in the answer tell what the game limited, such as a camera "
            + "that it lifted out of the ground, and what solid thing hides the point you pointed at.\n"
            + "Example, to look closer and more from above at something at pixel 900, 430 of your last picture: "
            + "{\"centerX\": 900, \"centerY\": 430, \"distanceFactor\": 0.4, \"tilt\": 15, \"picture\": true}"
    )]
    public Task<CallToolResult> MoveCamera(
        [Description(
            "Brings what you see at this point of the last picture from this server to the middle of the screen: pixels "
                + "from the left edge of that picture. Needs centerY. The answer names what you hit. A mast, sign or post "
                + "without a collider is found by the box around it, up to 60 metres away and only with ground or sky behind it; "
                + "otherwise you hit what is behind it. Trees and grass always let the point through."
        )]
            double? centerX = null,
        [Description("Goes with centerX: pixels from the top edge of the picture.")] double? centerY = null,
        [Description("Point in the middle, metres from west to east.")] double? x = null,
        [Description("Height of the point in the middle, in metres.")] double? y = null,
        [Description("Point in the middle, metres from south to north.")] double? z = null,
        [Description("Heading in degrees: 0 looks north, 90 east, 180 south, 270 west.")] double? yaw = null,
        [Description("Downward angle in degrees, -30 to 90: 0 looks level, 90 straight down.")] double? pitch = null,
        [Description("Distance from the camera to the point in the middle, 1 to 500 metres.")] double? distance = null,
        [Description("Moves sideways, in metres. Negative moves left.")] double? right = null,
        [Description("Moves ahead over the ground in the heading of the camera, in metres. Negative moves back.")]
            double? forward = null,
        [Description("Moves up, in metres. Negative moves down.")] double? up = null,
        [Description("Turns the camera on the spot, in degrees. Positive looks more to the right.")]
            double? turn = null,
        [Description(
            "Goes around the point in the middle and keeps looking at it, in degrees. Positive goes clockwise as seen from "
                + "above; 180 shows the other side."
        )]
            double? orbit = null,
        [Description("Looks more from above, in degrees. Negative looks from lower down.")] double? tilt = null,
        [Description("Multiplies the distance: 0.5 comes twice as close, 2 goes twice as far.")]
            double? distanceFactor = null,
        [Description(PictureHelp)] bool picture = false,
        [Description(GameHelp)] string? game = null,
        CancellationToken cancel = default
    ) =>
        Run(
            game,
            running =>
            {
                var body = new JsonObject { ["action"] = "view", ["picture"] = picture };
                if (centerX != null || centerY != null)
                    body["center"] = Center(running, centerX, centerY);
                foreach (
                    var (name, value) in new[]
                    {
                        ("x", x),
                        ("y", y),
                        ("z", z),
                        ("yaw", yaw),
                        ("pitch", pitch),
                        ("distance", distance),
                        ("right", right),
                        ("forward", forward),
                        ("up", up),
                        ("turn", turn),
                        ("orbit", orbit),
                        ("tilt", tilt),
                        ("distanceFactor", distanceFactor),
                    }
                )
                    if (value != null)
                        body[name] = value;
                return body.Count > 2
                    ? body
                    : throw new CameraProblemException("Give at least one value to change, or use get_camera_view.");
            },
            cancel
        );

    JsonObject Center(RunningGame running, double? x, double? y)
    {
        if (x is not { } left || y is not { } top)
            throw new CameraProblemException("Give both centerX and centerY.");
        if (!pictures.TryGetValue(running.ProcessId, out var seen))
            throw new CameraProblemException(
                "centerX and centerY point into the last picture from this server, and there is none yet. Call "
                    + "get_camera_view with picture: true first."
            );
        if (left < 0 || left > seen.Width || top < 0 || top > seen.Height)
            throw new CameraProblemException(
                $"That point lies outside the last picture, which is {seen.Width} x {seen.Height} pixels."
            );
        return new JsonObject
        {
            ["x"] = left / seen.Width,
            ["y"] = top / seen.Height,
            ["lens"] = seen.Lens.DeepClone(),
        };
    }

    async Task<CallToolResult> Run(string? game, Func<RunningGame, JsonObject> build, CancellationToken cancel)
    {
        try
        {
            var running = RunningGame.Find(game);
            var answer = await CameraRequest.Send(running, build(running), cancel);
            var content = new List<ContentBlock>();
            if (answer["picture"] is JsonObject taken && (string?)taken["file"] is { } file)
            {
                content.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(file, cancel), "image/jpeg"));
                CameraRequest.Discard(file);
                pictures.TryRemove(running.ProcessId, out _);
                if (answer["lens"] is { } lens)
                    pictures[running.ProcessId] = new(Whole(taken["width"]), Whole(taken["height"]), lens.DeepClone());
            }
            content.Insert(0, new TextContentBlock { Text = Describe(running, answer) });
            return new CallToolResult { Content = content };
        }
        catch (Exception e)
            when (e is CameraProblemException or IOException or UnauthorizedAccessException or JsonException)
        {
            return Refusal(e.Message);
        }
    }

    static CallToolResult Refusal(string text) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = text }] };

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> CheckArguments(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next
    ) =>
        (context, cancel) =>
            WrongArguments(context) is { } problem ? ValueTask.FromResult(Refusal(problem)) : next(context, cancel);

    static string? WrongArguments(RequestContext<CallToolRequestParams> context)
    {
        if (context.MatchedPrimitive is not McpServerTool tool || context.Params?.Arguments is not { } given)
            return null;
        var known = tool.ProtocolTool.InputSchema.GetProperty("properties");
        var unknown = given.Keys.Where(name => !known.TryGetProperty(name, out _)).ToList();
        if (unknown.Count > 0)
            return $"Unknown: {string.Join(", ", unknown)}. This tool takes "
                + string.Join(", ", known.EnumerateObject().Select(p => p.Name))
                + ".";
        var wrong = given
            .Select(argument => (argument.Key, argument.Value, Kinds: Kinds(known.GetProperty(argument.Key))))
            .Where(argument => !argument.Kinds.Contains(Kind(argument.Value)))
            .Select(argument => $"{argument.Key} takes {Expected(argument.Kinds)}, not {argument.Value.GetRawText()}.")
            .ToList();
        return wrong.Count > 0 ? string.Join(" ", wrong) : null;
    }

    static List<string?> Kinds(JsonElement property)
    {
        var type = property.GetProperty("type");
        return type.ValueKind == JsonValueKind.Array
            ? [.. type.EnumerateArray().Select(kind => kind.GetString())]
            : [type.GetString()];
    }

    static string Kind(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? "boolean"
            : value.ValueKind.ToString().ToLowerInvariant();

    static string Expected(List<string?> kinds) =>
        kinds.Contains("number") ? "a number"
        : kinds.Contains("boolean") ? "true or false"
        : "text";

    static int Whole(JsonNode? value) => (int)Number(value);

    static double Number(JsonNode? value) =>
        value?.GetValue<double>() ?? throw new JsonException("the answer of the camera helper lacks a number");

    static string N(JsonNode? value) => N(Number(value));

    static string N(double value) => (Math.Round(value, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);

    static string Describe(RunningGame running, JsonObject answer)
    {
        var text = new StringBuilder();
        var lens = answer["lens"];
        if ((string?)answer["camera"] == "Strategy")
        {
            var view = answer["view"];
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"View: x={N(view?["x"])} y={N(view?["y"])} z={N(view?["z"])} yaw={N(view?["yaw"])} pitch={N(view?["pitch"])} distance={N(view?["distance"])}"
            );
        }
        else
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"The game's {(string?)answer["camera"]} camera is active. move_camera starts from this spot and switches to the strategy camera, the one that looks at a point from a distance."
            );
        if (lens != null)
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"The camera itself is at x={N(lens["x"])} y={N(lens["y"])} z={N(lens["z"])} and looks {Direction(Number(lens["yaw"]))}, {Slope(Number(lens["pitch"]))}."
            );
        if ((string?)answer["followCar"] is { Length: > 0 } car)
            text.AppendLine(CultureInfo.InvariantCulture, $"It follows car {car}; move_camera ends that.");
        if (answer["centered"] is { } hit)
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"You pointed at: {(string?)hit["object"]}, at x={N(hit["x"])} y={N(hit["y"])} z={N(hit["z"])}.{((bool?)hit["byBox"] == true ? " It was found by the box around it, so you may have pointed just beside it." : "")}"
            );
        foreach (var note in answer["adjusted"] as JsonArray ?? [])
            text.AppendLine(CultureInfo.InvariantCulture, $"Note: {(string?)note}.");
        if (answer["picture"] is { } taken)
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"Picture: {N(taken["width"])} x {N(taken["height"])} pixels. centerX and centerY of move_camera point into it."
            );
        if ((string?)answer["pictureError"] is { } problem)
            text.AppendLine(CultureInfo.InvariantCulture, $"No picture: {problem}.");
        text.Append(
            CultureInfo.InvariantCulture,
            $"Game: {running.Home}, camera helper {(string?)answer["helperVersion"]}."
        );
        return text.ToString();
    }

    static string Slope(double pitch) => $"{N(Math.Abs(pitch))} degrees {(pitch < 0 ? "up" : "down")}";

    static string Direction(double yaw) => Compass[(int)Math.Round(yaw / 45) % 8];
}
