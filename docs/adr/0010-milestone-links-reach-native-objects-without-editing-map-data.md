<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Milestone links reach native objects without editing map data

A scene patch file can link a Prop or a structure from the native map editor to a milestone, so that the object shows only from the linked build phase or completion on. The link names the object by its map object name and decides only when the object shows. Its placement and every other value stay in native map data, which the patcher still never writes, and no other scene patch editing function applies to it. The reason is that the game shows a Prop from the start and unlocks a structure for a milestone only under the name that the milestone lists, while the native map editor offers no control for either. The cost is that renaming a linked object in the native map editor breaks its link until the modder links it again. See ADR 0005 and ADR 0007, which continue to hold for placement and map data.
