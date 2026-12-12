#!/usr/bin/env python3
"""Run canonical Lane 0 preview captures (Godot --drive + Headless --export-body) and assemble
a self-contained HTML comparison page via scripts/art/preview-page.py.

Two modes:
  --mode baseline-repo   Build the Lane 0 baseline preview directly from committed renders in
                         plans/evidence/ plus live Headless --export-body GLB exports (works
                         without an X11 display).
  --mode live            Launch Godot against the 4 canonical preview scenes across Noon (Tick 600),
                         Golden Hour (Tick 1067) and Night (Tick 1451), collect family_bodies
                         telemetry and screenshots, export representative GLB lineups, and build
                         the self-contained HTML comparison page.
"""

from __future__ import annotations

import argparse
import datetime as dt
import json
import os
import re
import subprocess
import sys
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[2]

# Representative families exported via Borough.Headless --export-body for Blender studio look-dev.
DEFAULT_EXPORTS: list[dict[str, Any]] = [
    {"family": "rowhouses", "frontage": 8, "depth": 12, "storeys": 3, "lineup": 6, "seed": 1},
    {"family": "house-staggered-gables", "frontage": 24, "depth": 16, "storeys": 2, "lineup": 4, "seed": 3},
    {"family": "house-mansion-colonial", "frontage": 40, "depth": 24, "storeys": 2, "lineup": 3, "seed": 5},
    {"family": "shop-house-gabled-oriel", "frontage": 12, "depth": 12, "storeys": 3, "lineup": 4, "seed": 2},
    {"family": "perimeter-brick-loggia", "frontage": 32, "depth": 16, "storeys": 5, "lineup": 2, "seed": 4},
    {"family": "tower-stepped-point", "frontage": 116, "depth": 116, "storeys": 45, "lineup": 1, "seed": 1},
]

# Canonical Godot --drive scenes (Noon=600, Golden Hour=1067, Night=1451; Tick 0 is 05:00).
CANONICAL_SCENES: list[dict[str, Any]] = [
    {
        "id": "rowhouses",
        "label": "Rowhouses",
        "ruleset": "rulesets/rowhouses.toml",
        "citizens": 1000,
        "seed": 1,
        "views": [
            {"distance": "55 m (Street)", "focus": (40, 14, 55), "tilt": 18, "turns": 0},
            {"distance": "140 m (Game)", "focus": (48, 16, 140), "tilt": 30, "turns": 0},
            {"distance": "320 m (Aerial)", "focus": (48, 24, 320), "tilt": 50, "turns": 0},
        ],
    },
    {
        "id": "wide-contemporary",
        "label": "Wide Contemporary",
        "ruleset": "rulesets/gridded.toml",
        "citizens": 10000,
        "seed": 1,
        "views": [
            {"distance": "60 m (Street)", "focus": (440, 284, 60), "tilt": 20, "turns": 2},
            {"distance": "140 m (Game)", "focus": (440, 284, 140), "tilt": 28, "turns": 2},
            {"distance": "360 m (Aerial)", "focus": (451, 340, 360), "tilt": 45, "turns": 2},
        ],
    },
    {
        "id": "midrise-perimeter",
        "label": "Midrise & Slabs",
        "ruleset": "rulesets/platted.toml",
        "citizens": 40000,
        "seed": 1,
        "views": [
            {"distance": "90 m (Street)", "focus": (180, 180, 90), "tilt": 22, "turns": 0},
            {"distance": "200 m (Game)", "focus": (180, 180, 200), "tilt": 32, "turns": 0},
            {"distance": "450 m (Aerial)", "focus": (180, 180, 450), "tilt": 48, "turns": 0},
        ],
    },
    {
        "id": "downtown-towers",
        "label": "Downtown Towers",
        "ruleset": "rulesets/platted.toml",
        "citizens": 40000,
        "seed": 1,
        "views": [
            {"distance": "120 m (Street)", "focus": (128, 128, 120), "tilt": 20, "turns": 1},
            {"distance": "240 m (Game)", "focus": (128, 128, 240), "tilt": 35, "turns": 1},
            {"distance": "480 m (Aerial)", "focus": (128, 128, 480), "tilt": 50, "turns": 1},
        ],
    },
]

TIMES_OF_DAY: list[tuple[str, int]] = [
    ("Noon", 600),
    ("Golden Hour", 1067),
    ("Night", 1451),
]


