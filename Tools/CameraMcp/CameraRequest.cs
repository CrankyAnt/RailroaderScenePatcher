// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CameraMcp;

internal static class CameraRequest
{
    const int TimeoutSeconds = 30;

    public static async Task<JsonObject> Send(RunningGame game, JsonObject body, CancellationToken cancel)
    {
        if (!Directory.Exists(game.RequestDirectory))
            throw new CameraProblemException(
                $"The request folder of the camera helper is missing: {game.RequestDirectory}. Start the game again."
            );
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var answer = await SendOnce(game, body, clock, cancel);
            if ((string?)answer["status"] == "ok")
                return answer;
            var error = (string?)answer["error"] ?? "no reason given";
            if (
                error.StartsWith("stale request", StringComparison.Ordinal)
                && clock.Elapsed.TotalSeconds < TimeoutSeconds
            )
                continue;
            throw new CameraProblemException(
                error == "no world is loaded"
                    ? "The game runs, but no world is loaded. Load a save or open a map in the Map Editor, then try again."
                    : $"The camera helper refused this: {error}."
            );
        }
    }

    static async Task<JsonObject> SendOnce(RunningGame game, JsonObject body, Stopwatch clock, CancellationToken cancel)
    {
        var id = Guid.NewGuid().ToString("N");
        body["schemaVersion"] = 1;
        body["id"] = id;
        body["issuedUtc"] = DateTime.UtcNow.ToString("o");
        var stem = Path.Combine(game.RequestDirectory, "Camera-" + id);
        await File.WriteAllTextAsync(stem + ".tmp", body.ToJsonString(), cancel);
        File.Move(stem + ".tmp", stem + ".request.json");
        try
        {
            while (!File.Exists(stem + ".result.json"))
            {
                if (clock.Elapsed.TotalSeconds > TimeoutSeconds)
                    throw new CameraProblemException(
                        $"The game didn't answer within {TimeoutSeconds} seconds. It is probably loading a world, or it hangs. "
                            + "Look at the game window and try again."
                    );
                await Task.Delay(50, cancel);
            }
            var answer = JsonNode.Parse(await File.ReadAllTextAsync(stem + ".result.json", cancel));
            return answer as JsonObject ?? throw new JsonException("the answer of the camera helper is no object");
        }
        finally
        {
            Discard(stem + ".request.json");
            Discard(stem + ".result.json");
        }
    }

    public static void Discard(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
