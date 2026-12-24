<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Camera helper

A test mod that sets Railroader's strategy camera to an exact view. An agent uses it through the MCP server in [`Tools/CameraMcp`](../CameraMcp), a script through `Request-Camera.ps1`, and a person through the panel in the game (F8). It only moves the camera and changes nothing in the world. It works in any test home and isn't part of Scene Patcher.

## Build and install the mod

You need Windows, the .NET 10 SDK or newer, and an installed Railroader 0.6.3 or later. Close the game and run this from the root of this repository. It builds the mod straight into the test home:

```powershell
dotnet build Tools/CameraHelper --configuration Release -p:GameManaged="<Railroader>\Railroader_Data\Managed" --output "<test home>\Mods\CameraHelper"
```

- The test home is the folder that the game gets with `-homedir`. Never install the mod in a personal game home.
- The mod needs **Unsafe DLL Mods** under **Preferences > Mods**, and must be turned on there itself.
- `GameTest.ps1` of the local test harness builds and installs the mod by itself.

To see which version runs, look at the title of the F8 panel, the first line of `CameraHelper.log`, or `helperVersion` in every answer. `Info.json` holds the number. Raise it with every change to the mod.

## Add the MCP server to a project

Build the server once on each computer. Run the command again after an update, with every agent session that uses the server closed:

```powershell
dotnet publish Tools/CameraMcp --configuration Release --output "$HOME\.local\RailroaderCamera"
```

For Claude Code, put this in `.mcp.json` in the root of the project:

```json
{
  "mcpServers": {
    "railroader-camera": { "command": "${USERPROFILE}/.local/RailroaderCamera/CameraMcp.exe" }
  }
}
```

For Codex, put this in `.codex/config.toml` in the root of the project, with your own path. Codex reads it only in a project that you trust:

```toml
[mcp_servers.railroader-camera]
command = 'C:\Users\<name>\.local\RailroaderCamera\CameraMcp.exe'
```

The server has two tools, `get_camera_view` and `move_camera`, which explain themselves. It finds the running game through its `-homedir`. If it can't reach the camera, the answer says what to do.

## Use the script

`Request-Camera.ps1` needs PowerShell 7.5 or later. It prints the new view as one line, with notes about anything that needs attention, then the path of the result file. After `-Center`, `centered.object` in that file is the name of what you pointed at.

```powershell
Tools/CameraHelper/Request-Camera.ps1                                              # shows the current view
Tools/CameraHelper/Request-Camera.ps1 -Right 5 -Orbit 90 -Zoom 0.5                 # combine what you like
Tools/CameraHelper/Request-Camera.ps1 -Picture view.jpg                            # also saves a picture
Tools/CameraHelper/Request-Camera.ps1 -Center 900,430 -PictureSize 1280,720        # points at something in it
Tools/CameraHelper/Request-Camera.ps1 -View 'camera x=4106.889 y=529 z=5269.223 yaw=70 pitch=20 distance=40'
Tools/CameraHelper/Request-Camera.ps1 -Record tour.csv -Seconds 60                 # records what you do with the camera
Tools/CameraHelper/Request-Camera.ps1 -SavePreset 'Front view'                     # -Preset brings it back
```

The script uses the one running game that has the mod. With a harness run (`-RunsRoot` or `GAMETEST_DATAROOT`) it uses that run, and `-RequestDirectory` names a request folder yourself.

`-Record` waits until you go to the game with Alt+Tab or a click on its title bar. Don't click inside the game view: that can select something. It then counts down in the game and records every frame: the view on the screen and the place of the pointer. It stops after `-Seconds`, at most 120, or when you switch to another window. The mouse and keyboard work as usual, and nothing else is recorded. `Request-FlightCheck.ps1` in `Tools/PerformanceProbe` plays the file.

## Values

A view is the point in the middle, the direction and the distance. Everything you leave out stays as it is. The values apply in the order of this table.

| MCP server | Script | Meaning |
| --- | --- | --- |
| | `-Preset` | Starts from a saved view |
| `centerX`, `centerY` | `-Center` with `-PictureSize` | Brings a point of the picture to the middle; the script needs the width and height of that picture |
| `x`, `y`, `z` | `-X`, `-Y`, `-Z` | Point in the middle in metres: east, height, north |
| `yaw` | `-Yaw` | Heading: 0 north, 90 east |
| `pitch` | `-Pitch` | Downward angle, -30 to 90 |
| `distance` | `-Distance` | Distance to the point in the middle, 1 to 500 m |
| `right`, `forward`, `up` | `-Right`, `-Forward`, `-Up` | Moves in metres |
| `turn` | `-Turn` | Turns on the spot |
| `orbit` | `-Orbit` | Goes around the point in the middle |
| `tilt` | `-Tilt` | Looks more from above |
| `distanceFactor` | `-Zoom` | Multiplies the distance |

- The answer reports what the game limits: pitch and distance outside their range, and a camera that the game lifted out of the ground.
- Pointing finds things with a collider, such as buildings, bridges, rails and the ground. It finds a mast, sign or post without one by the box around it, so a point just beside it may count too; the answer then says so (`centered.byBox` in the result file). That works up to 60 m from the camera, for things that the game draws, at most 2.5 m wide and 7 m long, with only ground or sky behind them. Otherwise the point goes through to what is behind, as it does with trees and grass. Check the name in the answer.
- When something with a collider hides the point after pointing, a note names it. A collider can be smaller than what you see: the top of a depot's roof hides a mast without a note. There is no note when the same call also moves the middle or turns, or for parts of the same object and ground behind ground.
- After a far jump a picture waits up to 15 seconds for the ground, the track and the objects. If something is still loading then, a note says so. Without a picture nothing waits, and there may be nothing to point at yet.

## Request files

The mod reads `Camera-<id>.request.json` and answers with `Camera-<id>.result.json` in `Requests` beside the mod, or in the `requestDirectory` that `CameraHelper.config.json` names. Besides `get`, `view` and `save-preset` it takes three timed actions, which `Request-Camera.ps1 -Record` and `Tools/PerformanceProbe` use:

- `path` turns and zooms in steps from the current view and returns to it.
- `route` flies along points of `[seconds, x, y, z, yaw, pitch, distance]`. With `drive` set to `input` it moves through the game's own movement input, written in `LateUpdate` because the game resets that input each `Update`. Between two equal points the camera stands still. A recording has two more numbers in each point, the place of the pointer as a share of the window's width and height. It plays with `drive` set to `set`, moves the pointer too, and stops when the game loses focus.
- `record` records a player's camera work for at most `seconds`, after `countdownSeconds`. The result names the CSV file.
