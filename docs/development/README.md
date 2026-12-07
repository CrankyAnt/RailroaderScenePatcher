<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development documentation

Developer notes for the main mod (`Src/`) and its development tools (`Tools/`).

## Contents

- [railroader.md](railroader.md): external Railroader, Unity, UI, logging, and multiplayer behavior.
- [extensions.md](extensions.md): packaging, out-of-inventory scope exclusions, and extension contracts.
- [test-tools.md](test-tools.md): the helper mods and scripts under `Tools/` for testing and profiling.
- [use-test-tools.md](use-test-tools.md): how to build, install and use the helper mods.

## Rules

- Never write code walkthroughs, class/method lists, test lists, or one-off build measurements.
- Keep every file under 60 lines and 450 words, using short bullets (~20 words per sentence).
- On every update, rewrite the whole file to weave in new facts, keep still-valid facts, and cut obsolete ones.
- Add to an existing file first; create a new file only when a topic truly fits none, and update this list.
