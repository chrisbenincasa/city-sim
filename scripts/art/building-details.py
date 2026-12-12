"""Architectural detail kits for Borough's near-band BodySocket system & multi-silhouette foliage:
- Kit A (Rooftop life): hvac-chiller, plant-screen, water-tank, skylight-ridge, solar-bank, roof-pergola
- Kit B (Facade details): entry-canopy-modern, entry-portico, shop-awning, blade-sign, window-box
- Kit C (Multi-silhouette trees): tree-columnar, tree-conifer, tree-canopy
- Kit D (Civic landmark accents): civic-cupola, hospital-helipad

Run with Blender in the background:
  "$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python scripts/art/building-details.py -- export
  "$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python scripts/art/building-details.py -- render OUTDIR

Coordinate convention (matching forecourt.py / front-yard.py):
- Origin at attachment point / footprint centre, z = 0 on mounting plane (or wall at y = 0 for facade sockets).
- Street / outward facing direction is -Y in Blender, which Godot receives as +Z.
- Materials in PAINTED export pure white so MultiMesh per-instance colours tint awnings, signs and blooms.
"""
import hashlib
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import forecourt as kit  # noqa: E402
from forecourt import BOX_FACES, box, lathe, rgb, solid  # noqa: E402


def tube(name, a, b, radius, sides, material):
    kit.tube(name, a, b, radius, material, sides)


def blob(name, centre, scale, seed, material, subdivisions=2):
    made = bmesh.new()
    bmesh.ops.create_icosphere(made, subdivisions=subdivisions, radius=1)
    for idx, vertex in enumerate(made.verts):
        h = math.sin((idx * 12.9898) + (seed * 78.233)) * 43758.5453
        jit = 0.86 + 0.28 * (h - math.floor(h))
        vertex.co = Vector((
            vertex.co.x * scale[0] * jit + centre[0],
            vertex.co.y * scale[1] * jit + centre[1],
            vertex.co.z * scale[2] * jit + centre[2],
        ))
    data = bpy.data.meshes.new(name)
    made.to_mesh(data)
    made.free()
    kit.finish(name, data, material)

ROOT = Path(__file__).resolve().parents[2]
SOURCES = ROOT / 'art/building-details'
EXPORT = ROOT / 'src/Borough.Godot/assets/building-details'

COLOURS = {
    'steel': '8d949b',
    'steel-dark': '3b4148',
    'galv': 'b7bec4',
    'iron': '23272c',
    'louver': '555d66',
    'timber': '9b734e',
    'timber-dark': '5f442e',
    'slate': '3a4148',
    'copper': '5a8274',
    'stone': 'd8d1c2',
    'concrete': '9a9891',
    'glass': '31495c',
    'solar': '1d314d',
    'solar-rib': 'a9b3bc',
    'bark': '523c2a',
    'leaf': '497438',
    'leaf-dark': '2e4e27',
    'leaf-light': '6c9848',
    'pine': '2b4b34',
    'pine-dark': '1d3525',
    'cypress': '355635',
    'soil': '4a3628',
    'pad': '4d5359',
    'safety-yellow': 'd8aa32',
    'beacon': 'c94438',
    'clock-face': 'f2ede0',
    'canvas': 'ffffff',
    'paint': 'ffffff',
    'bloom': 'ffffff',
}
PAINTED = ('canvas', 'paint', 'bloom')


def reset():
    for thing in list(bpy.data.objects):
        bpy.data.objects.remove(thing)
    for data in list(bpy.data.meshes):
        bpy.data.meshes.remove(data)
    for material in list(bpy.data.materials):
        bpy.data.materials.remove(material)
    kit.parts.clear()
    kit.materials.clear()
    for name, code in COLOURS.items():
        material = bpy.data.materials.new(name)
        colour = rgb(code) + (1,)
        material.use_nodes = True
        shader = material.node_tree.nodes['Principled BSDF']
        shader.inputs['Base Color'].default_value = colour
        if name in ('glass', 'solar', 'copper'):
            shader.inputs['Roughness'].default_value = .18
            shader.inputs['Metallic'].default_value = .25 if name == 'copper' else .12
        elif name in ('steel', 'steel-dark', 'galv', 'iron', 'solar-rib'):
            shader.inputs['Roughness'].default_value = .42
            shader.inputs['Metallic'].default_value = .55
        else:
            shader.inputs['Roughness'].default_value = .88
            shader.inputs['Metallic'].default_value = 0.0
        material.diffuse_color = colour
        kit.materials[name] = material


