# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
"""Export identity evidence from the offline scene extraction."""

import argparse
from collections import defaultdict
import json
from pathlib import Path
import sqlite3


def local_id(pointer):
    if pointer["m_FileID"] != 0:
        raise ValueError("Expected an in-scene transform reference")
    return pointer["m_PathID"]


def export(database, output):
    with sqlite3.connect(database.resolve().as_uri() + "?mode=ro", uri=True) as db:
        metadata = dict(db.execute("SELECT key, value FROM metadata"))
        if metadata["scene"] != "level5":
            raise ValueError("This index expects the base-map level5 extraction")
        sha, = db.execute("SELECT sha256 FROM files WHERE file = 'level5'").fetchone()
        names = dict(db.execute("SELECT id, name FROM objects"))
        types = defaultdict(list)
        transforms = {}
        for path_id, owner, kind, script, assembly, status, fields in db.execute(
            "SELECT id, object_id, class_name, script_class, assembly, status, fields_json FROM components"
        ):
            if kind == "MonoBehaviour" and (not script or not assembly):
                raise ValueError(f"Unresolved script component {path_id}")
            types[owner].append(f"{assembly}:{script}" if script else kind)
            if kind in ("Transform", "RectTransform"):
                if status != "exact":
                    raise ValueError(f"Unresolved transform {path_id}")
                fields = json.loads(fields)
                if local_id(fields["m_GameObject"]) != owner:
                    raise ValueError(f"Wrong GameObject owner for transform {path_id}")
                pose = [[fields[key][axis] for axis in axes] for key, axes in (
                    ("m_LocalPosition", "xyz"), ("m_LocalRotation", "xyzw"), ("m_LocalScale", "xyz")
                )]
                transforms[path_id] = (
                    owner, local_id(fields["m_Father"]), list(map(local_id, fields["m_Children"])), pose
                )

    roots = [path_id for path_id, (_, parent, _, _) in transforms.items() if parent == 0]
    root_counts = defaultdict(int)
    for root in roots:
        root_counts[names[transforms[root][0]]] += 1
    records = []
    by_path = defaultdict(list)
    seen = set()

    def walk(transform_id, parent, names_so_far, child_indexes):
        owner, expected_parent, children, pose = transforms[transform_id]
        if expected_parent != parent or owner in seen:
            raise ValueError(f"Inconsistent hierarchy at GameObject {owner}")
        seen.add(owner)
        path = [*names_so_far, names[owner]]
        record = {
            "id": str(owner), "path": path, "childIndexes": child_indexes,
            "rootNameUnique": root_counts[path[0]] == 1, "components": sorted(types[owner]),
        }
        records.append(record)
        by_path[tuple(path)].append((record, pose))
        for index, child in enumerate(children):
            walk(child, transform_id, path, [*child_indexes, index])

    for root in roots:
        walk(root, 0, [], [])
    if len(seen) != len(names) or len(seen) != len(transforms):
        raise ValueError("Offline transform hierarchy did not cover every object")
    for matches in by_path.values():
        if len(matches) > 1:
            for record, pose in matches:
                record["duplicatePathPose"] = pose
                record["indistinguishable"] = sum(
                    other["components"] == record["components"] and other_pose == pose
                    for other, other_pose in matches
                ) > 1

    header = {
        "schemaVersion": 1, "sceneFile": "level5", "sceneSha256": sha,
        "buildIndex": 5, "sceneAsset": "Assets/Scenes/BushnellWhittier-MapManager.unity",
        "unityVersion": metadata["unity_version"], "count": len(records),
    }
    with output.open("x", encoding="utf-8", newline="\n") as handle:
        for record in [header, *records]:
            handle.write(json.dumps(record, ensure_ascii=False, separators=(",", ":")) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("database", type=Path)
    parser.add_argument("output", type=Path)
    options = parser.parse_args()
    export(options.database, options.output)
