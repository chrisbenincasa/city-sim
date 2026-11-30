#!/usr/bin/env python3
"""Build a single self-contained HTML visual comparison page from a JSON manifest.

Follows .claude/live-rules/rules/visual-comparison-page.md:
- Single self-contained HTML file (all images embedded as data URIs, no external runtime assets).
- Side-by-side comparison of any two options, curtain-slider / opacity overlay, and all-options grid.
- Switchers for scene, camera distance (including the game camera) and time of day.
- Recommended / rejected badges with one-line rationale per option.
- Telemetry diff table (meshes, layers, instances, triangles, timings) and dated round log.
"""

from __future__ import annotations

import argparse
import base64
import html
import io
import json
import mimetypes
from pathlib import Path
from typing import Any


def encode_image(path: Path, max_width: int | None, jpeg_quality: int | None) -> tuple[str, int]:
    """Return (data_uri, encoded_bytes) for an image file, optionally resizing via Pillow if installed."""
    raw = path.read_bytes()
    if max_width is not None or jpeg_quality is not None:
        try:
            from PIL import Image  # type: ignore

            with Image.open(io.BytesIO(raw)) as img:
                if max_width and img.width > max_width:
                    new_h = max(1, round(img.height * (max_width / img.width)))
                    img = img.resize((max_width, new_h), Image.Resampling.LANCZOS)
                buf = io.BytesIO()
                if jpeg_quality is not None:
                    if img.mode in ("RGBA", "LA", "P"):
                        bg = Image.new("RGB", img.size, (24, 32, 37))
                        rgba = img.convert("RGBA")
                        bg.paste(rgba, mask=rgba.split()[-1])
                        img = bg
                    else:
                        img = img.convert("RGB")
                    img.save(buf, format="JPEG", quality=jpeg_quality, optimize=True)
                    mime = "image/jpeg"
                else:
                    img.save(buf, format="PNG", optimize=True)
                    mime = "image/png"
                data = buf.getvalue()
                return f"data:{mime};base64,{base64.b64encode(data).decode('ascii')}", len(data)
        except ImportError:
            pass

    mime = mimetypes.guess_type(path.name)[0] or "image/png"
    return f"data:{mime};base64,{base64.b64encode(raw).decode('ascii')}", len(raw)


def resolve_manifest(manifest_path: Path, max_width: int | None, jpeg_quality: int | None) -> tuple[dict[str, Any], int]:
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    base_dir = manifest_path.parent
    total_img_bytes = 0
    cache: dict[str, tuple[str, int]] = {}

    for option in manifest.get("options", []):
        for shot in option.get("shots", []):
            src = shot.get("src", "")
            if not src or src.startswith("data:"):
                continue
            resolved = (base_dir / src).resolve()
            if not resolved.exists():
                raise FileNotFoundError(f"Shot image not found: {resolved} (from {src})")
            key = str(resolved)
            if key not in cache:
                uri, size = encode_image(resolved, max_width, jpeg_quality)
                cache[key] = (uri, size)
                total_img_bytes += size
            shot["src"] = cache[key][0]
            shot.setdefault("source_path", src)

    return manifest, total_img_bytes


