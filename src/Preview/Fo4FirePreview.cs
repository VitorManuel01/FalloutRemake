using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Scenery fire rebuilt from Fallout 4's own effect data (tools/Export-Fo4FireFx.py → Assets/Effects/Fo4Fire): each FO4
/// particle system (MPSFireMed01's flame and sparks, MPSFireSmall01/02, MPSSmokeFireMed01) becomes a GPUParticles3D
/// whose process shader runs the NIF's emitter and modifiers and whose draw shader is FO4's effect shader (atlas frame,
/// greyscale-to-palette colour and alpha, soft depth fade, additive or mixed blend). The flicker light follows
/// FireFlickerLight01's dimmer curve and shake. Values and their meaning: <see cref="Fo4ParticleLibrary"/>.
/// Presentation only.
/// </summary>
public partial class TemplePreview
{
    private const string Fo4FireDir = "res://Assets/Effects/Fo4Fire/";
    /// <summary>Metres per FO4 unit in this scene (the FO4 human's <see cref="HumanScale"/>).</summary>
    private const float Fo4WorldScale = HumanScale;

    private Fo4ParticleLibrary? _fo4Fire;
    private bool _fo4FireTried;
    private Shader? _fo4ParticleProcessShader, _fo4ParticleAddShader, _fo4ParticleMixShader;
    private QuadMesh? _fo4ParticleQuad;
    private readonly Dictionary<string, Texture2D?> _fo4FireTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShaderMaterial> _fo4ParticleDrawMats = new(StringComparer.Ordinal);
    private Fo4FlickerLight? _fo4Flicker;
    private float _fo4FlickerMean = 1f;

    /// <summary>A FO4 particle effect placed in a fire: the effect, one of its systems (null: all) and its scale.</summary>
    private readonly record struct Fo4FirePart(string Effect, string? System, float Scale);

    /// <summary>
    /// The FO4 effects a scene fire of this kind is made of. FO4's campfire fire (Effects\FXFireMed01.nif) carries only
    /// AddOnNode05 = MPSFireMed01; the black smoke (AddOnNode06 = MPSSmokeFireMed01) belongs to FXFireMedSmokey01, the
    /// burning-wreck fire. The campfires' thin light-grey smoke is FO4's small chimney puff (SmokeStackSmallHalf's
    /// SuperSpraySmokeMid) at a third of its size and speed: FO4 puts no smoke on a campfire, this is an addition.
    /// </summary>
    private static Fo4FirePart[] Fo4FireFor(TempleFireKind kind) => kind switch
    {
        TempleFireKind.Torch => new[] { new Fo4FirePart("MPSFireSmall01", null, 1.1f) },
        TempleFireKind.Brazier => new[] { new Fo4FirePart("MPSFireSmall02", null, 1.0f) },
        TempleFireKind.BlazingBrazier => new[] { new Fo4FirePart("MPSFireMed01", null, 0.85f) },
        TempleFireKind.FireBarrel => new[] { new Fo4FirePart("MPSFireSmall02", null, 1.1f) },
        TempleFireKind.Firepit => new[] { new Fo4FirePart("MPSFireMed01", null, 1.35f), new Fo4FirePart("SmokeStackSmallHalf", "SuperSpraySmokeMid", 0.4f) },
        _ => new[] { new Fo4FirePart("MPSFireMed01", null, 1.0f), new Fo4FirePart("SmokeStackSmallHalf", "SuperSpraySmokeMid", 0.33f) },
    };

    private Fo4ParticleLibrary? Fo4Fire()
    {
        if (_fo4FireTried) return _fo4Fire;
        _fo4FireTried = true;
        string path = Fo4FireDir + "fo4_fire_fx.json";
        if (!FileAccess.FileExists(path)) { GD.PushWarning($"FO4 fire data missing: {path}"); return null; }
        _fo4Fire = Fo4ParticleLibrary.Parse(FileAccess.GetFileAsString(path));
        foreach (Fo4Effect effect in _fo4Fire.Effects.Values)
            if (effect.Lights.Count > 0) { _fo4Flicker = effect.Lights[0]; _fo4FlickerMean = (float)Math.Max(_fo4Flicker.MeanDimmer, 1e-3); }
        EnsureFo4ParticleShaders();
        return _fo4Fire;
    }

