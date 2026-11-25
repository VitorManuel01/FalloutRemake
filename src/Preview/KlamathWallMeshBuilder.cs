using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// 2K-4K Remake Grade procedural architectural wall &amp; anti-tiled roof mesh builder for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Features:
/// - Deep monumental Art-Deco facade relief (8.2cm stepped pilasters, dark coffer soffits, 8.8cm overhanging cornices, zero horizontal lines)
/// - Full-depth open window voids for 22cm-recessed broken-glass <c>KitV2</c> casements
/// - 100% sinusoidal corrugated &amp; bolted scrap-patch sheet-metal shacks (eliminating flat cement-like walls on Vic's Shack &amp; Dunton's Shed)
/// - Scalloped uneven corrugated shack eaves + overlapped 3D rusty roof patch sheets
/// - Dual-scale rotated stochastic UV roof shader eliminating perceptible texture tiling + 4 asymmetric blast-parapet silhouettes.
/// </summary>
public partial class TemplePreview
{
    private const string KlamathWallTexDir = "res://Assets/Klamath/Downtown/Textures/";

    private const string KlamathRoofAntiTileShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 albedo_tint : source_color = vec4(1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_tex : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float uv_world_scale = 0.38;
uniform float normal_strength = 1.0;
uniform float roughness_scale = 0.92;
uniform float metallic_scale = 0.0;
uniform float specular_val = 0.20;

varying vec3 v_world_pos;

float roofHash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float roofNoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(roofHash(i), roofHash(i + vec2(1.0, 0.0)), f.x),
        mix(roofHash(i + vec2(0.0, 1.0)), roofHash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    // Stochastic per-sheet UV phase jitter + multi-scale world-space tar/soot/bleach modulation -> ZERO perceptible tiling!
    vec2 wp = v_world_pos.xz;
    vec2 sheet_cell = floor(wp * vec2(0.42, 0.24));
    float sheet_rnd = roofHash(sheet_cell);
    float sheet_rnd2 = roofHash(sheet_cell + vec2(17.3, 9.1));

    vec2 uv1 = wp * uv_world_scale + vec2(0.0, sheet_rnd * 0.73);
    vec2 uv2 = wp * (uv_world_scale * 0.57) + vec2(3.71 + sheet_rnd2 * 0.41, 7.13);

    float n_low = roofNoise(wp * 0.075);
    float n_mid = roofNoise(wp * 0.21 + vec2(5.2, 1.9));
    float n_detail = roofNoise(wp * 0.65 + vec2(2.4, 8.8));
    float blend = smoothstep(0.28, 0.72, n_low * 0.60 + n_mid * 0.40);

    vec3 alb1 = texture(albedo_tex, uv1).rgb;
    vec3 alb2 = texture(albedo_tex, uv2).rgb;
    vec3 orm1 = texture(orm_tex, uv1).rgb;
    vec3 orm2 = texture(orm_tex, uv2).rgb;
    vec3 nrm1 = texture(normal_tex, uv1).rgb;
    vec3 nrm2 = texture(normal_tex, uv2).rgb;

    vec3 col = mix(alb1, alb2, blend * 0.62) * albedo_tint.rgb;
    // Per-sheet weathered age variation + localized bitumen tar patches & rainwater soot ponding
    col *= mix(0.87, 1.13, sheet_rnd * 0.45 + n_low * 0.55);
    float tar_patch = smoothstep(0.56, 0.80, roofNoise(wp * 0.16 + vec2(11.3, 4.7)) * 0.75 + n_detail * 0.25);
    col = mix(col, vec3(0.075, 0.068, 0.062), tar_patch * 0.52);

    ALBEDO = col;
    NORMAL_MAP = normalize(mix(nrm1 * 2.0 - 1.0, nrm2 * 2.0 - 1.0, blend * 0.55) * mix(1.0, 0.45, tar_patch)) * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = normal_strength;

    vec3 orm = mix(orm1, orm2, blend * 0.55);
    AO = orm.r * mix(1.0, 0.76, tar_patch);
    AO_LIGHT_AFFECT = 0.60;
    ROUGHNESS = clamp(orm.g * roughness_scale + tar_patch * 0.05, 0.80, 0.99);
    METALLIC = orm.b * metallic_scale * (1.0 - tar_patch * 0.8);
    SPECULAR = specular_val;
}
";

    private Shader? _klamathRoofAntiTileShader;

    private enum KlamathMatSlot : byte
    {
        DarkArtDeco = 0,
        RedBrick = 1,
        InteriorPlaster = 2,
        ShackCorrugated = 3,
        ShackMetal = 4,
        Cinderblock = 5,
        WallCap = 6,
        TrimDark = 7,
        TrimBrickStone = 8,
        TrimInteriorCap = 9,
        TrimInteriorBase = 10,
        CavityShadow = 11,
        BronzeAccent = 12,
        ShackWood = 13,
        RustyRebar = 14
    }

    private sealed class WallMeshAccum
    {
        private readonly SurfaceTool _st = new();
        private bool _hasVerts;

        public WallMeshAccum() => _st.Begin(Mesh.PrimitiveType.Triangles);

        public bool HasGeometry => _hasVerts;

        public void AddQuad(
            Vector3 p00, Vector3 p10, Vector3 p11, Vector3 p01,
            Vector2 uv00, Vector2 uv10, Vector2 uv11, Vector2 uv01,
            Vector3 normal)
        {
            AddQuadSmooth(p00, p10, p11, p01, uv00, uv10, uv11, uv01, normal, normal, normal, normal);
        }

        public void AddQuadSmooth(
            Vector3 p00, Vector3 p10, Vector3 p11, Vector3 p01,
            Vector2 uv00, Vector2 uv10, Vector2 uv11, Vector2 uv01,
            Vector3 n00, Vector3 n10, Vector3 n11, Vector3 n01)
        {
            Vector3 avgN = (n00 + n10 + n11 + n01).Normalized();
            if (avgN.LengthSquared() < 0.001f) avgN = Vector3.Up;
            Vector3 cross = (p10 - p00).Cross(p11 - p00);
            bool cw = cross.Dot(avgN) < 0f;
            _hasVerts = true;
            if (cw)
            {
                EmitVert(p00, uv00, n00); EmitVert(p10, uv10, n10); EmitVert(p11, uv11, n11);
                EmitVert(p00, uv00, n00); EmitVert(p11, uv11, n11); EmitVert(p01, uv01, n01);
            }
            else
            {
                EmitVert(p00, uv00, n00); EmitVert(p11, uv11, n11); EmitVert(p10, uv10, n10);
                EmitVert(p00, uv00, n00); EmitVert(p01, uv01, n01); EmitVert(p11, uv11, n11);
            }
        }

        public void AddBox(
            float x0, float x1, float y0, float y1, float z0, float z1,
            float uvScale = 2.2f,
            bool emitTop = true,
            bool emitBottom = false,
            bool emitNegX = true,
            bool emitPosX = true,
            bool emitNegZ = true,
            bool emitPosZ = true)
        {
            if (x1 <= x0 + 0.0005f || y1 <= y0 + 0.0005f || z1 <= z0 + 0.0005f) return;
            float inv = 1f / uvScale;
            float vy0 = 1f - y0 * inv, vy1 = 1f - y1 * inv;

            if (emitPosZ)
                AddQuad(
                    new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1),
                    new(x0 * inv, vy0), new(x1 * inv, vy0), new(x1 * inv, vy1), new(x0 * inv, vy1),
                    Vector3.Back);
            if (emitNegZ)
                AddQuad(
                    new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0),
                    new(x1 * inv, vy0), new(x0 * inv, vy0), new(x0 * inv, vy1), new(x1 * inv, vy1),
                    Vector3.Forward);
            if (emitPosX)
                AddQuad(
                    new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1),
                    new(z1 * inv, vy0), new(z0 * inv, vy0), new(z0 * inv, vy1), new(z1 * inv, vy1),
                    Vector3.Right);
            if (emitNegX)
                AddQuad(
                    new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0),
                    new(z0 * inv, vy0), new(z1 * inv, vy0), new(z1 * inv, vy1), new(z0 * inv, vy1),
                    Vector3.Left);
            if (emitTop)
                AddQuad(
                    new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z1), new(x0, y1, z1),
                    new(x0 * inv, z0 * inv), new(x1 * inv, z0 * inv), new(x1 * inv, z1 * inv), new(x0 * inv, z1 * inv),
                    Vector3.Up);
            if (emitBottom)
                AddQuad(
                    new(x0, y0, z1), new(x1, y0, z1), new(x1, y0, z0), new(x0, y0, z0),
                    new(x0 * inv, z1 * inv), new(x1 * inv, z1 * inv), new(x1 * inv, z0 * inv), new(x0 * inv, z0 * inv),
                    Vector3.Down);
        }

        public void AddChamferedBox(
            float x0, float x1, float y0, float y1, float z0, float z1,
            float bevel = 0.018f,
            float uvScale = 1.6f,
            bool emitBottom = false)
        {
            float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
            if (dx <= 0.002f || dy <= 0.002f || dz <= 0.002f) return;
            float b = MathF.Min(bevel, MathF.Min(dx, MathF.Min(dy, dz)) * 0.32f);
            if (b < 0.003f)
            {
                AddBox(x0, x1, y0, y1, z0, z1, uvScale, emitTop: true, emitBottom: emitBottom);
                return;
            }

            float ix0 = x0 + b, ix1 = x1 - b;
            float iy1 = y1 - b;
            float iz0 = z0 + b, iz1 = z1 - b;
            float inv = 1f / uvScale;
            float vy0 = 1f - y0 * inv, vy1 = 1f - iy1 * inv, vTop = 1f - y1 * inv;

            AddQuad(new(ix0, y0, z1), new(ix1, y0, z1), new(ix1, iy1, z1), new(ix0, iy1, z1),
                new(ix0 * inv, vy0), new(ix1 * inv, vy0), new(ix1 * inv, vy1), new(ix0 * inv, vy1), Vector3.Back);
            AddQuad(new(ix1, y0, z0), new(ix0, y0, z0), new(ix0, iy1, z0), new(ix1, iy1, z0),
                new(ix1 * inv, vy0), new(ix0 * inv, vy0), new(ix0 * inv, vy1), new(ix1 * inv, vy1), Vector3.Forward);
            AddQuad(new(x1, y0, iz1), new(x1, y0, iz0), new(x1, iy1, iz0), new(x1, iy1, iz1),
                new(iz1 * inv, vy0), new(iz0 * inv, vy0), new(iz0 * inv, vy1), new(iz1 * inv, vy1), Vector3.Right);
            AddQuad(new(x0, y0, iz0), new(x0, y0, iz1), new(x0, iy1, iz1), new(x0, iy1, iz0),
                new(iz0 * inv, vy0), new(iz1 * inv, vy0), new(iz1 * inv, vy1), new(iz0 * inv, vy1), Vector3.Left);

            const float s = 0.70710678f;
            AddQuad(new(ix1, y0, z1), new(x1, y0, iz1), new(x1, iy1, iz1), new(ix1, iy1, z1),
                new(ix1 * inv, vy0), new((ix1 + b) * inv, vy0), new((ix1 + b) * inv, vy1), new(ix1 * inv, vy1), new(s, 0f, s));
            AddQuad(new(x1, y0, iz0), new(ix1, y0, z0), new(ix1, iy1, z0), new(x1, iy1, iz0),
                new(iz0 * inv, vy0), new((iz0 - b) * inv, vy0), new((iz0 - b) * inv, vy1), new(iz0 * inv, vy1), new(s, 0f, -s));
            AddQuad(new(ix0, y0, z0), new(x0, y0, iz0), new(x0, iy1, iz0), new(ix0, iy1, z0),
                new(ix0 * inv, vy0), new((ix0 - b) * inv, vy0), new((ix0 - b) * inv, vy1), new(ix0 * inv, vy1), new(-s, 0f, -s));
            AddQuad(new(x0, y0, iz1), new(ix0, y0, z1), new(ix0, iy1, z1), new(x0, iy1, z1),
                new(iz1 * inv, vy0), new((iz1 + b) * inv, vy0), new((iz1 + b) * inv, vy1), new(iz1 * inv, vy1), new(-s, 0f, s));

            AddQuad(new(ix0, y1, iz0), new(ix1, y1, iz0), new(ix1, y1, iz1), new(ix0, y1, iz1),
                new(ix0 * inv, iz0 * inv), new(ix1 * inv, iz0 * inv), new(ix1 * inv, iz1 * inv), new(ix0 * inv, iz1 * inv), Vector3.Up);
            AddQuad(new(ix0, iy1, z1), new(ix1, iy1, z1), new(ix1, y1, iz1), new(ix0, y1, iz1),
                new(ix0 * inv, vy1), new(ix1 * inv, vy1), new(ix1 * inv, vTop), new(ix0 * inv, vTop), new(0f, s, s));
            AddQuad(new(ix1, iy1, z0), new(ix0, iy1, z0), new(ix0, y1, iz0), new(ix1, y1, iz0),
                new(ix1 * inv, vy1), new(ix0 * inv, vy1), new(ix0 * inv, vTop), new(ix1 * inv, vTop), new(0f, s, -s));
            AddQuad(new(x1, iy1, iz1), new(x1, iy1, iz0), new(ix1, y1, iz0), new(ix1, y1, iz1),
                new(iz1 * inv, vy1), new(iz0 * inv, vy1), new(iz0 * inv, vTop), new(iz1 * inv, vTop), new(s, s, 0f));
            AddQuad(new(x0, iy1, iz0), new(x0, iy1, iz1), new(ix0, y1, iz1), new(ix0, y1, iz0),
                new(iz0 * inv, vy1), new(iz1 * inv, vy1), new(iz1 * inv, vTop), new(iz0 * inv, vTop), new(-s, s, 0f));

            const float c3 = 0.57735027f;
            AddTri(new(ix1, iy1, z1), new(x1, iy1, iz1), new(ix1, y1, iz1), new(c3, c3, c3), inv);
            AddTri(new(x1, iy1, iz0), new(ix1, iy1, z0), new(ix1, y1, iz0), new(c3, c3, -c3), inv);
            AddTri(new(ix0, iy1, z0), new(x0, iy1, iz0), new(ix0, y1, iz0), new(-c3, c3, -c3), inv);
            AddTri(new(x0, iy1, iz1), new(ix0, iy1, z1), new(ix0, y1, iz1), new(-c3, c3, c3), inv);

            if (emitBottom)
                AddQuad(new(x0, y0, z1), new(x1, y0, z1), new(x1, y0, z0), new(x0, y0, z0),
                    new(x0 * inv, z1 * inv), new(x1 * inv, z1 * inv), new(x1 * inv, z0 * inv), new(x0 * inv, z0 * inv), Vector3.Down);
        }

        private void AddTri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, float inv)
        {
            Vector3 n = normal.Normalized();
            Vector3 cross = (b - a).Cross(c - a);
            _hasVerts = true;
            Vector2 uva = new(a.X * inv, 1f - a.Y * inv);
            Vector2 uvb = new(b.X * inv, 1f - b.Y * inv);
            Vector2 uvc = new(c.X * inv, 1f - c.Y * inv);
            if (cross.Dot(n) < 0f)
            {
                EmitVert(a, uva, n); EmitVert(b, uvb, n); EmitVert(c, uvc, n);
            }
            else
            {
                EmitVert(a, uva, n); EmitVert(c, uvc, n); EmitVert(b, uvb, n);
            }
        }

        public void AddSinusoidalCorrugatedWall(
            bool axisX, float perp, float a0, float a1, float y0, float y1,
            float halfThick = 0.013f, float waveAmp = 0.025f, float wavePitch = 0.15f, float uvScale = 2.3f, float uvPhase = 0f)
        {
            float span = a1 - a0;
            if (span < 0.012f || y1 - y0 < 0.012f) return;
            int steps = Math.Max(2, (int)MathF.Ceiling(span / 0.034f));
            float da = span / steps;
            float k = MathF.Tau / wavePitch;
            float inv = 1f / uvScale;
            float vy0 = 1f - y0 * inv + uvPhase, vy1 = 1f - y1 * inv + uvPhase;

            for (int i = 0; i < steps; i++)
            {
                float u0 = a0 + i * da;
                float u1 = u0 + da;
                float w0 = waveAmp * MathF.Sin(u0 * k);
                float w1 = waveAmp * MathF.Sin(u1 * k);
                float dw0 = waveAmp * k * MathF.Cos(u0 * k);
                float dw1 = waveAmp * k * MathF.Cos(u1 * k);

                if (axisX)
                {
                    Vector3 nPos0 = new Vector3(-dw0, 0f, 1f).Normalized();
                    Vector3 nPos1 = new Vector3(-dw1, 0f, 1f).Normalized();
                    float zPos0 = perp + w0 + halfThick, zPos1 = perp + w1 + halfThick;
                    float zNeg0 = perp + w0 - halfThick, zNeg1 = perp + w1 - halfThick;

                    AddQuadSmooth(
                        new(u0, y0, zPos0), new(u1, y0, zPos1), new(u1, y1, zPos1), new(u0, y1, zPos0),
                        new((u0 + uvPhase) * inv, vy0), new((u1 + uvPhase) * inv, vy0), new((u1 + uvPhase) * inv, vy1), new((u0 + uvPhase) * inv, vy1),
                        nPos0, nPos1, nPos1, nPos0);
                    AddQuadSmooth(
                        new(u1, y0, zNeg1), new(u0, y0, zNeg0), new(u0, y1, zNeg0), new(u1, y1, zNeg1),
                        new((u1 + uvPhase) * inv, vy0), new((u0 + uvPhase) * inv, vy0), new((u0 + uvPhase) * inv, vy1), new((u1 + uvPhase) * inv, vy1),
                        -nPos1, -nPos0, -nPos0, -nPos1);
                    AddQuad(
                        new(u0, y1, zNeg0), new(u1, y1, zNeg1), new(u1, y1, zPos1), new(u0, y1, zPos0),
                        new(u0 * inv, zNeg0 * inv), new(u1 * inv, zNeg1 * inv), new(u1 * inv, zPos1 * inv), new(u0 * inv, zPos0 * inv),
                        Vector3.Up);
                }
                else
                {
                    Vector3 nPos0 = new Vector3(1f, 0f, -dw0).Normalized();
                    Vector3 nPos1 = new Vector3(1f, 0f, -dw1).Normalized();
                    float xPos0 = perp + w0 + halfThick, xPos1 = perp + w1 + halfThick;
                    float xNeg0 = perp + w0 - halfThick, xNeg1 = perp + w1 - halfThick;

                    AddQuadSmooth(
                        new(xPos1, y0, u1), new(xPos0, y0, u0), new(xPos0, y1, u0), new(xPos1, y1, u1),
                        new((u1 + uvPhase) * inv, vy0), new((u0 + uvPhase) * inv, vy0), new((u0 + uvPhase) * inv, vy1), new((u1 + uvPhase) * inv, vy1),
                        nPos1, nPos0, nPos0, nPos1);
                    AddQuadSmooth(
                        new(xNeg0, y0, u0), new(xNeg1, y0, u1), new(xNeg1, y1, u1), new(xNeg0, y1, u0),
                        new((u0 + uvPhase) * inv, vy0), new((u1 + uvPhase) * inv, vy0), new((u1 + uvPhase) * inv, vy1), new((u0 + uvPhase) * inv, vy1),
                        -nPos0, -nPos1, -nPos1, -nPos0);
                    AddQuad(
                        new(xNeg0, y1, u0), new(xPos0, y1, u0), new(xPos1, y1, u1), new(xNeg1, y1, u1),
                        new(xNeg0 * inv, u0 * inv), new(xPos0 * inv, u0 * inv), new(xPos1 * inv, u1 * inv), new(xNeg1 * inv, u1 * inv),
                        Vector3.Up);
                }
            }
        }

        public void AddSinusoidalCorrugatedRoof(
            float x0, float x1, float z0, float z1, float baseY,
            bool emitNegX, bool emitPosX, bool emitNegZ, bool emitPosZ,
            float sheetThick = 0.024f, float waveAmp = 0.024f, float wavePitch = 0.165f, float uvScale = 2.4f, float uvOffset = 0f)
        {
            if (x1 - x0 < 0.02f || z1 - z0 < 0.02f) return;
            int steps = Math.Max(3, (int)MathF.Ceiling((x1 - x0) / 0.040f));
            float dx = (x1 - x0) / steps;
            float k = MathF.Tau / wavePitch;
            float inv = 1f / uvScale;

            for (int i = 0; i < steps; i++)
            {
                float u0 = x0 + i * dx;
                float u1 = u0 + dx;
                float yt0 = baseY + sheetThick + waveAmp * (1f + MathF.Sin(u0 * k));
                float yt1 = baseY + sheetThick + waveAmp * (1f + MathF.Sin(u1 * k));
                float yb0 = yt0 - sheetThick;
                float yb1 = yt1 - sheetThick;
                float dw0 = waveAmp * k * MathF.Cos(u0 * k);
                float dw1 = waveAmp * k * MathF.Cos(u1 * k);

                Vector3 nTop0 = new Vector3(-dw0, 1f, 0f).Normalized();
                Vector3 nTop1 = new Vector3(-dw1, 1f, 0f).Normalized();

                AddQuadSmooth(
                    new(u0, yt0, z0), new(u1, yt1, z0), new(u1, yt1, z1), new(u0, yt0, z1),
                    new((u0 + uvOffset) * inv, (z0 + uvOffset * 0.7f) * inv),
                    new((u1 + uvOffset) * inv, (z0 + uvOffset * 0.7f) * inv),
                    new((u1 + uvOffset) * inv, (z1 + uvOffset * 0.7f) * inv),
                    new((u0 + uvOffset) * inv, (z1 + uvOffset * 0.7f) * inv),
                    nTop0, nTop1, nTop1, nTop0);
                AddQuadSmooth(
                    new(u0, yb0, z1), new(u1, yb1, z1), new(u1, yb1, z0), new(u0, yb0, z0),
                    new(u0 * inv, z1 * inv), new(u1 * inv, z1 * inv), new(u1 * inv, z0 * inv), new(u0 * inv, z0 * inv),
                    -nTop0, -nTop1, -nTop1, -nTop0);

                if (emitPosZ)
                    AddQuad(new(u0, yb0, z1), new(u1, yb1, z1), new(u1, yt1, z1), new(u0, yt0, z1),
                        new(u0 * inv, 0f), new(u1 * inv, 0f), new(u1 * inv, 0.04f), new(u0 * inv, 0.04f), Vector3.Back);
                if (emitNegZ)
                    AddQuad(new(u1, yb1, z0), new(u0, yb0, z0), new(u0, yt0, z0), new(u1, yt1, z0),
                        new(u1 * inv, 0f), new(u0 * inv, 0f), new(u0 * inv, 0.04f), new(u1 * inv, 0.04f), Vector3.Forward);
            }

            if (emitNegX)
            {
                float yt = baseY + sheetThick + waveAmp * (1f + MathF.Sin(x0 * k));
                AddQuad(new(x0, yt - sheetThick, z0), new(x0, yt - sheetThick, z1), new(x0, yt, z1), new(x0, yt, z0),
                    new(z0 * inv, 0f), new(z1 * inv, 0f), new(z1 * inv, 0.04f), new(z0 * inv, 0.04f), Vector3.Left);
            }
            if (emitPosX)
            {
                float yt = baseY + sheetThick + waveAmp * (1f + MathF.Sin(x1 * k));
                AddQuad(new(x1, yt - sheetThick, z1), new(x1, yt - sheetThick, z0), new(x1, yt, z0), new(x1, yt, z1),
                    new(z1 * inv, 0f), new(z0 * inv, 0f), new(z0 * inv, 0.04f), new(z1 * inv, 0.04f), Vector3.Right);
            }
        }

        private void EmitVert(Vector3 pos, Vector2 uv, Vector3 normal)
        {
            _st.SetNormal(normal);
            _st.SetUV(uv);
            _st.AddVertex(pos);
        }

        public ArrayMesh Commit(bool generateTangents)
        {
            _st.Index();
            if (generateTangents)
                _st.GenerateTangents();
            return _st.Commit();
        }
    }

    private StandardMaterial3D LoadKlamathWallPbrMaterial(
        string prefix,
        Color tint,
        float roughnessScale,
        float metallic,
        float normalScale,
        bool useMetallicMap,
        float specular = 0.20f,
        float weatheringMode = 1f)
    {
        var mat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = tint,
            Roughness = roughnessScale,
            Metallic = metallic,
            MetallicSpecular = specular,
            NormalEnabled = true,
            NormalScale = normalScale,
            AOEnabled = true,
            AOLightAffect = 0.58f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic
        });
        if (weatheringMode > 0.1f)
            mat.SetMeta("urban_weathering", weatheringMode);

        string albedoPath = $"{KlamathWallTexDir}{prefix}_albedo.png";
        string normalPath = $"{KlamathWallTexDir}{prefix}_normal.png";
        string ormPath = $"{KlamathWallTexDir}{prefix}_orm.png";

        if (ResourceLoader.Exists(albedoPath))
            mat.AlbedoTexture = ResourceLoader.Load<Texture2D>(albedoPath);
        if (ResourceLoader.Exists(normalPath))
            mat.NormalTexture = ResourceLoader.Load<Texture2D>(normalPath);
        if (ResourceLoader.Exists(ormPath))
        {
            Texture2D orm = ResourceLoader.Load<Texture2D>(ormPath);
            mat.AOTexture = orm;
            mat.AOTextureChannel = BaseMaterial3D.TextureChannel.Red;
            mat.RoughnessTexture = orm;
            mat.RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Green;
            if (useMetallicMap && metallic > 0.001f)
            {
                mat.MetallicTexture = orm;
                mat.MetallicTextureChannel = BaseMaterial3D.TextureChannel.Blue;
            }
        }
        return mat;
    }

    private ShaderMaterial CreateKlamathAntiTiledRoofMaterial(
        string prefix,
        Color tint,
        float uvWorldScale,
        float roughnessScale,
        float metallicScale,
        float normalStrength,
        float specular = 0.18f)
    {
        _klamathRoofAntiTileShader ??= _resources.Own(new Shader { Code = KlamathRoofAntiTileShaderCode });
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _klamathRoofAntiTileShader });
        mat.SetShaderParameter("albedo_tint", tint);
        mat.SetShaderParameter("uv_world_scale", uvWorldScale);
        mat.SetShaderParameter("roughness_scale", roughnessScale);
        mat.SetShaderParameter("metallic_scale", metallicScale);
        mat.SetShaderParameter("normal_strength", normalStrength);
        mat.SetShaderParameter("specular_val", specular);

        string albedoPath = $"{KlamathWallTexDir}{prefix}_albedo.png";
        string normalPath = $"{KlamathWallTexDir}{prefix}_normal.png";
        string ormPath = $"{KlamathWallTexDir}{prefix}_orm.png";
        if (ResourceLoader.Exists(albedoPath))
            mat.SetShaderParameter("albedo_tex", ResourceLoader.Load<Texture2D>(albedoPath));
        if (ResourceLoader.Exists(normalPath))
            mat.SetShaderParameter("normal_tex", ResourceLoader.Load<Texture2D>(normalPath));
        if (ResourceLoader.Exists(ormPath))
            mat.SetShaderParameter("orm_tex", ResourceLoader.Load<Texture2D>(ormPath));
        return mat;
    }

    private Dictionary<KlamathMatSlot, StandardMaterial3D> CreateKlamathWallMaterials()
    {
        var mats = new Dictionary<KlamathMatSlot, StandardMaterial3D>
        {
            // Cool dark slate-charcoal pre-war basalt/concrete (ZERO horizontal lines, crisp aggregate normal!)
            [KlamathMatSlot.DarkArtDeco] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.90f, 0.93f, 0.97f), roughnessScale: 0.95f, metallic: 0.0f, normalScale: 1.05f, useMetallicMap: false, specular: 0.18f),
            [KlamathMatSlot.RedBrick] = LoadKlamathWallPbrMaterial(
                "KlaWall_RedBrick", new Color(0.84f, 0.80f, 0.77f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 1.15f, useMetallicMap: false, specular: 0.16f),
            [KlamathMatSlot.InteriorPlaster] = LoadKlamathWallPbrMaterial(
                "KlaWall_InteriorPlaster", new Color(0.86f, 0.88f, 0.91f), roughnessScale: 0.97f, metallic: 0.0f, normalScale: 1.08f, useMetallicMap: false, specular: 0.12f, weatheringMode: 2f),
            // True metallic galvanized zinc vs matte flaky rust!
            [KlamathMatSlot.ShackCorrugated] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackCorrugated", new Color(0.95f, 0.93f, 0.91f), roughnessScale: 0.92f, metallic: 0.82f, normalScale: 1.10f, useMetallicMap: true, specular: 0.42f),
            [KlamathMatSlot.ShackMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackMetal", new Color(0.95f, 0.92f, 0.88f), roughnessScale: 0.92f, metallic: 0.78f, normalScale: 1.10f, useMetallicMap: true, specular: 0.40f),
            [KlamathMatSlot.Cinderblock] = LoadKlamathWallPbrMaterial(
                "KlaWall_Cinderblock", new Color(0.88f, 0.88f, 0.90f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.90f, useMetallicMap: false, specular: 0.16f),

            [KlamathMatSlot.WallCap] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.96f, 0.98f, 1.02f), roughnessScale: 0.94f, metallic: 0.0f, normalScale: 0.80f, useMetallicMap: false, specular: 0.18f, weatheringMode: 0f),
            [KlamathMatSlot.TrimDark] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(1.16f, 1.18f, 1.22f), roughnessScale: 0.90f, metallic: 0.0f, normalScale: 0.85f, useMetallicMap: false, specular: 0.24f),
            [KlamathMatSlot.TrimBrickStone] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(1.04f, 1.02f, 1.02f), roughnessScale: 0.93f, metallic: 0.0f, normalScale: 0.88f, useMetallicMap: false, specular: 0.20f),
            [KlamathMatSlot.TrimInteriorCap] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(1.10f, 1.13f, 1.17f), roughnessScale: 0.92f, metallic: 0.0f, normalScale: 0.78f, useMetallicMap: false, specular: 0.20f, weatheringMode: 0f),
            [KlamathMatSlot.TrimInteriorBase] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.068f, 0.065f, 0.063f),
                Roughness = 0.95f,
                Metallic = 0.0f,
                MetallicSpecular = 0.12f
            }),
            [KlamathMatSlot.CavityShadow] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.035f, 0.038f, 0.042f),
                Roughness = 0.98f,
                Metallic = 0.0f,
                MetallicSpecular = 0.08f
            }),
            [KlamathMatSlot.BronzeAccent] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.46f, 0.31f, 0.16f),
                Roughness = 0.44f,
                Metallic = 0.78f,
                MetallicSpecular = 0.60f
            }),
            [KlamathMatSlot.ShackWood] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.28f, 0.185f, 0.12f),
                Roughness = 0.94f,
                Metallic = 0.0f,
                MetallicSpecular = 0.12f
            }),
            [KlamathMatSlot.RustyRebar] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.20f, 0.105f, 0.068f),
                Roughness = 0.84f,
                Metallic = 0.36f,
                MetallicSpecular = 0.30f
            })
        };
        return mats;
    }

    private static KlamathMatSlot StyleToMatSlot(KlamathWallStyle style) => style switch
    {
        KlamathWallStyle.RedBrick => KlamathMatSlot.RedBrick,
        KlamathWallStyle.InteriorPlaster => KlamathMatSlot.InteriorPlaster,
        KlamathWallStyle.ShackCorrugated => KlamathMatSlot.ShackCorrugated,
        KlamathWallStyle.ShackMetal => KlamathMatSlot.ShackMetal,
        KlamathWallStyle.Cinderblock => KlamathMatSlot.Cinderblock,
        _ => KlamathMatSlot.DarkArtDeco
    };

    private static float StyleUvScale(KlamathWallStyle style) => style switch
    {
        KlamathWallStyle.RedBrick => 1.70f,
        KlamathWallStyle.InteriorPlaster => 2.5f,
        KlamathWallStyle.Cinderblock => 1.8f,
        KlamathWallStyle.ShackCorrugated => 2.3f,
        KlamathWallStyle.ShackMetal => 2.3f,
        _ => 2.35f
    };

    private static bool IsShackStyle(KlamathWallStyle s) =>
        s is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    private static bool IsDoorOpeningKind(KlamathOpeningKind k) =>
        k is KlamathOpeningKind.Door or KlamathOpeningKind.ArtDecoDoor or KlamathOpeningKind.VicBulkheadDoor;

    private static uint HashU32(int seed)
    {
        uint x = (uint)seed * 747796405u + 2891336453u;
        x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (x >> 22) ^ x;
    }

    private void BuildKlamathWallMeshes(Node3D parent, KlamathWallPlan plan)
    {
        Dictionary<KlamathMatSlot, StandardMaterial3D> materials = CreateKlamathWallMaterials();
        var accums = new Dictionary<KlamathMatSlot, WallMeshAccum>();
        foreach (KlamathMatSlot slot in materials.Keys)
            accums[slot] = new WallMeshAccum();

        foreach (KlamathWallRun run in plan.Runs)
            EmitWallRunGeometry(run, accums);

        foreach (KlamathCornerJoint corner in plan.Corners)
            EmitCornerJointGeometry(corner, accums);

        foreach (var (slot, accum) in accums)
        {
            if (!accum.HasGeometry) continue;
            bool hasNormalMap = slot <= KlamathMatSlot.TrimInteriorCap;
            ArrayMesh mesh = _worldResources.Own(accum.Commit(generateTangents: hasNormalMap));
            var mi = new MeshInstance3D
            {
                Name = $"KlaWalls_{slot}",
                Mesh = mesh,
                MaterialOverride = materials[slot],
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            ApplyWallCutoutToMesh(mi);
            parent.AddChild(mi);
        }
    }

    private static void EmitWallRunGeometry(KlamathWallRun run, Dictionary<KlamathMatSlot, WallMeshAccum> accums)
    {
        float from = (float)run.From;
        float to = (float)run.To;
        if (to - from < 0.05f) return;

        float perp = (float)run.Perp;
        float ht = (float)(run.Thickness * 0.5);
        float h = (float)run.Height;
        bool axisX = run.Axis == WallAxis.X;

        KlamathMatSlot negSlot = StyleToMatSlot(run.NegFaceStyle);
        KlamathMatSlot posSlot = StyleToMatSlot(run.PosFaceStyle);
        float negUv = StyleUvScale(run.NegFaceStyle);
        float posUv = StyleUvScale(run.PosFaceStyle);
        bool isShack = IsShackStyle(run.NegFaceStyle) || IsShackStyle(run.PosFaceStyle);
        KlamathMatSlot capSlot = isShack ? negSlot : KlamathMatSlot.WallCap;
        KlamathMatSlot jambSlot = isShack ? KlamathMatSlot.ShackWood : KlamathMatSlot.TrimDark;

        void EmitChamferedLocal(KlamathMatSlot slot, float a0, float a1, float y0, float y1, float p0, float p1, float bevel = 0.016f, float uvScale = 1.6f, bool emitBottom = false)
        {
            if (a1 - a0 < 0.003f || y1 - y0 < 0.003f || p1 - p0 < 0.003f) return;
            if (axisX)
                accums[slot].AddChamferedBox(a0, a1, y0, y1, perp + p0, perp + p1, bevel, uvScale, emitBottom);
            else
                accums[slot].AddChamferedBox(perp + p0, perp + p1, y0, y1, a0, a1, bevel, uvScale, emitBottom);
        }

        void EmitDualWallSlab(
            float a0, float a1, float y0, float y1,
            bool emitTop, bool emitBottom, bool emitStartCap, bool emitEndCap)
        {
            if (a1 - a0 < 0.005f || y1 - y0 < 0.005f) return;

            // ALL shack walls (BOTH ShackCorrugated AND ShackMetal!) render as thin 3D mismatched corrugated & scrap sheet metal!
            // Eliminates 100% of flat cement-like box walls on Vic's Shack, Dunton's Shed, and Outhouses!
            if (isShack)
            {
                const float sheetPanelW = 1.15f;
                int panels = Math.Max(1, (int)MathF.Round((a1 - a0) / sheetPanelW));
                float pw = (a1 - a0) / panels;
                for (int p = 0; p < panels; p++)
                {
                    float pa0 = a0 + p * pw;
                    float pa1 = pa0 + pw;
                    uint ph = HashU32((int)MathF.Round((pa0 + perp * 3.7f) * 10f) + p * 17);
                    KlamathMatSlot sheetSlot = (ph % 3u) == 0u ? KlamathMatSlot.ShackMetal : KlamathMatSlot.ShackCorrugated;
                    float uvShift = ((ph >> 4) & 31u) * 0.13f;
                    float amp = 0.021f + ((ph >> 9) & 3u) * 0.003f;
                    accums[sheetSlot].AddSinusoidalCorrugatedWall(axisX, perp, pa0, pa1, y0, y1, waveAmp: amp, uvScale: negUv, uvPhase: uvShift);

                    // Overlapping sheet lap-seam strap between adjacent corrugated sheets
                    if (p > 0 && y1 - y0 > 1.2f)
                        EmitChamferedLocal(KlamathMatSlot.ShackMetal, pa0 - 0.022f, pa0 + 0.022f, y0, y1, -0.042f, 0.042f, bevel: 0.005f);
                }
                return;
            }

            float x0 = axisX ? a0 : perp - ht;
            float x1 = axisX ? a1 : perp + ht;
            float z0 = axisX ? perp - ht : a0;
            float z1 = axisX ? perp + ht : a1;

            if (axisX)
            {
                accums[negSlot].AddBox(x0, x1, y0, y1, z0, z1, negUv,
                    emitTop: false, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: true, emitPosZ: false);
                accums[posSlot].AddBox(x0, x1, y0, y1, z0, z1, posUv,
                    emitTop: false, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: true);
                if (emitTop)
                    accums[capSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.8f,
                        emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);
                if (emitBottom || emitStartCap || emitEndCap)
                    accums[jambSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.6f,
                        emitTop: false, emitBottom: emitBottom, emitNegX: emitStartCap, emitPosX: emitEndCap, emitNegZ: false, emitPosZ: false);
            }
            else
            {
                accums[negSlot].AddBox(x0, x1, y0, y1, z0, z1, negUv,
                    emitTop: false, emitBottom: false, emitNegX: true, emitPosX: false, emitNegZ: false, emitPosZ: false);
                accums[posSlot].AddBox(x0, x1, y0, y1, z0, z1, posUv,
                    emitTop: false, emitBottom: false, emitNegX: false, emitPosX: true, emitNegZ: false, emitPosZ: false);
                if (emitTop)
                    accums[capSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.8f,
                        emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);
                if (emitBottom || emitStartCap || emitEndCap)
                    accums[jambSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.6f,
                        emitTop: false, emitBottom: emitBottom, emitNegX: false, emitPosX: false, emitNegZ: emitStartCap, emitPosZ: emitEndCap);
            }
        }

        var solidIntervals = new List<(float A0, float A1)>();
        float cur = from;

        foreach (KlamathWallOpening op in run.Openings)
        {
            float carve0 = op.Kind == KlamathOpeningKind.VicBulkheadDoor
                ? (float)op.CenterAlong - 1.62f
                : op.Kind == KlamathOpeningKind.VicShutterHatch
                    ? (float)op.CenterAlong - 1.30f
                    : (float)(op.CenterAlong - op.Width * 0.5);
            float carve1 = op.Kind == KlamathOpeningKind.VicBulkheadDoor
                ? (float)op.CenterAlong + 1.52f
                : op.Kind == KlamathOpeningKind.VicShutterHatch
                    ? (float)op.CenterAlong + 1.30f
                    : (float)(op.CenterAlong + op.Width * 0.5);

            float o0 = MathF.Max(cur, carve0);
            float o1 = MathF.Min(to, carve1);
            if (o1 - o0 < 0.12f) continue;

            if (o0 > cur + 0.01f)
            {
                EmitDualWallSlab(cur, o0, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
                solidIntervals.Add((cur, o0));
            }

            if (op.Kind is KlamathOpeningKind.VicBulkheadDoor or KlamathOpeningKind.VicShutterHatch)
            {
                cur = o1;
                continue;
            }

            float ob = Math.Clamp((float)op.BottomY, 0f, h - 0.15f);
            float ot = Math.Clamp((float)op.TopY, ob + 0.15f, h - 0.08f);

            // Emit solid wall ONLY below sill (0..ob) and above lintel (ot..h) so windows & doorways are true full-depth hollow reveals!
            if (ob > 0.02f)
                EmitDualWallSlab(o0, o1, 0f, ob, emitTop: true, emitBottom: false, emitStartCap: false, emitEndCap: false);

            if (ot < h - 0.02f)
                EmitDualWallSlab(o0, o1, ot, h, emitTop: true, emitBottom: true, emitStartCap: false, emitEndCap: false);

            if (op.Kind == KlamathOpeningKind.Door && isShack)
            {
                float frameW = 0.048f;
                float frameOut = 0.052f;
                EmitChamferedLocal(KlamathMatSlot.ShackWood, o0, o0 + frameW, 0f, ot, -frameOut, frameOut, bevel: 0.008f);
                EmitChamferedLocal(KlamathMatSlot.ShackWood, o1 - frameW, o1, 0f, ot, -frameOut, frameOut, bevel: 0.008f);
                EmitChamferedLocal(KlamathMatSlot.ShackWood, o0 - 0.025f, o1 + 0.025f, ot - 0.038f, ot + 0.038f, -frameOut, frameOut, bevel: 0.008f, emitBottom: true);
            }

            cur = o1;
        }

        if (to > cur + 0.01f)
        {
            EmitDualWallSlab(cur, to, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
            solidIntervals.Add((cur, to));
        }

        // Shack exterior scrap-metal repair plates (matching Fallout 2 jcs3002/jds3000!) + interior-only timber framing!
        if (isShack)
        {
            if (!run.IsInteriorDivider)
            {
                float extSign = (run.PosIsInside && !run.NegIsInside) ? -1f : 1f;
                float pIn = extSign > 0f ? 0.020f : -0.056f;
                float pOut = extSign > 0f ? 0.056f : -0.020f;
                float boltIn = extSign > 0f ? 0.048f : -0.072f;
                float boltOut = extSign > 0f ? 0.072f : -0.048f;

                foreach (var (s0, s1) in solidIntervals)
                {
                    float span = s1 - s0;
                    if (span < 1.35f) continue;
                    int patchSlots = Math.Max(1, (int)MathF.Floor(span / 2.35f));
                    for (int k = 0; k < patchSlots; k++)
                    {
                        uint sh = HashU32((int)MathF.Round((s0 + perp * 5.1f) * 10f) + k * 43);
                        if ((sh % 3u) == 2u) continue;
                        float cx = s0 + (k + 0.52f) * (span / patchSlots);
                        float pw = MathF.Min(span * 0.42f, 0.78f + ((sh >> 4) & 7u) * 0.08f);
                        float py0 = (sh & 1u) == 0u ? 0.04f : 0.88f;
                        float py1 = MathF.Min(h - 0.06f, py0 + 1.05f + ((sh >> 8) & 3u) * 0.16f);
                        float patchUv = 1.45f + (sh & 3u) * 0.37f;
                        EmitChamferedLocal(KlamathMatSlot.ShackMetal, cx - pw * 0.5f, cx + pw * 0.5f, py0, py1, pIn, pOut, bevel: 0.007f, uvScale: patchUv);
                        // Corner rivets on bolted scrap-metal patch plate
                        foreach (float bx in new[] { cx - pw * 0.42f, cx + pw * 0.42f })
                            foreach (float by in new[] { py0 + 0.08f, py1 - 0.08f })
                                EmitChamferedLocal(KlamathMatSlot.RustyRebar, bx - 0.018f, bx + 0.018f, by - 0.018f, by + 0.018f, boltIn, boltOut, bevel: 0.004f);
                    }
                }
            }

            float beamIn = ht + 0.016f;
            float beamOut = ht + 0.095f;
            bool emitNegBeam = run.NegIsInside;
            bool emitPosBeam = run.PosIsInside;

            foreach (var (s0, s1) in solidIntervals)
            {
                float span = s1 - s0;
                if (span < 0.22f) continue;

                if (emitNegBeam)
                {
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, h - 0.24f, h - 0.13f, -beamOut, -beamIn, bevel: 0.010f, emitBottom: true);
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 0f, 0.09f, -beamOut, -beamIn, bevel: 0.010f);
                }
                if (emitPosBeam)
                {
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, h - 0.24f, h - 0.13f, beamIn, beamOut, bevel: 0.010f, emitBottom: true);
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 0f, 0.09f, beamIn, beamOut, bevel: 0.010f);
                }

                if (span < 0.90f) continue;
                int studs = Math.Max(1, (int)MathF.Floor(span / 1.70f));
                float step = span / (studs + 1);
                for (int k = 1; k <= studs; k++)
                {
                    float sx = s0 + k * step;
                    if (emitNegBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, sx - 0.044f, sx + 0.044f, 0.09f, h - 0.24f, -beamOut, -beamIn, bevel: 0.009f);
                    if (emitPosBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, sx - 0.044f, sx + 0.044f, 0.09f, h - 0.24f, beamIn, beamOut, bevel: 0.009f);
                }

                if (run.IsInteriorDivider && span > 1.35f)
                {
                    if (emitNegBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 1.08f, 1.17f, -beamOut, -beamIn, bevel: 0.009f, emitBottom: true);
                    if (emitPosBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 1.08f, 1.17f, beamIn, beamOut, bevel: 0.009f, emitBottom: true);
                }
            }
            return;
        }

        // 3D Interior Architectural Relief on ALL InteriorPlaster faces (both dividers & room-facing exterior walls!):
        // - Dark soot-stained 3D baseboard skirting (y = 0..0.18m)
        // - Upper shadow picture-rail reveal + continuous beveled medium-slate stone wall coping cap (eliminating black strips & T-dots!)
        // - Structural plaster piers on long interior walls (> 5.2m)
        {
            var baseSpansInt = new List<(float A0, float A1)>();
            float bCur = from;
            foreach (KlamathWallOpening op in run.Openings)
            {
                if (!IsDoorOpeningKind(op.Kind)) continue;
                float d0 = MathF.Max(bCur, (float)(op.CenterAlong - op.Width * 0.5) - 0.14f);
                float d1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5) + 0.14f);
                if (d0 > bCur + 0.06f) baseSpansInt.Add((bCur, d0));
                bCur = d1;
            }
            if (to > bCur + 0.06f) baseSpansInt.Add((bCur, to));

            void EmitInteriorFaceTrim(KlamathWallStyle faceStyle, float faceSign)
            {
                if (faceStyle != KlamathWallStyle.InteriorPlaster) return;
                float p0 = faceSign > 0f ? ht - 0.005f : -ht - 0.024f;
                float p1 = faceSign > 0f ? ht + 0.024f : -ht + 0.005f;
                foreach (var (b0, b1) in baseSpansInt)
                    EmitChamferedLocal(KlamathMatSlot.TrimInteriorBase, b0, b1, 0.00f, 0.18f, p0, p1, bevel: 0.009f);

                // Upper interior cornice shadow molding below ceiling/coping
                float c0 = faceSign > 0f ? ht - 0.005f : -ht - 0.020f;
                float c1 = faceSign > 0f ? ht + 0.020f : -ht + 0.005f;
                EmitChamferedLocal(KlamathMatSlot.TrimInteriorBase, from, to, 2.24f, 2.29f, c0, c1, bevel: 0.006f, emitBottom: true);

                // Subtle vertical structural wall piers on long room spans (> 5.2m)
                foreach (var (s0, s1) in solidIntervals)
                {
                    float span = s1 - s0;
                    if (span < 5.2f) continue;
                    int piers = Math.Max(1, (int)MathF.Floor(span / 3.8f));
                    float step = span / (piers + 1);
                    for (int k = 1; k <= piers; k++)
                    {
                        float px = s0 + k * step;
                        float pp0 = faceSign > 0f ? ht - 0.005f : -ht - 0.032f;
                        float pp1 = faceSign > 0f ? ht + 0.032f : -ht + 0.005f;
                        EmitChamferedLocal(KlamathMatSlot.InteriorPlaster, px - 0.095f, px + 0.095f, 0.18f, 2.24f, pp0, pp1, bevel: 0.012f, uvScale: 2.1f);
                    }
                }
            }

            EmitInteriorFaceTrim(run.NegFaceStyle, -1f);
            EmitInteriorFaceTrim(run.PosFaceStyle, +1f);

            if (run.IsInteriorDivider)
            {
                // Continuous beveled cool-slate stone wall coping along top of interior dividers (matches FO2 nec094..124!)
                EmitChamferedLocal(KlamathMatSlot.TrimInteriorCap, from, to, h - 0.09f, h + 0.016f, -(ht + 0.028f), ht + 0.028f, bevel: 0.015f, uvScale: 1.8f, emitBottom: true);
            }
        }

        // Deep Monumental Urban Architectural Relief:
        // - Buckner House (RedBrick): stepped stone dado + projecting water-table + multi-tone terracotta masonry + entablature + coping
        // - Dark Art-Deco: bold 7.2cm stepped plinth, 8.2cm deep twin-stepped pilasters, deep dark coffer shadow soffit, and 8.8cm overhanging cornice!
        if (!run.IsInteriorDivider)
        {
            void EmitExteriorDetailing(KlamathWallStyle faceStyle, float faceSign)
            {
                if (faceStyle is not (KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick)) return;
                bool isArtDeco = faceStyle == KlamathWallStyle.DarkArtDeco;

                void FaceBand(KlamathMatSlot mat, float a0, float a1, float y0, float y1, float depthOut, float bevel = 0.016f, bool bottom = false)
                {
                    float p0 = faceSign > 0f ? ht - 0.008f : -ht - depthOut;
                    float p1 = faceSign > 0f ? ht + depthOut : -ht + 0.008f;
                    EmitChamferedLocal(mat, a0, a1, y0, y1, p0, p1, bevel, 1.6f, bottom);
                }

                var baseSpans = new List<(float A0, float A1)>();
                float pCur = from;
                foreach (KlamathWallOpening op in run.Openings)
                {
                    if (!IsDoorOpeningKind(op.Kind)) continue;
                    float d0 = MathF.Max(pCur, (float)(op.CenterAlong - op.Width * 0.5) - 0.05f);
                    float d1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5) + 0.05f);
                    if (d0 > pCur + 0.05f) baseSpans.Add((pCur, d0));
                    pCur = d1;
                }
                if (to > pCur + 0.05f) baseSpans.Add((pCur, to));

                if (!isArtDeco)
                {
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.00f, 0.56f, 0.045f, bevel: 0.018f);
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.56f, 0.68f, 0.068f, bevel: 0.016f, bottom: true);
                    }
                    FaceBand(KlamathMatSlot.TrimBrickStone, from, to, h - 0.30f, h - 0.14f, 0.048f, bevel: 0.015f, bottom: true);
                    EmitChamferedLocal(KlamathMatSlot.TrimBrickStone, from, to, h - 0.14f, h + 0.015f, -(ht + 0.072f), ht + 0.072f, bevel: 0.018f, emitBottom: true);
                }
                else
                {
                    // Bold stepped Art-Deco plinth (7.2cm proud at base, 4.8cm water-table ledge)
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.00f, 0.32f, 0.072f, bevel: 0.020f);
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.32f, 0.40f, 0.048f, bevel: 0.014f);
                    }

                    // Deep overhanging Art-Deco frieze (+5.5cm) & crown cornice coping (+8.8cm!) casting strong facade shadow!
                    FaceBand(KlamathMatSlot.TrimDark, from, to, h - 0.24f, h - 0.12f, 0.055f, bevel: 0.015f, bottom: true);
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, from, to, h - 0.12f, h + 0.015f, -(ht + 0.088f), ht + 0.088f, bevel: 0.020f, emitBottom: true);

                    const float pitch = 0.98f;
                    foreach (var (s0, s1) in solidIntervals)
                    {
                        float span = s1 - s0;
                        if (span < 0.48f) continue;

                        // Deep recessed dark coffer soffit header at top of each sunken panel bay (matches nec003/nec014!)
                        FaceBand(KlamathMatSlot.CavityShadow, s0 + 0.03f, s1 - 0.03f, h - 0.33f, h - 0.24f, 0.026f, bevel: 0.006f, bottom: true);
                        FaceBand(KlamathMatSlot.TrimDark, s0 + 0.02f, s1 - 0.02f, h - 0.27f, h - 0.23f, 0.044f, bevel: 0.008f, bottom: true);

                        int count = Math.Max(1, (int)MathF.Floor(span / pitch));
                        float step = span / (count + 1);
                        for (int k = 1; k <= count; k++)
                        {
                            float cx = s0 + k * step;
                            if (cx - from < 0.28f || to - cx < 0.28f) continue;
                            // Deep 8.2cm twin-stepped Art-Deco vertical buttress pilaster!
                            FaceBand(KlamathMatSlot.TrimDark, cx - 0.084f, cx + 0.084f, 0.38f, h - 0.23f, 0.048f, bevel: 0.014f);
                            FaceBand(KlamathMatSlot.TrimDark, cx - 0.044f, cx + 0.044f, 0.40f, h - 0.24f, 0.082f, bevel: 0.012f);
                        }
                    }
                }
            }

            EmitExteriorDetailing(run.NegFaceStyle, -1f);
            EmitExteriorDetailing(run.PosFaceStyle, +1f);
        }
    }

    private static void EmitCornerJointGeometry(KlamathCornerJoint corner, Dictionary<KlamathMatSlot, WallMeshAccum> accums)
    {
        if (KlamathSceneryCatalog.CornerModuleAsset(corner.Kind) != null)
            return;

        float cx = (float)corner.Center.X;
        float cz = (float)corner.Center.Z;
        float hs = (float)(corner.Size * 0.5);
        float h = (float)corner.Height;

        if (corner.IsShackCorner)
        {
            accums[KlamathMatSlot.ShackWood].AddChamferedBox(cx - 0.052f, cx + 0.052f, 0f, h - 0.12f, cz - 0.052f, cz + 0.052f, bevel: 0.010f);
            accums[StyleToMatSlot(corner.Style)].AddChamferedBox(cx - 0.038f, cx + 0.038f, 0f, h, cz - 0.038f, cz + 0.038f, bevel: 0.008f);
            return;
        }

        KlamathMatSlot bodySlot = StyleToMatSlot(corner.Style);
        if (corner.Style == KlamathWallStyle.InteriorPlaster)
        {
            // Interior L/T/X corner pilaster: dark baseboard + slate plaster shaft + continuous beveled slate coping cap!
            accums[KlamathMatSlot.TrimInteriorBase].AddChamferedBox(cx - hs - 0.020f, cx + hs + 0.020f, 0f, 0.18f, cz - hs - 0.020f, cz + hs + 0.020f, bevel: 0.009f);
            accums[bodySlot].AddChamferedBox(cx - hs, cx + hs, 0f, h - 0.09f, cz - hs, cz + hs, bevel: 0.014f, uvScale: StyleUvScale(corner.Style));
            accums[KlamathMatSlot.TrimInteriorCap].AddChamferedBox(cx - hs - 0.028f, cx + hs + 0.028f, h - 0.09f, h + 0.018f, cz - hs - 0.028f, cz + hs + 0.028f, bevel: 0.015f, uvScale: 1.8f, emitBottom: true);
            return;
        }
        accums[bodySlot].AddChamferedBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, bevel: 0.016f, uvScale: StyleUvScale(corner.Style));
    }

    private void BuildKlamathFittedRoof(Node3D bldgNode, KlamathRoofCluster cluster, KlamathWallPlan wallPlan, GroundPoint origin)
    {
        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);

        bool TryFindBoundaryWall(WallAxis axis, float rawEdge, float span0, float span1, bool wantShack, out KlamathWallRun matched)
        {
            matched = null!;
            double bestDist = 1.45;
            foreach (KlamathWallRun r in wallPlan.Runs)
            {
                if (r.Axis != axis) continue;
                bool rShack = IsShackStyle(r.PosFaceStyle) || IsShackStyle(r.NegFaceStyle);
                if (rShack != wantShack) continue;
                if (!wantShack && r.IsInteriorDivider) continue;
                double ov0 = Math.Max(r.From - 0.25, span0);
                double ov1 = Math.Min(r.To + 0.25, span1);
                if (ov1 - ov0 < 0.65) continue;
                double d = Math.Abs(r.Perp - rawEdge);
                if (d < bestDist)
                {
                    bestDist = d;
                    matched = r;
                }
            }
            return matched != null;
        }

        if (cluster.Style == KlamathRoofStyle.CorrugatedShack)
        {
            var sheetAccum = new WallMeshAccum();
            var patchAccum = new WallMeshAccum();
            var woodAccum = new WallMeshAccum();
            float roofBaseY = (float)KlamathWallBuilder.ShackWallHeight - 0.015f;

            foreach (int sq in cluster.Squares)
            {
                int gz = sq / 100;
                int gx = 99 - (sq % 100);
                bool hasNegX = gx > 0 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx - 1)));
                bool hasPosX = gx + 1 < 100 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx + 1)));
                bool hasNegZ = gz > 0 && cluster.SquareSet.Contains((gz - 1) * 100 + (99 - gx));
                bool hasPosZ = gz + 1 < 100 && cluster.SquareSet.Contains((gz + 1) * 100 + (99 - gx));

                GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
                float x0 = (float)c.X - halfW, x1 = (float)c.X + halfW;
                float z0 = (float)c.Z - halfD, z1 = (float)c.Z + halfD;

                if (!hasNegX && TryFindBoundaryWall(WallAxis.Z, x0, z0, z1, true, out var wnx)) x0 = (float)wnx.Perp;
                if (!hasPosX && TryFindBoundaryWall(WallAxis.Z, x1, z0, z1, true, out var wpx)) x1 = (float)wpx.Perp;
                if (!hasNegZ && TryFindBoundaryWall(WallAxis.X, z0, x0, x1, true, out var wnz)) z0 = (float)wnz.Perp;
                if (!hasPosZ && TryFindBoundaryWall(WallAxis.X, z1, x0, x1, true, out var wpz)) z1 = (float)wpz.Perp;
                if (x1 <= x0 + 0.10f || z1 <= z0 + 0.10f) continue;

                // Split each cell along X into 2 individual ~0.86m corrugated sheets with stepped Z-course lap & scalloped ragged eaves (matching Image 3!)
                uint sqHash = HashU32(sq);
                float courseStepY = ((gz & 1) == 0) ? 0.016f : 0f;
                float ex0 = x0 - (hasNegX ? 0f : (0.17f + (sqHash & 3u) * 0.03f));
                float ex1 = x1 + (hasPosX ? 0f : (0.17f + ((sqHash >> 2) & 3u) * 0.03f));
                float midX = 0.5f * (ex0 + ex1);

                for (int strip = 0; strip < 2; strip++)
                {
                    uint stHash = HashU32(sq * 7 + strip * 31);
                    float sx0 = strip == 0 ? ex0 : midX;
                    float sx1 = strip == 0 ? midX : ex1;
                    // Ragged scalloped eave extension varying 0.15..0.32m per individual corrugated tin sheet!
                    float southEave = hasPosZ ? 0f : (0.15f + (stHash & 7u) * 0.024f);
                    float northEave = hasNegZ ? 0f : (0.15f + ((stHash >> 4) & 7u) * 0.022f);
                    float sz0 = z0 - northEave;
                    float sz1 = z1 + southEave;
                    float uvShift = ((stHash >> 8) & 31u) * 0.19f;

                    sheetAccum.AddSinusoidalCorrugatedRoof(
                        sx0, sx1, sz0, sz1, roofBaseY + courseStepY,
                        emitNegX: strip == 0 && !hasNegX,
                        emitPosX: strip == 1 && !hasPosX,
                        emitNegZ: !hasNegZ,
                        emitPosZ: !hasPosZ,
                        uvOffset: uvShift);
                }

                // 3D Overlapped Rusty Corrugated Repair Patch Sheets (~24% of cells, sitting 2.8cm proud just like Vic's roof in Image 3!)
                if ((sqHash % 4u) == 1u)
                {
                    float px0 = x0 + 0.12f, px1 = x1 - 0.08f;
                    float pz0 = z0 + 0.10f, pz1 = z1 + (hasPosZ ? -0.12f : 0.18f);
                    if (px1 - px0 > 0.4f && pz1 - pz0 > 0.4f)
                        patchAccum.AddSinusoidalCorrugatedRoof(
                            px0, px1, pz0, pz1, roofBaseY + courseStepY + 0.028f,
                            emitNegX: true, emitPosX: true, emitNegZ: true, emitPosZ: true,
                            uvOffset: 1.37f);
                }

                // Under-eave timber purlin rafters tucked cleanly along exterior edges
                if (!hasPosZ) woodAccum.AddChamferedBox(ex0 + 0.04f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, z1 - 0.08f, z1 + 0.13f, bevel: 0.008f, emitBottom: true);
                if (!hasNegZ) woodAccum.AddChamferedBox(ex0 + 0.04f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, z0 - 0.13f, z0 + 0.08f, bevel: 0.008f, emitBottom: true);
                if (!hasNegX) woodAccum.AddChamferedBox(ex0 + 0.04f, x0 + 0.08f, roofBaseY - 0.055f, roofBaseY + 0.005f, z0, z1, bevel: 0.008f, emitBottom: true);
                if (!hasPosX) woodAccum.AddChamferedBox(x1 - 0.08f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, z0, z1, bevel: 0.008f, emitBottom: true);
            }

            if (sheetAccum.HasGeometry)
            {
                StandardMaterial3D sheetMat = LoadKlamathWallPbrMaterial(
                    "KlaWall_ShackCorrugated", new Color(0.96f, 0.94f, 0.92f), roughnessScale: 0.88f, metallic: 0.78f, normalScale: 1.08f, useMetallicMap: true, specular: 0.42f, weatheringMode: 0f);
                bldgNode.AddChild(new MeshInstance3D
                {
                    Name = $"{cluster.Id}_CorrugatedSheet",
                    Mesh = _worldResources.Own(sheetAccum.Commit(generateTangents: true)),
                    MaterialOverride = sheetMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                });
            }
            if (patchAccum.HasGeometry)
            {
                StandardMaterial3D patchMat = LoadKlamathWallPbrMaterial(
                    "KlaWall_ShackMetal", new Color(0.84f, 0.68f, 0.56f), roughnessScale: 0.92f, metallic: 0.45f, normalScale: 1.15f, useMetallicMap: true, specular: 0.30f, weatheringMode: 0f);
                bldgNode.AddChild(new MeshInstance3D
                {
                    Name = $"{cluster.Id}_RustPatches",
                    Mesh = _worldResources.Own(patchAccum.Commit(generateTangents: true)),
                    MaterialOverride = patchMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                });
            }
            if (woodAccum.HasGeometry)
            {
                var woodMat = _worldResources.Own(new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.19f, 0.12f), Roughness = 0.94f });
                bldgNode.AddChild(new MeshInstance3D
                {
                    Name = $"{cluster.Id}_Rafters",
                    Mesh = _worldResources.Own(woodAccum.Commit(generateTangents: false)),
                    MaterialOverride = woodMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                });
            }
            return;
        }

        var deckAccum = new WallMeshAccum();
        var trimAccum = new WallMeshAccum();
        bool isRuined = cluster.Style == KlamathRoofStyle.RuinedRoof;
        var roofKitBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddRoofKit(string assetPath, Transform3D tf)
        {
            if (!roofKitBatches.TryGetValue(assetPath, out var list))
                roofKitBatches[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        const float deckBottomY = 2.39f;
        const float deckTopY = 2.45f;

        foreach (int sq in cluster.Squares)
        {
            int gz = sq / 100;
            int gx = 99 - (sq % 100);
            bool hasNegX = gx > 0 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx - 1)));
            bool hasPosX = gx + 1 < 100 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx + 1)));
            bool hasNegZ = gz > 0 && cluster.SquareSet.Contains((gz - 1) * 100 + (99 - gx));
            bool hasPosZ = gz + 1 < 100 && cluster.SquareSet.Contains((gz + 1) * 100 + (99 - gx));

            GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
            float x0 = (float)c.X - halfW, x1 = (float)c.X + halfW;
            float z0 = (float)c.Z - halfD, z1 = (float)c.Z + halfD;

            KlamathWallRun wnx = null!, wpx = null!, wnz = null!, wpz = null!;
            bool wallNegX = !hasNegX && TryFindBoundaryWall(WallAxis.Z, x0, z0, z1, false, out wnx);
            bool wallPosX = !hasPosX && TryFindBoundaryWall(WallAxis.Z, x1, z0, z1, false, out wpx);
            bool wallNegZ = !hasNegZ && TryFindBoundaryWall(WallAxis.X, z0, x0, x1, false, out wnz);
            bool wallPosZ = !hasPosZ && TryFindBoundaryWall(WallAxis.X, z1, x0, x1, false, out wpz);

            if (wallNegX) x0 = (float)wnx.Perp + 0.03f;
            if (wallPosX) x1 = (float)wpx.Perp - 0.03f;
            if (wallNegZ) z0 = (float)wnz.Perp + 0.03f;
            if (wallPosZ) z1 = (float)wpz.Perp - 0.03f;
            if (x1 <= x0 + 0.08f || z1 <= z0 + 0.08f) continue;

            if (!isRuined)
            {
                deckAccum.AddBox(x0, x1, deckBottomY, deckTopY, z0, z1, uvScale: 2.6f,
                    emitTop: true, emitBottom: true,
                    emitNegX: !hasNegX, emitPosX: !hasPosX, emitNegZ: !hasNegZ, emitPosZ: !hasPosZ);

                if (wallNegX) trimAccum.AddChamferedBox(x0, x0 + 0.22f, deckTopY, deckTopY + 0.048f, z0, z1, bevel: 0.012f);
                if (wallPosX) trimAccum.AddChamferedBox(x1 - 0.22f, x1, deckTopY, deckTopY + 0.048f, z0, z1, bevel: 0.012f);
                if (wallNegZ) trimAccum.AddChamferedBox(x0, x1, deckTopY, deckTopY + 0.048f, z0, z0 + 0.22f, bevel: 0.012f);
                if (wallPosZ) trimAccum.AddChamferedBox(x0, x1, deckTopY, deckTopY + 0.048f, z1 - 0.22f, z1, bevel: 0.012f);
            }
            else
            {
                bool craterNegX = !hasNegX && !wallNegX;
                bool craterPosX = !hasPosX && !wallPosX;
                bool craterNegZ = !hasNegZ && !wallNegZ;
                bool craterPosZ = !hasPosZ && !wallPosZ;

                float y00 = deckTopY - ((craterNegX || craterNegZ) ? 0.07f : 0f);
                float y10 = deckTopY - ((craterPosX || craterNegZ) ? 0.07f : 0f);
                float y11 = deckTopY - ((craterPosX || craterPosZ) ? 0.07f : 0f);
                float y01 = deckTopY - ((craterNegX || craterPosZ) ? 0.07f : 0f);
                float inv = 1f / 2.6f;

                deckAccum.AddQuad(
                    new(x0, y00, z0), new(x1, y10, z0), new(x1, y11, z1), new(x0, y01, z1),
                    new(x0 * inv, z0 * inv), new(x1 * inv, z0 * inv), new(x1 * inv, z1 * inv), new(x0 * inv, z1 * inv),
                    Vector3.Up);
                deckAccum.AddQuad(
                    new(x0, deckBottomY - 0.06f, z1), new(x1, deckBottomY - 0.06f, z1), new(x1, deckBottomY - 0.06f, z0), new(x0, deckBottomY - 0.06f, z0),
                    new(x0 * inv, z1 * inv), new(x1 * inv, z1 * inv), new(x1 * inv, z0 * inv), new(x0 * inv, z0 * inv),
                    Vector3.Down);

                uint hSeed = HashU32(sq);
                if ((hSeed % 6u) == 0u && !craterNegX && !craterPosX && !craterNegZ && !craterPosZ)
                {
                    float mx = 0.5f * (x0 + x1) + (((hSeed >> 8) & 15) / 15f - 0.5f) * 0.45f;
                    float mz = 0.5f * (z0 + z1) + (((hSeed >> 12) & 15) / 15f - 0.5f) * 0.45f;
                    trimAccum.AddChamferedBox(mx - 0.48f, mx + 0.48f, deckTopY - 0.01f, deckTopY + 0.075f, mz - 0.13f, mz + 0.13f, bevel: 0.022f);
                }

                // Distribute across 4 distinct asymmetric UpperBlastParapet variants (A/B/C/D) — ZERO repetitive sawtooth pattern!
                const float parapetBaseY = 2.56f;
                const float craterRimY = 2.39f;
                float spanZ = z1 - z0, spanX = x1 - x0;
                float midZ = 0.5f * (z0 + z1), midX = 0.5f * (x0 + x1);

                if (wallNegX)
                    AddRoofKit(KlamathSceneryCatalog.UpperBlastParapetVariantAsset((int)HashU32(sq * 11 + 1)),
                        new Transform3D(new Basis(Vector3.Up, -Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 2.0f, 1f, 1f)), new Vector3((float)wnx.Perp, parapetBaseY, midZ)));
                else if (craterNegX)
                    AddRoofKit(KlamathSceneryCatalog.RuinedRoofCraterRimAsset,
                        new Transform3D(new Basis(Vector3.Up, -Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 1.8f, 1f, 1f)), new Vector3(x0, craterRimY, midZ)));

                if (wallPosX)
                    AddRoofKit(KlamathSceneryCatalog.UpperBlastParapetVariantAsset((int)HashU32(sq * 11 + 2)),
                        new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 2.0f, 1f, 1f)), new Vector3((float)wpx.Perp, parapetBaseY, midZ)));
                else if (craterPosX)
                    AddRoofKit(KlamathSceneryCatalog.RuinedRoofCraterRimAsset,
                        new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 1.8f, 1f, 1f)), new Vector3(x1, craterRimY, midZ)));

                if (wallNegZ)
                    AddRoofKit(KlamathSceneryCatalog.UpperBlastParapetVariantAsset((int)HashU32(sq * 11 + 3)),
                        new Transform3D(new Basis(Vector3.Up, Mathf.Pi) * Basis.FromScale(new Vector3(spanX / 2.0f, 1f, 1f)), new Vector3(midX, parapetBaseY, (float)wnz.Perp)));
                else if (craterNegZ)
                    AddRoofKit(KlamathSceneryCatalog.RuinedRoofCraterRimAsset,
                        new Transform3D(new Basis(Vector3.Up, Mathf.Pi) * Basis.FromScale(new Vector3(spanX / 1.8f, 1f, 1f)), new Vector3(midX, craterRimY, z0)));

                if (wallPosZ)
                    AddRoofKit(KlamathSceneryCatalog.UpperBlastParapetVariantAsset((int)HashU32(sq * 11 + 4)),
                        new Transform3D(Basis.FromScale(new Vector3(spanX / 2.0f, 1f, 1f)), new Vector3(midX, parapetBaseY, (float)wpz.Perp)));
                else if (craterPosZ)
                    AddRoofKit(KlamathSceneryCatalog.RuinedRoofCraterRimAsset,
                        new Transform3D(Basis.FromScale(new Vector3(spanX / 1.8f, 1f, 1f)), new Vector3(midX, craterRimY, z1)));
            }
        }

        if (deckAccum.HasGeometry)
        {
            ShaderMaterial deckMat = cluster.Style switch
            {
                KlamathRoofStyle.FlatTar => CreateKlamathAntiTiledRoofMaterial(
                    "KlaRoof_TarGravel", new Color(0.94f, 0.94f, 0.95f), uvWorldScale: 0.34f, roughnessScale: 0.96f, metallicScale: 0.0f, normalStrength: 1.05f, specular: 0.16f),
                KlamathRoofStyle.RuinedRoof => CreateKlamathAntiTiledRoofMaterial(
                    "KlaRoof_Blasted2F", new Color(0.96f, 0.93f, 0.91f), uvWorldScale: 0.36f, roughnessScale: 0.97f, metallicScale: 0.0f, normalStrength: 1.15f, specular: 0.14f),
                _ => CreateKlamathAntiTiledRoofMaterial(
                    "KlaRoof_RibbedRust", new Color(0.94f, 0.91f, 0.88f), uvWorldScale: 0.38f, roughnessScale: 0.88f, metallicScale: 0.32f, normalStrength: 1.08f, specular: 0.24f)
            };
            bldgNode.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_Deck",
                Mesh = _worldResources.Own(deckAccum.Commit(generateTangents: true)),
                MaterialOverride = deckMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (trimAccum.HasGeometry)
        {
            var trimMat = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.84f, 0.85f, 0.88f), roughnessScale: 0.95f, metallic: 0.0f, normalScale: 0.82f, useMetallicMap: false, specular: 0.16f, weatheringMode: 0f);
            bldgNode.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_ParapetFlashing",
                Mesh = _worldResources.Own(trimAccum.Commit(generateTangents: true)),
                MaterialOverride = trimMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (roofKitBatches.Count > 0)
            EmitKlamathMultiMeshBatches(bldgNode, roofKitBatches, applyWallCutout: false, castShadow: true);
    }
}
