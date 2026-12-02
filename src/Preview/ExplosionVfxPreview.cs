using System;
using System.Collections.Generic;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Real 3D explosion visual effects (FO4 HD fireball flipbook, fireburst core, expanding shockwave ring,
/// ballistic stone debris chunks, radial spark streaks, billowing smoke plume, dynamic blast OmniLight3D,
/// and damped isometric camera shake) plus layered FO4 / classic Fallout 2 explosion audio.
/// Pure presentation layer: lives on a sibling node of <c>_world</c> so same-map <c>BuildWorld()</c>
/// rebuilds (e.g. blasting open the Temple stone barrier) never cut the detonation VFX short.
/// </summary>
public partial class TemplePreview
{
    private const string ExplosiveVfxDir = "res://Assets/Props/Explosives/VFX/";

    // 8x4 FO4 fluid-sim fireball flipbook with blackbody heat-to-soot cooling ramp
    private const string ExplosionFireballShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D flipbook_tex : filter_linear_mipmap, repeat_disable;
uniform float cols = 8.0;
uniform float rows = 4.0;

instance uniform float progress = 0.0;
instance uniform float heat = 1.0;
instance uniform float alpha_mul = 1.0;
instance uniform float spin_rad = 0.0;

vec4 sample_cell(float idx, vec2 uv) {
    float total = cols * rows;
    float fi = clamp(floor(idx), 0.0, total - 1.0);
    float c = mod(fi, cols);
    float r = floor(fi / cols);
    vec2 cell_uv = (vec2(c, r) + clamp(uv, vec2(0.015), vec2(0.985))) / vec2(cols, rows);
    return texture(flipbook_tex, cell_uv);
}

void vertex() {
    float cs = cos(spin_rad);
    float sn = sin(spin_rad);
    vec3 r0 = INV_VIEW_MATRIX[0].xyz;
    vec3 u0 = INV_VIEW_MATRIX[1].xyz;
    vec3 f0 = INV_VIEW_MATRIX[2].xyz;
    vec3 right = (r0 * cs + u0 * sn) * length(MODEL_MATRIX[0].xyz);
    vec3 up    = (-r0 * sn + u0 * cs) * length(MODEL_MATRIX[1].xyz);
    vec3 fwd   = f0 * length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right, 0.0),
        vec4(up, 0.0),
        vec4(fwd, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float total = cols * rows;
    float f = clamp(progress, 0.0, 0.999) * (total - 1.0);
    vec4 s0 = sample_cell(floor(f), UV);
    vec4 s1 = sample_cell(min(floor(f) + 1.0, total - 1.0), UV);
    vec4 s = mix(s0, s1, fract(f));

    float dist = length((UV - vec2(0.5)) * 2.0);
    float radial = smoothstep(1.0, 0.62, dist);
    float mask = s.a * radial;
    if (mask * alpha_mul < 0.012) discard;

    float luma = dot(s.rgb, vec3(0.299, 0.587, 0.114));
    float core = clamp((luma - 0.20) / 0.72, 0.0, 1.0);
    float t = clamp(core * (0.45 + 0.95 * heat), 0.0, 1.0);

    vec3 c_soot  = vec3(0.07, 0.055, 0.05);
    vec3 c_red   = vec3(0.92, 0.14, 0.01);
    vec3 c_orang = vec3(1.00, 0.44, 0.03);
    vec3 c_gold  = vec3(1.00, 0.78, 0.18);
    vec3 c_white = vec3(1.00, 0.96, 0.78);

    vec3 fire_col = mix(c_soot, c_red, smoothstep(0.05, 0.28, t));
    fire_col = mix(fire_col, c_orang, smoothstep(0.24, 0.54, t));
    fire_col = mix(fire_col, c_gold, smoothstep(0.50, 0.78, t));
    fire_col = mix(fire_col, c_white, smoothstep(0.76, 0.98, t));

    float glow_boost = mix(0.65, 2.55, heat * smoothstep(0.18, 0.85, t));
    ALBEDO = fire_col * glow_boost;
    ALPHA = clamp(smoothstep(0.04, 0.44, mask) * alpha_mul, 0.0, 0.96);
}
";

    // 2x2 FO4 additive radial fireburst flash core
    private const string ExplosionFireburstShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D atlas_tex : filter_linear_mipmap, repeat_disable;

instance uniform float cell_index = 0.0;
instance uniform float intensity = 2.2;
instance uniform float spin_rad = 0.0;

void vertex() {
    float cs = cos(spin_rad);
    float sn = sin(spin_rad);
    vec3 r0 = INV_VIEW_MATRIX[0].xyz;
    vec3 u0 = INV_VIEW_MATRIX[1].xyz;
    vec3 f0 = INV_VIEW_MATRIX[2].xyz;
    vec3 right = (r0 * cs + u0 * sn) * length(MODEL_MATRIX[0].xyz);
    vec3 up    = (-r0 * sn + u0 * cs) * length(MODEL_MATRIX[1].xyz);
    vec3 fwd   = f0 * length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right, 0.0),
        vec4(up, 0.0),
        vec4(fwd, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float c = mod(floor(cell_index), 2.0);
    float r = floor(mod(floor(cell_index), 4.0) / 2.0);
    vec2 uv = (vec2(c, r) + clamp(UV, vec2(0.02), vec2(0.98))) * 0.5;
    vec4 s = texture(atlas_tex, uv);
    float luma = dot(s.rgb, vec3(0.299, 0.587, 0.114));
    float m = s.a * smoothstep(1.0, 0.55, length((UV - vec2(0.5)) * 2.0));
    if (m * intensity < 0.01) discard;
    vec3 col = mix(vec3(1.0, 0.34, 0.03), vec3(1.0, 0.92, 0.55), smoothstep(0.25, 0.85, luma));
    ALBEDO = col * intensity * (0.45 + 0.85 * luma);
    ALPHA = clamp(m, 0.0, 1.0);
}
";

    // Expanding ground-hugging radial concussive shockwave ring
    private const string ExplosionShockwaveShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D ring_tex : filter_linear_mipmap, repeat_disable;

instance uniform float alpha_mul = 1.0;

void fragment() {
    vec4 s = texture(ring_tex, UV);
    float m = s.a * alpha_mul;
    if (m < 0.008) discard;
    vec3 col = mix(vec3(1.0, 0.56, 0.18), vec3(1.0, 0.90, 0.65), s.r);
    ALBEDO = col * 1.45 * alpha_mul;
    ALPHA = clamp(m, 0.0, 1.0);
}
";

    // 8x8 FO4 billowing dark smoke cloud with early under-lit fire bounce
    private const string ExplosionSmokeShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D smoke_tex : filter_linear_mipmap, repeat_disable;
uniform float cols = 8.0;
uniform float rows = 8.0;

instance uniform float progress = 0.0;
instance uniform float alpha_mul = 0.72;
instance uniform float fire_lit = 0.0;
instance uniform float spin_rad = 0.0;

vec4 sample_smoke(float idx, vec2 uv) {
    float total = cols * rows;
    float fi = clamp(floor(idx), 0.0, total - 1.0);
    float c = mod(fi, cols);
    float r = floor(fi / cols);
    return texture(smoke_tex, (vec2(c, r) + clamp(uv, vec2(0.02), vec2(0.98))) / vec2(cols, rows));
}

void vertex() {
    float cs = cos(spin_rad);
    float sn = sin(spin_rad);
    vec3 r0 = INV_VIEW_MATRIX[0].xyz;
    vec3 u0 = INV_VIEW_MATRIX[1].xyz;
    vec3 f0 = INV_VIEW_MATRIX[2].xyz;
    vec3 right = (r0 * cs + u0 * sn) * length(MODEL_MATRIX[0].xyz);
    vec3 up    = (-r0 * sn + u0 * cs) * length(MODEL_MATRIX[1].xyz);
    vec3 fwd   = f0 * length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right, 0.0),
        vec4(up, 0.0),
        vec4(fwd, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float total = cols * rows;
    float f = clamp(progress, 0.0, 0.999) * (total - 1.0);
    vec4 s = mix(sample_smoke(floor(f), UV), sample_smoke(min(floor(f) + 1.0, total - 1.0), UV), fract(f));
    float radial = smoothstep(1.0, 0.56, length((UV - vec2(0.5)) * 2.0));
    float a = s.a * radial * alpha_mul;
    if (a < 0.01) discard;
    float shade = dot(s.rgb, vec3(0.299, 0.587, 0.114));
    vec3 soot = mix(vec3(0.08, 0.075, 0.07), vec3(0.32, 0.30, 0.28), shade);
    vec3 ember = vec3(1.0, 0.36, 0.06) * fire_lit * smoothstep(0.15, 0.92, UV.y) * 1.15;
    ALBEDO = soot + ember;
    ALPHA = clamp(a, 0.0, 0.88);
}
";

    // 2x2 FO4 flying stone/rubble blast debris fragments
    private const string ExplosionDebrisShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D debris_tex : source_color, filter_linear_mipmap, repeat_disable;

instance uniform float cell_index = 0.0;
instance uniform float alpha_mul = 1.0;
instance uniform float fire_lit = 0.0;
instance uniform float spin_rad = 0.0;

void vertex() {
    float cs = cos(spin_rad);
    float sn = sin(spin_rad);
    vec3 r0 = INV_VIEW_MATRIX[0].xyz;
    vec3 u0 = INV_VIEW_MATRIX[1].xyz;
    vec3 f0 = INV_VIEW_MATRIX[2].xyz;
    vec3 right = (r0 * cs + u0 * sn) * length(MODEL_MATRIX[0].xyz);
    vec3 up    = (-r0 * sn + u0 * cs) * length(MODEL_MATRIX[1].xyz);
    vec3 fwd   = f0 * length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right, 0.0),
        vec4(up, 0.0),
        vec4(fwd, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float c = mod(floor(cell_index), 2.0);
    float r = floor(mod(floor(cell_index), 4.0) / 2.0);
    vec2 uv = (vec2(c, r) + clamp(UV, vec2(0.015), vec2(0.985))) * 0.5;
    vec4 s = texture(debris_tex, uv);
    float a = smoothstep(0.18, 0.62, s.a) * alpha_mul;
    if (a < 0.04) discard;
    vec3 stone = s.rgb * vec3(0.26, 0.19, 0.12);
    vec3 warm = vec3(1.0, 0.38, 0.06) * fire_lit * 0.32 * s.rgb;
    ALBEDO = stone + warm;
    ALPHA = clamp(a, 0.0, 0.94);
}
";

    // Additive blazing shrapnel / spark streak (4-column vertical streak atlas: 64x256 -> 4 cols x 1 row)
    private const string ExplosionSparkShaderCode = @"
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D spark_tex : filter_linear_mipmap, repeat_disable;

instance uniform float cell_index = 0.0;
instance uniform float intensity = 2.4;
instance uniform float spin_rad = 0.0;

void vertex() {
    float cs = cos(spin_rad);
    float sn = sin(spin_rad);
    vec3 r0 = INV_VIEW_MATRIX[0].xyz;
    vec3 u0 = INV_VIEW_MATRIX[1].xyz;
    vec3 f0 = INV_VIEW_MATRIX[2].xyz;
    vec3 right = (r0 * cs + u0 * sn) * length(MODEL_MATRIX[0].xyz);
    vec3 up    = (-r0 * sn + u0 * cs) * length(MODEL_MATRIX[1].xyz);
    vec3 fwd   = f0 * length(MODEL_MATRIX[2].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(right, 0.0),
        vec4(up, 0.0),
        vec4(fwd, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float col_idx = mod(floor(cell_index), 4.0);
    vec2 uv = vec2((col_idx + clamp(UV.x, 0.04, 0.96)) * 0.25, clamp(UV.y, 0.02, 0.98));
    vec4 s = texture(spark_tex, uv);
    float luma = dot(s.rgb, vec3(0.299, 0.587, 0.114));
    float taper = smoothstep(0.0, 0.15, UV.y) * smoothstep(1.0, 0.85, UV.y);
    float m = s.a * taper;
    if (m * intensity < 0.02) discard;
    vec3 col = mix(vec3(1.0, 0.42, 0.05), vec3(1.0, 0.94, 0.62), luma);
    ALBEDO = col * intensity;
    ALPHA = clamp(m, 0.0, 1.0);
}
";

    private sealed class ExplosionBillboards
    {
        public required MeshInstance3D Node { get; init; }
        public float Delay { get; init; }
        public float Duration { get; init; }
        public Vector3 StartOffset { get; init; }
        public Vector3 EndOffset { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
        public float BaseSpin { get; init; }
        public float SpinSpeed { get; init; }
        public float PeakAlpha { get; init; }
        public int CellIndex { get; init; }
    }

    private sealed class ExplosionDebrisParticle
    {
        public required MeshInstance3D Node { get; init; }
        public Vector3 Position { get; set; }
        public Vector3 Velocity { get; set; }
        public float Spin { get; set; }
        public float SpinSpeed { get; init; }
        public float Scale { get; init; }
        public float Lifetime { get; init; }
        public bool IsSpark { get; init; }
    }

    private sealed class ActiveExplosion
    {
        public required Node3D Root { get; init; }
        public required OmniLight3D FlashLight { get; init; }
        public MeshInstance3D? FlashHalo { get; init; }
        public MeshInstance3D? ShockwaveRing { get; init; }
        public required List<ExplosionBillboards> Firebursts { get; init; }
        public required List<ExplosionBillboards> Fireballs { get; init; }
        public required List<ExplosionBillboards> Smokes { get; init; }
        public required List<ExplosionDebrisParticle> Particles { get; init; }
        public float Elapsed { get; set; }
        public float TotalDuration { get; init; }
        public int MapIndex { get; init; }
        public int Elevation { get; init; }
    }

    private Node3D? _explosionVfxLayer;
    private readonly List<ActiveExplosion> _activeExplosions = new();
    private Shader? _expFireballShader, _expFireburstShader, _expShockwaveShader, _expSmokeShader, _expDebrisShader, _expSparkShader;
    private ShaderMaterial? _expFireballMat, _expFireburstMat, _expShockwaveMat, _expSmokeMat, _expDebrisMat, _expSparkMat;
    private QuadMesh? _expUnitQuad;
    private Texture2D? _expFireballTex, _expFireburstTex, _expShockwaveTex, _expSmokeTex, _expDebrisTex, _expSparkTex;
    private int _explosionAudioCounter;
    private float _explosionShakeTime;
    private float _explosionShakeDuration;
    private float _explosionShakeStrength;
    private Vector3 _explosionCameraShakeOffset = Vector3.Zero;

    private void EnsureExplosionVfxResources()
    {
        EnsureTempleFireResources();
        _expUnitQuad ??= _resources.Own(new QuadMesh { Size = Vector2.One });
        _expFireballTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_FireballAnim.png");
        _expFireburstTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_FireBurstsAtlas.png");
        _expShockwaveTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_ShockwaveRing.png");
        _expSmokeTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_SmokeBurstAnim.png");
        _expDebrisTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_StoneDebrisAtlas.png");
        _expSparkTex ??= LoadOptionalTexture(ExplosiveVfxDir + "FO4_SparkTrailsAtlas.png");

        if (_expFireballMat == null && _expFireballTex != null)
        {
            _expFireballShader ??= _resources.Own(new Shader { Code = ExplosionFireballShaderCode });
            _expFireballMat = _resources.Own(new ShaderMaterial { Shader = _expFireballShader });
            _expFireballMat.SetShaderParameter("flipbook_tex", _expFireballTex);
            _expFireballMat.SetShaderParameter("cols", 8.0f);
            _expFireballMat.SetShaderParameter("rows", 4.0f);
        }
        if (_expFireburstMat == null && _expFireburstTex != null)
        {
            _expFireburstShader ??= _resources.Own(new Shader { Code = ExplosionFireburstShaderCode });
            _expFireburstMat = _resources.Own(new ShaderMaterial { Shader = _expFireburstShader });
            _expFireburstMat.SetShaderParameter("atlas_tex", _expFireburstTex);
        }
        if (_expShockwaveMat == null && _expShockwaveTex != null)
        {
            _expShockwaveShader ??= _resources.Own(new Shader { Code = ExplosionShockwaveShaderCode });
            _expShockwaveMat = _resources.Own(new ShaderMaterial { Shader = _expShockwaveShader });
            _expShockwaveMat.SetShaderParameter("ring_tex", _expShockwaveTex);
        }
        if (_expSmokeMat == null && _expSmokeTex != null)
        {
            _expSmokeShader ??= _resources.Own(new Shader { Code = ExplosionSmokeShaderCode });
            _expSmokeMat = _resources.Own(new ShaderMaterial { Shader = _expSmokeShader });
            _expSmokeMat.SetShaderParameter("smoke_tex", _expSmokeTex);
            _expSmokeMat.SetShaderParameter("cols", 8.0f);
            _expSmokeMat.SetShaderParameter("rows", 8.0f);
        }
        if (_expDebrisMat == null && _expDebrisTex != null)
        {
            _expDebrisShader ??= _resources.Own(new Shader { Code = ExplosionDebrisShaderCode });
            _expDebrisMat = _resources.Own(new ShaderMaterial { Shader = _expDebrisShader });
            _expDebrisMat.SetShaderParameter("debris_tex", _expDebrisTex);
        }
        if (_expSparkMat == null && _expSparkTex != null)
        {
            _expSparkShader ??= _resources.Own(new Shader { Code = ExplosionSparkShaderCode });
            _expSparkMat = _resources.Own(new ShaderMaterial { Shader = _expSparkShader });
            _expSparkMat.SetShaderParameter("spark_tex", _expSparkTex);
        }
    }

    private void ClearExplosionVfx()
    {
        ClearFo4Bursts();
        foreach (ActiveExplosion exp in _activeExplosions)
            if (IsInstanceValid(exp.Root))
                exp.Root.QueueFree();
        _activeExplosions.Clear();
        _explosionShakeTime = 0f;
        _explosionShakeDuration = 0f;
        _explosionShakeStrength = 0f;
        if (_explosionCameraShakeOffset != Vector3.Zero)
        {
            _explosionCameraShakeOffset = Vector3.Zero;
            _cameraDirty = true;
        }
    }

    private void PlayExplosiveArmSfx()
    {
        if (Fo4CombatSoundsOn && ResourceLoader.Exists(Fo4CombatSounds.ExplosiveArmPath))
        {
            _sfxPlayer.PlaySfx(Fo4CombatSounds.ExplosiveArmPath, volumeDb: -3.0f);
            return;
        }
        if (_sfxPlayer.HasSfx("sound/sfx/dynamite.acm"))
            _sfxPlayer.PlaySfx("sound/sfx/dynamite.acm", volumeDb: -2.0f);
        else if (_sfxPlayer.HasSfx(AmbientAudioCatalog.UiButtonPress))
            _sfxPlayer.PlaySfx(AmbientAudioCatalog.UiButtonPress, volumeDb: -4.0f);
    }

    private void PlayExplosiveTickSfx()
    {
        if (Fo4CombatSoundsOn && ResourceLoader.Exists(Fo4CombatSounds.ExplosiveTickPath))
            _sfxPlayer.PlaySfx(Fo4CombatSounds.ExplosiveTickPath, volumeDb: -10.0f);
    }

    private void PlayExplosionSfx(bool barrierOpened)
    {
        int idx = _explosionAudioCounter++;
        bool played = false;
        if (Fo4CombatSoundsOn)
        {
            string boom = Fo4CombatSounds.ExplosiveDetonatePaths[Math.Abs(idx) % Fo4CombatSounds.ExplosiveDetonatePaths.Length];
            if (ResourceLoader.Exists(boom))
                played = _sfxPlayer.PlaySfx(boom, volumeDb: 1.5f);
            if (barrierOpened && ResourceLoader.Exists(Fo4CombatSounds.ExplosiveRubblePath))
                _sfxPlayer.PlaySfx(Fo4CombatSounds.ExplosiveRubblePath, volumeDb: -3.0f);
        }
        if (!played)
        {
            string[] classics = (idx & 1) == 0
                ? new[] { "sound/sfx/whn1xxx1.acm", "sound/sfx/whn1xxx2.acm", "sound/sfx/whp1xxx1.acm", "sound/sfx/whf1xxx1.acm" }
                : new[] { "sound/sfx/whn1xxx2.acm", "sound/sfx/whn1xxx1.acm", "sound/sfx/whp1xxx1.acm", "sound/sfx/whf1xxx1.acm" };
            foreach (string path in classics)
            {
                if (_sfxPlayer.HasSfx(path) && _sfxPlayer.PlaySfx(path, volumeDb: 1.0f))
                    break;
            }
        }
    }

    private void SpawnExplosionVfx(Vector3 worldPos, bool barrierOpened, int mapIndex, int elevation)
    {
        EnsureExplosionVfxResources();
        if (_explosionVfxLayer == null || !IsInstanceValid(_explosionVfxLayer))
        {
            _explosionVfxLayer = new Node3D { Name = "ExplosionVfxLayer" };
            AddChild(_explosionVfxLayer);
        }

        var root = new Node3D { Name = $"ExplosionVfx_{_explosionAudioCounter}", Position = worldPos };
        _explosionVfxLayer.AddChild(root);

        var rng = new Random(HashCode.Combine((int)(worldPos.X * 100f), (int)(worldPos.Z * 100f), _explosionAudioCounter + 31));
        float NextRange(float min, float max) => min + (float)rng.NextDouble() * (max - min);

        // 1) Dynamic warm-white -> fiery-orange blast light illuminating Temple stonework & actors
        var flashLight = new OmniLight3D
        {
            Name = "BlastFlashLight",
            Position = new Vector3(0f, 1.35f, 0f),
            LightColor = new Color(1.0f, 0.78f, 0.38f),
            LightEnergy = 24.0f,
            OmniRange = 16.0f,
            OmniAttenuation = 1.4f,
            ShadowEnabled = false
        };
        root.AddChild(flashLight);

        // 2) Additive blinding flash halo (reuses FO4_FireGlow.png)
        MeshInstance3D? flashHalo = null;
        if (_templeFireGlowMat != null || (_fo4FireGlowTex != null && _templeFireGlowShader != null))
        {
            if (_templeFireGlowMat == null)
            {
                _templeFireGlowMat = _resources.Own(new ShaderMaterial { Shader = _templeFireGlowShader! });
                _templeFireGlowMat.SetShaderParameter("glow_tex", _fo4FireGlowTex!);
                _templeFireGlowMat.SetShaderParameter("tint_color", new Vector3(1.0f, 0.52f, 0.12f));
            }
            flashHalo = new MeshInstance3D
            {
                Name = "BlastFlashHalo",
                Mesh = _expUnitQuad,
                MaterialOverride = _templeFireGlowMat,
                Position = new Vector3(0f, 0.9f, 0f),
                Scale = Vector3.One * 1.8f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            flashHalo.SetInstanceShaderParameter("intensity", 2.2f);
            flashHalo.SetInstanceShaderParameter("phase_offset", 0.0f);
            root.AddChild(flashHalo);
        }

        // 3) Ground-hugging concussive shockwave ring expanding across the 3-hex blast radius
        MeshInstance3D? shockwaveRing = null;
        if (_expShockwaveMat != null)
        {
            shockwaveRing = new MeshInstance3D
            {
                Name = "BlastShockwave",
                Mesh = _expUnitQuad,
                MaterialOverride = _expShockwaveMat,
                Position = new Vector3(0f, 0.11f, 0f),
                RotationDegrees = new Vector3(-90f, 0f, 0f),
                Scale = Vector3.One * 0.6f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            shockwaveRing.SetInstanceShaderParameter("alpha_mul", 1.0f);
            root.AddChild(shockwaveRing);
        }

        // 4) Explosive radial fireburst core flashes (0.00 - 0.50s)
        var firebursts = new List<ExplosionBillboards>(3);
        if (_expFireburstMat != null)
        {
            for (int i = 0; i < 3; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"BlastFireburst_{i}",
                    Mesh = _expUnitQuad,
                    MaterialOverride = _expFireburstMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                mi.SetInstanceShaderParameter("cell_index", (float)(i % 4));
                mi.SetInstanceShaderParameter("intensity", 2.6f);
                mi.SetInstanceShaderParameter("spin_rad", NextRange(0f, MathF.Tau));
                root.AddChild(mi);
                float angle = i * MathF.Tau / 3f + NextRange(-0.3f, 0.3f);
                float rad = i == 0 ? 0.0f : NextRange(0.35f, 0.72f);
                firebursts.Add(new ExplosionBillboards
                {
                    Node = mi,
                    Delay = i * 0.03f,
                    Duration = NextRange(0.34f, 0.48f),
                    StartOffset = new Vector3(MathF.Cos(angle) * rad * 0.3f, 0.35f, MathF.Sin(angle) * rad * 0.3f),
                    EndOffset = new Vector3(MathF.Cos(angle) * rad, NextRange(0.95f, 1.55f), MathF.Sin(angle) * rad),
                    StartScale = 0.65f,
                    EndScale = i == 0 ? 3.8f : NextRange(2.5f, 3.2f),
                    BaseSpin = NextRange(0f, MathF.Tau),
                    SpinSpeed = NextRange(-1.2f, 1.2f),
                    PeakAlpha = 2.6f,
                    CellIndex = i % 4
                });
            }
        }

        // 5) 5 staggered volumetric FO4 fireball plumes (8x4 flipbook, rising & cooling from white-orange -> ember -> dark smoke)
        var fireballs = new List<ExplosionBillboards>(5);
        if (_expFireballMat != null)
        {
            for (int i = 0; i < 5; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"BlastFireball_{i}",
                    Mesh = _expUnitQuad,
                    MaterialOverride = _expFireballMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                mi.SetInstanceShaderParameter("progress", 0.0f);
                mi.SetInstanceShaderParameter("heat", 1.0f);
                mi.SetInstanceShaderParameter("alpha_mul", 0.0f);
                mi.SetInstanceShaderParameter("spin_rad", 0.0f);
                root.AddChild(mi);
                bool centerLobe = i == 0;
                float angle = (i - 1) * (MathF.Tau / 4f) + NextRange(-0.28f, 0.28f);
                float spread = centerLobe ? 0.0f : NextRange(0.65f, 1.25f);
                fireballs.Add(new ExplosionBillboards
                {
                    Node = mi,
                    Delay = centerLobe ? 0.0f : NextRange(0.02f, 0.11f),
                    Duration = centerLobe ? 1.12f : NextRange(0.78f, 1.05f),
                    StartOffset = new Vector3(MathF.Cos(angle) * spread * 0.25f, 0.30f, MathF.Sin(angle) * spread * 0.25f),
                    EndOffset = new Vector3(MathF.Cos(angle) * spread, centerLobe ? 2.25f : NextRange(1.25f, 1.85f), MathF.Sin(angle) * spread),
                    StartScale = centerLobe ? 0.95f : 0.72f,
                    EndScale = centerLobe ? 3.85f : NextRange(2.55f, 3.25f),
                    BaseSpin = NextRange(-0.5f, 0.5f),
                    SpinSpeed = NextRange(-0.45f, 0.45f),
                    PeakAlpha = centerLobe ? 0.96f : 0.88f
                });
            }
        }

        // 6) 7 rising & expanding volumetric dark FO4 smoke clouds (8x8 flipbook, 0.10 - 2.85s)
        var smokes = new List<ExplosionBillboards>(7);
        if (_expSmokeMat != null)
        {
            for (int i = 0; i < 7; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"BlastSmoke_{i}",
                    Mesh = _expUnitQuad,
                    MaterialOverride = _expSmokeMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                mi.SetInstanceShaderParameter("progress", 0.0f);
                mi.SetInstanceShaderParameter("alpha_mul", 0.0f);
                mi.SetInstanceShaderParameter("fire_lit", 0.85f);
                mi.SetInstanceShaderParameter("spin_rad", 0.0f);
                root.AddChild(mi);
                float angle = i * (MathF.Tau / 7f) + NextRange(-0.25f, 0.25f);
                float spread = i == 0 ? 0.18f : NextRange(0.75f, 1.85f);
                smokes.Add(new ExplosionBillboards
                {
                    Node = mi,
                    Delay = 0.08f + i * 0.045f,
                    Duration = NextRange(1.85f, 2.55f),
                    StartOffset = new Vector3(MathF.Cos(angle) * spread * 0.3f, 0.55f, MathF.Sin(angle) * spread * 0.3f),
                    EndOffset = new Vector3(MathF.Cos(angle) * spread, NextRange(2.35f, 3.65f), MathF.Sin(angle) * spread),
                    StartScale = NextRange(1.1f, 1.5f),
                    EndScale = NextRange(3.6f, 5.1f),
                    BaseSpin = NextRange(0f, MathF.Tau),
                    SpinSpeed = NextRange(-0.38f, 0.38f),
                    PeakAlpha = NextRange(0.58f, 0.78f)
                });
            }
        }

        // 7) Ballistic flying stone debris chunks + blazing shrapnel spark streaks
        var particles = new List<ExplosionDebrisParticle>(32);
        if (_expDebrisMat != null)
        {
            int debrisCount = barrierOpened ? 14 : 9;
            for (int i = 0; i < debrisCount; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"BlastDebris_{i}",
                    Mesh = _expUnitQuad,
                    MaterialOverride = _expDebrisMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                mi.SetInstanceShaderParameter("cell_index", (float)(i % 4));
                mi.SetInstanceShaderParameter("alpha_mul", 1.0f);
                mi.SetInstanceShaderParameter("fire_lit", 1.0f);
                mi.SetInstanceShaderParameter("spin_rad", NextRange(0f, MathF.Tau));
                root.AddChild(mi);
                float angle = i * (MathF.Tau / debrisCount) + NextRange(-0.22f, 0.22f);
                float speed = NextRange(1.6f, 4.4f);
                particles.Add(new ExplosionDebrisParticle
                {
                    Node = mi,
                    Position = new Vector3(MathF.Cos(angle) * 0.22f, NextRange(0.20f, 0.55f), MathF.Sin(angle) * 0.22f),
                    Velocity = new Vector3(MathF.Cos(angle) * speed, NextRange(2.8f, 5.8f), MathF.Sin(angle) * speed),
                    Spin = NextRange(0f, MathF.Tau),
                    SpinSpeed = NextRange(-6.0f, 6.0f),
                    Scale = NextRange(0.50f, 0.95f),
                    Lifetime = NextRange(0.95f, 1.45f),
                    IsSpark = false
                });
            }
        }
        if (_expSparkMat != null)
        {
            for (int i = 0; i < 16; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"BlastSpark_{i}",
                    Mesh = _expUnitQuad,
                    MaterialOverride = _expSparkMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                mi.SetInstanceShaderParameter("cell_index", (float)(i % 4));
                mi.SetInstanceShaderParameter("intensity", 2.8f);
                mi.SetInstanceShaderParameter("spin_rad", 0.0f);
                root.AddChild(mi);
                float angle = i * (MathF.Tau / 16f) + NextRange(-0.18f, 0.18f);
                float speed = NextRange(4.2f, 8.6f);
                Vector3 vel = new(MathF.Cos(angle) * speed, NextRange(2.4f, 6.2f), MathF.Sin(angle) * speed);
                particles.Add(new ExplosionDebrisParticle
                {
                    Node = mi,
                    Position = new Vector3(MathF.Cos(angle) * 0.16f, NextRange(0.25f, 0.55f), MathF.Sin(angle) * 0.16f),
                    Velocity = vel,
                    Spin = 0f,
                    SpinSpeed = 0f,
                    Scale = NextRange(0.55f, 1.05f),
                    Lifetime = NextRange(0.38f, 0.72f),
                    IsSpark = true
                });
            }
        }

        var explosion = new ActiveExplosion
        {
            Root = root,
            FlashLight = flashLight,
            FlashHalo = flashHalo,
            ShockwaveRing = shockwaveRing,
            Firebursts = firebursts,
            Fireballs = fireballs,
            Smokes = smokes,
            Particles = particles,
            TotalDuration = 2.95f,
            MapIndex = mapIndex,
            Elevation = elevation
        };
        _activeExplosions.Add(explosion);

        // Apply initial frame immediately so detonation looks violent on frame 0
        AdvanceExplosionVisual(explosion, 0.016f);

        // Subtle damped isometric camera tremor during live gameplay only
        if (!_test && !_checkingNavigation)
        {
            _explosionShakeTime = 0f;
            _explosionShakeDuration = 0.44f;
            _explosionShakeStrength = barrierOpened ? 0.28f : 0.20f;
        }
    }

    private void UpdateExplosionVfx(double delta)
    {
        UpdateFo4Bursts(delta);
        float dt = (float)Math.Clamp(delta, 0.0, 0.12);
        int curMap = _campaign?.CurrentMap ?? -1;

        for (int i = _activeExplosions.Count - 1; i >= 0; i--)
        {
            ActiveExplosion exp = _activeExplosions[i];
            if (!IsInstanceValid(exp.Root) || exp.MapIndex != curMap || exp.Elevation != _elevation)
            {
                if (IsInstanceValid(exp.Root)) exp.Root.QueueFree();
                _activeExplosions.RemoveAt(i);
                continue;
            }
            AdvanceExplosionVisual(exp, dt);
            if (exp.Elapsed >= exp.TotalDuration)
            {
                exp.Root.QueueFree();
                _activeExplosions.RemoveAt(i);
            }
        }

        // Update damped camera shake
        if (_explosionShakeDuration > 0f && !_test && !_checkingNavigation)
        {
            _explosionShakeTime += dt;
            if (_explosionShakeTime >= _explosionShakeDuration)
            {
                _explosionShakeDuration = 0f;
                _explosionShakeStrength = 0f;
                if (_explosionCameraShakeOffset != Vector3.Zero)
                {
                    _explosionCameraShakeOffset = Vector3.Zero;
                    _cameraDirty = true;
                }
            }
            else
            {
                float remain = 1f - (_explosionShakeTime / _explosionShakeDuration);
                float amp = _explosionShakeStrength * remain * remain;
                float sx = MathF.Sin(_explosionShakeTime * 58f) * amp;
                float sz = MathF.Cos(_explosionShakeTime * 47f + 1.1f) * amp;
                _explosionCameraShakeOffset = new Vector3(sx, 0f, sz);
                _cameraDirty = true;
            }
        }
    }

    private void AdvanceExplosionVisual(ActiveExplosion exp, float dt)
    {
        exp.Elapsed += dt;
        float t = exp.Elapsed;

        // 1) Dynamic flash light
        if (IsInstanceValid(exp.FlashLight))
        {
            float lightLife = Math.Clamp(t / 0.68f, 0f, 1f);
            float flicker = 0.88f + 0.12f * MathF.Sin(t * 62f);
            float energy = lightLife < 0.06f
                ? Mathf.Lerp(14f, 26f, lightLife / 0.06f)
                : 26f * MathF.Pow(1f - ((lightLife - 0.06f) / 0.94f), 2.1f) * flicker;
            exp.FlashLight.LightEnergy = MathF.Max(0f, energy);
            exp.FlashLight.LightColor = new Color(1.0f, Mathf.Lerp(0.84f, 0.34f, lightLife), Mathf.Lerp(0.46f, 0.05f, lightLife));
            exp.FlashLight.Visible = energy > 0.05f;
        }

        // 2) Flash halo
        if (exp.FlashHalo != null && IsInstanceValid(exp.FlashHalo))
        {
            float u = Math.Clamp(t / 0.32f, 0f, 1f);
            bool alive = u < 1f;
            exp.FlashHalo.Visible = alive;
            if (alive)
            {
                float ease = 1f - MathF.Pow(1f - u, 3f);
                exp.FlashHalo.Scale = Vector3.One * Mathf.Lerp(1.5f, 5.6f, ease);
                exp.FlashHalo.SetInstanceShaderParameter("intensity", 2.4f * MathF.Pow(1f - u, 1.8f));
            }
        }

        // 3) Ground shockwave ring
        if (exp.ShockwaveRing != null && IsInstanceValid(exp.ShockwaveRing))
        {
            float u = Math.Clamp(t / 0.42f, 0f, 1f);
            bool alive = u < 1f;
            exp.ShockwaveRing.Visible = alive;
            if (alive)
            {
                float ease = 1f - MathF.Pow(1f - u, 2.6f);
                exp.ShockwaveRing.Scale = Vector3.One * Mathf.Lerp(0.75f, 6.2f, ease);
                exp.ShockwaveRing.SetInstanceShaderParameter("alpha_mul", MathF.Pow(1f - u, 1.6f));
            }
        }

        // 4) Fireburst core sprites
        foreach (ExplosionBillboards fb in exp.Firebursts)
        {
            if (!IsInstanceValid(fb.Node)) continue;
            float lt = t - fb.Delay;
            if (lt < 0f || lt >= fb.Duration) { fb.Node.Visible = false; continue; }
            fb.Node.Visible = true;
            float u = lt / fb.Duration;
            float ease = 1f - MathF.Pow(1f - u, 2.8f);
            fb.Node.Position = fb.StartOffset.Lerp(fb.EndOffset, ease);
            fb.Node.Scale = Vector3.One * Mathf.Lerp(fb.StartScale, fb.EndScale, ease);
            fb.Node.SetInstanceShaderParameter("intensity", fb.PeakAlpha * MathF.Pow(1f - u, 1.55f));
            fb.Node.SetInstanceShaderParameter("spin_rad", fb.BaseSpin + lt * fb.SpinSpeed);
        }

        // 5) Volumetric FO4 fireball plumes
        foreach (ExplosionBillboards fb in exp.Fireballs)
        {
            if (!IsInstanceValid(fb.Node)) continue;
            float lt = t - fb.Delay;
            if (lt < 0f || lt >= fb.Duration) { fb.Node.Visible = false; continue; }
            fb.Node.Visible = true;
            float u = lt / fb.Duration;
            float ease = 1f - MathF.Pow(1f - u, 2.3f);
            fb.Node.Position = fb.StartOffset.Lerp(fb.EndOffset, ease);
            fb.Node.Scale = Vector3.One * Mathf.Lerp(fb.StartScale, fb.EndScale, ease);
            float fadeIn = Math.Clamp(u / 0.08f, 0f, 1f);
            float fadeOut = MathF.Pow(Math.Clamp((1f - u) / 0.42f, 0f, 1f), 1.35f);
            float heat = MathF.Pow(Math.Clamp(1f - u * 1.15f, 0f, 1f), 1.2f);
            fb.Node.SetInstanceShaderParameter("progress", u);
            fb.Node.SetInstanceShaderParameter("heat", heat);
            fb.Node.SetInstanceShaderParameter("alpha_mul", fb.PeakAlpha * fadeIn * fadeOut);
            fb.Node.SetInstanceShaderParameter("spin_rad", fb.BaseSpin + lt * fb.SpinSpeed);
        }

        // 6) Volumetric dark smoke clouds
        foreach (ExplosionBillboards sm in exp.Smokes)
        {
            if (!IsInstanceValid(sm.Node)) continue;
            float lt = t - sm.Delay;
            if (lt < 0f || lt >= sm.Duration) { sm.Node.Visible = false; continue; }
            sm.Node.Visible = true;
            float u = lt / sm.Duration;
            float ease = 1f - MathF.Pow(1f - u, 2.0f);
            sm.Node.Position = sm.StartOffset.Lerp(sm.EndOffset, ease);
            sm.Node.Scale = Vector3.One * Mathf.Lerp(sm.StartScale, sm.EndScale, ease);
            float fadeIn = Math.Clamp(u / 0.14f, 0f, 1f);
            float fadeOut = MathF.Pow(Math.Clamp((1f - u) / 0.55f, 0f, 1f), 1.45f);
            float fireLit = MathF.Pow(Math.Clamp(1f - t / 0.72f, 0f, 1f), 1.6f);
            sm.Node.SetInstanceShaderParameter("progress", u);
            sm.Node.SetInstanceShaderParameter("alpha_mul", sm.PeakAlpha * fadeIn * fadeOut);
            sm.Node.SetInstanceShaderParameter("fire_lit", fireLit);
            sm.Node.SetInstanceShaderParameter("spin_rad", sm.BaseSpin + lt * sm.SpinSpeed);
        }

        // 7) Ballistic debris & spark streaks
        const float Gravity = -14.5f;
        Vector3 camRight = new(MathF.Cos(_yaw), 0f, -MathF.Sin(_yaw));
        Vector3 camUp = new(-MathF.Sin(_yaw) * MathF.Sin((float)CameraPitch), MathF.Cos((float)CameraPitch), -MathF.Cos(_yaw) * MathF.Sin((float)CameraPitch));
        foreach (ExplosionDebrisParticle p in exp.Particles)
        {
            if (!IsInstanceValid(p.Node)) continue;
            if (t >= p.Lifetime) { p.Node.Visible = false; continue; }
            p.Node.Visible = true;
            Vector3 vel = p.Velocity;
            vel.Y += (p.IsSpark ? Gravity * 0.85f : Gravity) * dt;
            Vector3 pos = p.Position + vel * dt;
            if (pos.Y < 0.12f)
            {
                pos.Y = 0.12f;
                vel.Y = MathF.Abs(vel.Y) * 0.28f;
                vel.X *= 0.58f;
                vel.Z *= 0.58f;
            }
            p.Position = pos;
            p.Velocity = vel;
            p.Spin += p.SpinSpeed * dt;
            float u = t / p.Lifetime;
            float fade = Math.Clamp((1f - u) / 0.35f, 0f, 1f);
            p.Node.Position = pos;
            if (p.IsSpark)
            {
                // Align the single vertical spark streak cleanly with its screen-projected flight vector
                float vx = vel.Dot(camRight);
                float vy = vel.Dot(camUp);
                float screenAngle = MathF.Atan2(vx, vy);
                p.Node.Scale = new Vector3(p.Scale * 0.16f, p.Scale * 1.45f, 1f);
                p.Node.SetInstanceShaderParameter("intensity", 3.2f * fade);
                p.Node.SetInstanceShaderParameter("spin_rad", screenAngle);
            }
            else
            {
                p.Node.Scale = Vector3.One * p.Scale * Mathf.Lerp(0.85f, 1.15f, Math.Clamp(u * 2.5f, 0f, 1f));
                p.Node.SetInstanceShaderParameter("alpha_mul", fade);
                p.Node.SetInstanceShaderParameter("fire_lit", Math.Clamp(1f - t / 0.45f, 0f, 1f));
                p.Node.SetInstanceShaderParameter("spin_rad", p.Spin);
            }
        }
    }
}