    private void EnsureFo4ParticleShaders()
    {
        if (_fo4ParticleProcessShader != null) return;
        _fo4ParticleProcessShader = _resources.Own(new Shader { Code = Fo4ParticleProcessShaderCode });
        _fo4ParticleAddShader = _resources.Own(new Shader { Code = Fo4ParticleDrawShaderCode.Replace("BLEND_MODE", "blend_add").Replace("LIT_DEFINE", "") });
        // A blended effect (smoke) takes the scene's light by its lighting influence: NifSkope's mix(colour,
        // colour × light, influence) as emission (1 − influence) plus a lit albedo (influence).
        _fo4ParticleMixShader = _resources.Own(new Shader { Code = Fo4ParticleDrawShaderCode.Replace("BLEND_MODE, unshaded", "blend_mix").Replace("LIT_DEFINE", "#define LIT") });
        _fo4ParticleQuad = _resources.Own(new QuadMesh { Size = Vector2.One });
    }

    private Texture2D? Fo4FireTexture(string fo4Path)
    {
        if (_fo4FireTextures.TryGetValue(fo4Path, out Texture2D? cached)) return cached;
        Texture2D? texture = null;
        if (_fo4Fire?.TextureFile(fo4Path) is { } file && ResourceLoader.Exists(Fo4FireDir + file))
            texture = ResourceLoader.Load<Texture2D>(Fo4FireDir + file);
        if (texture == null) GD.PushWarning($"FO4 fire texture missing: {fo4Path}");
        return _fo4FireTextures[fo4Path] = texture;
    }

    /// <summary>Places the FO4 particle effects of a fire under <paramref name="parent"/>; null without the FO4 data.</summary>
    private Node3D? AttachFo4Fire(Node3D parent, Vector3 localPos, TempleFireKind kind, int seed, float invParentScale)
    {
        if (Fo4Fire() is not { } library) return null;
        var root = new Node3D { Name = $"Fo4Fire_{kind}_{seed}", Position = localPos, Scale = Vector3.One * invParentScale };
        parent.AddChild(root);
        int index = 0;
        foreach (Fo4FirePart part in Fo4FireFor(kind))
        {
            if (!library.Effects.TryGetValue(part.Effect, out Fo4Effect? effect)) { GD.PushWarning($"FO4 fire effect missing: {part.Effect}"); continue; }
            foreach (Fo4ParticleSystem system in effect.Systems)
                if (part.System == null || system.Name == part.System)
                    root.AddChild(Fo4Particles(effect.Name, system, part.Scale, unchecked(seed * 31 + index++)));
        }
        return root;
    }