def prism(name, x0, x1, y0, y1, z0, z1, z_ridge, material):
    """A symmetric gabled prism along X from x0..x1, width y0..y1, eaves z1, ridge z_ridge."""
    ym = .5 * (y0 + y1)
    verts = [
        (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
        (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
        (x0, ym, z_ridge), (x1, ym, z_ridge),
    ]
    faces = [
        (0, 3, 2, 1),
        (0, 1, 5, 4), (2, 3, 7, 6),
        (4, 5, 9, 8), (6, 7, 8, 9),
        (0, 4, 8, 7, 3), (1, 2, 6, 9, 5),
    ]
    solid(name, verts, faces, material)


def wedge(name, x0, x1, y_back, y_front, z_back_lo, z_back_hi, z_front_lo, z_front_hi, material):
    """A sloped awning/canopy slab from y_back (wall) out to y_front (-Y street)."""
    verts = [
        (x0, y_back, z_back_lo), (x1, y_back, z_back_lo),
        (x1, y_front, z_front_lo), (x0, y_front, z_front_lo),
        (x0, y_back, z_back_hi), (x1, y_back, z_back_hi),
        (x1, y_front, z_front_hi), (x0, y_front, z_front_hi),
    ]
    solid(name, verts, BOX_FACES, material)


# ---------------------------------------------------------------------------------------------
# Kit A — Rooftop Life

def build_hvac_chiller():
    """Industrial dual-fan rooftop HVAC chiller on steel skid beams (2.6 x 1.5 x 1.35 m)."""
    for y in (-.60, .60):
        box(f'skid-{y}', (-1.30, y - .07, 0), (1.30, y + .07, .12), 'steel-dark')
    box('body', (-1.22, -.68, .12), (1.22, .68, 1.12), 'galv')
    box('cap', (-1.26, -.72, 1.12), (1.26, .72, 1.18), 'steel')
    # Intake louvers on front and back
    for side in (-1, 1):
        y_face = side * .69
        for z in (.28, .44, .60, .76, .92):
            box(f'louver-{side}-{z}', (-1.05, y_face - .02, z), (1.05, y_face + .02, z + .07), 'louver')
    # Twin fan shrouds & hubs on top
    for cx in (-.58, .58):
        lathe(f'shroud-{cx}', [(.44, 1.18), (.44, 1.35), (.38, 1.35), (.38, 1.18)], 14, 'steel-dark', (cx, 0))
        lathe(f'hub-{cx}', [(.14, 1.18), (.14, 1.29), (.04, 1.31)], 10, 'iron', (cx, 0))
        box(f'bar-x-{cx}', (cx - .40, -.02, 1.31), (cx + .40, .02, 1.34), 'iron')
        box(f'bar-y-{cx}', (cx - .02, -.40, 1.31), (cx + .02, .40, 1.34), 'iron')
    # Side electrical box & duct elbow
    box('elec', (1.22, -.34, .32), (1.36, .28, .92), 'steel-dark')
    tube('pipe', Vector((-1.22, .25, .45)), Vector((-1.45, .25, .45)), .08, 8, 'steel')
    tube('pipe-dn', Vector((-1.42, .25, .45)), Vector((-1.42, .25, 0)), .08, 8, 'steel')


def build_plant_screen():
    """Louvered rooftop mechanical penthouse enclosure (4.2 x 3.2 x 2.1 m)."""
    box('plinth', (-2.12, -1.62, 0), (2.12, 1.62, .14), 'concrete')
    # Corner and mid structural posts
    for x in (-2.05, 0.0, 2.05):
        for y in (-1.55, 1.55):
            box(f'post-{x}-{y}', (x - .07, y - .07, .14), (x + .07, y + .07, 2.08), 'steel-dark')
    for y in (-1.55, 1.55):
        box(f'rail-x-{y}', (-2.10, y - .06, 2.02), (2.10, y + .06, 2.12), 'steel-dark')
    for x in (-2.05, 2.05):
        box(f'rail-y-{x}', (x - .06, -1.60, 2.02), (x + .06, 1.60, 2.12), 'steel-dark')
    # Horizontal louver slats around all four walls
    for i in range(9):
        z = .24 + i * .19
        for y in (-1.53, 1.53):
            box(f'lx-{y}-{i}', (-2.02, y - .03, z), (2.02, y + .03, z + .10), 'louver')
        for x in (-2.03, 2.03):
            box(f'ly-{x}-{i}', (x - .03, -1.52, z), (x + .03, 1.52, z + .10), 'louver')
    # Recessed internal equipment & twin exhaust flues
    box('core', (-1.55, -1.05, .14), (1.55, 1.05, 1.68), 'steel')
    for cx in (-.75, .75):
        lathe(f'flue-{cx}', [(.22, 1.68), (.22, 2.38), (.27, 2.42), (.27, 2.48), (.05, 2.52)], 12, 'galv', (cx, .15))


def build_water_tank():
    """Prewar timber stave rooftop water tank on braced steel legs (2.4 x 2.4 x 4.6 m)."""
    leg_off = .82
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * leg_off, sy * leg_off
            box(f'foot-{sx}-{sy}', (x - .14, y - .14, 0), (x + .14, y + .14, .10), 'concrete')
            box(f'leg-{sx}-{sy}', (x - .06, y - .06, .10), (x + .06, y + .06, 1.82), 'iron')
    # Cross bracing & platform deck
    for z in (.88, 1.72):
        box(f'tie-x1-{z}', (-leg_off, -leg_off - .03, z), (leg_off, -leg_off + .03, z + .07), 'iron')
        box(f'tie-x2-{z}', (-leg_off, leg_off - .03, z), (leg_off, leg_off + .03, z + .07), 'iron')
        box(f'tie-y1-{z}', (-leg_off - .03, -leg_off, z), (-leg_off + .03, leg_off, z + .07), 'iron')
        box(f'tie-y2-{z}', (leg_off - .03, -leg_off, z), (leg_off + .03, leg_off, z + .07), 'iron')
    box('deck', (-1.12, -1.12, 1.78), (1.12, 1.12, 1.92), 'timber-dark')
    # Timber barrel & iron tension hoops
    lathe('barrel', [(1.02, 1.92), (1.02, 3.72), (.98, 3.74)], 18, 'timber')
    for hz in (2.06, 2.34, 2.66, 3.04, 3.48):
        lathe(f'hoop-{hz}', [(1.045, hz), (1.045, hz + .05)], 18, 'iron')
    # Conical slate cap + finial + riser pipe
    lathe('roof', [(1.14, 3.72), (1.14, 3.78), (.08, 4.48), (.03, 4.65)], 18, 'slate')
    tube('riser', Vector((0, 0, 0)), Vector((0, 0, 1.82)), .14, 10, 'steel-dark')


def build_skylight_ridge():
    """Pitched glazed rooftop skylight with mullions (3.2 x 1.8 x 0.85 m)."""
    box('curb', (-1.60, -.90, 0), (1.60, .90, .24), 'concrete')
    prism('glaze', -1.52, 1.52, -.82, .82, .22, .28, .82, 'glass')
    box('ridge', (-1.56, -.04, .78), (1.56, .04, .86), 'steel-dark')
    for x in (-1.52, -.76, 0.0, .76, 1.52):
        tube(f'rib-f-{x}', Vector((x, -.82, .26)), Vector((x, 0, .82)), .03, 6, 'steel-dark')
        tube(f'rib-b-{x}', Vector((x, .82, .26)), Vector((x, 0, .82)), .03, 6, 'steel-dark')


def build_solar_bank():
    """Angled rooftop photovoltaic solar array bank (3.4 x 2.2 x 0.75 m)."""
    for x in (-1.45, 0.0, 1.45):
        box(f'ballast-{x}', (x - .12, -1.02, 0), (x + .12, 1.02, .08), 'concrete')
        tube(f'strut-lo-{x}', Vector((x, -.88, .08)), Vector((x, -.88, .22)), .03, 6, 'steel')
        tube(f'strut-hi-{x}', Vector((x, .88, .08)), Vector((x, .88, .72)), .03, 6, 'steel')
    # Tilted aluminum frame + dark blue cells
    wedge('frame', -1.68, 1.68, .94, -.94, .68, .74, .18, .24, 'solar-rib')
    wedge('cells', -1.62, 1.62, .88, -.88, .72, .755, .22, .255, 'solar')
    for x in (-.82, 0.0, .82):
        wedge(f'mull-{x}', x - .02, x + .02, .90, -.90, .73, .765, .23, .265, 'solar-rib')


def build_roof_pergola():
    """Contemporary rooftop terrace timber/steel pergola with planters (4.4 x 3.0 x 2.65 m)."""
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * 2.05, sy * 1.35
            box(f'post-{sx}-{sy}', (x - .07, y - .07, 0), (x + .07, y + .07, 2.55), 'steel-dark')
    # Perimeter beams
    for y in (-1.35, 1.35):
        box(f'beam-x-{y}', (-2.16, y - .08, 2.48), (2.16, y + .08, 2.64), 'steel-dark')
    for x in (-2.05, 2.05):
        box(f'beam-y-{x}', (x - .08, -1.46, 2.48), (x + .08, 1.46, 2.64), 'steel-dark')
    # Overhead timber shade slats
    for i in range(11):
        x = -1.85 + i * .37
        box(f'slat-{i}', (x - .035, -1.32, 2.54), (x + .035, 1.32, 2.66), 'timber')
    # Flanking terrace planters with greenery
    for sx in (-1, 1):
        px = sx * 1.98
        box(f'planter-{sx}', (px - .26, -.95, 0), (px + .26, .95, .52), 'concrete')
        box(f'soil-{sx}', (px - .22, -.90, .48), (px + .22, .90, .54), 'soil')
        for k, py in enumerate((-.62, 0.0, .62)):
            blob(f'shrub-{sx}-{k}', (px, py, .76), (.26, .30, .28), 30 + k * 7, 'leaf' if k % 2 == 0 else 'leaf-light')


# ---------------------------------------------------------------------------------------------
# Kit B — Facade Details (wall plane at y = 0, projecting outward toward -Y / Godot +Z)

def build_entry_canopy_modern():
    """Cantilevered steel-and-glass entrance canopy with tension tie-rods (2.2 x 1.25 x 0.55 m)."""
    box('ledger', (-1.10, -.08, -.06), (1.10, .02, .08), 'steel-dark')
    box('rim-front', (-1.10, -1.25, -.04), (1.10, -1.16, .06), 'steel-dark')
    for x in (-1.08, 0.0, 1.08):
        box(f'arm-{x}', (x - .035, -1.22, -.04), (x + .035, -.04, .06), 'steel-dark')
    box('glass', (-1.04, -1.17, .01), (1.04, -.06, .045), 'glass')
    # Twin diagonal tie-rods up to wall brackets
    for sx in (-1, 1):
        x = sx * .82
        box(f'anchor-{sx}', (x - .06, -.05, .44), (x + .06, .02, .56), 'steel-dark')
        tube(f'rod-{sx}', Vector((x, -1.04, .05)), Vector((x, -.02, .50)), .018, 6, 'steel')


def build_entry_portico():
    """Traditional bracketed cornice entrance hood (2.1 x 1.05 x 0.90 m)."""
    box('frieze', (-1.02, -1.00, .02), (1.02, .02, .22), 'stone')
    box('cornice', (-1.12, -1.10, .22), (1.12, .02, .32), 'stone')
    wedge('cap', -1.08, 1.08, .02, -1.06, .32, .56, .32, .36, 'slate')
    for sx in (-1, 1):
        x = sx * .84
        box(f'corbel-v-{sx}', (x - .07, -.20, -.46), (x + .07, .02, .04), 'timber-dark')
        tube(f'corbel-d-{sx}', Vector((x, -.08, -.42)), Vector((x, -.82, .02)), .055, 6, 'timber-dark')


def build_shop_awning():
    """Pitched commercial shopfront awning with valance (3.2 x 1.35 x 0.90 m; canvas PAINTED)."""
    box('headbox', (-1.62, -.12, .74), (1.62, .02, .90), 'steel-dark')
    # Sloped canopy fabric + front valance
    wedge('fabric', -1.60, 1.60, -.04, -1.35, .74, .82, .12, .20, 'canvas')
    box('valance', (-1.60, -1.36, -.02), (1.60, -1.31, .16), 'canvas')
    # Side gusset triangles & steel arms
    for sx in (-1, 1):
        x = sx * 1.58
        verts = [(x - .02, -.04, .18), (x + .02, -.04, .18), (x + .02, -1.34, .16), (x - .02, -1.34, .16),
                 (x - .02, -.04, .78), (x + .02, -.04, .78)]
        faces = [(0, 1, 2, 3), (0, 4, 5, 1), (0, 3, 4), (1, 5, 2), (2, 5, 4, 3)]
        solid(f'gusset-{sx}', verts, faces, 'canvas')
        tube(f'arm-{sx}', Vector((x * .95, -.02, .18)), Vector((x * .95, -1.26, .16)), .024, 6, 'iron')


def build_blade_sign():
    """Hanging perpendicular bracketed commercial blade sign (0.14 x 0.95 x 0.65 m; paint PAINTED)."""
    box('plate', (-.06, -.04, -.26), (.06, .02, .34), 'iron')
    tube('top-bar', Vector((0, 0, .28)), Vector((0, -.96, .28)), .022, 8, 'iron')
    tube('brace', Vector((0, 0, -.14)), Vector((0, -.42, .28)), .018, 6, 'iron')
    for y in (-.24, -.76):
        tube(f'ring-{y}', Vector((0, y, .26)), Vector((0, y, .16)), .012, 6, 'iron')
    # Framed double-sided painted signboard
    box('frame', (-.045, -.88, -.30), (.045, -.12, .18), 'iron')
    box('board', (-.055, -.83, -.25), (.055, -.17, .13), 'paint')


def build_window_box():
    """Bracketed window sill planter with greenery and painted blooms (1.45 x 0.34 x 0.42 m)."""
    for sx in (-1, 1):
        x = sx * .52
        box(f'brk-{sx}', (x - .03, -.26, -.16), (x + .03, .02, .02), 'iron')
    box('trough', (-.72, -.32, 0), (.72, -.02, .22), 'timber-dark')
    box('soil', (-.68, -.28, .18), (.68, -.05, .23), 'soil')
    for i in range(5):
        x = -.52 + i * .26
        blob(f'leaf-{i}', (x, -.17, .31), (.18, .14, .12), 11 + i * 5, 'leaf' if i % 2 == 0 else 'leaf-dark')
    for i in range(4):
        x = -.39 + i * .26
        blob(f'bloom-{i}', (x, -.19, .38), (.09, .09, .07), 53 + i * 7, 'bloom')


# ---------------------------------------------------------------------------------------------
# Kit C — Multi-Silhouette Trees

def build_tree_columnar():
    """Tall slender cypress / Lombardy poplar silhouette (2.2 x 2.2 x 8.2 m)."""
    lathe('trunk', [(.20, 0), (.16, 1.4), (.09, 3.2)], 8, 'bark')
    tiers = [
        (0, 0, 2.2, (.82, .82, 1.25), 'cypress'),
        (.12, -.08, 3.6, (.92, .88, 1.45), 'leaf-dark'),
        (-.10, .10, 5.1, (.78, .76, 1.40), 'cypress'),
        (.05, .04, 6.5, (.56, .54, 1.15), 'leaf'),
        (0, 0, 7.6, (.30, .30, .75), 'cypress'),
    ]
    for i, (cx, cy, cz, scale, mat) in enumerate(tiers):
        blob(f'cyp-{i}', (cx, cy, cz), scale, 101 + i * 13, mat)


def build_tree_conifer():
    """Tiered evergreen spruce / pine silhouette (4.2 x 4.2 x 8.6 m)."""
    lathe('trunk', [(.28, 0), (.22, 1.8), (.10, 5.2)], 8, 'bark')
    tiers = [
        (1.65, 2.10, 3.30, 'pine-dark'),
        (2.85, 1.82, 4.45, 'pine'),
        (4.10, 1.48, 5.60, 'pine-dark'),
        (5.30, 1.12, 6.75, 'pine'),
        (6.45, .76, 7.80, 'pine-dark'),
        (7.45, .42, 8.65, 'pine'),
    ]
    for i, (z0, r0, z1, mat) in enumerate(tiers):
        lathe(f'tier-{i}', [(r0 * .18, z0), (r0, z0 + .12), (r0 * .52, .5 * (z0 + z1)), (.04, z1)], 9, mat)


def build_tree_canopy():
    """Broad spreading street-shade oak / plane tree (6.2 x 6.2 x 7.6 m)."""
    lathe('trunk', [(.38, 0), (.28, 1.2), (.24, 2.8)], 8, 'bark')
    for i, ang in enumerate((0.4, 2.4, 4.5)):
        dx, dy = math.cos(ang) * 1.1, math.sin(ang) * 1.1
        tube(f'limb-{i}', Vector((0, 0, 2.4)), Vector((dx, dy, 4.1)), .14, 6, 'bark')
    lobes = [
        (0.0, 0.0, 5.6, (2.25, 2.15, 1.75), 'leaf'),
        (1.55, .65, 4.9, (1.55, 1.45, 1.25), 'leaf-light'),
        (-1.45, .85, 5.0, (1.60, 1.50, 1.30), 'leaf'),
        (.35, -1.55, 4.8, (1.65, 1.45, 1.25), 'leaf-dark'),
        (-1.15, -1.10, 4.6, (1.45, 1.40, 1.15), 'leaf-dark'),
        (1.20, -.95, 5.4, (1.40, 1.35, 1.20), 'leaf-light'),
        (-.25, .40, 6.4, (1.45, 1.40, 1.10), 'leaf-light'),
    ]
    for i, (cx, cy, cz, scale, mat) in enumerate(lobes):
        blob(f'crown-{i}', (cx, cy, cz), scale, 203 + i * 17, mat)


# ---------------------------------------------------------------------------------------------
# Kit D — Civic Landmark Accents

def build_civic_cupola():
    """Classical/modern civic roof clock-lantern cupola for schools & civic halls (3.2 x 3.2 x 5.2 m)."""
    box('plinth', (-1.55, -1.55, 0), (1.55, 1.55, .75), 'stone')
    box('trim1', (-1.65, -1.65, .75), (1.65, 1.65, .90), 'stone')
    # Clock drum with pale clock dials on all 4 faces
    box('drum', (-1.22, -1.22, .90), (1.22, 1.22, 2.45), 'stone')
    for sx in (-1, 1):
        box(f'dial-x-{sx}', (sx * 1.22 - .03, -.52, 1.16), (sx * 1.22 + .03, .52, 2.20), 'clock-face')
        tube(f'hand-h-x-{sx}', Vector((sx * 1.26, 0, 1.68)), Vector((sx * 1.26, -.28, 1.92)), .03, 6, 'iron')
        tube(f'hand-m-x-{sx}', Vector((sx * 1.26, 0, 1.68)), Vector((sx * 1.26, .34, 2.02)), .025, 6, 'iron')
    for sy in (-1, 1):
        box(f'dial-y-{sy}', (-.52, sy * 1.22 - .03, 1.16), (.52, sy * 1.22 + .03, 2.20), 'clock-face')
        tube(f'hand-h-y-{sy}', Vector((0, sy * 1.26, 1.68)), Vector((-.28, sy * 1.26, 1.92)), .03, 6, 'iron')
        tube(f'hand-m-y-{sy}', Vector((0, sy * 1.26, 1.68)), Vector((.34, sy * 1.26, 2.02)), .025, 6, 'iron')
    box('cornice', (-1.38, -1.38, 2.45), (1.38, 1.38, 2.62), 'stone')
    # Open columned lantern belfry
    for sx in (-1, 1):
        for sy in (-1, 1):
            box(f'col-{sx}-{sy}', (sx * .88 - .10, sy * .88 - .10, 2.62), (sx * .88 + .10, sy * .88 + .10, 3.65), 'stone')
    box('bell', (-.36, -.36, 2.95), (.36, .36, 3.45), 'copper')
    # Patinated copper dome & spire
    lathe('dome', [(1.18, 3.65), (1.14, 3.82), (.92, 4.25), (.48, 4.62), (.12, 4.82), (.04, 5.25)], 12, 'copper')


def build_hospital_helipad():
    """Raised rooftop helipad deck with safety ring, H marking & beacons (7.0 x 7.0 x 0.45 m)."""
    for sx in (-1, 1):
        for sy in (-1, 1):
            box(f'strut-{sx}-{sy}', (sx * 2.4 - .16, sy * 2.4 - .16, 0), (sx * 2.4 + .16, sy * 2.4 + .16, .34), 'steel-dark')
    lathe('deck', [(3.45, .30), (3.45, .44), (3.35, .44)], 16, 'pad')
    # Hollow yellow safety ring around the dark pad
    segs = 20
    r_in, r_out, z_lo, z_hi = 2.40, 2.78, .44, .47
    rverts, rfaces = [], []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        ca, sa = math.cos(a), math.sin(a)
        rverts += [(ca * r_in, sa * r_in, z_lo), (ca * r_out, sa * r_out, z_lo),
                   (ca * r_out, sa * r_out, z_hi), (ca * r_in, sa * r_in, z_hi)]
    for i in range(segs):
        b0, b1 = i * 4, ((i + 1) % segs) * 4
        rfaces += [(b0 + 3, b0 + 2, b1 + 2, b1 + 3), (b0 + 1, b0 + 2, b1 + 2, b1 + 1), (b0, b1, b1 + 3, b0 + 3)]
    solid('ring', rverts, rfaces, 'safety-yellow')
    # Crisp H marking
    box('h-left', (-1.05, -1.35, .44), (-.65, 1.35, .47), 'clock-face')
    box('h-right', (.65, -1.35, .44), (1.05, 1.35, .47), 'clock-face')
    box('h-bar', (-.70, -.22, .44), (.70, .22, .47), 'clock-face')
    # Perimeter safety lights
    for i in range(8):
        ang = i * (math.pi / 4)
        bx, by = math.cos(ang) * 3.25, math.sin(ang) * 3.25
        lathe(f'beacon-{i}', [(.08, .44), (.08, .58), (.03, .62)], 8, 'beacon', (bx, by))


MODULES = {
    'hvac-chiller': build_hvac_chiller,
    'plant-screen': build_plant_screen,
    'water-tank': build_water_tank,
    'skylight-ridge': build_skylight_ridge,
    'solar-bank': build_solar_bank,
    'roof-pergola': build_roof_pergola,
    'entry-canopy-modern': build_entry_canopy_modern,
    'entry-portico': build_entry_portico,
    'shop-awning': build_shop_awning,
    'blade-sign': build_blade_sign,
    'window-box': build_window_box,
    'tree-columnar': build_tree_columnar,
    'tree-conifer': build_tree_conifer,
    'tree-canopy': build_tree_canopy,
    'civic-cupola': build_civic_cupola,
    'hospital-helipad': build_hospital_helipad,
}


def export_one(name, build):
    reset()
    build()
    assert all(p.area > 1e-8 for part in kit.parts for p in part.data.polygons), name
    body = kit.joined(name)
    low = [min(v.co[i] for v in body.data.vertices) for i in range(3)]
    high = [max(v.co[i] for v in body.data.vertices) for i in range(3)]
    geometry = hashlib.sha256(repr(([tuple(round(c, 5) for c in v.co) for v in body.data.vertices],
                                    [tuple(p.vertices) for p in body.data.polygons])).encode()).hexdigest()
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCES / f'{name}.blend'))
    bpy.ops.export_scene.gltf(filepath=str(EXPORT / f'{name}.glb'), export_format='GLB', use_selection=True,
                              export_apply=True, export_yup=True)
    return {
        'module': name,
        'vertices': len(body.data.vertices),
        'faces': len(body.data.polygons),
        'triangles': sum(len(p.vertices) - 2 for p in body.data.polygons),
        'bounds_min': [round(v, 3) for v in low],
        'bounds_max': [round(v, 3) for v in high],
        'materials': sorted({m.name for m in body.data.materials}),
        'geometry_sha256': geometry,
    }


