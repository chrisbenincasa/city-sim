// UV counts bays and storeys; UV2.x selects the facade cell. COLOR carries linear family paint.
// The pulse integral averages each opening over the pixel footprint to suppress distant shimmer.

shader_type spatial;
render_mode cull_back, depth_draw_opaque;

#include "body-fade.gdshaderinc"

// Each cell names an opening (u0, u1, v0, v1) and an inset frame thickness (u, v).
uniform vec4 opening[16];
uniform vec4 band[16];

// Linear RGB, converted by the factory. Deliberately not `source_color`, which would convert a
// second time.
uniform vec4 glass_color;
uniform vec4 frame_color;
uniform sampler2D palette_map : filter_nearest;
uniform int frame_palette_slot = -1;
uniform int glass_palette_slot = -1;

uniform float wall_roughness = 0.82;
uniform float glass_roughness = 0.24;

// Live visual atmosphere & night lighting uniforms (driven by Main.BodyLook and Main.Sky).
uniform float style_strength : hint_range(0.0, 1.5) = 0.0;
uniform float night_emission : hint_range(0.0, 5.0) = 0.0;
uniform float contact_ao_strength : hint_range(0.0, 1.0) = 0.0;
uniform float instance_jitter : hint_range(0.0, 0.2) = 0.0;
uniform float night_phase = 1.0;
uniform float night_index = 0.0;

varying float local_y;
varying flat vec4 inst_custom;

float hash31(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

vec2 hash22(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.xx + q.yz) * q.zy);
}

vec3 srgb_to_linear(vec3 srgb) {
    return mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(0.04045, srgb));
}

vec3 palette_or(int slot, vec3 fallback) {
    if (slot < 0 || inst_custom.r < 0.0) return fallback;
    vec4 entry = texelFetch(palette_map, ivec2(slot, int(inst_custom.r + 0.5)), 0);
    return entry.a > 0.5 ? srgb_to_linear(entry.rgb) : fallback;
}

// The mean of the unit-period pulse that is 1 on [a, b], over the footprint [t - w, t + w].
float pulse(float t, float a, float b, float w) {
    if (b <= a) return 0.0;
    float at = fract(t);
    if (w <= 0.0) return step(a, at) * (1.0 - step(b, at));

    // Folding into one period keeps high storeys from losing precision in the subtraction.
    float duty = b - a;
    float lo = at - w;
    float hi = at + w;
    float below = (floor(lo) * duty) + clamp(fract(lo), a, b) - a;
    float above = (floor(hi) * duty) + clamp(fract(hi), a, b) - a;
    return clamp((above - below) / (hi - lo), 0.0, 1.0);
}

float rectangle(vec2 at, vec4 box, vec2 footprint) {
    return pulse(at.x, box.x, box.y, footprint.x) * pulse(at.y, box.z, box.w, footprint.y);
}

