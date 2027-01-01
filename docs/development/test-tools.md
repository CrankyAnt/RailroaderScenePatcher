<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

Testing and profiling helpers under `Tools/`; keys in parentheses toggle a window. Build against `GameManaged` with `-p:BuildArtifactsRoot`; install only in a separate test home. The scripts need Windows and PowerShell 7.5 or later; the start of each script explains its parameters.

## Helper mods

- **NativeObservation** (`F11`) records patcher traces and live culling, collider, crossing and inventory state.
  - Keep `Attempt trace: ` and its JSON payload unchanged; NativeObservation parses them from `Application.logMessageReceived`.
  - `F4` writes a pointer readout: `hovered` is the topmost raycast hit under the pointer, `selected` the selected object.
  - `Inventory dump` rows give `kind` (the scene kind), `structure` (the schema id) and, for listed objects kept out of the patcher's scope, `reason`.
  - Its crossing readout avoids `TrackSpan.Length`, whose cache goes stale.
- **SceneFaultSwitch** (`F9`) arms one-shot mutation and persistent read faults.
  - Needs a `-p:SceneFaults=true` patcher build, output under `faults/`.
  - Mutations before a fault change live state; **Recheck** can trip `between-addition-steps`.
  - `after-taking-over` trips once Scene Patcher has taken an object over from RR Editor Tools, before the check of the result.
- **SceneFactsDump** captures the scene objects around the camera to `facts.jsonl.gz`.
  - `SceneFactsDump.config.json` beside the mod names two existing folders outside the test home: `requestDirectory` and `outputDirectory`.
  - The output folder needs the index `scene-identity.jsonl`. `py -3.13 Export-SceneIdentity.py <database> <index>` makes it from the offline extraction of the base map.
  - An empty file `<label>.request` in the request folder starts a capture once the camera stands still. `<label>.result.json` in the output folder reports the result.
- **TerrainHeightReadout** (`F10`) reads terrain height at points **A**, **B** or the cursor.
  - Wait for `Terrain updated` on **Details**; only built tiles sample.
- **VisualPartsViewer** (`Ctrl+F7`, Map Editor) lists renderers below a path, bounds in map coordinates.
- **PerformanceProbe** measures frame, latency, geometry, audio and UI metrics via `Request-*.ps1`.

    | Script | What it reads |
    | --- | --- |
    | `Request-Window.ps1` | Frame times, and with `-Mode timed` the patcher's methods, for a number of seconds |
    | `Request-FlightCheck.ps1` | The same while the camera flies a route file |
    | `Request-LagCheck.ps1` | Frame times during one turn and zoom at the current view |
    | `Request-Counters.ps1` | The names of the game's own counters |
    | `Request-Geometry.ps1` | Meshes, bounds and culling of an object, also compared with an earlier result |
    | `Request-Handlers.ps1` | Event handlers that are still attached, to find leaks |
    | `Request-Watch.ps1` | Every moment that an object becomes active or inactive |
    | `Request-Audio.ps1` | State, time and volume of each sound of a crossing |
    | `Request-TrackMarker.ps1` | Where `Track.Graph` has a track marker registered |
    | `Request-MilePost.ps1` | The origin that the game keeps for a milepost prefix |
    | `Request-PassengerStops.ps1` | Spans, named locations and agents of passenger stops |
    | `Request-UiStyle.ps1` | Place, text, font, colors and state of the parts of a window |

  - p50 and p95 are nearest rank over the sorted samples: the value at index `ceiling(q × count) − 1`.
  - `Request-FlightCheck.ps1 -FrameLimit off` lifts the frame limit and VSync for one window. It also records main thread, render thread and GPU time per frame, and focus.
    - These counters lag a few frames behind the frame times: compare them over a flight, not frame by frame. A missing value is `null`, and so is GPU time whose median exceeds 1.5 times the frame time, the limit of the game's own overlay.
  - `-Counters` of `Request-Window.ps1` and `Request-FlightCheck.ps1` records named counters of the game for every frame. `Request-Counters.ps1` lists the names in this build of the game.
    - A name that starts with `loop:` is a step of Unity's frame loop, such as `loop:PostLateUpdate.PlayerUpdateCanvases`. Its value is the main thread's time in that step, waiting included.
    - The result file `Performance-<id>.result.json` has the values under `counters.series`, one per row of `frames`, times in nanoseconds. A frame without a sample has `null`.
  - `-Mode timed` gives per method the calls, the total time and the own time (`selfTicks`, without the timed methods it calls), also per second of the window (`perSecond`). Timing costs frame time, mostly in methods that call many timed methods.
  - `Request-FlightCheck.ps1` plays a route file. A recording of `Request-Camera.ps1 -Record` is one too: it repeats the view and pointer place of every frame.
  - A window takes at most 130 seconds, so a recording of 120 seconds fits.