TEMPLATE = r"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>__TITLE__</title>
<style>
:root {
  --bg: #10161a;
  --surface: #172026;
  --surface-2: #1f2a31;
  --ink: #e2e8ea;
  --ink-soft: #b2c0c4;
  --muted: #7e9094;
  --rule: #2d3b43;
  --accent: #62b6c1;
  --accent-bg: #152b30;
  --good: #6cc08b;
  --good-bg: #172d22;
  --warn: #d8a73f;
  --warn-bg: #2b2313;
  --bad: #d9756c;
  --bad-bg: #2e1918;
  --sans: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
  --mono: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
}
:root[data-theme="light"] {
  --bg: #e9ece9;
  --surface: #fafbfa;
  --surface-2: #eef1ee;
  --ink: #171c1e;
  --ink-soft: #3d484b;
  --muted: #62706e;
  --rule: #c7cfc9;
  --accent: #24727e;
  --accent-bg: #dceced;
  --good: #256f46;
  --good-bg: #ddf0e4;
  --warn: #7e5d10;
  --warn-bg: #f3ead4;
  --bad: #8f3630;
  --bad-bg: #f5e0de;
}
* { box-sizing: border-box; }
body {
  margin: 0;
  background: var(--bg);
  color: var(--ink);
  font: 15px/1.5 var(--sans);
}
header {
  border-bottom: 1px solid var(--rule);
  background: var(--surface);
  padding: 20px 24px 16px;
}
.wrap { max-width: 1640px; margin: 0 auto; }
.top-row { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; align-items: flex-start; }
.eyebrow {
  font: 600 11px/1 var(--mono);
  letter-spacing: .14em;
  text-transform: uppercase;
  color: var(--accent);
  margin-bottom: 6px;
}
h1 { margin: 0 0 6px; font-size: clamp(22px, 2.5vw, 32px); letter-spacing: -.02em; }
.summary { margin: 0; color: var(--ink-soft); max-width: 82ch; }
.focus-box {
  margin-top: 12px;
  padding: 10px 14px;
  border-left: 3px solid var(--accent);
  background: var(--accent-bg);
  color: var(--ink);
  font-size: 14px;
}
.controls {
  position: sticky;
  top: 0;
  z-index: 20;
  background: var(--surface);
  border-bottom: 1px solid var(--rule);
  padding: 10px 24px;
}
.ctrl-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 14px 20px;
  align-items: center;
}
.ctrl-group { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
.ctrl-label {
  font: 600 11px/1 var(--mono);
  letter-spacing: .08em;
  text-transform: uppercase;
  color: var(--muted);
  margin-right: 2px;
}
button, select {
  font: 500 13px/1.2 var(--sans);
  background: var(--surface-2);
  color: var(--ink);
  border: 1px solid var(--rule);
  border-radius: 5px;
  padding: 6px 10px;
  cursor: pointer;
}
button:hover, select:hover { border-color: var(--accent); }
button.active {
  background: var(--accent-bg);
  border-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}
main { padding: 20px 24px 64px; }
.badge {
  display: inline-block;
  font: 600 11px/1 var(--mono);
  text-transform: uppercase;
  letter-spacing: .07em;
  padding: 3px 7px;
  border-radius: 3px;
}
.badge.recommended { background: var(--good-bg); color: var(--good); }
.badge.rejected { background: var(--bad-bg); color: var(--bad); }
.badge.baseline { background: var(--warn-bg); color: var(--warn); }
.badge.candidate { background: var(--accent-bg); color: var(--accent); }

.option-strip {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 10px;
  margin-bottom: 18px;
}
.option-card {
  background: var(--surface);
  border: 1px solid var(--rule);
  border-radius: 6px;
  padding: 10px 12px;
}
.option-card.sel-a { border-color: var(--accent); box-shadow: inset 0 0 0 1px var(--accent); }
.option-card.sel-b { border-color: var(--warn); box-shadow: inset 0 0 0 1px var(--warn); }
.option-card h3 { margin: 4px 0; font-size: 15px; display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.option-card p { margin: 4px 0 8px; font-size: 13px; color: var(--ink-soft); }
.option-actions { display: flex; gap: 6px; }
.option-actions button { padding: 3px 8px; font-size: 12px; }

.stage-side {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
}
@media (max-width: 960px) { .stage-side { grid-template-columns: 1fr; } }
.frame {
  background: var(--surface);
  border: 1px solid var(--rule);
  border-radius: 6px;
  overflow: hidden;
}
.frame-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  padding: 8px 12px;
  border-bottom: 1px solid var(--rule);
  background: var(--surface-2);
  font-size: 13px;
}
.frame-head .meta { font-family: var(--mono); font-size: 11.5px; color: var(--muted); }
.frame-body { position: relative; background: #0c1013; min-height: 220px; display: flex; align-items: center; justify-content: center; }
.frame-body img { width: 100%; height: auto; display: block; }
.frame-cap { padding: 8px 12px; font-size: 13px; color: var(--ink-soft); border-top: 1px solid var(--rule); }
.missing { padding: 48px 20px; color: var(--muted); font-family: var(--mono); font-size: 13px; text-align: center; }

.overlay-box {
  background: var(--surface);
  border: 1px solid var(--rule);
  border-radius: 6px;
  overflow: hidden;
}
.overlay-stage {
  position: relative;
  user-select: none;
  background: #0c1013;
  overflow: hidden;
}
.overlay-stage img { width: 100%; height: auto; display: block; pointer-events: none; }
.overlay-top {
  position: absolute;
  inset: 0;
  overflow: hidden;
}
.overlay-divider {
  position: absolute;
  top: 0;
  bottom: 0;
  width: 2px;
  background: var(--accent);
  box-shadow: 0 0 8px rgba(0,0,0,.8);
  cursor: ew-resize;
}
.overlay-handle {
  position: absolute;
  top: 50%;
  left: 50%;
  transform: translate(-50%, -50%);
  background: var(--surface);
  color: var(--accent);
  border: 2px solid var(--accent);
  border-radius: 999px;
  padding: 5px 9px;
  font: 700 11px/1 var(--mono);
  white-space: nowrap;
}
.overlay-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  padding: 10px 14px;
  border-top: 1px solid var(--rule);
  background: var(--surface-2);
}
.overlay-bar input[type="range"] { flex: 1; min-width: 180px; }

.stage-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(420px, 1fr));
  gap: 14px;
}

