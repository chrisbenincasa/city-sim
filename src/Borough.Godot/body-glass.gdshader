shader_type spatial;
render_mode cull_disabled;

// Dedicated glazing shader for FamilyBody "glass" and "lobby" parts.
//
// Daytime: Fresnel sky reflection, recessed interior depth gradient, and per-window blind/curtain
// variation so panes read as real glazing instead of flat dark polygons.
// Nighttime: occupancy-driven per-room lamp schedule driven by Main.Sky (night_phase, night_index)
// and INSTANCE_CUSTOM (G = occupancy, B = wear/abandoned, A = kind tag + per-building hash).
// When style_strength == 0.0 and night_emission == 0.0, reproduces the flat baseline glass material.

uniform vec4 albedo : source_color = vec4(0.12, 0.16, 0.20, 1.0);
uniform float base_roughness : hint_range(0.0, 1.0) = 0.22;
uniform float base_metallic : hint_range(0.0, 1.0) = 0.0;
uniform float base_specular : hint_range(0.0, 1.0) = 0.5;
uniform bool is_lobby = false;
uniform bool tint_by_vertex_colour = false;
uniform sampler2D palette_map : filter_nearest;
uniform int palette_slot = -1;

// Calibrated look controls (driven live by ui body-look baseline|subtle|balanced|vibrant).
uniform float style_strength : hint_range(0.0, 1.5) = 1.0;
uniform float glass_roughness : hint_range(0.02, 1.0) = 0.12;
uniform float glass_metallic : hint_range(0.0, 1.0) = 0.12;
uniform float blind_strength : hint_range(0.0, 1.0) = 0.55;
uniform float night_emission : hint_range(0.0, 5.0) = 2.4;

// Clock uniforms forwarded by Main.Sky.cs alongside buildings.gdshader.
uniform float night_phase = 1.0;
uniform float night_index = 0.0;

#include "body-fade.gdshaderinc"

varying vec3 local_pos;
varying vec3 local_nrm;
varying vec3 world_pos;
varying vec2 pane_uv2;
varying flat vec4 inst_custom;

float hash31(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

vec3 srgb_to_linear(vec3 srgb) {
    return mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(0.04045, srgb));
}

