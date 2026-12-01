shader_type spatial;

// A family body part dressed from the texture library.
//
// COLOR carries the part's sRGB paint in rgb, and 1 in alpha where the part is painted. Paint
// multiplies the photograph with its mean luminance divided out, so the paint reads true.
// Each Building shifts the texture by an offset hashed from its origin, so neighbours built from
// one mesh do not repeat in step. World-space noise at 24, 12 and 6 m scales brightness by up to
// macro_strength either way, which breaks the tile repeat across a wall.

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D roughness_map : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D palette_map : filter_nearest;
uniform int palette_slot = -1;
uniform float mean_luminance = 0.7;
uniform float macro_strength = 0.25;
uniform float contact_ao_strength : hint_range(0.0, 1.0) = 0.0;
uniform float contact_ao_height : hint_range(0.05, 3.0) = 0.6;
uniform float instance_jitter : hint_range(0.0, 0.2) = 0.0;
uniform float upper_lift : hint_range(0.0, 0.3) = 0.0;
uniform float weather_strength : hint_range(0.0, 1.0) = 0.0;

#include "body-fade.gdshaderinc"

varying vec3 world;
varying vec2 offset;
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

float value_noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = p - i;
	vec3 u = f * f * (3.0 - 2.0 * f);
	return mix(
		mix(mix(hash31(i), hash31(i + vec3(1, 0, 0)), u.x),
			mix(hash31(i + vec3(0, 1, 0)), hash31(i + vec3(1, 1, 0)), u.x), u.y),
		mix(mix(hash31(i + vec3(0, 0, 1)), hash31(i + vec3(1, 0, 1)), u.x),
			mix(hash31(i + vec3(0, 1, 1)), hash31(i + vec3(1, 1, 1)), u.x), u.y),
		u.z);
}

float macro(vec3 p) {
	return (0.5 * value_noise(p / 24.0) + 0.3 * value_noise(p / 12.0 + 17.0) + 0.2 * value_noise(p / 6.0 + 41.0));
}

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	offset = hash22(floor(MODEL_MATRIX[3].xz * 10.0 + 0.5));
	local_y = VERTEX.y;
	inst_custom = INSTANCE_CUSTOM;
	fade_in = body_fade_weight(MODEL_MATRIX[3].xyz, MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
	POSITION = body_fade_position(VERTEX, MODELVIEW_MATRIX, PROJECTION_MATRIX);
}

void fragment() {
	if (body_fade_discards(fade_in, FRAGCOORD.xy)) {
		discard;
	}

	vec2 uv = UV + offset;
	vec3 photo = texture(albedo_map, uv).rgb;
	vec3 srgb = COLOR.rgb;
	float painted = COLOR.a;
	if (palette_slot >= 0 && inst_custom.r >= 0.0) {
		vec4 entry = texelFetch(palette_map, ivec2(palette_slot, int(inst_custom.r + 0.5)), 0);
		srgb = entry.rgb;
		painted = entry.a;
	}
	vec3 paint = mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(0.04045, srgb)) / mean_luminance;
	vec3 albedo = mix(photo, photo * paint, painted);
	float m = macro(world);
	float shade = 1.0 + macro_strength * clamp((m - 0.5) / 0.2, -1.0, 1.0);

	// Ground contact AO, subtle height lift, per-building warmth/value jitter, and weathering.
	float y_pos = max(local_y, 0.0);
	float contact_ao = 1.0 - contact_ao_strength * (1.0 - smoothstep(0.0, max(contact_ao_height, 0.05), y_pos));
	float height_lift = 1.0 + upper_lift * smoothstep(2.0, 22.0, y_pos);
	vec2 bldg_h = hash22(vec2(fract(inst_custom.a) * 1024.0 + 3.1, floor(inst_custom.a / 16.0) + 11.7));
	float val_jit = (bldg_h.x * 2.0 - 1.0) * instance_jitter;
	float warm_jit = (bldg_h.y * 2.0 - 1.0) * (instance_jitter * 0.65);
	vec3 jitter_tint = (1.0 + val_jit) * vec3(1.0 + warm_jit, 1.0, 1.0 - warm_jit);

	float wear = clamp(inst_custom.b, 0.0, 1.0);
	float damp_zone = (1.0 - smoothstep(0.0, 2.2, y_pos)) * smoothstep(0.35, 0.72, 1.0 - m);
	float grime = weather_strength * (damp_zone * 0.26 + wear * 0.24);
	vec3 lit = albedo * shade * contact_ao * height_lift * jitter_tint * (1.0 - grime);
	float luma = dot(lit, vec3(0.2126, 0.7152, 0.0722));
	lit = mix(lit, vec3(luma), weather_strength * wear * 0.35);

	ALBEDO = clamp(lit, 0.0, 1.0);
	NORMAL_MAP = texture(normal_map, uv).rgb;
	ROUGHNESS = clamp(texture(roughness_map, uv).r + grime * 0.30, 0.0, 1.0);
}