section.block {
  margin-top: 28px;
  background: var(--surface);
  border: 1px solid var(--rule);
  border-radius: 6px;
  padding: 16px 18px;
}
section.block h2 {
  margin: 0 0 12px;
  font: 600 13px/1 var(--mono);
  letter-spacing: .1em;
  text-transform: uppercase;
  color: var(--muted);
}
table { width: 100%; border-collapse: collapse; font-size: 13.5px; }
th, td { text-align: left; padding: 8px 10px; border-bottom: 1px solid var(--rule); }
th { font: 600 11px/1 var(--mono); text-transform: uppercase; letter-spacing: .07em; color: var(--muted); }
td.num { font-family: var(--mono); font-variant-numeric: tabular-nums; }
.delta-good { color: var(--good); font-weight: 600; }
.delta-bad { color: var(--bad); font-weight: 600; }
.log-entry { padding: 10px 0; border-bottom: 1px solid var(--rule); }
.log-entry:last-child { border-bottom: 0; }
.log-date { font: 600 12px/1 var(--mono); color: var(--accent); margin-right: 10px; }
.log-round { font-weight: 600; }
.log-note { margin: 4px 0 0; color: var(--ink-soft); font-size: 14px; }
.kbd { font: 11px/1 var(--mono); padding: 2px 5px; border: 1px solid var(--rule); border-radius: 3px; color: var(--muted); }
</style>
</head>
<body>
<header>
  <div class="wrap">
    <div class="top-row">
      <div>
        <div class="eyebrow" id="eyebrow"></div>
        <h1 id="title"></h1>
        <p class="summary" id="summary"></p>
      </div>
      <div style="display:flex;gap:8px;align-items:center;">
        <button id="themeBtn" type="button">Light / Dark</button>
      </div>
    </div>
    <div class="focus-box" id="focusBox" style="display:none;"></div>
  </div>
</header>

