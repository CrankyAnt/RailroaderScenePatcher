<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development documentation

Reference and instructions for working on Railroader Scene Patcher and its development tools.

## Contents

- [Railroader game behavior](railroader.md) lists the closed-source game behavior the patcher depends on.
- [Mod packaging and extension contracts](extensions.md) lists the build output, inventory exclusions, and rules for extensions.
- [Development tools](test-tools.md) lists the helper mods and scripts for testing and profiling.
- [Use the development tools](use-test-tools.md) explains how to build, install, and run helper mods.

## Rules

- Never write code walkthroughs, class or method lists, test lists, or one-off build measurements.
- Never write `:line` references, explanations of this repository's own code, or general Unity, C#, or Harmony knowledge.
- Record game quirks only in `railroader.md`, which stays at most 600 words and is never split to escape that limit.
- Keep every other document in this folder at most 300 words, with sentences of about 20 words.
- Review a file in full when you update it, and remove every fact that no longer holds.
- List every document in this folder under Contents.
