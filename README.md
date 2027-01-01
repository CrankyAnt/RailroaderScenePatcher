# Railroader Scene Patcher

Railroader Scene Patcher is a DLL mod for Railroader. Use it in Railroader's Map Editor to edit scene objects that map data doesn't cover, or install it when a mod you play with requires it.

## Download

Download Scene Patcher from [Nexus Mods](https://www.nexusmods.com/railroader/mods/2760). You can also get the same ZIP file from [GitHub Releases](https://github.com/CrankyAnt/RailroaderScenePatcher/releases). On GitHub, choose `RailroaderScenePatcher.zip`. The files named **Source code** don't work as a mod.

## What this mod does

In Railroader's Map Editor, map modders can move, rotate, disable, or duplicate supported scene objects such as signs, bridges, stations, spawn points, and grade crossings, and repair broken track bindings or crossing detection. The patcher saves those changes with the mod and applies them when a player loads the scene target map or a layered map that includes it. Use the Map Editor for native map data such as track, terrain, and industry spans.

## Compatibility

- **Game version.** Built for Railroader's Experimental branch, version 0.6.3 or later.
- **Platform.** Railroader's [Steam page](https://store.steampowered.com/app/1683150/Railroader/) lists 64-bit Windows. The installation steps below are for Windows.
- **Dependencies.** The patcher requires no other mods. Mods that ship scene patches list Railroader Scene Patcher as a required dependency.
- **Multiplayer.** The host and each player apply scene changes locally when they load the scene target map or a layered map that includes it. Everyone needs the same version of the map mod, and a version of Scene Patcher that is new enough for it. The game checks both when you join. It's best if everyone also uses the same version of Scene Patcher, because the game doesn't always check that. Each player must also enable DLL mods on their own computer. Multiplayer has been tested with a host and one client. See [how each peer applies changes](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/Scene-patch-file-v1#application-on-each-peer).
- **RR Editor Tools.** Scene Patcher works together with RR Editor Tools, tested with version 0.26.1. There is one known limitation with removed objects, which a later version of Scene Patcher will fix. See [Use Scene Patcher with RR Editor Tools](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/Use-RR-Editor-Tools).

Scene Patcher works on the base-game map and on maps built on it. Maps with their own terrain usually have no built-in objects for Scene Patcher to change.

## Install and enable the patcher

1. Install the mod you want to use and the version of Railroader Scene Patcher it requires. If either comes as a ZIP file, extract it first. Put each mod folder in `Documents\Railroader\Mods`, with `Info.json` directly inside the mod folder. If you changed [Railroader's home directory](https://docs.railroadergame.com/game/home-directory/), use its `Mods` folder.
2. In Railroader, open **Preferences**, select **Features**, and find the **Experimental** section. Enable **Allow DLL Mods** and confirm the change when prompted. This setting lets Railroader run DLL mods on your computer. Only install DLL mods from authors you trust.
3. Quit and reopen Railroader after installing the files, changing DLL permission, or replacing the patcher's DLL. Railroader needs a full restart to pick up those changes.
4. On the main menu, click **Mods** to open **Manage Mods**. Enable the mod that requires the patcher and click **Apply**. Railroader enables its installed dependency automatically. To use the patcher on its own in the Map Editor, enable **Scene Patcher** directly. If a dependency is missing, incompatible, or blocked by DLL permission, check the reason shown in **Manage Mods**.

To remove the patcher, disable it and any mods that require it in **Manage Mods**, quit Railroader, and delete its folder from `Documents\Railroader\Mods`.

See Railroader's [mod installation guide](https://docs.railroadergame.com/modding/installing-mods/) and [DLL mod settings](https://docs.railroadergame.com/modding/dll-mods/).

## Updates

The patcher can check GitHub for a newer stable release each time the game starts. This check is off by default. To enable it, open **Preferences** and select the **Mods** tab. In the **Scene Patcher** section, enable **Check for updates**.

If a newer release is available, the main menu shows a message with a button that opens the Nexus Mods page. You see this message once per version. The patcher never downloads or installs updates.

The update check sends no information about you, your mods, or your saves, but GitHub sees your IP address, as any website does. While the check is off, the patcher doesn't contact GitHub.

## For map modders

See the [Wiki](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki) for editing and distributing your own scene changes. The Wiki also covers installation and reporting problems for players.

## Limitations

The patcher applies the scene patch files in Railroader's load order. If mods set different values for the same setting of an existing scene object, the patcher uses the value from the mod that loads last. During play, the **Log** then shows an overlap notice with the object, the setting, and the mods, unless one of the mods requires the other.

On some maps, all the scene objects the patcher checks are created by the game while the map is running. The patcher lists no objects to edit on those maps, and its window explains why.

## Diagnostics

If a scene change fails to apply, look for a **Railroader Scene Patcher** warning in the game's **Log** window. If the **Log** can't show the warning, the patcher writes it to the Player log. On Windows, the Player log is at `%USERPROFILE%\AppData\LocalLow\Giraffe Lab LLC\Railroader\Player.log`.

For more detail, open **Preferences** and select the **Mods** tab. In the **Scene Patcher** section, turn on **Debug logging**, reproduce the problem, then turn the option off again.

## Report an issue

Follow any instructions in the warning for reporting the issue. If a scene patch file contains an invalid definition, contact the author of the mod that supplied it. The warning may include the author's name and the mod's website. For a patcher fault or a failure with an unknown cause, report the issue through [GitHub Issues](https://github.com/CrankyAnt/RailroaderScenePatcher/issues).

Include the full warning. It lists the supplying mod and its ID and version when available. It also shows the error, the patcher version, and the game version. If an operation failed, it identifies the operation and any object the patcher found.

In your report, include the map you loaded, your Railroader and patcher versions, your operating system, the other mods you have installed, and the steps to reproduce the issue. If you collected a Player log, attach the relevant part. Remove personal information from any warning or log before sharing it.

## License

This repository records per-file license assignments in [REUSE.toml](REUSE.toml) according to the REUSE specification.

Every tracked file is licensed under the [MIT License](LICENSE.md), free to use, modify, and redistribute. If you copy or build on this project, retain the original copyright and attribution to CrankyAnt as the MIT License requires.

The mod's ZIP file also includes [Harmony](https://github.com/pardeike/Harmony) by Andreas Pardeike, which uses the MIT License as well. The `Licenses` folder in the ZIP file contains the license texts for Harmony and the code Harmony includes.

## [Changelog](CHANGELOG.md)