<div class="controls">
  <div class="wrap ctrl-grid">
    <div class="ctrl-group">
      <span class="ctrl-label">View</span>
      <button type="button" data-mode="side" class="active">Side by Side</button>
      <button type="button" data-mode="overlay">Overlay Slider</button>
      <button type="button" data-mode="grid">All Grid</button>
    </div>
    <div class="ctrl-group" id="sceneGroup"></div>
    <div class="ctrl-group" id="distanceGroup"></div>
    <div class="ctrl-group" id="timeGroup"></div>
    <div class="ctrl-group" style="margin-left:auto;">
      <span class="ctrl-label">Compare</span>
      <select id="selectA" aria-label="Option A"></select>
      <span style="color:var(--muted)">vs</span>
      <select id="selectB" aria-label="Option B"></select>
      <button type="button" id="swapBtn" title="Swap A and B (Space)">Swap <span class="kbd">Space</span></button>
    </div>
  </div>
</div>

<main class="wrap">
  <div class="option-strip" id="optionStrip"></div>
  <div id="stage"></div>

  <section class="block" id="metricsSection" style="display:none;">
    <h2>Telemetry &amp; Geometry Budget</h2>
    <div style="overflow-x:auto;"><table id="metricsTable"></table></div>
  </section>

  <section class="block" id="exportsSection" style="display:none;">
    <h2>Headless GLB Exports (Blender-Ready Street Lineups)</h2>
    <div style="overflow-x:auto;"><table id="exportsTable"></table></div>
  </section>

  <section class="block" id="logSection" style="display:none;">
    <h2>Round Log</h2>
    <div id="logList"></div>
  </section>
</main>

<script>
const DATA = __DATA_JSON__;

const state = {
  mode: DATA.options.length > 1 ? 'side' : 'grid',
  scene: null,
  distance: null,
  time: null,
  optA: DATA.options[0]?.id ?? null,
  optB: DATA.options[1]?.id ?? DATA.options[0]?.id ?? null,
  split: 50,
  blendMode: 'curtain',
};

function uniq(arr) { return [...new Set(arr.filter(Boolean))]; }
const allShots = DATA.options.flatMap(o => o.shots || []);
const scenes = uniq(allShots.map(s => s.scene));
const distances = uniq(allShots.map(s => s.distance));
const times = uniq(allShots.map(s => s.time));
state.scene = scenes[0] || null;
state.distance = distances[0] || null;
state.time = times[0] || null;

document.getElementById('eyebrow').textContent = DATA.eyebrow || 'BOROUGH / VISUAL PREVIEW';
document.getElementById('title').textContent = DATA.title || 'Visual Comparison';
document.getElementById('summary').textContent = DATA.summary || '';
if (DATA.look_at_first) {
  const box = document.getElementById('focusBox');
  box.style.display = 'block';
  box.innerHTML = '<strong>What to look at first:</strong> ' + esc(DATA.look_at_first);
}

function esc(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
}

function renderPills(containerId, label, items, key) {
  const el = document.getElementById(containerId);
  if (items.length <= 1) { el.style.display = 'none'; return; }
  el.style.display = 'flex';
  el.innerHTML = `<span class="ctrl-label">${esc(label)}</span>` + items.map(v =>
    `<button type="button" data-k="${key}" data-v="${esc(v)}" class="${state[key] === v ? 'active' : ''}">${esc(v)}</button>`
  ).join('');
  el.querySelectorAll('button').forEach(btn => btn.onclick = () => {
    state[key] = btn.dataset.v;
    syncAvailableDims(key);
    renderAll();
  });
}

function syncAvailableDims(changedKey) {
  const matching = allShots.filter(s =>
    (!state.scene || s.scene === state.scene) &&
    (!state.distance || s.distance === state.distance) &&
    (!state.time || s.time === state.time)
  );
  if (matching.length > 0) return;
  const fallback = allShots.find(s => s[changedKey] === state[changedKey]);
  if (fallback) {
    state.scene = fallback.scene || state.scene;
    state.distance = fallback.distance || state.distance;
    state.time = fallback.time || state.time;
  }
}

