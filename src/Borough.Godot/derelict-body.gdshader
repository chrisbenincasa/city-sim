shader_type spatial;

// An overlay pass that greys an abandoned family body toward Main.Derelict, lit like the body.
// Uses a uniform tint so INSTANCE_CUSTOM stays free for per-instance palette and simulation state.

#include "body-fade.gdshaderinc"

// The overlay takes the same side of the fade and the same depth bias as the body under it, so it
// greys the pixels that body keeps and sits flush with them.

uniform vec4 derelict_tint = vec4(0.18, 0.19, 0.20, 0.75);

void vertex() {
	fade_in = body_fade_weight(MODEL_MATRIX[3].xyz, MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
	POSITION = body_fade_position(VERTEX, MODELVIEW_MATRIX, PROJECTION_MATRIX);
}

void fragment() {
	if (body_fade_discards(fade_in, FRAGCOORD.xy)) {
		discard;
	}

	ALBEDO = derelict_tint.rgb;
	ALPHA = derelict_tint.a;
	ROUGHNESS = 0.95;
}
