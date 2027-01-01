"""Architectural detail kits for Borough's near-band BodySocket system & multi-silhouette foliage:
- Kit A (Rooftop life): hvac-chiller, plant-screen, water-tank, skylight-ridge, solar-bank, roof-pergola
- Kit B (Facade details): entry-canopy-modern, entry-portico, shop-awning, blade-sign, window-box
- Kit C (Multi-silhouette trees): tree-columnar, tree-conifer, tree-canopy
- Kit D (Civic landmark accents): civic-cupola, hospital-helipad
- Kit E (Entries & porches): porch-gable, porch-veranda, porch-modern-box, stoop-steps
- Kit F (Roofs & dormers): dormer-gable, dormer-shed, chimney-brick-stack, chimney-modern-flue
- Kit G (Facade projections): bay-window-canted, bay-window-box, balcony-juliet, balcony-cantilever

Run with Blender in the background:
  "$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python scripts/art/building-details.py -- export [names...]
  "$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python scripts/art/building-details.py -- render OUTDIR
  "$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python scripts/art/building-details.py -- render-phase3 OUTDIR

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
    'brick': '9b4f3d',
    'brick-dark': '783c2e',
    'terracotta': 'c26d4a',
    'trim': 'ede9df',
    'plaster': 'd9d2c3',
    'zinc': '4c555e',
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
        elif name in ('steel', 'steel-dark', 'galv', 'iron', 'solar-rib', 'zinc'):
            shader.inputs['Roughness'].default_value = .38 if name == 'zinc' else .42
            shader.inputs['Metallic'].default_value = .45 if name == 'zinc' else .55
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


def gable_y(name, x0, x1, y_front, y_back, z0, z_eave, z_ridge, material):
    """A symmetric gabled prism with its ridge running along Y (from y_front toward y_back)."""
    xm = .5 * (x0 + x1)
    verts = [
        (x0, y_front, z0), (x1, y_front, z0), (x1, y_back, z0), (x0, y_back, z0),
        (x0, y_front, z_eave), (x1, y_front, z_eave), (x1, y_back, z_eave), (x0, y_back, z_eave),
        (xm, y_front, z_ridge), (xm, y_back, z_ridge),
    ]
    faces = [
        (0, 3, 2, 1),
        (0, 1, 5, 8, 4),
        (2, 3, 7, 9, 6),
        (0, 4, 7, 3),
        (1, 2, 6, 5),
        (4, 8, 9, 7),
        (5, 6, 9, 8),
    ]
    solid(name, verts, faces, material)


def gable_roof_slopes(prefix, x_mid, half_w, y_front, y_back, z_eave, z_ridge, thick, material):
    """Two closed pitched roof slabs meeting at a ridge along Y, giving crisp eaves & bargeboard thickness."""
    for side, sx in (('l', -1), ('r', 1)):
        xe = x_mid + sx * half_w
        verts = [
            (xe, y_front, z_eave), (x_mid, y_front, z_ridge),
            (x_mid, y_back, z_ridge), (xe, y_back, z_eave),
            (xe, y_front, z_eave + thick), (x_mid, y_front, z_ridge + thick),
            (x_mid, y_back, z_ridge + thick), (xe, y_back, z_eave + thick),
        ]
        solid(f'{prefix}-{side}', verts, BOX_FACES, material)


def poly_prism(name, pts, z0, z1, material):
    """An extruded closed vertical prism from an ordered 2D polygon [(x, y), ...]."""
    n = len(pts)
    verts = [(x, y, z0) for x, y in pts] + [(x, y, z1) for x, y in pts]
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    solid(name, verts, faces, material)


def poly_frustum(name, bot_pts, top_pts, z0, z1, material):
    """A closed tapered/hipped frustum connecting matching 2D polygons at z0 and z1."""
    n = len(bot_pts)
    verts = [(x, y, z0) for x, y in bot_pts] + [(x, y, z1) for x, y in top_pts]
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    solid(name, verts, faces, material)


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


# ---------------------------------------------------------------------------------------------
# Kit E — Entries & Porches (wall plane at y = 0, outward -Y / Godot +Z, ground z = 0)

def _balustrade_x(prefix, x0, x1, y, z_lo, z_hi, step, material, bar=.022):
    """Horizontal top/bottom rails and evenly spaced vertical balusters along X."""
    box(f'{prefix}-rb', (x0, y - .03, z_lo), (x1, y + .03, z_lo + .05), material)
    box(f'{prefix}-rt', (x0, y - .038, z_hi - .06), (x1, y + .038, z_hi), material)
    span = x1 - x0
    count = max(1, int(round(span / step)) - 1)
    for i in range(1, count + 1):
        bx = x0 + span * (i / (count + 1))
        box(f'{prefix}-b{i}', (bx - bar, y - bar, z_lo + .04), (bx + bar, y + bar, z_hi - .05), material)


def _balustrade_y(prefix, x, y0, y1, z_lo, z_hi, step, material, bar=.022):
    """Horizontal top/bottom rails and evenly spaced vertical balusters along Y."""
    box(f'{prefix}-rb', (x - .03, y0, z_lo), (x + .03, y1, z_lo + .05), material)
    box(f'{prefix}-rt', (x - .038, y0, z_hi - .06), (x + .038, y1, z_hi), material)
    span = y1 - y0
    count = max(1, int(round(span / step)) - 1)
    for i in range(1, count + 1):
        by = y0 + span * (i / (count + 1))
        box(f'{prefix}-b{i}', (x - bar, by - bar, z_lo + .04), (x + bar, by + bar, z_hi - .05), material)


def build_porch_gable():
    """Classic front-gabled entry porch on brick piers with side railings (2.6 x 1.65 x 3.45 m).

    Origin: doorway centre (x = 0), wall plane y = 0, ground z = 0; projects to -Y.
    """
    # Raised stone porch deck & entry step
    box('deck-base', (-1.12, -1.32, 0), (1.12, .06, .28), 'concrete')
    box('deck-cap', (-1.18, -1.38, .28), (1.18, .06, .34), 'stone')
    box('step', (-.76, -1.66, 0), (.76, -1.34, .16), 'stone')
    # Corner brick pedestals & timber posts
    for sx in (-1, 1):
        px = sx * .96
        box(f'pier-{sx}', (px - .16, -1.32, .34), (px + .16, -1.00, .96), 'brick')
        box(f'pier-cap-{sx}', (px - .19, -1.35, .96), (px + .19, -.97, 1.03), 'stone')
        box(f'post-{sx}', (px - .085, -1.245, 1.03), (px + .085, -1.075, 2.48), 'trim')
        box(f'post-cap-{sx}', (px - .12, -1.28, 2.44), (px + .12, -1.04, 2.52), 'trim')
        # Wall pilaster & knee braces
        box(f'pilaster-{sx}', (px - .07, -.10, .34), (px + .07, .06, 2.52), 'trim')
        tube(f'brace-x-{sx}', Vector((px - sx * .04, -1.16, 2.16)), Vector((px - sx * .38, -1.16, 2.52)), .036, 4, 'trim')
        tube(f'brace-y-{sx}', Vector((px, -1.12, 2.16)), Vector((px, -.78, 2.52)), .036, 4, 'trim')
        _balustrade_y(f'rail-{sx}', px, -1.02, -.06, .42, 1.02, .18, 'trim')
    # Entablature beams
    box('beam-f', (-1.12, -1.28, 2.50), (1.12, -1.04, 2.70), 'trim')
    for sx in (-1, 1):
        px = sx * .96
        box(f'beam-s-{sx}', (px - .10, -1.24, 2.50), (px + .10, .06, 2.70), 'trim')
    # Recessed gable tympanum & pitched slate roof
    gable_y('tympanum', -1.08, 1.08, -1.22, .06, 2.66, 2.69, 3.36, 'plaster')
    gable_roof_slopes('roof', 0.0, 1.32, -1.48, .08, 2.62, 3.39, .085, 'slate')
    gable_roof_slopes('barge', 0.0, 1.34, -1.52, -1.44, 2.56, 3.35, .13, 'trim')
    for sx in (-1, 1):
        ex = sx * 1.32
        box(f'fascia-{sx}', (ex - .03, -1.50, 2.56), (ex + .03, .08, 2.69), 'trim')
        box(f'gutter-{sx}', (ex + sx * .04 - .03, -1.48, 2.55), (ex + sx * .04 + .03, .08, 2.63), 'steel-dark')
    box('ridge-cap', (-.055, -1.52, 3.43), (.055, .08, 3.50), 'steel-dark')
    box('flashing', (-1.34, -.02, 2.68), (1.34, .08, 2.76), 'zinc')


def build_porch_veranda():
    """Wide Craftsman covered front veranda with centered steps & rafter tails (4.85 x 2.15 x 3.32 m).

    Origin: veranda centre (x = 0), wall plane y = 0, ground z = 0; projects to -Y.
    """
    # Foundation skirt & timber plank deck
    box('skirt', (-2.26, -1.62, 0), (2.26, .06, .30), 'stone')
    box('deck', (-2.32, -1.68, .30), (2.32, .06, .36), 'timber')
    # Centered entry stair (2 risers) with flanking cheek curbs
    box('step-1', (-.80, -2.18, 0), (.80, -1.90, .17), 'stone')
    box('step-2', (-.80, -1.92, 0), (.80, -1.66, .33), 'stone')
    for sx in (-1, 1):
        cx = sx * .88
        box(f'cheek-{sx}', (cx - .09, -2.18, 0), (cx + .09, -1.64, .38), 'concrete')
        box(f'cheek-cap-{sx}', (cx - .11, -2.20, .38), (cx + .11, -1.64, .43), 'stone')
    # Four brick-pier Craftsman columns
    for px in (-2.12, -.88, .88, 2.12):
        box(f'pier-{px}', (px - .17, -1.66, .36), (px + .17, -1.32, .90), 'brick')
        box(f'pier-cap-{px}', (px - .20, -1.69, .90), (px + .20, -1.29, .97), 'stone')
        box(f'post-{px}', (px - .08, -1.57, .97), (px + .08, -1.41, 2.48), 'trim')
        box(f'post-cap-{px}', (px - .115, -1.605, 2.44), (px + .115, -1.375, 2.52), 'trim')
    # Front & side balustrades (open central stair bay)
    _balustrade_x('rail-fl', -1.96, -1.04, -1.49, .44, 1.00, .19, 'trim')
    _balustrade_x('rail-fr', 1.04, 1.96, -1.49, .44, 1.00, .19, 'trim')
    for sx in (-1, 1):
        px = sx * 2.12
        box(f'pilaster-{sx}', (px - .07, -.10, .36), (px + .07, .06, 2.52), 'trim')
        _balustrade_y(f'rail-s-{sx}', px, -1.34, -.06, .44, 1.00, .19, 'trim')
    # Front & side fascia beams + Craftsman brackets
    box('beam-f', (-2.28, -1.60, 2.48), (2.28, -1.38, 2.68), 'trim')
    for sx in (-1, 1):
        px = sx * 2.12
        box(f'beam-s-{sx}', (px - .10, -1.56, 2.48), (px + .10, .06, 2.68), 'trim')
    for px, dx in ((-2.12, 1), (-.88, -1), (.88, 1), (2.12, -1)):
        tube(f'brk-{px}-{dx}', Vector((px + dx * .05, -1.49, 2.18)), Vector((px + dx * .36, -1.49, 2.50)), .034, 4, 'trim')
    # Sloped lean-to slate roof, exposed rafter tails & front gutter
    wedge('roof', -2.42, 2.42, .08, -1.86, 3.20, 3.30, 2.60, 2.70, 'slate')
    box('fascia-f', (-2.44, -1.89, 2.56), (2.44, -1.83, 2.71), 'trim')
    box('gutter-f', (-2.44, -1.96, 2.54), (2.44, -1.88, 2.62), 'steel-dark')
    box('flashing', (-2.44, -.02, 3.28), (2.44, .08, 3.38), 'zinc')
    for i in range(9):
        rx = -2.20 + i * .55
        wedge(f'rafter-{i}', rx - .03, rx + .03, .04, -1.86, 3.12, 3.21, 2.50, 2.61, 'timber-dark')


def build_porch_modern_box():
    """Contemporary zinc portal entry porch with warm timber soffit & slat screen (2.4 x 1.7 x 2.98 m).

    Origin: doorway centre (x = 0), wall plane y = 0, ground z = 0; projects to -Y.
    """
    # Floating-style concrete entry slabs over recessed shadow plinth
    box('plinth-recess', (-1.04, -1.24, 0), (1.04, .06, .10), 'steel-dark')
    box('slab-top', (-1.18, -1.36, .10), (1.18, .06, .28), 'concrete')
    box('step-low', (-.98, -1.70, 0), (.98, -1.32, .14), 'concrete')
    # Crisp dark zinc portal hood & right blade post
    box('hood-top', (-1.20, -1.38, 2.76), (1.20, .06, 2.98), 'zinc')
    box('soffit', (-1.06, -1.28, 2.70), (1.08, .04, 2.77), 'timber')
    box('drip-edge', (-1.22, -1.40, 2.92), (1.22, -1.36, 3.00), 'steel-dark')
    # Left architectural fin wall + vertical cedar privacy slat screen
    box('fin-top', (-1.20, -1.36, 2.68), (-1.02, .06, 2.78), 'zinc')
    box('fin-front', (-1.20, -1.36, .28), (-1.02, -1.14, 2.76), 'zinc')
    box('fin-back', (-1.20, -.12, .28), (-1.02, .06, 2.76), 'zinc')
    box('fin-base', (-1.20, -1.36, .28), (-1.02, .06, .38), 'zinc')
    for i in range(6):
        sy = -1.04 + i * .168
        box(f'slat-{i}', (-1.14, sy - .028, .38), (-1.06, sy + .028, 2.68), 'timber')
    # Slender right steel corner post & modern sconce plaque
    box('post-r', (1.08, -1.30, .28), (1.16, -1.22, 2.76), 'steel-dark')
    box('sconce', (-1.23, -1.30, 1.72), (-1.19, -1.18, 2.02), 'steel-dark')
    box('sconce-glow', (-1.24, -1.28, 1.78), (-1.21, -1.20, 1.96), 'clock-face')


def build_stoop_steps():
    """Traditional raised townhouse stoop with stone treads, cheek walls & iron railings (1.96 x 1.62 x 1.48 m).

    Origin: doorway centre (x = 0), wall plane y = 0, ground z = 0; projects to -Y.
    Top landing sits at z = 0.56 m (3 risers of ~0.185 m).
    """
    # Stepped concrete body + overhanging stone bullnose treads
    treads = [
        (-1.60, -1.28, 0.0, .14, .18),
        (-1.30, -.98, 0.0, .33, .37),
        (-1.00, -.68, 0.0, .52, .56),
        (-.70, .06, 0.0, .52, .56),
    ]
    for i, (y0, y1, z0, z_core, z_top) in enumerate(treads):
        box(f'core-{i}', (-.84, y0 + .02, z0), (.84, y1, z_core), 'concrete')
        box(f'tread-{i}', (-.84, y0 - .02, z_core), (.84, y1, z_top), 'stone')
    # Low flanking cheek walls with coping caps
    for sx in (-1, 1):
        x0, x1 = (sx * .84, sx * .98) if sx > 0 else (sx * .98, sx * .84)
        xm = sx * .91
        box(f'cheek-hi-{sx}', (x0, -.76, 0), (x1, .06, .62), 'stone')
        wedge(f'cheek-lo-{sx}', x0, x1, -.74, -1.58, 0, .62, 0, .24, 'stone')
        box(f'cope-hi-{sx}', (x0 - .02, -.78, .62), (x1 + .02, .06, .67), 'concrete')
        wedge(f'cope-lo-{sx}', x0 - .02, x1 + .02, -.74, -1.60, .62, .67, .24, .29, 'concrete')
        # Wrought-iron railing newels, raked handrail & vertical pickets
        box(f'newel-lo-{sx}', (xm - .032, -1.54, .26), (xm + .032, -1.476, 1.06), 'iron')
        box(f'finial-lo-{sx}', (xm - .044, -1.552, 1.05), (xm + .044, -1.464, 1.12), 'iron')
        box(f'newel-mid-{sx}', (xm - .032, -.74, .64), (xm + .032, -.676, 1.42), 'iron')
        box(f'finial-mid-{sx}', (xm - .044, -.752, 1.41), (xm + .044, -.664, 1.48), 'iron')
        box(f'newel-wall-{sx}', (xm - .03, -.06, .64), (xm + .03, .04, 1.42), 'iron')
        tube(f'rail-top-a-{sx}', Vector((xm, -1.51, 1.02)), Vector((xm, -.71, 1.38)), .024, 6, 'iron')
        tube(f'rail-bot-a-{sx}', Vector((xm, -1.51, .42)), Vector((xm, -.71, .78)), .016, 4, 'iron')
        box(f'rail-top-b-{sx}', (xm - .024, -.72, 1.36), (xm + .024, .04, 1.40), 'iron')
        box(f'rail-bot-b-{sx}', (xm - .016, -.72, .76), (xm + .016, .04, .795), 'iron')
        for k in range(1, 5):
            t = k / 5.0
            py = -1.51 + t * .80
            pz = .42 + t * .36
            box(f'pick-a-{sx}-{k}', (xm - .012, py - .012, pz), (xm + .012, py + .012, pz + .60), 'iron')
        for k in range(1, 4):
            py = -.71 + k * .17
            box(f'pick-b-{sx}-{k}', (xm - .012, py - .012, .78), (xm + .012, py + .012, 1.38), 'iron')


# ---------------------------------------------------------------------------------------------
# Kit F — Roofs & Dormers (outward -Y / Godot +Z; embedded back/skirt for pitched-roof seating)

def build_dormer_gable():
    """Classic front-gabled pitched roof dormer with 2x2 sash window (1.58 x 3.04 x 1.80 m).

    Origin: front face centre (x = 0, y = 0), bottom of front face at roof line z = 0.
    Cheeks & roof extend back to y = +2.80 m so the ridge seats into 30-45 deg roof slopes.
    """
    gable_y('body', -.62, .62, 0.0, 2.75, -.06, 1.22, 1.70, 'plaster')
    for sx in (-1, 1):
        cx = sx * .60
        box(f'corner-{sx}', (cx - .04, -.03, -.02), (cx + .04, .06, 1.24), 'trim')
    box('sill-base', (-.64, -.03, -.04), (.64, .04, .05), 'zinc')
    # Framed 2x2 sash window on front wall (4 casing strips around recessed glass)
    box('win-cas-l', (-.50, -.06, .19), (-.40, .02, 1.12), 'trim')
    box('win-cas-r', (.40, -.06, .19), (.50, .02, 1.12), 'trim')
    box('win-cas-t', (-.50, -.06, 1.05), (.50, .02, 1.12), 'trim')
    box('win-sill', (-.54, -.12, .12), (.54, .02, .20), 'stone')
    box('win-lintel', (-.54, -.08, 1.10), (.54, .02, 1.18), 'trim')
    box('glass', (-.41, -.025, .20), (.41, .02, 1.06), 'glass')
    box('mull-v', (-.026, -.055, .20), (.026, -.01, 1.06), 'trim')
    box('mull-h', (-.41, -.055, .61), (.41, -.01, .66), 'trim')
    # Pitched front-gable slate roof, front bargeboards & ridge cap
    gable_roof_slopes('roof', 0.0, .79, -.22, 2.82, 1.18, 1.72, .075, 'slate')
    gable_roof_slopes('barge', 0.0, .81, -.25, -.18, 1.13, 1.68, .11, 'trim')
    for sx in (-1, 1):
        ex = sx * .79
        box(f'eave-{sx}', (ex - .024, -.24, 1.13), (ex + .024, 2.82, 1.24), 'trim')
    box('ridge', (-.044, -.25, 1.75), (.044, 2.82, 1.82), 'steel-dark')


def build_dormer_shed():
    """Wide triple-window shed-roof dormer with standing-seam zinc roof (2.56 x 3.06 x 1.56 m).

    Origin: front face centre (x = 0, y = 0), bottom of front face at roof line z = 0.
    Roof tail extends to y = +2.80 m so it seats into 28-45 deg roof slopes.
    """
    wedge('body', -1.12, 1.12, 2.75, 0.0, -.06, 1.46, -.06, 1.20, 'plaster')
    for sx in (-1, 1):
        cx = sx * 1.10
        box(f'corner-{sx}', (cx - .04, -.03, -.02), (cx + .04, .06, 1.20), 'trim')
    box('sill-base', (-1.14, -.03, -.04), (1.14, .04, .05), 'zinc')
    # Wide triple casement window band (4 casing strips around recessed glass)
    box('win-cas-l', (-.98, -.06, .19), (-.88, .02, 1.08), 'trim')
    box('win-cas-r', (.88, -.06, .19), (.98, .02, 1.08), 'trim')
    box('win-cas-t', (-.98, -.06, 1.00), (.98, .02, 1.08), 'trim')
    box('win-sill', (-1.04, -.12, .12), (1.04, .02, .20), 'stone')
    box('glass', (-.89, -.025, .20), (.89, .02, 1.01), 'glass')
    for mx in (-.29, .29):
        box(f'mull-{mx}', (mx - .032, -.055, .20), (mx + .032, -.01, 1.01), 'steel-dark')
    box('transom', (-.89, -.048, .77), (.89, -.01, .82), 'steel-dark')
    # Low-slope standing-seam zinc shed roof & crisp fascia
    wedge('roof', -1.28, 1.28, 2.82, -.24, 1.46, 1.55, 1.16, 1.25, 'zinc')
    box('fascia-f', (-1.30, -.27, 1.12), (1.30, -.21, 1.27), 'trim')
    for sx in (-1, 1):
        ex = sx * 1.28
        wedge(f'fascia-s-{sx}', ex - .024, ex + .024, 2.82, -.24, 1.42, 1.57, 1.12, 1.27, 'trim')
    for i in range(5):
        rx = -1.00 + i * .50
        wedge(f'seam-{i}', rx - .018, rx + .018, 2.82, -.22, 1.55, 1.59, 1.25, 1.29, 'steel-dark')


def build_chimney_brick_stack():
    """Traditional corbeled brick chimney stack with stone cap & twin terracotta pots (0.98 x 0.74 x 2.22 m above roof).

    Origin: stack centre (x = 0, y = 0), roof intersection z = 0; skirt embeds down to z = -0.50 m
    so it never floats on pitched roofs up to 50 deg.
    """
    box('base', (-.42, -.30, -.50), (.42, .30, .52), 'brick')
    box('flashing', (-.46, -.34, -.26), (.46, .34, .12), 'zinc')
    box('shoulder', (-.45, -.33, .52), (.45, .33, .60), 'brick-dark')
    box('shaft', (-.36, -.25, .60), (.36, .25, 1.46), 'brick')
    # Stepped corbeled crown
    box('corbel-1', (-.41, -.29, 1.46), (.41, .29, 1.58), 'brick-dark')
    box('corbel-2', (-.46, -.33, 1.58), (.46, .33, 1.70), 'brick-dark')
    box('cap', (-.49, -.37, 1.70), (.49, .37, 1.82), 'stone')
    # Twin octagonal terracotta chimney pots
    for sx in (-1, 1):
        cx = sx * .19
        lathe(f'pot-{sx}', [(.11, 1.82), (.11, 2.12), (.135, 2.16), (.135, 2.22), (.095, 2.22)], 8, 'terracotta', (cx, 0))
        lathe(f'flue-{sx}', [(.08, 2.19), (.08, 2.225)], 8, 'iron', (cx, 0))


def build_chimney_modern_flue():
    """Contemporary twin-wall insulated stainless flue pipe with rain cowl (0.48 x 0.48 x 2.18 m above roof).

    Origin: flue centre (x = 0, y = 0), roof intersection z = 0; skirt embeds down to z = -0.35 m.
    """
    box('flashing-plate', (-.24, -.24, -.04), (.24, .24, .06), 'zinc')
    lathe('boot', [(.19, .06), (.13, .28), (.115, .30)], 12, 'steel-dark')
    lathe('pipe', [(.11, -.35), (.11, 1.90)], 14, 'galv')
    for bz in (.62, 1.22, 1.78):
        lathe(f'band-{bz}', [(.122, bz), (.122, bz + .055)], 14, 'steel-dark')
    lathe('mouth', [(.095, 1.88), (.095, 1.91)], 12, 'iron')
    # Open-sided rain cowl cap on 3 struts
    for i in range(3):
        ang = i * (2 * math.pi / 3)
        sx, sy = math.cos(ang) * .10, math.sin(ang) * .10
        tube(f'strut-{i}', Vector((sx, sy, 1.86)), Vector((sx * 1.15, sy * 1.15, 2.04)), .012, 4, 'steel-dark')
    lathe('cowl', [(.21, 2.02), (.21, 2.05), (.03, 2.18)], 14, 'steel-dark')


# ---------------------------------------------------------------------------------------------
# Kit G — Facade Projections (wall plane at y = 0, outward -Y / Godot +Z)

def _canted_pts(half_w, half_front, depth, inset=0.0):
    hw = half_w - inset
    hf = half_front - inset * .45
    d = depth - inset
    return [(-hw, .06), (-hw, -.02), (-hf, -d), (hf, -d), (hw, -.02), (hw, .06)]


def build_bay_window_canted():
    """Classic 3-sided canted bay window with stone plinth, mullions & hipped slate roof (2.30 x 0.80 x 3.06 m).

    Origin: bay centre (x = 0), wall plane y = 0, floor/ground level z = 0; projects to -Y.
    """
    poly_prism('plinth', _canted_pts(1.12, .65, .72), 0.0, .32, 'stone')
    poly_prism('apron', _canted_pts(1.06, .61, .68), .32, .80, 'plaster')
    poly_prism('apron-band', _canted_pts(1.09, .63, .70), .44, .50, 'trim')
    poly_prism('sill', _canted_pts(1.14, .67, .74), .80, .89, 'stone')
    # Recessed glazed body
    poly_prism('glass', _canted_pts(1.02, .58, .64), .89, 2.44, 'glass')
    # Corner & front vertical mullions
    for x, y in ((-1.05, -.02), (-.61, -.67), (0.0, -.67), (.61, -.67), (1.05, -.02)):
        w = .045 if abs(x) > .1 else .032
        box(f'mull-{x}', (x - w, y - w, .89), (x + w, y + w, 2.44), 'trim')
    poly_prism('transom', _canted_pts(1.08, .63, .70), 1.96, 2.02, 'trim')
    # Lintel fascia, cornice & faceted hipped slate hood
    poly_prism('fascia', _canted_pts(1.09, .63, .70), 2.44, 2.58, 'trim')
    poly_prism('cornice', _canted_pts(1.15, .68, .75), 2.58, 2.65, 'trim')
    roof_bot = _canted_pts(1.16, .68, .76)
    roof_top = [(-.62, .06), (-.62, 0.0), (-.54, -.06), (.54, -.06), (.62, 0.0), (.62, .06)]
    poly_frustum('roof', roof_bot, roof_top, 2.65, 3.06, 'slate')
    box('flashing', (-.66, -.02, 3.03), (.66, .08, 3.10), 'zinc')


def build_bay_window_box():
    """Contemporary cantilevered zinc-and-timber oriel box window (2.28 x 0.70 x 2.14 m).

    Origin: window centre (x = 0), wall plane y = 0, window sill baseline z = 0; projects to -Y.
    """
    # Bold outer zinc sleeve
    box('bot', (-1.14, -.66, 0.0), (1.14, .08, .12), 'zinc')
    box('top', (-1.14, -.66, 1.96), (1.14, .08, 2.08), 'zinc')
    box('drip', (-1.16, -.68, 2.08), (1.16, .08, 2.14), 'steel-dark')
    box('side-l', (-1.14, -.66, .12), (-1.02, -.42, 1.96), 'zinc')
    box('side-r', (1.02, -.66, .12), (1.14, -.42, 1.96), 'zinc')
    box('back-l', (-1.14, -.12, .12), (-1.02, .08, 1.96), 'zinc')
    box('back-r', (1.02, -.12, .12), (1.14, .08, 1.96), 'zinc')
    # Slim glazed side-return slots
    box('sglass-l', (-1.10, -.44, .14), (-1.04, -.10, 1.94), 'glass')
    box('sglass-r', (1.04, -.44, .14), (1.10, -.10, 1.94), 'glass')
    # Warm timber inner reveal & recessed core
    box('rev-bot', (-1.02, -.62, .12), (1.02, -.28, .17), 'timber')
    box('rev-top', (-1.02, -.62, 1.91), (1.02, -.28, 1.96), 'timber')
    box('rev-l', (-1.02, -.62, .17), (-.97, -.28, 1.91), 'timber')
    box('rev-r', (.97, -.62, .17), (1.02, -.28, 1.91), 'timber')
    box('back-core', (-1.04, -.30, .12), (1.04, .08, 1.96), 'steel-dark')
    # Recessed front glazing with asymmetric modern picture + vent mullion
    box('glass', (-.97, -.35, .17), (.97, -.29, 1.91), 'glass')
    box('mull-v', (.34, -.38, .17), (.40, -.29, 1.91), 'iron')
    box('mull-h', (.38, -.38, 1.38), (.97, -.29, 1.43), 'iron')


def build_balcony_juliet():
    """Flush-mounted wrought-iron Juliet balustrade for upper French doors (1.64 x 0.28 x 1.09 m).

    Origin: French door centre (x = 0), wall plane y = 0, floor/sill level z = 0; projects to -Y.
    """
    box('ledge', (-.82, -.26, -.09), (.82, .06, .03), 'stone')
    for sx in (-1, 1):
        bx = sx * .64
        box(f'corbel-{sx}', (bx - .055, -.20, -.22), (bx + .055, .04, -.09), 'stone')
        rx = sx * .74
        # Corner posts & wall-return brackets
        box(f'post-{sx}', (rx - .022, -.222, .03), (rx + .022, -.178, 1.06), 'iron')
        for rz in (.12, .90, 1.04):
            box(f'ret-{sx}-{rz}', (rx - .018, -.20, rz - .016), (rx + .018, .05, rz + .016), 'iron')
            box(f'plate-{sx}-{rz}', (rx - .038, -.02, rz - .038), (rx + .038, .05, rz + .038), 'iron')
    # Double upper frieze rails & bottom rail
    box('rail-bot', (-.75, -.22, .10), (.75, -.18, .14), 'iron')
    box('rail-mid', (-.75, -.22, .88), (.75, -.18, .92), 'iron')
    box('rail-top', (-.77, -.235, 1.025), (.77, -.165, 1.08), 'iron')
    # Crisp vertical iron pickets
    for i in range(11):
        px = -.60 + i * .12
        box(f'pick-{i}', (px - .012, -.212, .12), (px + .012, -.188, .90), 'iron')
        if i % 2 == 0:
            box(f'frieze-{i}', (px - .012, -.212, .90), (px + .012, -.188, 1.04), 'iron')


def build_balcony_cantilever():
    """Projecting contemporary cantilevered slab balcony with glass-and-steel guard (2.56 x 1.20 x 1.08 m).

    Origin: balcony centre (x = 0), wall plane y = 0, floor/deck level z = 0; projects to -Y.
    """
    # Cantilevered concrete deck, steel drip fascia & warm timber deck inlay
    box('slab', (-1.26, -1.16, -.20), (1.26, .08, 0.0), 'concrete')
    box('deck', (-1.18, -1.08, -.01), (1.18, .04, .035), 'timber')
    box('fascia-f', (-1.28, -1.19, -.21), (1.28, -1.14, .02), 'steel-dark')
    for sx in (-1, 1):
        ex = sx * 1.26
        box(f'fascia-s-{sx}', (ex - .025, -1.18, -.21), (ex + .025, .08, .02), 'steel-dark')
        # Tapered under-slab cantilever structural ribs
        rx = sx * .88
        wedge(f'rib-{sx}', rx - .06, rx + .06, .08, -1.04, -.34, -.20, -.23, -.20, 'steel-dark')
    # Stanchion posts (4 front, 2 wall return)
    for px in (-1.20, -.40, .40, 1.20):
        box(f'post-f-{px}', (px - .026, -1.136, .02), (px + .026, -1.084, 1.04), 'steel-dark')
    for sx in (-1, 1):
        px = sx * 1.20
        box(f'post-b-{sx}', (px - .026, -.08, .02), (px + .026, .04, 1.04), 'steel-dark')
        box(f'hand-s-{sx}', (px - .034, -1.14, 1.02), (px + .034, .04, 1.08), 'steel-dark')
        box(f'glass-s-{sx}', (px - .014, -1.08, .10), (px + .014, -.06, .96), 'glass')
    box('hand-f', (-1.23, -1.145, 1.02), (1.23, -1.075, 1.08), 'steel-dark')
    # Inset glazed balustrade panels with architectural toe & head gaps
    for x0, x1 in ((-1.17, -.43), (-.37, .37), (.43, 1.17)):
        box(f'glass-f-{x0}', (x0, -1.124, .10), (x1, -1.096, .96), 'glass')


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
    'porch-gable': build_porch_gable,
    'porch-veranda': build_porch_veranda,
    'porch-modern-box': build_porch_modern_box,
    'stoop-steps': build_stoop_steps,
    'dormer-gable': build_dormer_gable,
    'dormer-shed': build_dormer_shed,
    'chimney-brick-stack': build_chimney_brick_stack,
    'chimney-modern-flue': build_chimney_modern_flue,
    'bay-window-canted': build_bay_window_canted,
    'bay-window-box': build_bay_window_box,
    'balcony-juliet': build_balcony_juliet,
    'balcony-cantilever': build_balcony_cantilever,
}

PHASE3_MODULES = (
    'porch-gable', 'porch-veranda', 'porch-modern-box', 'stoop-steps',
    'dormer-gable', 'dormer-shed', 'chimney-brick-stack', 'chimney-modern-flue',
    'bay-window-canted', 'bay-window-box', 'balcony-juliet', 'balcony-cantilever',
)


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


def _setup_render_scene(width=1600, height=900, lens=34):
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x, scene.render.resolution_y = width, height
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
    camera.data.lens = lens
    return scene, camera


def _place_scene(scene, camera, built, out, items, floor_bounds, wall_bounds, eye, target, filename, extra_fn=None):
    temp = []
    kit.parts.clear()
    (fx0, fy0, fx1, fy1) = floor_bounds
    box('floor', (fx0, fy0, -.12), (fx1, fy1, 0), 'concrete')
    if wall_bounds:
        (wx0, wy0, wx1, wy1, wz1) = wall_bounds
        box('wall', (wx0, wy0, 0), (wx1, wy1, wz1), 'stone')
    if extra_fn:
        extra_fn()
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


def _kit_e_extras():
    # Recessed dummy doors & subtle plinth line on the test wall for scale reference
    box('ctx-plinth', (-10.0, -.03, 0), (10.5, .02, .30), 'concrete')
    for dx in (-6.6, -1.6, 3.6, 7.2):
        box(f'ctx-door-{dx}', (dx - .55, -.015, .30), (dx + .55, .04, 2.62), 'steel-dark')
    box('ctx-band', (-10.0, -.04, 3.46), (10.5, .02, 3.56), 'trim')


def _kit_f_extras():
    # 35-deg pitched test roof block (z = 0.25 at y = -0.6 rising to z = 3.89 at y = 4.6, slope 0.70)
    wedge('ctx-roof', -8.0, 4.8, 4.6, -.6, 0.0, 3.89, 0.0, .25, 'slate')
    box('ctx-roof-eave', (-8.0, -.64, .10), (4.8, -.56, .27), 'trim')
    box('ctx-flat-pad', (5.4, -1.2, 0), (9.0, 1.8, .35), 'concrete')


def _kit_g_extras():
    box('ctx-plinth', (-8.5, -.03, 0), (8.5, .02, .30), 'concrete')
    box('ctx-band', (-8.5, -.04, 3.46), (8.5, .02, 3.56), 'trim')
    # Dummy French-door & window openings behind the balconies/box bay
    box('ctx-win-jul', (2.1 - .62, -.015, 3.60), (2.1 + .62, .04, 5.95), 'glass')
    box('ctx-win-cant', (5.4 - .82, -.015, 3.60), (5.4 + .82, .04, 5.95), 'glass')
    box('ctx-win-gnd', (2.1 - .62, -.015, .82), (2.1 + .62, .04, 2.60), 'glass')
    box('ctx-win-gnd2', (5.4 - .82, -.015, .82), (5.4 + .82, .04, 2.60), 'glass')
    box('ctx-win-up1', (-4.8 - .68, -.015, 4.30), (-4.8 + .68, .04, 6.00), 'glass')
    box('ctx-win-up2', (-1.4 - .68, -.015, 4.30), (-1.4 + .68, .04, 6.00), 'glass')


def _render_phase3_kit_sheets(scene, camera, built, out):
    # Kit E — Entries & Porches
    e_items = [
        ('porch-gable', -6.6, 0, 0, None),
        ('porch-veranda', -1.6, 0, 0, None),
        ('porch-modern-box', 3.6, 0, 0, None),
        ('stoop-steps', 7.2, 0, 0, None),
    ]
    _place_scene(scene, camera, built, out, e_items, (-10, -6.5, 10.5, 1.0), (-10, 0, 10.5, .8, 5.2),
                 (.2, -17.5, 3.8), (.2, -.5, 1.8), 'kit-e-entries.png', _kit_e_extras)
    # Kit F — Roofs & Dormers (seated on 33-deg pitched test roof + flat pad for modern flue)
    f_items = [
        ('dormer-gable', -5.4, .20, .81, None),
        ('dormer-shed', -1.4, .20, .81, None),
        ('chimney-brick-stack', 2.4, 1.80, 1.93, None),
        ('chimney-modern-flue', 7.0, .20, .35, None),
    ]
    _place_scene(scene, camera, built, out, f_items, (-9.5, -6.0, 10.5, 5.0), None,
                 (.2, -16.5, 6.2), (.4, .8, 1.7), 'kit-f-roofs.png', _kit_f_extras)
    # Kit G — Facade Projections
    g_items = [
        ('bay-window-canted', -4.8, 0, 0, None),
        ('bay-window-box', -1.4, 0, .82, None),
        ('balcony-juliet', 2.1, 0, 3.50, None),
        ('balcony-cantilever', 5.4, 0, 3.50, None),
    ]
    _place_scene(scene, camera, built, out, g_items, (-8.5, -6.5, 8.5, 1.0), (-8.5, 0, 8.5, .8, 7.0),
                 (.2, -16.5, 4.2), (.2, -.3, 2.9), 'kit-g-projections.png', _kit_g_extras)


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

    scene, camera = _setup_render_scene()

    _place_scene(
        scene, camera, built, out,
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
    _place_scene(
        scene, camera, built, out,
        [
            ('entry-canopy-modern', -5.4, 0, 2.5, None),
            ('entry-portico', -2.0, 0, 2.5, None),
            ('shop-awning', 1.4, 0, 2.2, '9e3b33'),
            ('blade-sign', 4.0, 0, 2.8, '2a5468'),
            ('window-box', 6.0, 0, 1.4, 'c94f6d'),
        ],
        (-9, -5.5, 9.5, .8), (-9, 0, 9.5, .6, 4.6), (.3, -15.5, 3.2), (.3, -.3, 1.9), 'kit-b-facade.png',
    )
    _place_scene(
        scene, camera, built, out,
        [
            ('tree-columnar', -5.0, 0, 0, None),
            ('tree-conifer', 0.0, 0, 0, None),
            ('tree-canopy', 6.0, 0, 0, None),
        ],
        (-9, -6, 11, 6), None, (1.0, -19.0, 6.2), (.8, 0, 4.0), 'kit-c-foliage.png',
    )
    _place_scene(
        scene, camera, built, out,
        [
            ('civic-cupola', -4.2, 0, 0, None),
            ('hospital-helipad', 3.6, 0, 0, None),
        ],
        (-8, -6, 9, 6), None, (0.0, -16.5, 6.8), (0.0, 0, 1.8), 'kit-d-civic.png',
    )
    _render_phase3_kit_sheets(scene, camera, built, out)


def render_phase3(out):
    """Render the full Phase 3 option-sheet suite: kit lineups (front, 3/4, game camera) + hero close-ups."""
    out.mkdir(parents=True, exist_ok=True)
    reset()
    built = {}
    for name in PHASE3_MODULES:
        kit.parts.clear()
        MODULES[name]()
        body = kit.joined(name)
        body.hide_render = True
        built[name] = body

    scene, camera = _setup_render_scene(1600, 900, 34)
    _render_phase3_kit_sheets(scene, camera, built, out)

    # Alternate 3/4 & elevated game-camera shots per kit
    e_items = [
        ('porch-gable', -6.6, 0, 0, None),
        ('porch-veranda', -1.6, 0, 0, None),
        ('porch-modern-box', 3.6, 0, 0, None),
        ('stoop-steps', 7.2, 0, 0, None),
    ]
    _place_scene(scene, camera, built, out, e_items, (-10, -6.5, 10.5, 1.0), (-10, 0, 10.5, .8, 5.2),
                 (-10.8, -16.2, 4.8), (.0, -.5, 1.6), 'kit-e-entries-angle.png', _kit_e_extras)
    _place_scene(scene, camera, built, out, e_items, (-10, -6.5, 10.5, 1.0), (-10, 0, 10.5, .8, 5.2),
                 (11.0, -21.0, 15.5), (.2, -.5, 1.6), 'kit-e-entries-game.png', _kit_e_extras)

    f_items = [
        ('dormer-gable', -5.4, .20, .81, None),
        ('dormer-shed', -1.4, .20, .81, None),
        ('chimney-brick-stack', 2.4, 1.80, 1.93, None),
        ('chimney-modern-flue', 7.0, .20, .35, None),
    ]
    _place_scene(scene, camera, built, out, f_items, (-9.5, -6.0, 10.5, 5.0), None,
                 (10.5, -12.5, 5.6), (.4, .8, 1.6), 'kit-f-roofs-angle.png', _kit_f_extras)
    _place_scene(scene, camera, built, out, f_items, (-9.5, -6.0, 10.5, 5.0), None,
                 (-11.0, -19.5, 15.0), (.4, .8, 1.6), 'kit-f-roofs-game.png', _kit_f_extras)

    g_items = [
        ('bay-window-canted', -4.8, 0, 0, None),
        ('bay-window-box', -1.4, 0, .82, None),
        ('balcony-juliet', 2.1, 0, 3.50, None),
        ('balcony-cantilever', 5.4, 0, 3.50, None),
    ]
    _place_scene(scene, camera, built, out, g_items, (-8.5, -6.5, 8.5, 1.0), (-8.5, 0, 8.5, .8, 7.0),
                 (9.8, -13.0, 5.0), (.2, -.3, 2.8), 'kit-g-projections-angle.png', _kit_g_extras)
    _place_scene(scene, camera, built, out, g_items, (-8.5, -6.5, 8.5, 1.0), (-8.5, 0, 8.5, .8, 7.0),
                 (-10.5, -20.5, 16.5), (.2, -.3, 2.8), 'kit-g-projections-game.png', _kit_g_extras)

    # Hero 3/4 close-up for each of the 12 new modules
    scene.render.resolution_x, scene.render.resolution_y = 960, 720
    closeups = [
        ('porch-gable', 0, (-3.4, -4.6, 2.6), (0, -.6, 1.65), True, False),
        ('porch-veranda', 0, (-4.2, -6.8, 2.9), (0, -.7, 1.55), True, False),
        ('porch-modern-box', 0, (-3.4, -4.4, 2.3), (0, -.6, 1.45), True, False),
        ('stoop-steps', 0, (-2.6, -3.5, 1.65), (0, -.7, .62), True, False),
        ('dormer-gable', .68, (-2.6, -3.5, 2.25), (0, .4, 1.45), False, True),
        ('dormer-shed', .68, (-3.2, -4.1, 2.25), (0, .4, 1.35), False, True),
        ('chimney-brick-stack', .68, (-2.4, -3.2, 2.65), (0, 0, 1.75), False, True),
        ('chimney-modern-flue', .35, (-1.9, -2.5, 2.15), (0, 0, 1.35), False, False),
        ('bay-window-canted', 0, (-3.1, -4.0, 2.2), (0, -.3, 1.50), True, False),
        ('bay-window-box', .82, (-2.8, -3.6, 2.4), (0, -.25, 1.85), True, False),
        ('balcony-juliet', 1.2, (-2.2, -2.8, 2.15), (0, -.1, 1.68), True, False),
        ('balcony-cantilever', 1.2, (-3.2, -4.0, 2.25), (0, -.45, 1.62), True, False),
    ]
    for name, z_off, eye, target, has_wall, has_roof in closeups:
        wall = (-4.5, 0, 4.5, .6, 5.2) if has_wall else None
        extra = None
        if has_roof:
            extra = lambda: wedge('ctx-r', -3.6, 3.6, 4.2, -.9, 0.0, 3.62, 0.0, .05, 'slate')
        elif name == 'chimney-modern-flue':
            extra = lambda: box('ctx-p', (-1.8, -1.8, 0), (1.8, 1.8, .35), 'concrete')
        elif name in ('balcony-juliet', 'balcony-cantilever'):
            extra = lambda: box('ctx-fd', (-.65, -.015, 1.32), (.65, .04, 3.55), 'glass')
        elif name.startswith(('porch-', 'stoop-')):
            extra = lambda: box('ctx-dr', (-.55, -.015, .30), (.55, .04, 2.62), 'steel-dark')
        _place_scene(scene, camera, built, out, [(name, 0, 0, z_off, None)],
                     (-5.5, -5.5, 5.5, 5.5), wall, eye, target, f'hero-{name}.png', extra)


if __name__ == '__main__':
    arguments = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else ['export']
    if arguments[0] == 'render':
        render_sheets(Path(arguments[1]))
    elif arguments[0] == 'render-phase3':
        render_phase3(Path(arguments[1]))
    else:
        SOURCES.mkdir(parents=True, exist_ok=True)
        EXPORT.mkdir(parents=True, exist_ok=True)
        requested = arguments[1:] if len(arguments) > 1 else list(MODULES.keys())
        unknown = [n for n in requested if n not in MODULES]
        if unknown:
            raise SystemExit(f'Unknown module(s): {", ".join(unknown)}')
        manifest_path = SOURCES / 'modules.json'
        existing = {}
        if manifest_path.exists() and len(arguments) > 1:
            existing = {m['module']: m for m in json.loads(manifest_path.read_text())['modules']}
        for name in requested:
            existing[name] = export_one(name, MODULES[name])
        records = [existing[name] for name in MODULES if name in existing]
        manifest_path.write_text(json.dumps({'painted': list(PAINTED), 'modules': records}, indent=2) + '\n')
        print(f'Exported {len(requested)} detail kit module(s) to {EXPORT} ({len(records)} total in modules.json)')