function findShot(option) {
  if (!option) return null;
  return (option.shots || []).find(s =>
    (!state.scene || s.scene === state.scene) &&
    (!state.distance || s.distance === state.distance) &&
    (!state.time || s.time === state.time)
  ) || null;
}

function renderSelectors() {
  const selA = document.getElementById('selectA');
  const selB = document.getElementById('selectB');
  const optsHtml = DATA.options.map(o => `<option value="${esc(o.id)}">${esc(o.label)}</option>`).join('');
  selA.innerHTML = optsHtml;
  selB.innerHTML = optsHtml;
  selA.value = state.optA || '';
  selB.value = state.optB || '';
  selA.onchange = () => { state.optA = selA.value; renderAll(); };
  selB.onchange = () => { state.optB = selB.value; renderAll(); };
  document.getElementById('swapBtn').onclick = () => {
    [state.optA, state.optB] = [state.optB, state.optA];
    renderAll();
  };
}

function badgeHtml(status) {
  if (!status) return '';
  const cls = ['recommended', 'rejected', 'baseline', 'candidate'].includes(status) ? status : 'candidate';
  return `<span class="badge ${cls}">${esc(status)}</span>`;
}

function renderOptionStrip() {
  const el = document.getElementById('optionStrip');
  el.innerHTML = DATA.options.map(o => {
    const cls = [
      'option-card',
      o.id === state.optA && state.mode !== 'grid' ? 'sel-a' : '',
      o.id === state.optB && state.mode !== 'grid' && state.optB !== state.optA ? 'sel-b' : ''
    ].join(' ');
    return `<div class="${cls}">
      <h3>${esc(o.label)} ${badgeHtml(o.status)}</h3>
      <p>${esc(o.reason || o.description || '')}</p>
      <div class="option-actions">
        <button type="button" onclick="pickOpt('A','${esc(o.id)}')">Set A</button>
        <button type="button" onclick="pickOpt('B','${esc(o.id)}')">Set B</button>
      </div>
    </div>`;
  }).join('');
}

window.pickOpt = (slot, id) => {
  if (slot === 'A') state.optA = id; else state.optB = id;
  if (state.mode === 'grid') state.mode = 'side';
  renderAll();
};

function frameHtml(option, slotTag) {
  const shot = findShot(option);
  const tag = slotTag ? `<span class="badge candidate">${esc(slotTag)}</span> ` : '';
  const meta = shot ? [shot.scene, shot.distance, shot.time].filter(Boolean).join(' · ') : '';
  return `<div class="frame">
    <div class="frame-head">
      <div>${tag}<strong>${esc(option?.label || '')}</strong> ${badgeHtml(option?.status)}</div>
      <div class="meta">${esc(meta)}</div>
    </div>
    <div class="frame-body">
      ${shot ? `<img src="${shot.src}" alt="${esc(shot.caption || option.label)}">` : '<div class="missing">No capture for this view combination</div>'}
    </div>
    ${shot?.caption ? `<div class="frame-cap">${esc(shot.caption)}</div>` : ''}
  </div>`;
}

