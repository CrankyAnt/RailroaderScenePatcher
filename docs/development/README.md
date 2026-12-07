<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development documentation

Reference and instructions for working on Railroader Scene Patcher and its development tools.

## Contents

- [Railroader and Unity behavior](railroader.md) records the game and engine behavior the patcher relies on.
- [Mod packaging and extension contracts](extensions.md) lists the build output, inventory exclusions, and rules for extensions.
- [Development tools](test-tools.md) lists the helper mods and scripts for testing and profiling.
- [Use the development tools](use-test-tools.md) explains how to build, install, and run helper mods.

## Rules

- Never write code walkthroughs, class/method lists, test lists, or one-off build measurements.
- Keep every file under 60 lines and 450 words, using short bullets (~20 words per sentence).
- When updating a file, review it in full. Integrate new facts, keep current ones, and remove obsolete ones.
- Add material to an existing file when it fits. If you add a file for a new topic, update this list.