void vertex() {
    local_y = VERTEX.y;
    inst_custom = INSTANCE_CUSTOM;
    fade_in = body_fade_weight(MODEL_MATRIX[3].xyz, MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
    POSITION = body_fade_position(VERTEX, MODELVIEW_MATRIX, PROJECTION_MATRIX);
}

void fragment() {
    if (body_fade_discards(fade_in, FRAGCOORD.xy)) {
        discard;
    }

    int cell = clamp(int(UV2.x + 0.5), 0, 15);
    int wall_slot = int(UV2.y + 0.5) - 1;
    vec4 outer = opening[cell];
    vec2 inset = band[cell].xy;

    // Half the pixel's own footprint in cell units. The box filter over a screen-aligned footprint
    // separates exactly for an axis-aligned rectangle, so the two pulses may simply multiply.
    vec2 footprint = 0.5 * fwidth(UV);

    float open = rectangle(UV, outer, footprint);
    float glass = rectangle(UV, outer + vec4(inset.x, -inset.x, inset.y, -inset.y), footprint);
    float frame = max(open - glass, 0.0);

    vec3 wall_rgb = palette_or(wall_slot, COLOR.rgb);
    vec3 frame_rgb = palette_or(frame_palette_slot, frame_color.rgb);
    vec3 glass_rgb = palette_or(glass_palette_slot, glass_color.rgb);

    // Subtle per-building tone jitter & ground contact AO matching near walls.
    float occupancy = clamp(inst_custom.g, 0.0, 1.0);
    float wear = clamp(inst_custom.b, 0.0, 1.0);
    float abandoned = step(0.99, wear);
    int kind = int(floor(inst_custom.a / 16.0));
    float bldg_seed = clamp(inst_custom.a - float(kind) * 16.0, 0.0, 1.0);

    vec2 bldg_h = hash22(vec2(bldg_seed * 1024.0 + 3.1, float(kind) + 11.7));
    float val_jit = (bldg_h.x * 2.0 - 1.0) * instance_jitter;
    float warm_jit = (bldg_h.y * 2.0 - 1.0) * (instance_jitter * 0.65);
    vec3 jitter_tint = (1.0 + val_jit) * vec3(1.0 + warm_jit, 1.0, 1.0 - warm_jit);
    float contact_ao = 1.0 - contact_ao_strength * (1.0 - smoothstep(0.0, 0.9, max(local_y, 0.0)));
    wall_rgb = clamp(wall_rgb * jitter_tint * contact_ao, 0.0, 1.0);

    // Subtle daytime Fresnel sky reflection on distant glass panes.
    float fresnel = pow(1.0 - max(dot(normalize(NORMAL), normalize(VIEW)), 0.0), 3.0);
    float dusk_glow = (1.0 - smoothstep(0.0, 0.14, night_phase)) * step(night_phase, 0.995);
    float is_day = max(smoothstep(0.84, 0.99, night_phase), dusk_glow * 0.65);
    vec3 sky_refl = mix(vec3(0.08, 0.11, 0.19), vec3(0.46, 0.58, 0.74), is_day);
    sky_refl = mix(sky_refl, vec3(0.74, 0.46, 0.28), dusk_glow * 0.65);
    glass_rgb = mix(glass_rgb, sky_refl, fresnel * 0.34 * clamp(style_strength, 0.0, 1.2) * (1.0 - abandoned));

    // Occupancy-driven night window lighting with smooth distant anti-aliasing.
    float bay_f = floor(UV.x);
    float storey_f = floor(max(local_y, 0.0) / 3.5);
    float ground_shop = float(storey_f < 0.5 && kind == 1);
    float office_like = float(kind == 2);
    float sched_bay = office_like > 0.5 ? floor(bay_f / 3.0) : bay_f;

    float ever = hash31(vec3(sched_bay, storey_f, 19.3 + bldg_seed * 61.0));
    float in_tonight = hash31(vec3(sched_bay, storey_f, 101.0 + bldg_seed * 19.0 + night_index * 7.31));
    float on_draw = hash31(vec3(sched_bay, storey_f, 29.0 + bldg_seed * 23.0 + night_index * 4.17));
    float off_draw = hash31(vec3(storey_f, sched_bay, 71.0 + bldg_seed * 41.0 + night_index * 2.53));
    float occ_draw = hash31(vec3(bay_f, storey_f, 157.0 + bldg_seed * 73.0));
    float room_h1 = hash31(vec3(bay_f, storey_f, 13.7 + bldg_seed * 89.0));
    float room_h2 = hash31(vec3(storey_f, bay_f, 47.3 + bldg_seed * 53.0));

    float shut = step(occupancy, occ_draw);
    float on_at = mix(0.0, 0.44, on_draw);
    float off_at = max(on_at + 0.14, mix(0.22, 0.88, off_draw));
    float dwelling_lit = step(ever, 0.82) * step(in_tonight, 0.64) * (1.0 - shut)
        * step(on_at, night_phase) * (1.0 - step(off_at, night_phase));
    float shop_lit = ground_shop * step(0.05, occupancy) * step(ever, 0.92)
        * step(0.0, night_phase) * (1.0 - step(mix(0.40, 0.58, off_draw), night_phase));
    float cell_lit = max(dwelling_lit, shop_lit);

    // Smoothly blend to analytical expected lit fraction when pixels span multiple bays/storeys.
    float far_blur = smoothstep(0.28, 0.90, max(footprint.x, footprint.y));
    float wakeful = smoothstep(0.0, 0.30, night_phase) * (1.0 - smoothstep(0.38, 0.86, night_phase));
    float expected_lit = occupancy * 0.52 * mix(0.22, 0.82, wakeful);
    float burning = mix(cell_lit, expected_lit, far_blur) * (1.0 - abandoned) * step(night_phase, 0.995);

    vec3 warm_home = mix(vec3(1.00, 0.38, 0.07), vec3(1.00, 0.62, 0.20), mix(room_h1, 0.55, far_blur));
    vec3 warm_shop = vec3(1.00, 0.66, 0.25);
    vec3 office_lamp = mix(vec3(1.00, 0.72, 0.36), vec3(0.68, 0.82, 1.00), mix(step(0.62, room_h2), 0.45, far_blur));
    vec3 lamp_col = mix(warm_home, office_lamp, office_like * 0.85);
    lamp_col = mix(lamp_col, warm_shop, ground_shop);

    ALBEDO = (wall_rgb * (1.0 - open)) + (frame_rgb * frame) + (glass_rgb * glass);
    ROUGHNESS = mix(wall_roughness, mix(glass_roughness, 0.14, clamp(style_strength, 0.0, 1.0)), glass);
    EMISSION = lamp_col * (glass * burning * night_emission);
}