- **AudioCapture** records what the player hears to a WAV file via `Request-AudioCapture.ps1`. `Request-Audio.ps1` of PerformanceProbe reads the state of the sounds instead.
- **CameraHelper** (`F8`) and its MCP server **CameraMcp** set exact camera views; see [its README](../../Tools/CameraHelper/README.md).
- **GamePilot** does in the running game what `Request-Game.ps1` asks, without clicks: opens, saves and loads railroads and the Map Editor, drives trains, fills cars, plays milestones, and reports the state of the world. `Get-Help Request-Game.ps1 -Full` lists the actions.
  - It works only in the test home `C:\TMP\RailroaderMapResearch\RuntimeHome`.
  - A dialog of the game ends an action that takes time, and the error has the text of the dialog.

## Mouse, keyboard and pictures

- **GameInput** sends mouse and keyboard steps to the test game and takes pictures of its window, many steps in one call of `Send-Input.ps1`. It needs no mod.

## Shared support

- **GameTestRuns** has the functions in `GameTestRequests.ps1` with which every `Request-*.ps1` finds the current run, sends a request and waits for the answer.
  - `current.json` in the `Runs` folder names the folder of the run. `deploy.json` there names the folder of each helper mod, and the process of the game under `launch`.
  - The `Runs` folder comes from `-RunsRoot`, else from `GAMETEST_DATAROOT`, else from `C:\TMP\RailroaderGameTest`.
- **ProbeTargetCheck** fails a PerformanceProbe build unless every patcher target resolves to one method.

## Release package

- **ReleasePackage** builds and checks `RailroaderScenePatcher.zip`. It needs PowerShell 7 and a clean checkout.
  - `Build-ReleasePackage.ps1 -GameManaged <Railroader_Data/Managed> [-OutputDirectory <folder>]` builds the ZIP and prints its SHA-256. The default folder is `RailroaderScenePatcherRelease` in the temporary folder.
  - The lists under `archives` in `.github/ci-config.yml` name the files in the ZIP. The release kinds `stable` and `beta` hold the same list. A file that the build adds or drops fails the check until both lists follow.
  - `Update-ReleaseNotes.ps1 -Version <version>` copies that version's entry in `CHANGELOG.md` to `.github/release-notes.md`, the body of the release. Run it after each change of the entry and commit both files.
  - The tag `v<version>` publishes a stable release. The tag `beta-v<version>` publishes a beta as a prerelease on GitHub, which doesn't become the latest release. Each release, stable or beta, takes the next higher `major.minor.patch` number, because the game doesn't read a version such as `1.1.1-beta`.
  - `verify-release.sh <folder> <tag>` runs the checks that CI runs before publication, on a ZIP in that folder.
  - A new Harmony version can merge other code: compare `Harmony-merged-code.txt` with it.

## Wiki

- **WikiBanners** draws the banners at the top of the Wiki pages as WebP files. It needs Python 3.12 or later, ImageMagick, and Microsoft Edge or Google Chrome.
  - `python Tools/WikiBanners/Draw-Banners.py <folder> [banner ...]` draws the named banners, or all of them. In a clone of the Wiki, the folder is `images/design`.
  - A new page gets a scene function and a line in `BANNERS`. The number there is the tile of the line that the landscape shows. `kit.py` holds the objects, the colors and the lettering.
  - The banner `use-rr-editor-tools` has no scene here; only its picture in the Wiki exists.
