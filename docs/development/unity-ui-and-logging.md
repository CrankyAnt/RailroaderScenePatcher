<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Unity UI, input, and logging

Railroader and Unity behavior that the input, UI, overlay, and logging code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`, and `Tools/` starts at the repository root.

## World input

- `MapEditorController` and `ObjectPicker` call `ClaimPrimaryPress` in `Update`, after the patcher's `Update`. The patcher reads the claim in `LateUpdate` and acts on the press the next frame (`World/InspectionInputBlocker.cs:248`, `Railroader/UiAccess.cs:54`).
- `MapEditorController.HandleMouseInput` handles reserved tools and visible gizmo handles, and `PickAt` handles ordinary selection. `ObjectPicker` can activate a world object before it falls back to `TrackContextMenu.TryShow`. Each path needs its own block (`Railroader/WorldInputHooks.cs:62`, `:68`).
- `GameInput.IsMouseOverUI` blocks clicks, pan, and rotation, and reads the cached `EventSystem` hover state. Take the patcher's native window and drag image out of hit tests before you read it (`World/InspectionInputBlocker.cs:192`, `:223`).
- `EventSystem` hover includes only canvases with a raycaster. The world overlay has none, so a postfix adds it to `IsMouseOverUI` (`Railroader/WorldInputHooks.cs:172`).
- Strategy-camera zoom checks `IsMouseOverGameWindow`, which uses `WindowManager.HitTest` instead of UI raycasts. An invisible native window covers the patcher's own UI (`World/InspectionInputBlocker.cs:101`).
- A Map Editor reload replaces the `WindowManager` and orphans windows parented to the old one. Renew the native window after a reload (`World/InspectionInputBlocker.cs:121`).
- `TransformGizmo` clears hover and pointer ownership in its own `Update` while `Visible` is false (`Railroader/WorldInputHooks.cs:227`).
- In the Map Editor, a mouse button-up over exposed world is a selection click one tick later. The compact window moves only after that (`Core/Editing/CompactRail.cs:89`, `UI/Window/CompactRailController.cs:61`).

## Unity UI and scenes

- `GameInput` tooltips hit only the `UI` layer, and native builders leave rows and disclosures on `Default`. Set the layer yourself (`Railroader/ClickedTooltips.cs:58`, `UI/Window/NativePresentation.cs:175`).
- The overlay canvas runs at execution order 32000, after the camera has moved (`World/Overlay/OverlayCanvas.cs:15`).
- `HideFlags.HideAndDontSave` keeps the icon texture through scene unloads (`World/Overlay/OverlayIcons.cs:63`).
- `DontDestroyOnLoad` objects live in a scene that `SceneManager` doesn't list (`Session/SceneHierarchy.cs:118`).
- `WindowManager.CreateWindowWithComponent` saves the window layout, and instantiating `windowPrefab` doesn't (`Tools/VisualPartsViewer/ViewerHost.cs:29`).
- The `Graphic.canvasRenderer` getter adds a missing `CanvasRenderer`. Read-only code uses `GetComponent` (`Tools/PerformanceProbe/UiStyleCapture.cs:127`).
- `OnAudioFilterRead` runs on Unity's audio thread. It only copies samples for the main thread (`Tools/AudioCapture/AudioCapture.cs:19`).

## Logging and Preferences

- Railroader drops mod logger `Debug` lines without `-logLevelDebug`. `PatcherLog` writes debug lines at `Info` with a `[debug]` tag (`Session/LogOutputs.cs:14`, `:19`).
- The mod logger reads each line as a message template, so literal braces are doubled (`Session/LogOutputs.cs:15`).
- `MessageLog` copies Log window rows to `Player.log`. A native row goes to `PatcherLog` only when the Log window can't show it (`Core/Runtime/NativeRows.cs:60`).
- Mods share **Preferences > Mods** through the `AppDomain` slot `ashenmare.preferences-mods.v1`, which another mod can own (`Session/PreferencesModsTab.cs:16`).