def run_exports(out_dir: Path, preset: str) -> list[dict[str, Any]]:
    glb_dir = out_dir / "glb"
    glb_dir.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault("NUGET_PACKAGES", str(Path.home() / ".nuget" / "packages"))
    results: list[dict[str, Any]] = []
    for spec in DEFAULT_EXPORTS:
        glb_path = glb_dir / f"{spec['family']}.glb"
        cmd = [
            "dotnet", "run", "--no-build", "--project", str(ROOT / "src/Borough.Headless"), "--",
            "--export-body", spec["family"],
            "--appearance", str(ROOT / preset),
            "--frontage", str(spec["frontage"]),
            "--depth", str(spec["depth"]),
            "--storeys", str(spec["storeys"]),
            "--lineup", str(spec["lineup"]),
            "--seed", str(spec["seed"]),
            "--out", str(glb_path),
        ]
        proc = subprocess.run(cmd, cwd=ROOT, env=env, capture_output=True, text=True, check=True)
        info = json.loads(proc.stdout)
        info["output"] = str(glb_path.relative_to(out_dir))
        results.append(info)
    return results


def parse_family_bodies_log(log_text: str) -> dict[str, Any]:
    match = re.search(r"family_bodies\t(\d+)\t(\d+) meshes\t(\d+) layers\t([\d.]+) ms", log_text)
    if not match:
        return {}
    return {
        "bodies": int(match.group(1)),
        "unique_meshes": int(match.group(2)),
        "instance_layers": int(match.group(3)),
        "placement_ms": float(match.group(4)),
    }


def write_drive_script(path: Path, start_tick: int, views: list[dict[str, Any]], shot_dir: Path, prefix: str) -> list[tuple[dict[str, Any], Path]]:
    lines = [
        f"{start_tick + 1} pause",
        f"{start_tick + 1} ui family-bodies on 600",
        f"{start_tick + 1} speed 5",
    ]
    tick = start_tick + 2
    outputs: list[tuple[dict[str, Any], Path]] = []
    for idx, view in enumerate(views):
        e, n, dist = view["focus"]
        shot_path = shot_dir / f"{prefix}-{idx:02d}.png"
        lines.append(f"{tick} pause")
        lines.append(f"{tick} focus {e} {n} {dist}")
        lines.append(f"{tick} tilt {view['tilt']}")
        for _ in range(view.get("turns", 0)):
            lines.append(f"{tick} turn left")
        lines.append(f"{tick} speed 5")
        tick += 1
        lines.append(f"{tick} pause")
        lines.append(f"{tick} focus {e} {n} {dist}")
        lines.append(f"{tick} tilt {view['tilt']}")
        lines.append(f"{tick} shoot {shot_path}")
        if idx == 0:
            lines.append(f"{tick} draw {shot_dir / (prefix + '-draw.tsv')}")
        lines.append(f"{tick} speed 5")
        tick += 1
        outputs.append((view, shot_path))
    lines.append(f"{tick} quit")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return outputs


