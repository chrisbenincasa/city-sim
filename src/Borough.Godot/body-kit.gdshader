shader_type spatial;
render_mode cull_disabled;

#include "body-fade.gdshaderinc"

// Main.FarFade.cs copies these properties and warns on unsupported authored material settings.
uniform vec4 albedo : source_color = vec4(1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.8;
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float specular : hint_range(0.0, 1.0) = 0.5;
uniform bool tint_by_vertex_colour = false;
uniform sampler2D palette_map : filter_nearest;
uniform int palette_slot = -1;
uniform float contact_ao_strength : hint_range(0.0, 1.0) = 0.0;
uniform float contact_ao_height : hint_range(0.05, 3.0) = 0.6;
uniform float instance_jitter : hint_range(0.0, 0.2) = 0.0;
uniform float upper_lift : hint_range(0.0, 0.3) = 0.0;
uniform float weather_strength : hint_range(0.0, 1.0) = 0.0;

varying float local_y;
varying flat vec4 inst_custom;

vec2 hash22(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.xx + q.yz) * q.zy);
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

    vec4 base = albedo;
    if (palette_slot >= 0 && inst_custom.r >= 0.0) {
        vec4 entry = texelFetch(palette_map, ivec2(palette_slot, int(inst_custom.r + 0.5)), 0);
        if (entry.a > 0.5) {
            vec3 srgb = entry.rgb;
            base.rgb = mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(0.04045, srgb));
        }
    } else if (tint_by_vertex_colour) {
        base *= COLOR;
    }

    float y_pos = max(local_y, 0.0);
    float contact_ao = 1.0 - contact_ao_strength * (1.0 - smoothstep(0.0, max(contact_ao_height, 0.05), y_pos));
    float height_lift = 1.0 + upper_lift * smoothstep(2.0, 22.0, y_pos);
    vec2 bldg_h = hash22(vec2(fract(inst_custom.a) * 1024.0 + 3.1, floor(inst_custom.a / 16.0) + 11.7));
    float val_jit = (bldg_h.x * 2.0 - 1.0) * instance_jitter;
    float warm_jit = (bldg_h.y * 2.0 - 1.0) * (instance_jitter * 0.65);
    vec3 jitter_tint = (1.0 + val_jit) * vec3(1.0 + warm_jit, 1.0, 1.0 - warm_jit);

    float wear = clamp(inst_custom.b, 0.0, 1.0);
    float grime = weather_strength * ((1.0 - smoothstep(0.0, 1.5, y_pos)) * 0.14 + wear * 0.22);
    vec3 lit = base.rgb * contact_ao * height_lift * jitter_tint * (1.0 - grime);
    float luma = dot(lit, vec3(0.2126, 0.7152, 0.0722));
    lit = mix(lit, vec3(luma), weather_strength * wear * 0.30);

    ALBEDO = clamp(lit, 0.0, 1.0);
    ROUGHNESS = clamp(roughness + grime * 0.25, 0.0, 1.0);
    METALLIC = metallic;
    SPECULAR = specular;
}
