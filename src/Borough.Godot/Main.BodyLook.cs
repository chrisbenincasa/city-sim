using System;
using System.Collections.Generic;
using Godot;

namespace Borough.Shell;

/// <summary>
/// Calibrated visual atmosphere presets for FamilyBodies (<c>ui body-look baseline|subtle|balanced|vibrant</c>):
/// glass reflectivity/blinds, occupancy-driven night lighting, ground-contact AO, per-instance micro-jitter
/// and weathering. Every uniform updates live with zero mesh rebuilds.
/// </summary>
public partial class Main
{
    private readonly record struct BodyLookSettings(
        string Name,
        float GlassStyle,
        float GlassRoughness,
        float GlassMetallic,
        float BlindStrength,
        float NightEmission,
        float ContactAoStrength,
        float ContactAoHeight,
        float InstanceJitter,
        float UpperLift,
        float WeatherStrength);

    private static readonly Dictionary<string, BodyLookSettings> BodyLookPresets = new(StringComparer.Ordinal)
    {
        ["baseline"] = new("baseline",
            GlassStyle: 0.0f, GlassRoughness: 0.22f, GlassMetallic: 0.0f, BlindStrength: 0.0f,
            NightEmission: 0.0f, ContactAoStrength: 0.0f, ContactAoHeight: 0.6f,
            InstanceJitter: 0.0f, UpperLift: 0.0f, WeatherStrength: 0.0f),

        ["subtle"] = new("subtle",
            GlassStyle: 0.65f, GlassRoughness: 0.16f, GlassMetallic: 0.08f, BlindStrength: 0.35f,
            NightEmission: 1.05f, ContactAoStrength: 0.14f, ContactAoHeight: 0.45f,
            InstanceJitter: 0.025f, UpperLift: 0.04f, WeatherStrength: 0.15f),

        ["balanced"] = new("balanced",
            GlassStyle: 1.0f, GlassRoughness: 0.11f, GlassMetallic: 0.14f, BlindStrength: 0.55f,
            NightEmission: 1.65f, ContactAoStrength: 0.24f, ContactAoHeight: 0.65f,
            InstanceJitter: 0.04f, UpperLift: 0.07f, WeatherStrength: 0.28f),

        ["vibrant"] = new("vibrant",
            GlassStyle: 1.3f, GlassRoughness: 0.07f, GlassMetallic: 0.20f, BlindStrength: 0.72f,
            NightEmission: 2.35f, ContactAoStrength: 0.32f, ContactAoHeight: 0.85f,
            InstanceJitter: 0.06f, UpperLift: 0.10f, WeatherStrength: 0.40f),
    };

    private string _bodyLookName = "balanced";
    private float _lastNightPhase = 1f;
    private float _lastNightIndex;

    private readonly HashSet<ShaderMaterial> _bodyWallShaders = [];
    private readonly HashSet<ShaderMaterial> _bodyGlassShaders = [];
    private readonly HashSet<ShaderMaterial> _bodyFarShaders = [];

    /// <summary><c>ui body-look baseline|subtle|balanced|vibrant</c></summary>
    private void BodyLookStudy(string[] words)
    {
        if (words.Length != 2 || !BodyLookPresets.ContainsKey(words[1]))
        {
            _refused = "body-look baseline|subtle|balanced|vibrant";
            return;
        }

        _bodyLookName = words[1];
        ApplyBodyLookToAll();
        GD.Print($"body_look\t{_bodyLookName}");
    }

    private BodyLookSettings CurrentBodyLook => BodyLookPresets[_bodyLookName];

    private void RegisterBodyShader(ShaderMaterial shader)
    {
        switch (shader.Shader?.ResourcePath)
        {
            case "res://body-glass.gdshader":
                RegisterBodyGlassShader(shader);
                break;
            case "res://far-shader.gdshader":
                RegisterBodyFarShader(shader);
                break;
            case "res://library-body.gdshader":
            case "res://body-kit.gdshader":
            case "res://body-textured-kit.gdshader":
                RegisterBodyWallShader(shader);
                break;
        }
    }

    private void RegisterBodyWallShader(ShaderMaterial shader)
    {
        _bodyWallShaders.Add(shader);
        ApplyBodyWallLook(shader, CurrentBodyLook);
    }

    private void RegisterBodyGlassShader(ShaderMaterial shader)
    {
        _bodyGlassShaders.Add(shader);
        ApplyBodyGlassLook(shader, CurrentBodyLook);
        shader.SetShaderParameter("night_phase", _lastNightPhase);
        shader.SetShaderParameter("night_index", _lastNightIndex);
    }

    private void RegisterBodyFarShader(ShaderMaterial shader)
    {
        _bodyFarShaders.Add(shader);
        ApplyBodyFarLook(shader, CurrentBodyLook);
        shader.SetShaderParameter("night_phase", _lastNightPhase);
        shader.SetShaderParameter("night_index", _lastNightIndex);
    }

    private void ApplyBodyNight(float nightPhase, float nightIndex)
    {
        _lastNightPhase = nightPhase;
        _lastNightIndex = nightIndex;
        foreach (ShaderMaterial glass in _bodyGlassShaders)
        {
            glass.SetShaderParameter("night_phase", nightPhase);
            glass.SetShaderParameter("night_index", nightIndex);
        }

        foreach (ShaderMaterial far in _bodyFarShaders)
        {
            far.SetShaderParameter("night_phase", nightPhase);
            far.SetShaderParameter("night_index", nightIndex);
        }
    }

    private void ApplyBodyLookToAll()
    {
        BodyLookSettings look = CurrentBodyLook;
        foreach (ShaderMaterial wall in _bodyWallShaders) ApplyBodyWallLook(wall, look);
        foreach (ShaderMaterial glass in _bodyGlassShaders) ApplyBodyGlassLook(glass, look);
        foreach (ShaderMaterial far in _bodyFarShaders) ApplyBodyFarLook(far, look);
    }

    private static void ApplyBodyWallLook(ShaderMaterial shader, BodyLookSettings look)
    {
        shader.SetShaderParameter("contact_ao_strength", look.ContactAoStrength);
        shader.SetShaderParameter("contact_ao_height", look.ContactAoHeight);
        shader.SetShaderParameter("instance_jitter", look.InstanceJitter);
        shader.SetShaderParameter("upper_lift", look.UpperLift);
        shader.SetShaderParameter("weather_strength", look.WeatherStrength);
    }

    private static void ApplyBodyGlassLook(ShaderMaterial shader, BodyLookSettings look)
    {
        shader.SetShaderParameter("style_strength", look.GlassStyle);
        shader.SetShaderParameter("glass_roughness", look.GlassRoughness);
        shader.SetShaderParameter("glass_metallic", look.GlassMetallic);
        shader.SetShaderParameter("blind_strength", look.BlindStrength);
        shader.SetShaderParameter("night_emission", look.NightEmission);
    }

    private static void ApplyBodyFarLook(ShaderMaterial shader, BodyLookSettings look)
    {
        shader.SetShaderParameter("style_strength", look.GlassStyle);
        shader.SetShaderParameter("night_emission", look.NightEmission);
        shader.SetShaderParameter("contact_ao_strength", look.ContactAoStrength * 0.75f);
        shader.SetShaderParameter("instance_jitter", look.InstanceJitter);
    }
}
