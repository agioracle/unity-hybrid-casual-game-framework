#!/usr/bin/env python3
"""Minimal config export demo: copies validated JSON source tables from Sources/ConfigSource/ to Assets/Game/Data/Configs/Tables/."""
import json
import pathlib
import shutil

ROOT = pathlib.Path(__file__).resolve().parents[2]
SRC = ROOT / "Sources" / "ConfigSource"
DST = ROOT / "Assets" / "Game" / "Data" / "Configs" / "Tables"

def main() -> None:
    DST.mkdir(parents=True, exist_ok=True)
    for src_file in sorted(SRC.glob("*.json")):
        json.loads(src_file.read_text(encoding="utf-8"))
        dst_file = DST / src_file.name
        shutil.copy2(src_file, dst_file)
        print(f"Exported {src_file.name} -> {dst_file.relative_to(ROOT)}")

if __name__ == "__main__":
    main()