function renderStage() {
  const stage = document.getElementById('stage');
  const optA = DATA.options.find(o => o.id === state.optA);
  const optB = DATA.options.find(o => o.id === state.optB);

  document.querySelectorAll('[data-mode]').forEach(b => b.classList.toggle('active', b.dataset.mode === state.mode));

  if (state.mode === 'grid') {
    stage.innerHTML = `<div class="stage-grid">${DATA.options.map(o => frameHtml(o, '')).join('')}</div>`;
    return;
  }

  if (state.mode === 'side') {
    stage.innerHTML = `<div class="stage-side">${frameHtml(optA, 'A')}${frameHtml(optB, 'B')}</div>`;
    return;
  }

  const shotA = findShot(optA);
  const shotB = findShot(optB);
  if (!shotA || !shotB) {
    stage.innerHTML = `<div class="stage-side">${frameHtml(optA, 'A')}${frameHtml(optB, 'B')}</div>`;
    return;
  }

  const clipStyle = state.blendMode === 'curtain'
    ? `clip-path: inset(0 ${100 - state.split}% 0 0); opacity: 1;`
    : `clip-path: none; opacity: ${state.split / 100};`;

  stage.innerHTML = `<div class="overlay-box">
    <div class="frame-head">
      <div><strong>A: ${esc(optA.label)}</strong> vs <strong>B: ${esc(optB.label)}</strong></div>
      <div class="meta">${esc([shotA.scene, shotA.distance, shotA.time].filter(Boolean).join(' · '))}</div>
    </div>
    <div class="overlay-stage" id="overlayStage">
      <img src="${shotB.src}" alt="${esc(optB.label)}">
      <div class="overlay-top" id="overlayTop" style="${clipStyle}">
        <img src="${shotA.src}" alt="${esc(optA.label)}">
      </div>
      ${state.blendMode === 'curtain' ? `<div class="overlay-divider" id="overlayDivider" style="left:${state.split}%;"><div class="overlay-handle">A ◀ ${state.split}% ▶ B</div></div>` : ''}
    </div>
    <div class="overlay-bar">
      <button type="button" id="blendToggle">${state.blendMode === 'curtain' ? 'Switch to Opacity Blend' : 'Switch to Curtain Slider'}</button>
      <input type="range" id="splitRange" min="0" max="100" value="${state.split}">
      <span class="meta" style="font-family:var(--mono);font-size:12px;">A ${state.split}% / B ${100 - state.split}%</span>
    </div>
  </div>`;

  const range = document.getElementById('splitRange');
  const stageEl = document.getElementById('overlayStage');
  const applySplit = (val) => {
    state.split = Math.max(0, Math.min(100, Math.round(val)));
    range.value = state.split;
    const top = document.getElementById('overlayTop');
    if (state.blendMode === 'curtain') {
      top.style.clipPath = `inset(0 ${100 - state.split}% 0 0)`;
      const div = document.getElementById('overlayDivider');
      if (div) {
        div.style.left = state.split + '%';
        div.firstElementChild.textContent = `A ◀ ${state.split}% ▶ B`;
      }
    } else {
      top.style.opacity = state.split / 100;
    }
    range.nextElementSibling.textContent = `A ${state.split}% / B ${100 - state.split}%`;
  };
  range.oninput = () => applySplit(Number(range.value));
  document.getElementById('blendToggle').onclick = () => {
    state.blendMode = state.blendMode === 'curtain' ? 'opacity' : 'curtain';
    renderStage();
  };
  let dragging = false;
  const moveAt = (e) => {
    const rect = stageEl.getBoundingClientRect();
    applySplit(((e.clientX - rect.left) / rect.width) * 100);
  };
  stageEl.onpointerdown = (e) => { dragging = true; stageEl.setPointerCapture(e.pointerId); moveAt(e); };
  stageEl.onpointermove = (e) => { if (dragging) moveAt(e); };
  stageEl.onpointerup = () => { dragging = false; };
}

