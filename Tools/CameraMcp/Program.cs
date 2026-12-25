// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using CameraMcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

var version = typeof(CameraTools).Assembly.GetName().Version?.ToString(3) ?? "unknown";
var tools = new CameraTools();
var options = new McpServerOptions
{
    ServerInfo = new Implementation { Name = "railroader-camera", Version = version },
    ServerInstructions =
        "Places the camera of a running Railroader test game exactly, so that you don't have to steer it with mouse and "
        + "keyboard. Start with get_camera_view and picture: true to see the game, then use move_camera. Both find the "
        + "running game by themselves and say what to do when they can't reach it.",
    ToolCollection = [McpServerTool.Create(tools.GetCameraView), McpServerTool.Create(tools.MoveCamera)],
    Filters = { Request = { CallToolFilters = { CameraTools.CheckArguments } } },
};
await using var transport = new StdioServerTransport("railroader-camera");
await using var server = McpServer.Create(transport, options);
await server.RunAsync();
