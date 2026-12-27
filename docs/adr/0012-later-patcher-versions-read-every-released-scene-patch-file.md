<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Later patcher versions read every released scene patch file

Every patcher version reads the scene patch files that earlier released versions wrote, with the same meaning, so that a patcher update never requires a mod to be published again. Players update the patcher and their mods at different times, and some mods are never updated. A new function therefore adds members to the file, while a released member keeps its name, meaning and allowed values. The format version rises only for a change that can't be made that way, and the patcher then keeps reading the earlier formats. The cost is that a poorly chosen member stays, and that the code that reads an earlier format is never removed. The other direction isn't promised: an earlier patcher version doesn't know later functions, so Save raises the minimum patcher version of a mod that uses them. ADR 0003 covers how unknown content is preserved.