    private GpuParticles3D Fo4Particles(string effect, Fo4ParticleSystem s, float scale, int seed, Func<string, Texture2D?>? texture = null)
    {
        texture ??= Fo4FireTexture;
        float unit = Fo4WorldScale * scale;
        (int cols, int rows) = s.AtlasGrid ?? (1, 1);
        var process = _resources.Own(new ShaderMaterial { Shader = _fo4ParticleProcessShader });
        Vector3 G(Vec3d v) { Vec3d g = Fo4Axes.ToGodot(v); return new Vector3((float)g.X, (float)g.Y, (float)g.Z); }
        double[] r = Fo4Axes.RotationToGodot(s.EmitterRotation);
        process.SetShaderParameter("unit_scale", unit);
        process.SetShaderParameter("shape", (int)s.Shape);
        process.SetShaderParameter("emitter_size", new Vector3((float)s.EmitterSize[0], s.EmitterSize.Length > 1 ? (float)s.EmitterSize[1] : 0f, s.EmitterSize.Length > 2 ? (float)s.EmitterSize[2] : 0f));
        process.SetShaderParameter("emitter_basis", new Basis(
            new Vector3((float)r[0], (float)r[3], (float)r[6]), new Vector3((float)r[1], (float)r[4], (float)r[7]), new Vector3((float)r[2], (float)r[5], (float)r[8])));
        process.SetShaderParameter("emitter_offset", G(s.EmitterOffset));
        process.SetShaderParameter("speed", (float)s.Speed);
        process.SetShaderParameter("speed_var", (float)s.SpeedVariation);
        process.SetShaderParameter("decl", (float)s.Declination);
        process.SetShaderParameter("decl_var", (float)s.DeclinationVariation);
        process.SetShaderParameter("planar", (float)s.PlanarAngle);
        process.SetShaderParameter("planar_var", (float)s.PlanarAngleVariation);
        process.SetShaderParameter("radius", (float)s.InitialRadius);
        process.SetShaderParameter("radius_var", (float)s.RadiusVariation);
        process.SetShaderParameter("life", (float)s.LifeSpan);
        process.SetShaderParameter("life_var", (float)s.LifeSpanVariation);
        process.SetShaderParameter("initial_color", new Color((float)s.InitialColor[0], (float)s.InitialColor[1], (float)s.InitialColor[2], (float)s.InitialColor[3]));
        process.SetShaderParameter("gravity", G(s.GravityAcceleration));
        double turbulence = 0, turbulenceScale = 1;
        foreach (Fo4Gravity g in s.Gravity) if (g.Turbulence > turbulence) { turbulence = g.Turbulence; turbulenceScale = g.TurbulenceScale; }
        process.SetShaderParameter("turbulence", (float)(turbulence * turbulenceScale));
        Vec3d drag = s.DragRate;
        process.SetShaderParameter("drag_rate", new Vector3((float)drag.X, (float)drag.Z, (float)drag.Y));
        process.SetShaderParameter("has_color", s.HasColorModifier);
        process.SetShaderParameter("fade_in", (float)s.FadeIn);
        process.SetShaderParameter("fade_out", (float)s.FadeOut);
        process.SetShaderParameter("c1_end", (float)s.Color1End);
        process.SetShaderParameter("c1_start", (float)s.Color1Start);
        process.SetShaderParameter("c2_end", (float)s.Color2End);
        process.SetShaderParameter("c2_start", (float)s.Color2Start);
        for (int i = 0; i < 3; i++)
            process.SetShaderParameter($"col{i}", new Color((float)s.Colors[i][0], (float)s.Colors[i][1], (float)s.Colors[i][2], (float)s.Colors[i][3]));
        var scales = new float[256];
        int count = Math.Min(s.Scales.Length, scales.Length);
        for (int i = 0; i < count; i++) scales[i] = (float)s.Scales[i];
        process.SetShaderParameter("scales", scales);
        process.SetShaderParameter("scale_count", count);
        process.SetShaderParameter("has_subtex", s.HasSubTex);
        process.SetShaderParameter("frame_total", cols * rows);
        process.SetShaderParameter("start_frame", (float)s.StartFrame);
        process.SetShaderParameter("start_fudge", (float)s.StartFrameFudge);
        process.SetShaderParameter("end_frame", (float)(s.HasSubTex ? s.EndFrame : cols * rows - 1));
        process.SetShaderParameter("loop_start", (float)s.LoopStartFrame);
        process.SetShaderParameter("frame_count", (float)s.FrameCount);
        process.SetShaderParameter("count_fudge", (float)s.FrameCountFudge);
        process.SetShaderParameter("has_rotation", s.HasRotation);
        process.SetShaderParameter("rot_speed", (float)s.RotationSpeed);
        process.SetShaderParameter("rot_speed_var", (float)s.RotationSpeedVariation);
        process.SetShaderParameter("rot_angle", (float)s.RotationAngle);
        process.SetShaderParameter("rot_angle_var", (float)s.RotationAngleVariation);
        process.SetShaderParameter("rot_random_sign", s.RandomRotationSign);
        process.SetShaderParameter("aspect", (float)s.AspectRatio);
        process.SetShaderParameter("aspect2", (float)s.Aspect2);
        process.SetShaderParameter("aspect_s1", (float)s.AspectSpeed1);
        process.SetShaderParameter("aspect_s2", (float)s.AspectSpeed2);
        process.SetShaderParameter("speed_to_aspect", s.SpeedToAspect);
        process.SetShaderParameter("seed", (uint)seed);

        string drawKey = $"{effect}/{s.Name}/{scale:0.###}";
        if (!_fo4ParticleDrawMats.TryGetValue(drawKey, out ShaderMaterial? draw))
        {
            draw = _resources.Own(new ShaderMaterial { Shader = s.Blend == Fo4ParticleBlend.Additive ? _fo4ParticleAddShader : _fo4ParticleMixShader });
            draw.SetShaderParameter("lighting_influence", (float)s.LightingInfluence);
            draw.SetShaderParameter("base_tex", texture(s.SourceTexture));
            draw.SetShaderParameter("palette_tex", texture(s.GreyscaleTexture));
            draw.SetShaderParameter("grey_color", s.GreyscaleToPaletteColor);
            draw.SetShaderParameter("grey_alpha", s.GreyscaleToPaletteAlpha);
            draw.SetShaderParameter("emissive", new Color((float)s.EmissiveColor[0], (float)s.EmissiveColor[1], (float)s.EmissiveColor[2], (float)s.EmissiveColor[3]));
            draw.SetShaderParameter("emissive_mult", (float)s.EmissiveMultiple);
            draw.SetShaderParameter("cols", cols);
            draw.SetShaderParameter("rows", rows);
            draw.SetShaderParameter("uv_offset", new Vector2((float)s.UvOffset[0], (float)s.UvOffset[1]));
            draw.SetShaderParameter("uv_scale", new Vector2((float)s.UvScale[0], (float)s.UvScale[1]));
            draw.SetShaderParameter("soft", s.SoftEffect);
            draw.SetShaderParameter("soft_depth", (float)(s.SoftFalloffDepth * unit));
            draw.SetShaderParameter("velocity_oriented", s.VelocityOriented);
            _fo4ParticleDrawMats[drawKey] = draw;
        }
        var quad = (QuadMesh)_fo4ParticleQuad!.Duplicate();
        quad.Material = draw;
        _resources.Own(quad);

        // Room for the fastest particle over its longest life, with the pull and the largest size it can reach.
        double reach = s.EmitterSize[0] + (s.Speed + s.SpeedVariation) * s.MaxLife + 0.5 * s.GravityAcceleration.Length * s.MaxLife * s.MaxLife
            + 2 * (s.InitialRadius + s.RadiusVariation) * Math.Max(1.0, s.Scales.Length > 0 ? MaxOf(s.Scales) : 1) / Math.Max(Math.Min(s.AspectRatio, s.SpeedToAspect ? s.Aspect2 : s.AspectRatio), 0.2);
        float extent = (float)(reach * unit);
        return new GpuParticles3D
        {
            Name = $"{effect}_{s.Name}",
            Amount = s.PoolSize,
            Lifetime = s.PoolCycle,
            Preprocess = s.MaxLife,
            Explosiveness = 0f,
            Randomness = 0f,
            LocalCoords = false,
            Interpolate = true,
            FractDelta = true,
            ProcessMaterial = process,
            DrawPass1 = quad,
            DrawOrder = s.Blend == Fo4ParticleBlend.Mix ? GpuParticles3D.DrawOrderEnum.ViewDepth : GpuParticles3D.DrawOrderEnum.Index,
            VisibilityAabb = new Aabb(new Vector3(-extent, -extent * 0.25f, -extent), new Vector3(extent * 2, extent * 2.25f, extent * 2)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    private static double MaxOf(double[] values) { double m = values[0]; foreach (double v in values) m = Math.Max(m, v); return m; }

    /// <summary>
    /// The FO4 flicker on a scene light. FireFlickerLight01 swings its dimmer tenfold (0.6 → 6) about three times a
    /// second, which on the scene's one strong light per fire strobes the whole room; here the curve keeps its shape at
    /// half speed and a fifth of its depth (±15–20% around the light's energy), plus its shake.
    /// </summary>
    private const float Fo4FlickerSpeed = 0.5f, Fo4FlickerDepth = 0.2f;

    private bool ApplyFo4Flicker(TempleFlickerLight fl, float time)
    {
        if (_fo4Flicker == null && Fo4Fire() == null) return false;
        if (_fo4Flicker is not { } flicker) return false;
        double t = time * Fo4FlickerSpeed + fl.Phase / Mathf.Tau * flicker.CycleSeconds;
        double swing = flicker.DimmerAt(t) / _fo4FlickerMean - 1.0;
        fl.Light.LightEnergy = fl.BaseEnergy * (float)(1.0 + Fo4FlickerDepth * swing);
        Vec3d shake = Fo4Axes.ToGodot(flicker.OffsetAt(t));
        fl.Light.Position = fl.BasePosition + new Vector3((float)shake.X, (float)shake.Y, (float)shake.Z) * Fo4WorldScale;
        return true;
    }

    // Gamebryo/Bethesda particle system per particle (FO4 units, FO4 emitter axes; see Fo4ParticleLibrary).
    // USERDATA1 = (life, radius, first frame, frames over the life); USERDATA2 = (spin angle, spin speed, age, —).
    // Draw data: TRANSFORM[0] = (width, height), TRANSFORM[1] = velocity (world), CUSTOM = (frame, spin, age 0..1).
    private const string Fo4ParticleProcessShaderCode = @"
shader_type particles;
render_mode disable_velocity, disable_force;

uniform float unit_scale = 0.0128;
uniform int shape = 0;
uniform vec3 emitter_size;
uniform mat3 emitter_basis = mat3(1.0);
uniform vec3 emitter_offset;
uniform float speed; uniform float speed_var;
uniform float decl; uniform float decl_var;
uniform float planar; uniform float planar_var;
uniform float radius; uniform float radius_var;
uniform float life = 1.0; uniform float life_var;
uniform vec4 initial_color = vec4(1.0);
uniform vec3 gravity;
uniform float turbulence;
uniform vec3 drag_rate;
uniform bool has_color;
uniform float fade_in; uniform float fade_out = 1.0;
uniform float c1_end; uniform float c1_start; uniform float c2_end; uniform float c2_start = 1.0;
uniform vec4 col0 = vec4(1.0); uniform vec4 col1 = vec4(1.0); uniform vec4 col2 = vec4(1.0);
uniform bool color_alpha = false;
uniform float scales[256];
uniform int scale_count;
uniform bool has_subtex;
uniform int frame_total = 1;
uniform float start_frame; uniform float start_fudge; uniform float end_frame; uniform float loop_start;
uniform float frame_count; uniform float count_fudge;
uniform bool has_rotation;
uniform float rot_speed; uniform float rot_speed_var; uniform float rot_angle; uniform float rot_angle_var;
uniform bool rot_random_sign;
uniform float aspect = 1.0; uniform float aspect2 = 1.0; uniform float aspect_s1; uniform float aspect_s2;
uniform bool speed_to_aspect;
uniform uint seed;
// Scripted emission (FO4 bursts): one row per particle, (position, spawn time), (direction, radius), (life, speed, -, -),
// FO4 units and axes in effect space; the particle waits hidden until its spawn time. Drag stops at drag_until
// (sequence time); a spherical pull towards sph_center by sph_strength.
uniform bool scripted = false;
uniform sampler2D spawn_tex : filter_nearest, repeat_disable;
uniform float drag_until = 1e9;
uniform bool sph_gravity = false;
uniform vec3 sph_center;
uniform float sph_strength;

float hash01(uint x) {
    x ^= x >> 16u; x *= 0x7feb352du; x ^= x >> 15u; x *= 0x846ca68bu; x ^= x >> 16u;
    return float(x) / 4294967295.0;
}

float rnd(uint base_key, uint k) { return hash01(base_key + k * 104729u); }

float scale_at(float t) {
    if (scale_count <= 0) return 1.0;
    if (scale_count == 1) return scales[0];
    float x = clamp(t, 0.0, 1.0) * float(scale_count - 1);
    int i = min(int(x), scale_count - 2);
    return mix(scales[i], scales[i + 1], x - float(i));
}

vec4 color_at(float t) {
    if (!has_color) return initial_color;
    vec4 c;
    if (t <= c1_end) c = col0;
    else if (t < c1_start) c = mix(col0, col1, (t - c1_end) / max(c1_start - c1_end, 1e-6));
    else if (t <= c2_end) c = col1;
    else if (t < c2_start) c = mix(col1, col2, (t - c2_end) / max(c2_start - c2_end, 1e-6));
    else c = col2;
    float a = 1.0;
    if (fade_in > 0.0 && t < fade_in) a = t / fade_in;
    if (fade_out < 1.0 && t > fade_out) a = min(a, (1.0 - t) / (1.0 - fade_out));
    if (color_alpha) a *= c.a;
    return vec4(c.rgb, a) * initial_color;
}

vec3 fo4_to_godot(vec3 v) { return vec3(v.x, v.z, -v.y); }

void start() {
    uint bk = NUMBER * 7919u + RANDOM_SEED * 131u + seed * 2654435761u;
    vec3 p;
    if (shape == 0) {
        float r = emitter_size.x * sqrt(rnd(bk, 1u)); float a = 6.2831853 * rnd(bk, 2u);
        p = vec3(r * cos(a), r * sin(a), (rnd(bk, 3u) - 0.5) * emitter_size.y);
    } else if (shape == 1) {
        float z = rnd(bk, 1u) * 2.0 - 1.0; float a = 6.2831853 * rnd(bk, 2u); float r = emitter_size.x * pow(rnd(bk, 3u), 1.0 / 3.0);
        float s = sqrt(max(1.0 - z * z, 0.0));
        p = vec3(s * cos(a), s * sin(a), z) * r;
    } else {
        p = (vec3(rnd(bk, 1u), rnd(bk, 2u), rnd(bk, 3u)) - 0.5) * emitter_size;
    }
    float d = decl + decl_var * (rnd(bk, 4u) * 2.0 - 1.0);
    float pl = planar + planar_var * (rnd(bk, 5u) * 2.0 - 1.0);
    vec3 dir = vec3(sin(d) * cos(pl), sin(d) * sin(pl), cos(d));
    float spd = speed + speed_var * (rnd(bk, 6u) - 0.5);
    mat3 em = mat3(EMISSION_TRANSFORM);
    TRANSFORM = mat4(1.0);
    TRANSFORM[3] = EMISSION_TRANSFORM * vec4((emitter_offset + emitter_basis * fo4_to_godot(p)) * unit_scale, 1.0);
    VELOCITY = em * (emitter_basis * fo4_to_godot(dir)) * spd * unit_scale;
    float lifespan = max(life + life_var * (rnd(bk, 7u) - 0.5), 0.02);
    float size = max(radius + radius_var * (rnd(bk, 8u) - 0.5), 0.0);
    float wait = 0.0;
    if (scripted) {
        vec4 a = texelFetch(spawn_tex, ivec2(0, int(INDEX)), 0);
        vec4 b = texelFetch(spawn_tex, ivec2(1, int(INDEX)), 0);
        vec4 c = texelFetch(spawn_tex, ivec2(2, int(INDEX)), 0);
        TRANSFORM[3] = EMISSION_TRANSFORM * vec4(fo4_to_godot(a.xyz) * unit_scale, 1.0);
        VELOCITY = em * fo4_to_godot(b.xyz) * c.y * unit_scale;
        lifespan = c.x;
        size = b.w;
        wait = a.w;
    }
    float first = has_subtex ? start_frame + floor(rnd(bk, 9u) * start_fudge) : floor(rnd(bk, 9u) * float(frame_total));
    float frames = has_subtex ? max(frame_count + count_fudge * (rnd(bk, 10u) - 0.5), 0.0) : 0.0;
    USERDATA1 = vec4(lifespan, size, first, frames);
    float spin = 0.0; float spin_speed = 0.0;
    if (has_rotation) {
        spin = rot_angle + rot_angle_var * (rnd(bk, 11u) * 2.0 - 1.0);
        spin_speed = rot_speed + rot_speed_var * (rnd(bk, 12u) * 2.0 - 1.0);
        if (rot_random_sign && rnd(bk, 13u) < 0.5) spin_speed = -spin_speed;
    }
    USERDATA2 = vec4(spin, spin_speed, -wait, wait);
    COLOR = vec4(0.0);
    if (scripted) { TRANSFORM[0] = vec4(0.0); TRANSFORM[1] = vec4(0.0); TRANSFORM[2] = vec4(0.0, 0.0, 1.0, 0.0); }
}

void process() {
    uint bk = NUMBER * 7919u + RANDOM_SEED * 131u + seed * 2654435761u;
    float age = USERDATA2.z + DELTA;
    USERDATA2.z = age;
    float lifespan = USERDATA1.x;
    if (age < 0.0) { COLOR = vec4(0.0); TRANSFORM[0] = vec4(0.0); } else
    if (age >= lifespan) { ACTIVE = false; COLOR = vec4(0.0); } else {
    float t = age / lifespan;
    mat3 em = mat3(EMISSION_TRANSFORM);
    float node_scale = length(EMISSION_TRANSFORM[0].xyz);
    vec3 acc = em * gravity * unit_scale;
    if (turbulence > 0.0) {
        vec3 jitter = vec3(rnd(bk, 20u + uint(age * 60.0) * 3u), rnd(bk, 21u + uint(age * 60.0) * 3u), rnd(bk, 22u + uint(age * 60.0) * 3u)) * 2.0 - 1.0;
        acc += jitter * turbulence * 60.0 * unit_scale * node_scale;
    }
    if (sph_gravity) {
        vec3 center = (EMISSION_TRANSFORM * vec4(fo4_to_godot(sph_center) * unit_scale, 1.0)).xyz;
        vec3 to = center - TRANSFORM[3].xyz;
        if (length(to) > 1e-5) acc += normalize(to) * sph_strength * unit_scale * node_scale;
    }
    vec3 vel = VELOCITY + acc * DELTA;
    if (USERDATA2.w + age < drag_until) vel *= exp(-drag_rate * DELTA);
    VELOCITY = vel;
    vec3 pos = TRANSFORM[3].xyz + vel * DELTA;

    COLOR = color_at(t);
    float size = USERDATA1.y * scale_at(t) * unit_scale * node_scale;
    float fo4_speed = length(vel) / max(unit_scale * node_scale, 1e-6);
    float asp = aspect;
    if (speed_to_aspect && aspect_s2 > aspect_s1) asp = mix(aspect, aspect2, clamp((fo4_speed - aspect_s1) / (aspect_s2 - aspect_s1), 0.0, 1.0));
    USERDATA2.x += USERDATA2.y * DELTA;

    float frame = USERDATA1.z;
    if (has_subtex) {
        float f = USERDATA1.z + t * USERDATA1.w;
        if (f > end_frame) f = loop_start + mod(f - loop_start, max(end_frame - loop_start + 1.0, 1.0));
        frame = floor(f);
    }
    CUSTOM = vec4(frame, USERDATA2.x, t, 0.0);
    TRANSFORM[0] = vec4(2.0 * size, 2.0 * size / max(asp, 0.05), 0.0, 0.0);
    TRANSFORM[1] = vec4(vel, 0.0);
    TRANSFORM[2] = vec4(0.0, 0.0, 1.0, 0.0);
    TRANSFORM[3] = vec4(pos, 1.0);
    }
}
";

    // FO4's effect shader on a camera-facing quad (NifSkope fo4_effectshader): atlas frame, greyscale-to-palette colour
    // (u = texture green, v = emissive red × particle red) and alpha (u = texture alpha, v = particle alpha), the
    // emissive multiple, and the soft-effect depth fade. The quad's up follows the velocity on screen when the NIF says so.
    private const string Fo4ParticleDrawShaderCode = @"
shader_type spatial;
render_mode BLEND_MODE, unshaded, cull_disabled, depth_draw_never, shadows_disabled, skip_vertex_transform;
LIT_DEFINE

uniform sampler2D base_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D palette_tex : source_color, filter_linear, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform bool grey_color = true;
uniform bool grey_alpha = true;
uniform vec4 emissive = vec4(1.0);
uniform float emissive_mult = 1.0;
uniform int cols = 1;
uniform int rows = 1;
uniform vec2 uv_offset = vec2(0.0);
uniform vec2 uv_scale = vec2(1.0);
uniform bool soft = false;
uniform float soft_depth = 0.4;
uniform bool velocity_oriented = false;
uniform float lighting_influence = 0.0;
uniform float alpha_mult = 1.0;

varying vec4 v_color;
varying float v_frame;

void vertex() {
    vec3 pos = MODEL_MATRIX[3].xyz;
    float w = MODEL_MATRIX[0].x;
    float h = MODEL_MATRIX[0].y;
    float ang = INSTANCE_CUSTOM.y;
    if (velocity_oriented) {
        vec3 vv = (VIEW_MATRIX * vec4(MODEL_MATRIX[1].xyz, 0.0)).xyz;
        if (length(vv.xy) > 1e-5) ang = atan(-vv.x, vv.y);
    }
    vec2 q = VERTEX.xy * vec2(w, h);
    float c = cos(ang);
    float s = sin(ang);
    q = vec2(c * q.x - s * q.y, s * q.x + c * q.y);
    vec4 vp = VIEW_MATRIX * vec4(pos, 1.0);
    vp.xy += q;
    VERTEX = vp.xyz;
    NORMAL = vec3(0.0, 0.0, 1.0);
    TANGENT = vec3(1.0, 0.0, 0.0);
    BINORMAL = vec3(0.0, 1.0, 0.0);
    v_color = COLOR;
    v_frame = INSTANCE_CUSTOM.x;
}

void fragment() {
    int frame = int(v_frame);
    vec2 cell = vec2(float(frame % cols), float(frame / cols));
    vec2 uv = (cell + UV) / vec2(float(cols), float(rows));
    uv = uv * uv_scale + uv_offset;
    vec4 tex = texture(base_tex, uv);
    vec4 C = v_color;
    vec3 rgb;
    float a;
    if (grey_color) rgb = textureLod(palette_tex, vec2(tex.g, clamp(emissive.r * C.r, 0.0, 1.0)), 0.0).rgb * emissive_mult;
    else rgb = tex.rgb * C.rgb * emissive.rgb * emissive_mult;
    if (grey_alpha) a = textureLod(palette_tex, vec2(tex.a, clamp(C.a, 0.0, 1.0)), 0.0).a;
    else a = tex.a * C.a;
    a *= emissive.a * emissive.a * alpha_mult;
    if (soft) {
        float depth = texture(depth_tex, SCREEN_UV).r;
        vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
        float scene_z = view.z / view.w;
        a *= clamp((VERTEX.z - scene_z) / max(soft_depth, 1e-4), 0.0, 1.0);
    }
#ifdef LIT
    ALBEDO = rgb * lighting_influence;
    EMISSION = rgb * (1.0 - lighting_influence);
    ROUGHNESS = 1.0;
    SPECULAR = 0.0;
#else
    ALBEDO = rgb;
#endif
    ALPHA = clamp(a, 0.0, 1.0);
}
";
}