def build_baseline_repo_manifest(out_dir: Path, exports: list[dict[str, Any]]) -> dict[str, Any]:
    """Assemble the Lane 0 baseline comparison manifest from committed evidence renders + GLB exports."""
    ev = ROOT / "plans/evidence"
    rel = lambda p: os.path.relpath(p, out_dir)

    shots = [
        {
            "scene": "Rowhouses & Narrow Houses",
            "distance": "Street / Near",
            "time": "Noon",
            "src": rel(ev / "appearance-families/runs-h3-street.png"),
            "caption": "Narrow detached houses: flat dark-slate glass, flush elevations, faceted spherical trees and clean ground contact.",
        },
        {
            "scene": "Rowhouses & Narrow Houses",
            "distance": "Game Camera",
            "time": "Noon",
            "src": rel(ev / "appearance-families/terraces-rowhouses-street.png"),
            "caption": "Rowhouse terraces: strong roof silhouette variety, uniform green open blocks and bare dark flat roofs.",
        },
        {
            "scene": "Wide Contemporary & Mid-Century",
            "distance": "Street / Near",
            "time": "Noon",
            "src": rel(ev / "appearance-families/wide-house-street.png"),
            "caption": "Wide houses (staggered gables, pavilions, flat setback, span): great silhouette variety; flat roofs and matte glass stand out.",
        },
        {
            "scene": "Wide Contemporary & Mid-Century",
            "distance": "Game Camera",
            "time": "Noon",
            "src": rel(ev / "appearance-families/wide-house-deep.png"),
            "caption": "Deep wide houses: large featureless flat membrane roofs dominate the aerial read.",
        },
        {
            "scene": "Shop Houses & Workshops",
            "distance": "Street / Near",
            "time": "Noon",
            "src": rel(ev / "appearance-families/shops-gabled-oriel.png"),
            "caption": "Gabled oriel shop house: rich masonry and bay massing, but opaque dark shopfront glass, no contact AO and thin gable verge edges.",
        },
        {
            "scene": "Shop Houses & Workshops",
            "distance": "Game Camera",
            "time": "Noon",
            "src": rel(ev / "appearance-families/detached-shops-game.png"),
            "caption": "Detached shops & gardens: strong block-interior character; flat roofs and window glazing are primary upgrade targets.",
        },
        {
            "scene": "Midrise & Slabs",
            "distance": "Game Camera",
            "time": "Noon",
            "src": rel(ev / "midrise-families/midrise-variation.png"),
            "caption": "Prewar apartments & panel slabs: uniform punched-hole facades and large bare asphalt roof decks.",
        },
        {
            "scene": "Midrise & Slabs",
            "distance": "Street / Near",
            "time": "Noon",
            "src": rel(ev / "midrise-families/slab-street.png"),
            "caption": "Panel slab elevation: unbroken 16+ storey grid without articulation breaks or window specular depth.",
        },
        {
            "scene": "Downtown Towers & Far View",
            "distance": "Street / Near",
            "time": "Noon",
            "src": rel(ev / "tall-families/shell-tower-podium.png"),
            "caption": "Tower podium & shafts: crisp spandrel/fin massing, but rigid perimeter cone planters and monochrome mid-century palette.",
        },
        {
            "scene": "Downtown Towers & Far View",
            "distance": "Game Camera",
            "time": "Noon",
            "src": rel(ev / "tall-families/shell-tower-aerial.png"),
            "caption": "Downtown skyline: 0/4/0 contemporary tower forms; uniform dark/white extrusions and flat bare crowns.",
        },
        {
            "scene": "Downtown Towers & Far View",
            "distance": "Far / Aerial (1,000 m)",
            "time": "Noon",
            "src": rel(ev / "far-bodies/final/1000.jpg"),
            "caption": "Far view (1,000 m): midrise/tower far bodies hold silhouette, while low-rise flat roofs wash toward road grey.",
        },
    ]

    return {
        "eyebrow": "BOROUGH / PROCEDURAL BUILDING EVOLUTION / LANE 0 BASELINE",
        "title": "Baseline Visual Audit & Preview Harness (Round 0)",
        "summary": (
            "Pinned baseline before Lanes 1–6 touch the game. Every subsequent lane adds its candidate options "
            "directly to this comparison page so we can side-by-side and curtain-overlay every change across "
            "scenes, distances and times of day before merging."
        ),
        "look_at_first": (
            "Switch through all 5 scenes using the Scene pills and inspect: (1) flat opaque dark-slate windows "
            "with no night emission, (2) bare dark flat roofs and tower podium decks, (3) razor-sharp building-to-ground "
            "seams without contact AO, and (4) the Headless GLB export table at the bottom confirming zero-Godot Blender export."
        ),
        "options": [
            {
                "id": "baseline",
                "label": "Current Shipped Baseline (main @ 179ceee1)",
                "status": "baseline",
                "reason": "Reference state before Lanes 1–6; strong silhouettes, ready for per-instance palettes, glass/night shader, rooftop kits and grammar consolidation.",
                "shots": shots,
            }
        ],
        "metrics": [
            {
                "lane": "Lane 0 Baseline",
                "preset_lines": 4759,
                "preset_families": 140,
                "preset_paint_blocks": 388,
                "builder_files": 13,
                "night_glass_shader": "Missing on FamilyBodies",
                "paint_in_body_key": "Yes (splits MultiMesh)",
            }
        ],
        "exports": exports,
        "rounds": [
            {
                "date": dt.date.today().isoformat(),
                "round": "Round 0 — Lane 0 Baseline & Harness",
                "changes": (
                    "Added Borough.Headless --export-body GLB exporter, standardized self-contained HTML comparison "
                    "page builder (scripts/art/preview-page.py) and canonical capture runner (scripts/art/capture-preview.py)."
                ),
                "feedback": "Baseline established; ready to review and begin Lane 1 (BodyKey & INSTANCE_CUSTOM palettes).",
            }
        ],
    }


