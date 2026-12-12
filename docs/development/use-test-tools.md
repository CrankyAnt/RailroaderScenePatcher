<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Use the development tools

Use a separate test home to run helper mods from `Tools/`. The [development tools reference](test-tools.md) describes what each tool does.

## Build a tool

Build against the installed game assemblies and send the output to an absolute path outside the repository.

```powershell
dotnet build Tools/<Tool> -c Release -p:GameManaged="<Railroader_Data/Managed>" -p:BuildArtifactsRoot="<dir>"
```

## Install a tool in a test home

1. Copy `Info.json` and the tool's DLL from the build output into a folder named after the tool under the test home's `Mods` directory.
1. Enable DLL mods in the test profile.

## Inspect renderers with VisualPartsViewer

1. In the Map Editor, press <kbd>Ctrl</kbd>+<kbd>F7</kbd> to open VisualPartsViewer.
1. Enter the full hierarchy path and click **Inspect**. Start the path with the scene name, as Scene Patcher's **Identity** shows it, or with a root object of a loaded scene. For Ela, use `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge`, then `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge Scenery`.
1. Read each renderer's bounds. The center is in map coordinates, as the Map Editor and Scene Patcher show positions, so it doesn't change when the camera moves the floating origin.
1. Click **Hide** or **Hide group** to see what disappears.
1. Click **Restore all** to show the hidden renderers again. The viewer also restores them when you close the window, inspect another path, or unload the map.