void vertex() {
    local_pos = VERTEX;
    local_nrm = normalize(NORMAL);
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    pane_uv2 = UV2;
    inst_custom = INSTANCE_CUSTOM;
    fade_in = body_fade_weight(MODEL_MATRIX[3].xyz, MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
    POSITION = body_fade_position(VERTEX, MODELVIEW_MATRIX, PROJECTION_MATRIX);
}

void fragment() {
    if (body_fade_discards(fade_in, FRAGCOORD.xy)) {
        discard;
    }

    vec3 base = albedo.rgb;
    if (palette_slot >= 0 && inst_custom.r >= 0.0) {
        vec4 entry = texelFetch(palette_map, ivec2(palette_slot, int(inst_custom.r + 0.5)), 0);
        if (entry.a > 0.5) {
            base = srgb_to_linear(entry.rgb);
        }
    } else if (tint_by_vertex_colour && COLOR.a > 0.5) {
        base = srgb_to_linear(COLOR.rgb);
    }

    // Unpack live simulation state from INSTANCE_CUSTOM.
    float occupancy = clamp(inst_custom.g, 0.0, 1.0);
    float wear = clamp(inst_custom.b, 0.0, 1.0);
    float abandoned = step(0.99, wear);
    int kind = int(floor(inst_custom.a / 16.0)); // 0=Dwelling, 1=Shop, 2=Office, 3=Workshop, 4=Civic
    float bldg_seed = clamp(inst_custom.a - float(kind) * 16.0, 0.0, 1.0);

    // Stable per-window coordinates in object space. Individual panes carry their constant
    // pane center in UV2 (encoded +10000) so no single window ever splits across a bay boundary;
    // continuous curtain-wall ribbons fall back to architectural 3.0 m x 3.5 m bay subdivision.
    float y_clamped = max(local_pos.y, 0.0);
    float horiz = abs(local_nrm.x) > abs(local_nrm.z) ? local_pos.z : local_pos.x;
    bool has_pane = pane_uv2.y >= 5000.0;
    float pane_h = has_pane ? (pane_uv2.x - 10000.0) : horiz;
    float pane_y = has_pane ? max(pane_uv2.y - 10000.0, 0.0) : y_clamped;
    float storey_f = floor(pane_y / 3.5);
    float storey_v = fract(y_clamped / 3.5);
    float bay_f = has_pane ? floor((pane_h + 64.0) * 4.0 + 0.5) : floor((horiz + 64.0) / 3.0);
    float bay_u = fract((horiz + 64.0) / 3.0);

    // Deterministic per-window draws.
    float room_h1 = hash31(vec3(bay_f, storey_f, 13.7 + bldg_seed * 89.0));
    float room_h2 = hash31(vec3(storey_f, bay_f, 47.3 + bldg_seed * 53.0));
    float room_h3 = hash31(vec3(bay_f, storey_f, 101.0 + bldg_seed * 37.0 + night_index * 7.31));

    // ---- Daytime interior depth, blinds & Fresnel sky reflection ----
    float day_factor = clamp(style_strength, 0.0, 1.5);
    float ground_shop = float(storey_f < 0.5 && (is_lobby || kind == 1));
    float office_like = float(kind == 2);

    // Subtle interior depth: darker near ceiling/edges, slightly lighter warm/cool room hint below.
    float pane_vignette = mix(0.68, 1.12, smoothstep(0.05, 0.72, 1.0 - storey_v));
    vec3 interior_tint = mix(
        mix(vec3(0.07, 0.10, 0.14), vec3(0.15, 0.14, 0.12), room_h1 * 0.65),
        vec3(0.20, 0.17, 0.13),
        ground_shop * 0.75
    );
    vec3 day_pane = mix(base, interior_tint * pane_vignette, clamp(day_factor * 0.75, 0.0, 0.9));

    // Subtle linen/venetian blinds on a share of upper windows.
    float has_blind = step(0.45, room_h2) * (1.0 - ground_shop) * (1.0 - abandoned);
    float blind_bottom = mix(0.48, 0.80, room_h1);
    float in_blind = has_blind * smoothstep(blind_bottom - 0.03, blind_bottom + 0.03, storey_v);
    vec3 blind_col = mix(vec3(0.56, 0.54, 0.49), vec3(0.40, 0.44, 0.48), office_like * 0.7);
    day_pane = mix(day_pane, blind_col, in_blind * blind_strength * clamp(day_factor, 0.0, 1.0));

    // Fresnel sky reflection (warm at golden hour, muted navy at night, suppressed on abandoned panes).
    float fresnel = pow(1.0 - max(dot(normalize(NORMAL), normalize(VIEW)), 0.0), 3.2);
    float dusk_glow = (1.0 - smoothstep(0.0, 0.14, night_phase)) * step(night_phase, 0.995);
    float is_day = max(smoothstep(0.84, 0.99, night_phase), dusk_glow * 0.65);
    vec3 sky_refl = mix(vec3(0.08, 0.11, 0.19), vec3(0.48, 0.60, 0.76), is_day);
    sky_refl = mix(sky_refl, vec3(0.76, 0.48, 0.28), dusk_glow * 0.65);
    day_pane = mix(day_pane, sky_refl, fresnel * 0.42 * clamp(day_factor, 0.0, 1.2) * (1.0 - abandoned));

    // Abandoned windows go dusty/dark and rough.
    vec3 ruin_pane = base * mix(0.42, 0.65, room_h1);
    vec3 final_albedo = mix(day_pane, ruin_pane, abandoned * clamp(day_factor, 0.0, 1.0));

    float final_rough = mix(base_roughness, glass_roughness, clamp(day_factor, 0.0, 1.0));
    final_rough = mix(final_rough, 0.88, abandoned * clamp(day_factor, 0.0, 1.0));
    float final_metal = mix(base_metallic, glass_metallic, clamp(day_factor, 0.0, 1.0)) * (1.0 - abandoned);

    // ---- Nighttime occupancy-driven lighting (mirrors buildings.gdshader schedule) ----
    // Office floors group 3 adjacent bays together so commercial/tower floors read in bands.
    float sched_bay = office_like > 0.5 ? floor(bay_f / 3.0) : bay_f;
    float ever = hash31(vec3(sched_bay, storey_f, 19.3 + bldg_seed * 61.0));
    float in_tonight = hash31(vec3(sched_bay, storey_f, 101.0 + bldg_seed * 19.0 + night_index * 7.31));
    float on_draw = hash31(vec3(sched_bay, storey_f, 29.0 + bldg_seed * 23.0 + night_index * 4.17));
    float off_draw = hash31(vec3(storey_f, sched_bay, 71.0 + bldg_seed * 41.0 + night_index * 2.53));
    float occ_draw = hash31(vec3(bay_f, storey_f, 157.0 + bldg_seed * 73.0));

    float shut = step(occupancy, occ_draw);
    float on_at = mix(0.0, 0.44, on_draw);
    float off_at = max(on_at + 0.14, mix(0.22, 0.88, off_draw));

    float dwelling_lit = step(ever, 0.82) * step(in_tonight, 0.64) * (1.0 - shut)
        * step(on_at, night_phase) * (1.0 - step(off_at, night_phase));

    // Active ground-floor shops and lobbies glow reliably through evening hours (0.0 .. 0.48).
    float shop_lit = ground_shop * step(0.05, occupancy) * step(ever, 0.92)
        * step(0.0, night_phase) * (1.0 - step(mix(0.40, 0.58, off_draw), night_phase));

    float burning = max(dwelling_lit, shop_lit) * (1.0 - abandoned) * step(night_phase, 0.995);

    // Warm tungsten dwellings, inviting cream-gold shopfronts, and crisp banded office floors
    // (calibrated in linear space so ACES/Filmic tonemapping keeps golden warmth instead of clipping white).
    vec3 warm_home = mix(vec3(1.00, 0.38, 0.07), vec3(1.00, 0.62, 0.20), room_h1);
    vec3 warm_shop = vec3(1.00, 0.66, 0.25);
    vec3 office_lamp = mix(vec3(1.00, 0.72, 0.36), vec3(0.68, 0.82, 1.00), step(0.62, room_h2));
    vec3 lamp_col = mix(warm_home, office_lamp, office_like * 0.85);
    lamp_col = mix(lamp_col, warm_shop, ground_shop);

    // Subtle vertical interior glow gradient (softer through pulled blinds).
    float blind_dim = mix(1.0, 0.52, in_blind);
    float glow_grad = mix(0.78, 1.15, smoothstep(0.0, 0.75, 1.0 - storey_v)) * mix(0.88, 1.04, sin(bay_u * 3.14159));

    ALBEDO = final_albedo;
    ROUGHNESS = final_rough;
    METALLIC = final_metal;
    SPECULAR = base_specular;
    EMISSION = lamp_col * (burning * blind_dim * glow_grad * night_emission);
}