function renderTables() {
  if (DATA.metrics && DATA.metrics.length > 0) {
    document.getElementById('metricsSection').style.display = 'block';
    const cols = uniq(DATA.metrics.flatMap(m => Object.keys(m)));
    document.getElementById('metricsTable').innerHTML =
      '<thead><tr>' + cols.map(c => `<th>${esc(c.replace(/_/g, ' '))}</th>`).join('') + '</tr></thead>' +
      '<tbody>' + DATA.metrics.map(row =>
        '<tr>' + cols.map(c => {
          const v = row[c];
          const isNum = typeof v === 'number';
          return `<td class="${isNum ? 'num' : ''}">${isNum ? v.toLocaleString() : esc(v ?? '—')}</td>`;
        }).join('') + '</tr>'
      ).join('') + '</tbody>';
  }
  if (DATA.exports && DATA.exports.length > 0) {
    document.getElementById('exportsSection').style.display = 'block';
    const cols = ['family', 'frontage_metres', 'depth_metres', 'storeys', 'lineup', 'nodes', 'primitives', 'materials', 'vertices', 'triangles', 'bytes', 'output'];
    document.getElementById('exportsTable').innerHTML =
      '<thead><tr>' + cols.map(c => `<th>${esc(c.replace(/_/g, ' '))}</th>`).join('') + '</tr></thead>' +
      '<tbody>' + DATA.exports.map(row =>
        '<tr>' + cols.map(c => {
          const v = row[c];
          const isNum = typeof v === 'number';
          return `<td class="${isNum ? 'num' : ''}">${isNum ? v.toLocaleString() : esc(v ?? '—')}</td>`;
        }).join('') + '</tr>'
      ).join('') + '</tbody>';
  }
  if (DATA.rounds && DATA.rounds.length > 0) {
    document.getElementById('logSection').style.display = 'block';
    document.getElementById('logList').innerHTML = DATA.rounds.map(r =>
      `<div class="log-entry">
        <span class="log-date">${esc(r.date)}</span>
        <span class="log-round">${esc(r.round)}</span>
        <p class="log-note">${esc(r.changes)}${r.feedback ? ' <strong>Feedback:</strong> ' + esc(r.feedback) : ''}</p>
      </div>`
    ).join('');
  }
}

function renderAll() {
  renderPills('sceneGroup', 'Scene', scenes, 'scene');
  renderPills('distanceGroup', 'Distance', distances, 'distance');
  renderPills('timeGroup', 'Light', times, 'time');
  renderSelectors();
  renderOptionStrip();
  renderStage();
}

document.querySelectorAll('[data-mode]').forEach(btn => btn.onclick = () => {
  state.mode = btn.dataset.mode;
  renderStage();
  renderOptionStrip();
});
document.getElementById('themeBtn').onclick = () => {
  const root = document.documentElement;
  root.dataset.theme = root.dataset.theme === 'light' ? 'dark' : 'light';
};
window.addEventListener('keydown', (e) => {
  if (e.target.tagName === 'SELECT' || e.target.tagName === 'INPUT') return;
  if (e.code === 'Space') { e.preventDefault(); document.getElementById('swapBtn').click(); }
});

renderTables();
renderAll();
</script>
</body>
</html>
"""


def build_page(manifest_path: Path, output_path: Path, max_width: int | None, jpeg_quality: int | None) -> dict[str, Any]:
    manifest, img_bytes = resolve_manifest(manifest_path, max_width, jpeg_quality)
    data_json = json.dumps(manifest, separators=(",", ":")).replace("</", "<\\/")
    page = (
        TEMPLATE
        .replace("__TITLE__", html.escape(manifest.get("title", "Borough Visual Preview")))
        .replace("__DATA_JSON__", data_json)
    )
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(page, encoding="utf-8")
    return {
        "output": str(output_path),
        "html_bytes": len(page.encode("utf-8")),
        "embedded_image_bytes": img_bytes,
        "options": len(manifest.get("options", [])),
        "shots": sum(len(o.get("shots", [])) for o in manifest.get("options", [])),
    }


def main() -> None:
    parser = argparse.ArgumentParser(description="Build a self-contained HTML comparison page from a preview manifest.")
    parser.add_argument("manifest", type=Path, help="Path to the preview manifest JSON.")
    parser.add_argument("-o", "--out", type=Path, required=True, help="Output HTML path.")
    parser.add_argument("--max-width", type=int, default=1600, help="Downscale embedded images wider than this (0 keeps original).")
    parser.add_argument("--jpeg-quality", type=int, default=86, help="Encode embedded images as JPEG at this quality (0 keeps PNG).")
    args = parser.parse_args()

    max_w = args.max_width if args.max_width > 0 else None
    jpeg_q = args.jpeg_quality if args.jpeg_quality > 0 else None
    summary = build_page(args.manifest, args.out, max_w, jpeg_q)
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
