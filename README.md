# Railroader Scene Patcher

Railroader Scene Patcher is a DLL mod for Railroader. Map modders use it to move or repair supported scene objects. Players install it when a mod they use requires it.

> **Status:** Under development.

Author: CrankyAnt

## Download

There's no official release or mod package yet. Future releases will be available primarily on Nexus Mods and also on [GitHub Releases](https://github.com/CrankyAnt/RailroaderScenePatcher/releases).

## What this mod does

Map modders can move supported scene objects such as misplaced signs and bridges, or repair track markers with broken bindings. The patcher saves these changes with your mod. It applies them when players load the scene target map or a map that includes it as a map layer. Use Railroader's native map editor to change map data such as track and industry spans.

## Compatibility

- **Game version.** The patcher requires Railroader 0.6.2 or later. If Steam's default branch has an earlier version, switch to the Experimental branch. In your Steam Library, right-click Railroader and click **Properties**. Under **Game Versions & Betas**, select **experimental** and wait for Steam to finish downloading the update. See [Railroader's Experimental branch instructions](https://docs.railroadergame.com/experimental/#switching-to-experimental).
- **Platform.** Railroader's [Steam page](https://store.steampowered.com/app/1683150/Railroader/) lists 64-bit Windows. The installation steps below are for Windows.
- **Multiplayer.** The patcher is designed to apply scene changes on each computer when the scene target map loads or when a map that includes it as a map layer loads. The host and each client must install the required versions of the mod and the patcher and enable DLL mods on their own computer. Multiplayer hasn't been tested. See [how each peer applies changes](docs/guides/scene-patches/scene-patch-file-v1.md#application-on-each-peer).

Testing of scene edits covers the base-game map (`rr/bushnell-whittier`, terrain tile set `rr/nc-bryson`) and maps that include it as a map layer. In a separate play test on Everett, a map with its own terrain, the patcher skipped a scene patch file for the base-game map and showed a warning. The Everett map and save stayed intact. Scene edits on Everett and other maps with a different terrain tile set are untested.

## Install and enable the patcher

You install and update mods and manage DLL permissions on your own computer.

1. Install the mod you want to use and the version of Railroader Scene Patcher it requires. If either comes as a ZIP file, extract it first. Put each mod folder in `Documents\Railroader\Mods`, with `Info.json` directly inside the mod folder. If you changed [Railroader's home directory](https://docs.railroadergame.com/game/home-directory/), use its `Mods` folder.
2. In Railroader, open **Preferences**, select **Features**, and find the **Experimental** section. In 0.6.2, turn on **Allow Unsafe DLL Mods**. In 0.6.3, turn on **Allow DLL Mods** and confirm the change when prompted. This setting lets Railroader run DLL mods on your computer. Only install DLL mods from authors you trust.
3. Quit and reopen Railroader after installing the files, changing DLL permission, or replacing the patcher's DLL. Railroader needs a full restart to pick up those changes.
4. On the main menu, click **Mods** to open **Manage Mods**. Enable the mod that requires the patcher and click **Apply**. Railroader enables its installed dependency automatically. If the dependency is missing, incompatible, or blocked by DLL permission, check the reason shown in **Manage Mods**.

See Railroader's [mod installation guide](https://docs.railroadergame.com/modding/installing-mods/) and [DLL mod settings](https://docs.railroadergame.com/modding/dll-mods/).

## For map modders

See the [modder manual](docs/guides/scene-patches/modder-manual.md) for editing and distributing your own scene changes.

## Limitations

If more than one mod tries to change the same existing scene object, an informational overlap notice in the **Log** names the object and the mods. The notice alone can't tell you whether the changes conflict. The patcher continues in Railroader's load order without choosing a winner. Check each mod's description for its changes before deciding whether to use the mods together.

On some maps, the game creates every scene object the patcher checks while the map is running. The patcher lists no objects to edit on those maps, and its window explains why.

## Diagnostics

If a scene change fails to apply, look for a **Railroader Scene Patcher** warning in the game's **Log** window. If the **Log** can't show the warning, the patcher writes it to the Player log. On Windows, the Player log is at `%USERPROFILE%\AppData\LocalLow\Giraffe Lab LLC\Railroader\Player.log`.

For more detail, open **Preferences** and select the **Mods** tab. In the **Scene Patcher** section, turn on **Debug logging**, reproduce the problem, then turn the option off again.

## Report an issue

Follow any reporting instruction in the warning. If a patch definition is invalid, contact the author of the mod that supplied it. The warning may include the author's name and the mod's website. For a patcher fault or a failure with an unknown cause, report the issue through [GitHub Issues](https://github.com/CrankyAnt/RailroaderScenePatcher/issues). A warning about a scene patch file for a different map has no reporting instruction.

Include the full warning. It gives the supplying mod's name, its ID and version when available, the error, and the patcher and game versions. If an operation failed, the warning also names the operation and identifies the object if the patcher found it.

In your report, include the map you loaded, your Railroader and patcher versions, your operating system, the other mods you have installed, and the steps to reproduce the issue. If you collected a Player log, attach the relevant part. Remove personal information from any warning or log before sharing it.

## License

[MIT License](LICENSE.md) · [File license assignments](REUSE.toml)

## [Changelog](CHANGELOG.md)