def run_live_captures(out_dir: Path, preset: str, option_id: str, option_label: str, status: str, reason: str,
                      godot_bin: str, scenes_filter: set[str] | None, times_filter: set[str] | None) -> tuple[dict[str, Any], list[dict[str, Any]]]:
    shot_dir = out_dir / "shots" / option_id
    drive_dir = out_dir / "drives" / option_id
    shot_dir.mkdir(parents=True, exist_ok=True)
    drive_dir.mkdir(parents=True, exist_ok=True)

    shots: list[dict[str, Any]] = []
    metrics: list[dict[str, Any]] = []
    for scene in CANONICAL_SCENES:
        if scenes_filter and scene["id"] not in scenes_filter:
            continue
        for time_label, start_tick in TIMES_OF_DAY:
            if times_filter and time_label.lower() not in times_filter:
                continue
            prefix = f"{scene['id']}-{time_label.lower().replace(' ', '-')}"
            drive_path = drive_dir / f"{prefix}.drive"
            planned = write_drive_script(drive_path, start_tick, scene["views"], shot_dir, prefix)
            cmd = [
                godot_bin, "--path", str(ROOT / "src/Borough.Godot"), "--",
                "--ruleset", str(ROOT / scene["ruleset"]),
                "--citizens", str(scene["citizens"]),
                "--seed", str(scene["seed"]),
                "--start-at", str(start_tick),
                "--appearance", str(ROOT / preset),
                "--drive", str(drive_path),
            ]
            proc = subprocess.run(cmd, cwd=ROOT, capture_output=True, text=True, check=True)
            tel = parse_family_bodies_log(proc.stdout + "\n" + proc.stderr)
            if tel:
                metrics.append({"option": option_label, "scene": scene["label"], "time": time_label, **tel})
            for view, shot_path in planned:
                shots.append({
                    "scene": scene["label"],
                    "distance": view["distance"],
                    "time": time_label,
                    "src": os.path.relpath(shot_path, out_dir),
                    "caption": f"{scene['label']} · {view['distance']} · {time_label} (Tick {start_tick})",
                })

    option = {"id": option_id, "label": option_label, "status": status, "reason": reason, "shots": shots}
    return option, metrics


def main() -> None:
    parser = argparse.ArgumentParser(description="Capture Borough building previews and build a self-contained HTML page.")
    parser.add_argument("--mode", choices=["baseline-repo", "live"], default="baseline-repo")
    parser.add_argument("--out-dir", type=Path, default=ROOT / "artifacts/previews/building-evolution")
    parser.add_argument("--preset", default="appearance/test-street")
    parser.add_argument("--option-id", default="baseline")
    parser.add_argument("--option-label", default="Baseline")
    parser.add_argument("--status", default="baseline")
    parser.add_argument("--reason", default="")
    parser.add_argument("--godot", default=os.environ.get("GODOT_BIN", "godot"))
    parser.add_argument("--scenes", default="", help="Comma-separated scene ids for --mode live.")
    parser.add_argument("--times", default="", help="Comma-separated times (noon,golden hour,night) for --mode live.")
    parser.add_argument("--skip-exports", action="store_true")
    args = parser.parse_args()

    args.out_dir.mkdir(parents=True, exist_ok=True)
    exports = [] if args.skip_exports else run_exports(args.out_dir, args.preset)

    if args.mode == "baseline-repo":
        manifest = build_baseline_repo_manifest(args.out_dir, exports)
    else:
        scenes_filter = {s.strip() for s in args.scenes.split(",") if s.strip()} or None
        times_filter = {t.strip().lower() for t in args.times.split(",") if t.strip()} or None
        option, metrics = run_live_captures(
            args.out_dir, args.preset, args.option_id, args.option_label, args.status, args.reason,
            args.godot, scenes_filter, times_filter,
        )
        manifest_path = args.out_dir / "manifest.json"
        if manifest_path.exists():
            manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
            manifest["options"] = [o for o in manifest.get("options", []) if o.get("id") != option["id"]] + [option]
            manifest["metrics"] = [m for m in manifest.get("metrics", []) if m.get("option") != option["label"]] + metrics
            if exports:
                manifest["exports"] = exports
        else:
            manifest = {
                "eyebrow": "BOROUGH / PROCEDURAL BUILDING EVOLUTION",
                "title": "Building Visuals & Engine Comparison",
                "summary": "Live matched captures across canonical scenes, camera distances and times of day.",
                "options": [option],
                "metrics": metrics,
                "exports": exports,
                "rounds": [{
                    "date": dt.date.today().isoformat(),
                    "round": f"Captured {option['label']}",
                    "changes": f"Added live captures for '{option['id']}'.",
                }],
            }

    manifest_path = args.out_dir / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")

    html_out = args.out_dir / "index.html"
    subprocess.run(
        [sys.executable, str(ROOT / "scripts/art/preview-page.py"), str(manifest_path), "-o", str(html_out)],
        cwd=ROOT,
        check=True,
    )


if __name__ == "__main__":
    main()
