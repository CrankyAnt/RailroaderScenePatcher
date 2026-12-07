<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Recover a protected scene patch file

Use this guide when **Scene Patcher** protects the edited mod's `Data/scene-patches.json`. This can happen when the patcher can't read the file, the file has a missing or unsupported format version, the file names another map, or saving could alter how a number is written. Native **Save** leaves the protected file in place.

If the problem is an unreadable `Info.json`, correct that file and click **Read again**. **Start fresh** is only available for a problem in the scene patch file.

If the scene patch file changes outside an open session and the patcher can still read it, the **Version choice** panel offers **Use file version**, **Keep editor version**, and **Import**. If the patcher can't use the changed file, the **Repair** panel shows **File needs repair**. To keep the editor version in that case, the patcher first creates and verifies a backup. If the file was deleted, **Keep editor version** lets the next Save write the editor version without a backup.

## Read what is wrong

1. Open **Scene Patcher** in the native map editor and click the page icon for session details.
2. In **Scene patch file**, check the reason for protection, the JSON path (such as `sourceMap.mapId` or `modifications.place-board`), and the line numbers. A missing field shows **none** for line numbers. **Text there** shows up to eight lines and 1,200 characters and tells you how many lines it omitted. For an unreadable file, `(The file ends here.)` marks the actual end of the file. An open quote or bracket just before that marker belongs to the file. **Expected** shows the structure or value you need.
3. Click **Format reference** for the [scene patch file reference](scene-patch-file-v1.md) or **Recovery guide** for this guide.

For a readable file, this section also lists modifications that the patcher can't apply, such as content written by a later patcher. The patcher preserves those entries.

## Correct the file and read it again

1. If you edited the map in this session, save your native map work and reopen the editor. Recovery requires a session with no unsaved map work or changes to its Undo history.
2. Correct `Data/scene-patches.json` in a text editor. If a target is missing or its identity matches several objects, check the intended object's [inventory identity](inspect-scene-objects.md). You need one exact match. To keep content from a newer format version, use a patcher that can read it. Preserve any content you don't recognize unless you mean to remove it.
3. Click **Read again** and check the review. Click **Read again** to confirm or **Cancel** to keep the current file state.

If the patcher accepts the corrected file, it applies the modifications and tells you how many applied and which failed. It rereads the inventory and the mod's definitions. The file stays as you wrote it until you use **Save**. Edits preserve values outside the field you change. If the file still needs repair, it stays protected and the diagnosis updates.

## Start fresh

Use **Start fresh** only to remove the entire file's content, including content this patcher doesn't understand.

1. If you edited the map in this session, save your native map work and reopen the editor.
2. Click **Start fresh** and check the review. Click **Back up and start fresh** to confirm or **Cancel** to keep the current file.
3. Check **Scene patch file** or the result message for the backup path. The patcher saves and verifies a byte-for-byte copy next to the file at `scene-patches.json.backup-<id>`, even if the original isn't valid text. If it can't make the copy, the scene patch file stays protected.
4. Click native **Save** to replace the original with an empty file in format version 1. The new file names your map's bottom map layer. The backup stays in place until you remove it. Restore it by hand if needed.

If the original file or backup changes before Save, the patcher refuses to write anything and keeps both files. Your native map and terrain work stays unsaved. Reopen the native map editor to read the scene patch file again.

## Keep content you do not understand

The patcher preserves unknown fields at the root and inside known objects when it reads, edits, or saves the file. It also keeps modifications it can't apply. To edit or remove a modification with this content, change the file in a text editor and then read it again.

Save adds or raises the patcher dependency in `Info.json` when the scene patch file requires it. It keeps stricter minimums and other constraints and adds no upper bound. If a constraint excludes the required version, Save reports the problem and leaves that constraint in place.

## Keep the editor version while the file needs repair

Click **Keep editor version** to replace a file that needs repair with the version loaded in your session, including your edits. Check the relative backup path in the review. Confirm only if you want to keep a backup beside the file.

The patcher copies the changed file byte for byte and verifies the backup before Save can replace the original. If the backup fails, the original stays protected. Check the new backup path before retrying. After a successful backup, the diagnosis stays visible and its line numbers refer to the backup. To copy the diagnosis before backup, click **Copy** in the **Repair** panel. After backup, click **Copy to clipboard** in session details.

The file remains eligible for Save while the original stays unchanged, even if you change or delete the verified backup. If the original changes, review its new version before saving. If it becomes readable while it still has outside changes, the patcher shows `The file is readable again.` and offers the normal version choice.

Native **Save** writes the full editor version, including the content loaded at the start of the session, unknown content, and your edits. The patcher keeps the backup. Publishing the mod while the backup is there includes the backup. Delete it when you no longer need it.
