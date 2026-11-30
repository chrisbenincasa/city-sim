shader_type spatial;
render_mode cull_disabled;

// Authored textured .glb body part painted per instance via the shared Style Preset palette texture.
// Reproduces Main.Painted() (linear paint divided by photograph mean luminance, clamped to 1) while
// keeping one shared ArrayMesh across paint schemes.

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D roughness_map : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal_map = false;
uniform vec4 base_albedo : source_color = vec4(1.0);
uniform float roughness_scale : hint_range(0.0, 1.0) = 0.85;
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float specular : hint_range(0.0, 1.0) = 0.5;
uniform float mean_luminance = 1.0;
uniform sampler2D palette_map : filter_nearest;
uniform int palette_slot = -1;

#include "body-fade.gdshaderinc"

varying flat float palette_row;

void vertex() {
    palette_row = INSTANCE_CUSTOM.r;
    fade_in = body_fade_weight(MODEL_MATRIX[3].xyz, MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
    POSITION = body_fade_position(VERTEX, MODELVIEW_MATRIX, PROJECTION_MATRIX);
}

void fragment() {
    if (body_fade_discards(fade_in, FRAGCOORD.xy)) {
        discard;
    }

    vec3 photo = texture(albedo_map, UV).rgb;
    vec3 tint = base_albedo.rgb;
    if (palette_slot >= 0 && palette_row >= 0.0) {
        vec4 entry = texelFetch(palette_map, ivec2(palette_slot, int(palette_row + 0.5)), 0);
        if (entry.a > 0.5) {
            vec3 srgb = entry.rgb;
            vec3 linear = mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(0.04045, srgb));
            tint = min(linear / max(mean_luminance, 0.001), vec3(1.0));
        }
    }

    ALBEDO = clamp(photo * tint, 0.0, 1.0);
    if (has_normal_map) {
        NORMAL_MAP = texture(normal_map, UV).rgb;
    }
    ROUGHNESS = texture(roughness_map, UV).r * roughness_scale;
    METALLIC = metallic;
    SPECULAR = specular;
}