def render_sheets(out):
    out.mkdir(parents=True, exist_ok=True)
    reset()
    built = {}
    for name, build in MODULES.items():
        kit.parts.clear()
        build()
        body = kit.joined(name)
        body.hide_render = True
        built[name] = body

    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900
    scene.view_settings.view_transform = 'AgX'
    world = bpy.data.worlds.new('sky')
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (.55, .66, .80, 1)
    world.node_tree.nodes['Background'].inputs['Strength'].default_value = .8
    scene.world = world
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    sun.data.energy = 4.2
    sun.data.angle = .05
    sun.rotation_euler = Vector((-.55, .65, -.75)).to_track_quat('-Z', 'Y').to_euler()
    scene.collection.objects.link(sun)

    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera'))
    scene.collection.objects.link(camera)
    scene.camera = camera
    camera.data.lens = 34

    def place_scene(items, floor_bounds, wall_bounds, eye, target, filename):
        temp = []
        kit.parts.clear()
        (fx0, fy0, fx1, fy1) = floor_bounds
        box('floor', (fx0, fy0, -.12), (fx1, fy1, 0), 'concrete')
        if wall_bounds:
            (wx0, wy0, wx1, wy1, wz1) = wall_bounds
            box('wall', (wx0, wy0, 0), (wx1, wy1, wz1), 'stone')
        temp.extend(kit.parts)
        for name, x, y, z, paint in items:
            copy = built[name].copy()
            copy.data = built[name].data.copy()
            copy.hide_render = False
            copy.location = (x, y, z)
            if paint:
                tone = kit.paint_copy(paint)
                for slot in copy.material_slots:
                    if slot.material and slot.material.name in PAINTED:
                        slot.link = 'OBJECT'
                        slot.material = tone
            scene.collection.objects.link(copy)
            temp.append(copy)
        camera.location = eye
        camera.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = str(out / filename)
        bpy.ops.render.render(write_still=True)
        for obj in temp:
            bpy.data.objects.remove(obj)

    place_scene(
        [
            ('hvac-chiller', -9.2, 0, 0, None),
            ('plant-screen', -4.2, 0, 0, None),
            ('water-tank', .6, 0, 0, None),
            ('skylight-ridge', 4.6, 0, 0, None),
            ('solar-bank', 8.8, 0, 0, None),
            ('roof-pergola', 13.8, 0, 0, None),
        ],
        (-13, -5, 18, 5), None, (2.3, -24.0, 9.2), (2.3, 0, 1.5), 'kit-a-rooftop.png',
    )
    place_scene(
        [
            ('entry-canopy-modern', -5.4, 0, 2.5, None),
            ('entry-portico', -2.0, 0, 2.5, None),
            ('shop-awning', 1.4, 0, 2.2, '9e3b33'),
            ('blade-sign', 4.0, 0, 2.8, '2a5468'),
            ('window-box', 6.0, 0, 1.4, 'c94f6d'),
        ],
        (-9, -5.5, 9.5, .8), (-9, 0, 9.5, .6, 4.6), (.3, -15.5, 3.2), (.3, -.3, 1.9), 'kit-b-facade.png',
    )
    place_scene(
        [
            ('tree-columnar', -5.0, 0, 0, None),
            ('tree-conifer', 0.0, 0, 0, None),
            ('tree-canopy', 6.0, 0, 0, None),
        ],
        (-9, -6, 11, 6), None, (1.0, -19.0, 6.2), (.8, 0, 4.0), 'kit-c-foliage.png',
    )
    place_scene(
        [
            ('civic-cupola', -4.2, 0, 0, None),
            ('hospital-helipad', 3.6, 0, 0, None),
        ],
        (-8, -6, 9, 6), None, (0.0, -16.5, 6.8), (0.0, 0, 1.8), 'kit-d-civic.png',
    )


if __name__ == '__main__':
    arguments = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else ['export']
    if arguments[0] == 'render':
        render_sheets(Path(arguments[1]))
    else:
        SOURCES.mkdir(parents=True, exist_ok=True)
        EXPORT.mkdir(parents=True, exist_ok=True)
        records = [export_one(name, build) for name, build in MODULES.items()]
        (SOURCES / 'modules.json').write_text(json.dumps({'painted': list(PAINTED), 'modules': records}, indent=2) + '\n')
        print(f'Exported {len(records)} detail kit modules to {EXPORT}')
