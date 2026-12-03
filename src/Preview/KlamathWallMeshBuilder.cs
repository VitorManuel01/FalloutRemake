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
        RustyRebar = 14,
        RubbleStone = 15,
        WarehouseMetal = 16,
        SkylightGlass = 17
    }

    /// <summary>
    /// Kept part of a ruined wall: horizontal bands, each holding one or more along-axis spans. A span edge is a line in
    /// (height, face) so the fracture leans, zigzags band by band and differs between the two faces of the wall.
    /// </summary>
    private sealed class RuinRegion
    {
        public required bool AxisX;
        public required float Perp;
        public required float HalfThick;
        public required float[] Ys;
        public required RuinSpan[][] Spans;
        public float AlongOf(Vector3 p) => AxisX ? p.X : p.Z;
        public float FaceT(Vector3 p) => Math.Clamp(((AxisX ? p.Z : p.X) - Perp + HalfThick) / (2f * HalfThick), 0f, 1f);
    }

    private readonly record struct RuinEdge(float Neg0, float Neg1, float Pos0, float Pos1)
    {
        public static RuinEdge Flat(float a) => new(a, a, a, a);
        public float At(float ty, float tp) => (Neg0 + (Neg1 - Neg0) * ty) * (1f - tp) + (Pos0 + (Pos1 - Pos0) * ty) * tp;
    }

    private readonly record struct RuinSpan(RuinEdge Left, RuinEdge Right);

    private sealed class WallMeshAccum
    {
        private readonly SurfaceTool _st = new();
        private bool _hasVerts;
        // Clipping mode: triangles are cut against a ruin profile and forwarded to the target accumulator.
        private readonly WallMeshAccum? _target;
        private readonly RuinRegion? _clip;
        private readonly (Vector3 P, Vector2 Uv, Vector3 N)[] _pending = new (Vector3, Vector2, Vector3)[3];
        private int _pendingCount;

        public WallMeshAccum() => _st.Begin(Mesh.PrimitiveType.Triangles);

        public WallMeshAccum(WallMeshAccum target, RuinRegion clip)
        {
            _target = target;
            _clip = clip;
        }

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
            if (_clip != null)
            {
                _pending[_pendingCount++] = (pos, uv, normal);
                if (_pendingCount == 3)
                {
                    _pendingCount = 0;
                    ClipAndForward(_pending[0], _pending[1], _pending[2]);
                }
                return;
            }
            _st.SetNormal(normal);
            _st.SetUV(uv);
            _st.AddVertex(pos);
        }

        private void ClipAndForward((Vector3 P, Vector2 Uv, Vector3 N) a, (Vector3 P, Vector2 Uv, Vector3 N) b, (Vector3 P, Vector2 Uv, Vector3 N) c)
        {
            RuinRegion reg = _clip!;
            float yMin = MathF.Min(a.P.Y, MathF.Min(b.P.Y, c.P.Y));
            float yMax = MathF.Max(a.P.Y, MathF.Max(b.P.Y, c.P.Y));
            bool flat = yMax - yMin < 1e-4f;
            var poly = new List<(Vector3 P, Vector2 Uv, Vector3 N)>(8);
            for (int band = 0; band + 1 < reg.Ys.Length; band++)
            {
                float y0 = reg.Ys[band], y1 = reg.Ys[band + 1];
                if (flat ? (yMin < y0 || yMin >= y1) : (y1 <= yMin || y0 >= yMax)) continue;
                float invH = 1f / MathF.Max(y1 - y0, 1e-4f);
                foreach (RuinSpan span in reg.Spans[band])
                {
                    poly.Clear();
                    poly.Add(a); poly.Add(b); poly.Add(c);
                    if (!flat)
                    {
                        poly = ClipPoly(poly, v => v.Y - y0);
                        if (poly.Count < 3) continue;
                        poly = ClipPoly(poly, v => y1 - v.Y);
                        if (poly.Count < 3) continue;
                    }
                    RuinEdge left = span.Left, right = span.Right;
                    poly = ClipPoly(poly, v => reg.AlongOf(v) - left.At(Math.Clamp((v.Y - y0) * invH, 0f, 1f), reg.FaceT(v)));
                    if (poly.Count < 3) continue;
                    poly = ClipPoly(poly, v => right.At(Math.Clamp((v.Y - y0) * invH, 0f, 1f), reg.FaceT(v)) - reg.AlongOf(v));
                    if (poly.Count < 3) continue;
                    _target!._hasVerts = true;
                    for (int i = 1; i + 1 < poly.Count; i++)
                    {
                        _target.EmitVert(poly[0].P, poly[0].Uv, poly[0].N);
                        _target.EmitVert(poly[i].P, poly[i].Uv, poly[i].N);
                        _target.EmitVert(poly[i + 1].P, poly[i + 1].Uv, poly[i + 1].N);
                    }
                }
            }
        }

        /// <summary>Box of any orientation (fallen chunks, rebar); UVs are planar world projections per face.</summary>
        public void AddOrientedBox(Vector3 c, Basis basis, Vector3 half, float uvScale)
        {
            if (half.X <= 0.0005f || half.Y <= 0.0005f || half.Z <= 0.0005f) return;
            float inv = 1f / uvScale;
            Vector3 ax = basis.X.Normalized(), ay = basis.Y.Normalized(), az = basis.Z.Normalized();
            Vector2 Uv(Vector3 p, Vector3 n)
            {
                float nx = MathF.Abs(n.X), ny = MathF.Abs(n.Y), nz = MathF.Abs(n.Z);
                if (ny >= nx && ny >= nz) return new Vector2(p.X * inv, p.Z * inv);
                return nx >= nz ? new Vector2(p.Z * inv, 1f - p.Y * inv) : new Vector2(p.X * inv, 1f - p.Y * inv);
            }
            void Face(Vector3 n, Vector3 u, Vector3 v, float hn, float hu, float hv)
            {
                Vector3 fc = c + n * hn;
                Vector3 p00 = fc - u * hu - v * hv, p10 = fc + u * hu - v * hv, p11 = fc + u * hu + v * hv, p01 = fc - u * hu + v * hv;
                AddQuad(p00, p10, p11, p01, Uv(p00, n), Uv(p10, n), Uv(p11, n), Uv(p01, n), n);
            }
            Face(ax, ay, az, half.X, half.Y, half.Z); Face(-ax, ay, az, half.X, half.Y, half.Z);
            Face(ay, ax, az, half.Y, half.X, half.Z); Face(-ay, ax, az, half.Y, half.X, half.Z);
            Face(az, ax, ay, half.Z, half.X, half.Y); Face(-az, ax, ay, half.Z, half.X, half.Y);
        }

        private static readonly Vector3[] IcoVerts = BuildIco();
        private static readonly int[] IcoFaces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
        };

        private static Vector3[] BuildIco()
        {
            float t = (1f + MathF.Sqrt(5f)) / 2f;
            var v = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].Normalized();
            return v;
        }

        /// <summary>Irregular faceted rock (jittered icosahedron) for rubble and broken-concrete aggregate.</summary>
        public void AddRock(Vector3 c, float size, Vector3 scale, Func<float> rand, float uvScale)
        {
            var basis = Basis.FromEuler(new Vector3(rand() * 3f, rand() * 6.3f, rand() * 3f));
            var pts = new Vector3[IcoVerts.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                Vector3 q = IcoVerts[i] * (0.72f + 0.42f * rand());
                pts[i] = c + basis * new Vector3(q.X * scale.X, q.Y * scale.Y, q.Z * scale.Z) * size;
            }
            float inv = 1f / uvScale;
            for (int f = 0; f < IcoFaces.Length; f += 3)
            {
                Vector3 a = pts[IcoFaces[f]], b = pts[IcoFaces[f + 1]], d = pts[IcoFaces[f + 2]];
                Vector3 nrm = (b - a).Cross(d - a);
                if (nrm.LengthSquared() < 1e-12f) continue;
                nrm = nrm.Normalized();
                if (nrm.Dot((a + b + d) / 3f - c) < 0f) nrm = -nrm;
                AddTri(a, b, d, nrm, inv);
            }
        }

        /// <summary>Round (hexagonal) bar from a to b with flat ends.</summary>
        public void AddRod(Vector3 a, Vector3 b, float radius)
        {
            Vector3 d = b - a;
            float len = d.Length();
            if (len < 0.002f) return;
            Vector3 z = d / len;
            Vector3 x = (MathF.Abs(z.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(z).Normalized();
            Vector3 y = z.Cross(x);
            const int sides = 6;
            var ra = new Vector3[sides];
            var rb = new Vector3[sides];
            var nrm = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float ang = MathF.Tau * i / sides;
                nrm[i] = x * MathF.Cos(ang) + y * MathF.Sin(ang);
                ra[i] = a + nrm[i] * radius;
                rb[i] = b + nrm[i] * radius;
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                AddQuadSmooth(ra[i], ra[j], rb[j], rb[i], new(i / 6f, 0f), new(j / 6f, 0f), new(j / 6f, len * 4f), new(i / 6f, len * 4f), nrm[i], nrm[j], nrm[j], nrm[i]);
            }
            for (int i = 1; i + 1 < sides; i++)
            {
                AddTri(ra[0], ra[i + 1], ra[i], -z, 2f);
                AddTri(rb[0], rb[i], rb[i + 1], z, 2f);
            }
        }

        // Sutherland-Hodgman against one half-space (keeps inside >= 0); preserves winding, interpolates UV and normal.
        private static List<(Vector3 P, Vector2 Uv, Vector3 N)> ClipPoly(List<(Vector3 P, Vector2 Uv, Vector3 N)> input, Func<Vector3, float> inside)
        {
            var output = new List<(Vector3 P, Vector2 Uv, Vector3 N)>(input.Count + 2);
            for (int i = 0; i < input.Count; i++)
            {
                var cur = input[i];
                var prev = input[(i + input.Count - 1) % input.Count];
                float dc = inside(cur.P), dp = inside(prev.P);
                if (dc >= 0f)
                {
                    if (dp < 0f) output.Add(Lerp(prev, cur, dp / (dp - dc)));
                    output.Add(cur);
                }
                else if (dp >= 0f)
                {
                    output.Add(Lerp(prev, cur, dp / (dp - dc)));
                }
            }
            return output;
        }

        private static (Vector3 P, Vector2 Uv, Vector3 N) Lerp((Vector3 P, Vector2 Uv, Vector3 N) x, (Vector3 P, Vector2 Uv, Vector3 N) y, float t) =>
            (x.P.Lerp(y.P, t), x.Uv.Lerp(y.Uv, t), x.N.Lerp(y.N, t).Normalized());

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
            // Authentic Fallout 2 dark charcoal-slate basalt & large aged masonry blocks
            [KlamathMatSlot.DarkArtDeco] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.96f, 0.98f, 1.00f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 1.05f, useMetallicMap: false, specular: 0.10f),
            [KlamathMatSlot.RedBrick] = LoadKlamathWallPbrMaterial(
                "KlaWall_RedBrick", new Color(0.95f, 0.95f, 0.96f), roughnessScale: 0.97f, metallic: 0.0f, normalScale: 1.32f, useMetallicMap: false, specular: 0.10f),
            // Neutral dark-grey plaster -> renders true desaturated FO2 neutral grey in both lit & shadowed rooms!
            [KlamathMatSlot.InteriorPlaster] = LoadKlamathWallPbrMaterial(
                "KlaWall_InteriorPlaster", new Color(0.96f, 0.98f, 1.00f), roughnessScale: 0.98f, metallic: 0.0f, normalScale: 0.96f, useMetallicMap: false, specular: 0.06f, weatheringMode: 2f),
            // True metallic galvanized zinc vs matte flaky rust!
            [KlamathMatSlot.ShackCorrugated] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackCorrugated", new Color(0.95f, 0.93f, 0.91f), roughnessScale: 0.92f, metallic: 0.82f, normalScale: 1.10f, useMetallicMap: true, specular: 0.42f),
            [KlamathMatSlot.ShackMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackMetal", new Color(0.95f, 0.92f, 0.88f), roughnessScale: 0.92f, metallic: 0.78f, normalScale: 1.10f, useMetallicMap: true, specular: 0.40f),
            [KlamathMatSlot.Cinderblock] = LoadKlamathWallPbrMaterial(
                "KlaWall_Cinderblock", new Color(0.88f, 0.88f, 0.90f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.90f, useMetallicMap: false, specular: 0.12f),
            // Broken concrete of the ruins' rubble: the cinderblock surface, lighter, like the grey rocks of the FO2 ruins.
            [KlamathMatSlot.RubbleStone] = LoadKlamathWallPbrMaterial(
                "KlaWall_Cinderblock", new Color(0.80f, 0.80f, 0.85f), roughnessScale: 0.95f, metallic: 0.0f, normalScale: 1.0f, useMetallicMap: false, specular: 0.10f, weatheringMode: 0f),

            // Uniform, thick, ultra-matte neutral dark charcoal Fallout 2 wall top cut plane (ZERO blue sky sheen, ZERO #000 void!)
            [KlamathMatSlot.WallCap] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.18f, 0.185f),
                Roughness = 0.99f,
                Metallic = 0.0f,
                MetallicSpecular = 0.02f
            }),
            [KlamathMatSlot.TrimDark] = LoadKlamathWallPbrMaterial(
                "KlaWall_TrimDark", new Color(0.96f, 0.98f, 1.00f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.88f, useMetallicMap: false, specular: 0.08f),
            [KlamathMatSlot.TrimBrickStone] = LoadKlamathWallPbrMaterial(
                "KlaWall_TrimDark", new Color(0.92f, 0.94f, 0.96f), roughnessScale: 0.97f, metallic: 0.0f, normalScale: 0.92f, useMetallicMap: false, specular: 0.08f),
            [KlamathMatSlot.TrimInteriorCap] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.18f, 0.185f),
                Roughness = 0.99f,
                Metallic = 0.0f,
                MetallicSpecular = 0.02f
            }),
            [KlamathMatSlot.TrimInteriorBase] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.105f, 0.112f, 0.122f),
                Roughness = 0.98f,
                Metallic = 0.0f,
                MetallicSpecular = 0.05f
            }),
            [KlamathMatSlot.CavityShadow] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.055f, 0.058f, 0.064f),
                Roughness = 0.99f,
                Metallic = 0.0f,
                MetallicSpecular = 0.03f
            }),
            [KlamathMatSlot.BronzeAccent] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.36f, 0.24f, 0.12f),
                Roughness = 0.56f,
                Metallic = 0.68f,
                MetallicSpecular = 0.45f
            }),
            [KlamathMatSlot.ShackWood] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.28f, 0.185f, 0.12f),
                Roughness = 0.94f,
                Metallic = 0.0f,
                MetallicSpecular = 0.12f
            }),
            // Dark, barely rusty iron (rebar and bolts) that stays subordinate to the wall instead of an orange highlight.
            [KlamathMatSlot.RustyRebar] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.17f, 0.105f, 0.072f),
                Roughness = 0.62f,
                Metallic = 0.45f,
                MetallicSpecular = 0.35f
            }),
            // Very dark weathered charcoal-gray corrugated industrial steel panels for Klamath Mall West Warehouse & North Garage (ware001..020)
            [KlamathMatSlot.WarehouseMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_WarehouseSteel", new Color(0.95f, 0.97f, 1.00f), roughnessScale: 0.92f, metallic: 0.42f, normalScale: 1.55f, useMetallicMap: true, specular: 0.26f),
            [KlamathMatSlot.SkylightGlass] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.19f, 0.21f),
                Roughness = 0.34f,
                Metallic = 0.16f,
                EmissionEnabled = true,
                Emission = new Color(0.14f, 0.13f, 0.11f),
                EmissionEnergyMultiplier = 0.14f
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
        KlamathWallStyle.WarehouseMetal => KlamathMatSlot.WarehouseMetal,
        _ => KlamathMatSlot.DarkArtDeco
    };

    private static float StyleUvScale(KlamathWallStyle style) => style switch
    {
        KlamathWallStyle.RedBrick => 1.78f,
        KlamathWallStyle.InteriorPlaster => 2.45f,
        KlamathWallStyle.Cinderblock => 1.8f,
        KlamathWallStyle.ShackCorrugated => 2.3f,
        KlamathWallStyle.ShackMetal => 2.3f,
        KlamathWallStyle.WarehouseMetal => 2.10f,
        _ => 2.35f
    };

    private static bool IsShackStyle(KlamathWallStyle s) =>
        s is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    private static bool IsDoorOpeningKind(KlamathOpeningKind k) =>
        k is KlamathOpeningKind.Door or KlamathOpeningKind.ArtDecoDoor or KlamathOpeningKind.VicBulkheadDoor or KlamathOpeningKind.WarehouseGarageDoor;

    private static uint HashU32(int seed)
    {
        uint x = (uint)seed * 747796405u + 2891336453u;
        x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (x >> 22) ^ x;
    }

    // Materials of the procedural walls of the current Klamath build. The sculpted KitV2 GLBs (ruins, corners,
    // windows, parapets) are remapped onto them so every variant shares one material family.
    private Dictionary<KlamathMatSlot, StandardMaterial3D>? _klamathWallMaterials;
    private StandardMaterial3D? _klamathKitRebarMaterial;
    private StandardMaterial3D? _klamathKitCopperMaterial;
    // Crack decals around the ruins' broken edges (position, orientation, texture variant), filled by EmitRuinGeometry.
    private static readonly List<(Vector3 Pos, Basis Basis, int Variant)> RuinCrackDecals = new();
    private StandardMaterial3D? _klamathKitBrassMaterial;
    private readonly Dictionary<ulong, Mesh> _klamathUnifiedKitMeshes = new();

    /// <summary>
    /// Returns the KitV2 mesh with its stone, trim, brick and wall-top surfaces replaced by the procedural wall
    /// materials, and its rebar by a subdued shared iron. The GLBs embed their own uncalibrated texture copies, which
    /// made ruins and corners read as a different, darker material than the walls they continue.
    /// </summary>
    private Mesh UnifyKlamathKitMesh(Mesh mesh)
    {
        if (_klamathWallMaterials == null || mesh is not ArrayMesh) return mesh;
        ulong id = mesh.GetInstanceId();
        if (_klamathUnifiedKitMeshes.TryGetValue(id, out Mesh? cached) && IsInstanceValid(cached)) return cached;
        Mesh result = mesh;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            Material? shared = mesh.SurfaceGetMaterial(s)?.ResourceName switch
            {
                "KlaV2_DarkStone" => _klamathWallMaterials[KlamathMatSlot.DarkArtDeco],
                "KlaV2_TrimBasalt" => _klamathWallMaterials[KlamathMatSlot.TrimDark],
                "KlaV2_RedBrick" => _klamathWallMaterials[KlamathMatSlot.RedBrick],
                "KlaV2_WallTopCap" => _klamathWallMaterials[KlamathMatSlot.WallCap],
                "KlaV2_RustyIron" => _klamathKitRebarMaterial,
                "KlaV3_AgedCopper" => _klamathKitCopperMaterial,
                "KlaV3_StreakedBrass" => _klamathKitBrassMaterial,
                "KlaV3_DarkIron" => _klamathKitRebarMaterial,
                "KlaV2_ShadowCavity" => _klamathWallMaterials[KlamathMatSlot.CavityShadow],
                _ => null
            };
            // Baked V4 kit materials keep their own textures, but with the low specular of the walls: the glTF default
            // (0.5) mirrors the blue sky and sand onto the dark stone and tints it green.
            if (shared == null && mesh.SurfaceGetMaterial(s) is StandardMaterial3D baked
                && baked.ResourceName.StartsWith("KlaV4_", StringComparison.Ordinal))
                baked.MetallicSpecular = 0.12f;
            if (shared == null) continue;
            if (ReferenceEquals(result, mesh)) result = _worldResources.Own((Mesh)mesh.Duplicate(false));
            result.SurfaceSetMaterial(s, shared);
        }
        _klamathUnifiedKitMeshes[id] = result;
        return result;
    }

    private void BuildKlamathWallMeshes(Node3D parent, KlamathWallPlan plan)
    {
        Dictionary<KlamathMatSlot, StandardMaterial3D> materials = CreateKlamathWallMaterials();
        _klamathWallMaterials = materials;
        // The interior plaster texture is a 4:1 panorama covering 9.8 m of wall, so its wear does not repeat per room.
        materials[KlamathMatSlot.InteriorPlaster].Uv1Scale = new Vector3(0.25f, 1f, 1f);
        _klamathUnifiedKitMeshes.Clear();
        // Exposed rebar stays a dark, barely rusty accent of the broken wall instead of a saturated orange highlight.
        _klamathKitRebarMaterial = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0.17f, 0.105f, 0.072f),
            Roughness = 0.62f,
            Metallic = 0.45f,
            MetallicSpecular = 0.35f
        });
        // Textured metals of the V3 corner ornaments (aged copper and streaked brass plates).
        _klamathKitCopperMaterial = LoadKlamathWallPbrMaterial(
            "KlaTrim_AgedCopper", Colors.White, roughnessScale: 1.0f, metallic: 1.0f, normalScale: 0.9f, useMetallicMap: true, specular: 0.45f, weatheringMode: 0f);
        _klamathKitBrassMaterial = LoadKlamathWallPbrMaterial(
            "KlaTrim_StreakedBrass", Colors.White, roughnessScale: 1.0f, metallic: 1.0f, normalScale: 0.7f, useMetallicMap: true, specular: 0.45f, weatheringMode: 0f);
        var accums = new Dictionary<KlamathMatSlot, WallMeshAccum>();
        foreach (KlamathMatSlot slot in materials.Keys)
            accums[slot] = new WallMeshAccum();

        foreach (KlamathWallRun run in plan.Runs)
            EmitWallRunGeometry(run, plan.Runs, plan.Corners, accums);

        foreach (KlamathCornerJoint corner in plan.Corners)
            EmitCornerJointGeometry(corner, accums);

        RuinCrackDecals.Clear();
        foreach (KlamathRuinRun ruin in plan.Ruins)
            EmitRuinGeometry(ruin, plan.Runs, plan.Corners, plan.Ruins, accums);

        foreach (var (slot, accum) in accums)
        {
            if (!accum.HasGeometry) continue;
            bool hasNormalMap = slot is KlamathMatSlot.DarkArtDeco or KlamathMatSlot.RedBrick or KlamathMatSlot.InteriorPlaster
                or KlamathMatSlot.ShackCorrugated or KlamathMatSlot.ShackMetal or KlamathMatSlot.Cinderblock
                or KlamathMatSlot.TrimDark or KlamathMatSlot.TrimBrickStone or KlamathMatSlot.RubbleStone
                or KlamathMatSlot.WarehouseMetal;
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

        // Cracks running into the wall faces from every break, projected so they follow panels, frames and plinth.
        var crackTex = new Texture2D?[3];
        for (int i = 0; i < crackTex.Length; i++)
        {
            string path = $"{KlamathWallTexDir}KlaDecal_Cracks_{i}.png";
            crackTex[i] = ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        }
        int decalIndex = 0;
        foreach (var (pos, basis, variant) in RuinCrackDecals)
        {
            Texture2D? tex = crackTex[variant % crackTex.Length];
            if (tex == null) continue;
            parent.AddChild(new Decal
            {
                Name = $"KlaRuinCracks_{decalIndex++}",
                Transform = new Transform3D(basis, pos),
                Size = new Vector3(0.80f, 0.20f, 0.80f),
                TextureAlbedo = tex,
                Modulate = new Color(1f, 1f, 1f, 0.92f),
                NormalFade = 0.55f,
                UpperFade = 0.05f,
                LowerFade = 0.05f
            });
        }
    }

    /// <summary>
    /// Broken wall segment (FO2 nec129..140), after the upscaled Fallout 2 ruin: the wall keeps its full height, panels
    /// and cap, and ends in a near-vertical broken edge of chunky concrete with rebar sticking straight out and a heap
    /// of rubble at its foot. It is the intact neighbour run cut by a <see cref="RuinRegion"/>, so materials and
    /// world-space UVs continue across the junction without a seam. Ends that touch a wall or another ruin stay whole;
    /// a ruin held by walls at both ends is breached in the middle instead.
    /// </summary>
    private static void EmitRuinGeometry(KlamathRuinRun ruin, IReadOnlyList<KlamathWallRun> runs, IReadOnlyList<KlamathCornerJoint> corners, IReadOnlyList<KlamathRuinRun> allRuins, Dictionary<KlamathMatSlot, WallMeshAccum> accums)
    {
        bool axisX = ruin.Axis == WallAxis.X;
        float from = (float)ruin.From, to = (float)ruin.To, perp = (float)ruin.Perp;
        bool connFrom = ruin.ConnectsAtFrom, connTo = ruin.ConnectsAtTo;

        static bool IsFree(KlamathRuinRun r) => !r.ConnectsAtFrom && !r.ConnectsAtTo;
        // A free-standing fragment sits on the hex grid a step off the broken wall it belongs to: it joins the nearest
        // collinear ruin and closes the gap, so the two read as one continuous wall.
        (KlamathRuinRun? Target, bool AtTo) SnapTarget(KlamathRuinRun frag)
        {
            KlamathRuinRun? best = null;
            bool bestAtTo = false;
            double bestGap = double.MaxValue;
            foreach (KlamathRuinRun o in allRuins)
            {
                if (ReferenceEquals(o, frag) || o.Axis != frag.Axis || Math.Abs(o.Perp - frag.Perp) > 0.65) continue;
                double gapR = o.From - frag.To, gapL = frag.From - o.To;
                if (gapR > -0.1 && gapR < 0.72 && gapR < bestGap) { best = o; bestAtTo = true; bestGap = gapR; }
                if (gapL > -0.1 && gapL < 0.72 && gapL < bestGap) { best = o; bestAtTo = false; bestGap = gapL; }
            }
            return (best, bestAtTo);
        }

        if (IsFree(ruin))
        {
            var (target, atTo) = SnapTarget(ruin);
            if (target != null)
            {
                perp = (float)target.Perp;
                if (atTo) { to = (float)target.From + 0.02f; connTo = true; }
                else { from = (float)target.To - 0.02f; connFrom = true; }
            }
        }
        foreach (KlamathRuinRun o in allRuins)
        {
            if (ReferenceEquals(o, ruin) || o.Axis != ruin.Axis) continue;
            bool touchesTo = Math.Abs(o.From - ruin.To) < 0.25 && Math.Abs(o.Perp - ruin.Perp) < 0.3;
            bool touchesFrom = Math.Abs(o.To - ruin.From) < 0.25 && Math.Abs(o.Perp - ruin.Perp) < 0.3;
            if (IsFree(o))
            {
                var (t, oAtTo) = SnapTarget(o);
                if (ReferenceEquals(t, ruin)) { if (oAtTo) touchesFrom = true; else touchesTo = true; }
            }
            if (touchesTo) connTo = true;
            if (touchesFrom) connFrom = true;
        }

        float len = to - from;
        if (len < 0.2f) return;
        float ht = (float)(ruin.Thickness * 0.5);

        // Face styles of the intact neighbour (exterior facade on one side, plaster on the other).
        KlamathWallRun? neighbour = null;
        foreach (KlamathWallRun r in runs)
        {
            if (r.Axis != ruin.Axis || Math.Abs(r.Perp - perp) > 0.65 || IsShackStyle(r.PosFaceStyle) || IsShackStyle(r.NegFaceStyle)) continue;
            bool touches = (ruin.ConnectsAtFrom && Math.Abs(r.To - ruin.From) < 0.2) || (ruin.ConnectsAtTo && Math.Abs(r.From - ruin.To) < 0.2);
            double gap = Math.Max(0, Math.Max(r.From - to, from - r.To));
            if (touches) { neighbour = r; break; }
            if (gap < 3.0 && (neighbour == null)) neighbour = r;
        }
        const KlamathMatSlot coreSlot = KlamathMatSlot.TrimDark;

        uint seed = HashU32(ruin.VariantSeed * 7919 + (int)MathF.Round(from * 10f));
        float Rand()
        {
            seed = HashU32((int)seed + 0x9E37);
            return (seed & 0xFFFF) / 65535f;
        }

        // An end also counts as connected when a perpendicular wall meets it (corner).
        KlamathWallStyle fallbackNeg = KlamathWallStyle.DarkArtDeco, fallbackPos = KlamathWallStyle.DarkArtDeco;
        foreach (KlamathWallRun r in runs)
        {
            if (r.Axis == ruin.Axis || IsShackStyle(r.PosFaceStyle) || IsShackStyle(r.NegFaceStyle)) continue;
            bool spansPerp = perp >= r.From - 0.45 && perp <= r.To + 0.45;
            if (!spansPerp) continue;
            bool hit = false;
            if (Math.Abs(r.Perp - from) < 0.45) { connFrom = true; hit = true; }
            if (Math.Abs(r.Perp - to) < 0.45) { connTo = true; hit = true; }
            // the building lies on the side the perpendicular wall extends to (or BOTH sides if T-junction into middle of a wall -> InteriorPlaster!)
            if (hit && neighbour == null)
            {
                if (perp > r.From + 0.80 && perp < r.To - 0.80)
                {
                    fallbackNeg = KlamathWallStyle.InteriorPlaster;
                    fallbackPos = KlamathWallStyle.InteriorPlaster;
                }
                else
                {
                    bool insideIsPos = 0.5 * (r.From + r.To) > perp;
                    fallbackNeg = insideIsPos ? KlamathWallStyle.DarkArtDeco : KlamathWallStyle.InteriorPlaster;
                    fallbackPos = insideIsPos ? KlamathWallStyle.InteriorPlaster : KlamathWallStyle.DarkArtDeco;
                }
            }
        }
        KlamathWallRun synth = neighbour != null
            ? neighbour with { From = from, To = to, Perp = perp, Openings = Array.Empty<KlamathWallOpening>() }
            : new KlamathWallRun(ruin.Axis, perp, from, to, fallbackNeg, fallbackPos,
                ruin.Height, ruin.Thickness, false, Array.Empty<KlamathWallOpening>(), Array.Empty<string>());
        float fullH = (float)synth.Height;

        // ---- band boundaries (5-14 cm), so every band can break back by a different amount ------------------------
        var ysList = new List<float> { -0.3f, 0f };
        while (ysList[^1] < fullH - 0.05f)
            ysList.Add(MathF.Min(fullH, ysList[^1] + 0.05f + 0.09f * Rand()));
        ysList.Add(fullH + 0.2f);
        float[] ys = ysList.ToArray();
        int nb = ys.Length;

        // Recess of a broken edge behind its nominal end, per band boundary and per face: a slight lean, chunks that
        // broke off deeper, and the cap and frieze broken back a little more at the top.
        // The break slants like the upscaled Fallout 2 ruin: the wall keeps more at its foot and loses more towards the
        // top (`slope` metres of extra recess at full height), the edge zigzags in chunks and differs on each face.
        (float[] N, float[] P) EdgeRecess(float baseRec, float slope)
        {
            var rn = new float[nb];
            var rp = new float[nb];
            float chunk = 0f;
            int left = 0;
            for (int i = 0; i < nb; i++)
            {
                float y = Math.Clamp(ys[i], 0f, fullH);
                if (left-- <= 0)
                {
                    left = 1 + (int)(Rand() * 2f);
                    chunk = Rand() < 0.28f ? 0.06f + 0.10f * Rand() : 0.045f * Rand();
                }
                float rec = baseRec + slope * MathF.Pow(y / fullH, 1.15f) + chunk + (Rand() - 0.5f) * 0.03f;
                if (y > fullH - 0.25f) rec += (y - (fullH - 0.25f)) / 0.25f * (0.04f + 0.08f * Rand());
                rn[i] = MathF.Max(0.004f, rec);
                rp[i] = MathF.Max(0.004f, rec + (Rand() - 0.5f) * 0.12f);
            }
            return (rn, rp);
        }

        // ---- region: whole wall; free ends broken back; a wall held at both ends is breached in the middle ----------
        const float far = 5f;
        var spans = new RuinSpan[nb - 1][];
        var freeEdges = new List<(float[] N, float[] P, float Sign, int B0)>();   // sign: +1 edge faces +along
        float[]? lN = null, lP = null, rN = null, rP = null;
        float maxSlope = MathF.Max(0.15f, len * 0.42f);
        if (!connFrom) { (lN, lP) = EdgeRecess(0.02f, MathF.Min(maxSlope, 0.35f + 0.30f * Rand())); freeEdges.Add((Shift(lN, from, +1f), Shift(lP, from, +1f), -1f, 1)); }
        if (!connTo) { (rN, rP) = EdgeRecess(0.02f, MathF.Min(maxSlope, 0.35f + 0.30f * Rand())); freeEdges.Add((Shift(rN, to, -1f), Shift(rP, to, -1f), +1f, 1)); }
        static float[] Shift(float[] rec, float end, float dir)
        {
            var a = new float[rec.Length];
            for (int i = 0; i < rec.Length; i++) a[i] = end + dir * rec[i];
            return a;
        }

        bool breach = connFrom && connTo && len > 0.9f;
        int stubB = 0;
        float breachC = from + len * (0.35f + 0.30f * Rand());
        float[]? bLN = null, bLP = null, bRN = null, bRP = null;
        if (breach)
        {
            // breached down to the ground, a V wider at the top like the upscale
            stubB = 1;
            float stubH = ys[stubB];
            float w0 = MathF.Min(0.12f + 0.08f * Rand(), len * 0.12f), k = 0.0f;
            float sideSlope = MathF.Min(len * 0.30f, 0.30f + 0.25f * Rand());
            var (aN, aP) = EdgeRecess(0f, sideSlope);
            var (cN, cP) = EdgeRecess(0f, sideSlope);
            bLN = new float[nb]; bLP = new float[nb]; bRN = new float[nb]; bRP = new float[nb];
            for (int i = 0; i < nb; i++)
            {
                float hw = w0 + MathF.Max(0f, Math.Clamp(ys[i], 0f, fullH) - stubH) * k;
                float lo = from + 0.14f, hi = to - 0.14f;
                bLN[i] = Math.Clamp(breachC - hw - aN[i], lo, hi);
                bLP[i] = Math.Clamp(breachC - hw - aP[i], lo, hi);
                bRN[i] = Math.Clamp(breachC + hw + cN[i], bLN[i] + 0.04f, hi + 0.1f);
                bRP[i] = Math.Clamp(breachC + hw + cP[i], bLP[i] + 0.04f, hi + 0.1f);
            }
            freeEdges.Add((bLN, bLP, +1f, stubB));
            freeEdges.Add((bRN, bRP, -1f, stubB));
        }

        for (int b = 0; b < nb - 1; b++)
        {
            RuinEdge left = lN != null ? new RuinEdge(from + lN[b], from + lN[b + 1], from + lP![b], from + lP[b + 1]) : RuinEdge.Flat(from - far);
            RuinEdge right = rN != null ? new RuinEdge(to - rN[b], to - rN[b + 1], to - rP![b], to - rP[b + 1]) : RuinEdge.Flat(to + far);
            if (b == 0) { left = RuinEdge.Flat(from - far); right = RuinEdge.Flat(to + far); }
            if (breach && b >= stubB)
            {
                spans[b] = new[]
                {
                    new RuinSpan(left, new RuinEdge(bLN![b], bLN[b + 1], bLP![b], bLP[b + 1])),
                    new RuinSpan(new RuinEdge(bRN![b], bRN[b + 1], bRP![b], bRP[b + 1]), right)
                };
            }
            else
            {
                spans[b] = new[] { new RuinSpan(left, right) };
            }
        }

        // ---- faces: the intact neighbour wall itself (panels, plinth, frieze, cap, plaster) cut by the region ---------
        var region = new RuinRegion { AxisX = axisX, Perp = perp, HalfThick = ht, Ys = ys, Spans = spans };
        var clipAccums = new Dictionary<KlamathMatSlot, WallMeshAccum>();
        foreach (var (slot, accum) in accums)
            clipAccums[slot] = new WallMeshAccum(accum, region);
        EmitWallRunGeometry(synth, runs, corners, clipAccums);

        Vector3 P(float a, float y, float p) => axisX ? new Vector3(a, y, perp + p) : new Vector3(perp + p, y, a);
        Vector3 alongDir = axisX ? Vector3.Right : Vector3.Back;
        Vector3 perpDir = axisX ? Vector3.Back : Vector3.Right;

        // proud trims on each face are cut by the fracture plane too: extend the fracture over them
        float ProudAt(KlamathWallStyle style, float y) => style switch
        {
            KlamathWallStyle.DarkArtDeco => y < 0.40f ? 0.072f : y > 2.34f ? 0.074f : 0.042f,
            KlamathWallStyle.RedBrick => y < 0.56f ? 0.058f : y > 2.34f ? 0.048f : 0.012f,
            _ => 0.008f
        };

        // ---- fracture faces, rough chunks and rebar along every broken edge ----------------------------------------
        // The broken concrete shows the facade material (same family as the wall), split across the thickness into
        // strips whose inner seams bulge in and out so the fracture reads as torn concrete, not a cut.
        KlamathWallStyle extStyle = synth.NegFaceStyle == KlamathWallStyle.InteriorPlaster ? synth.PosFaceStyle : synth.NegFaceStyle;
        KlamathMatSlot fractureSlot = extStyle == KlamathWallStyle.InteriorPlaster ? coreSlot : StyleToMatSlot(extStyle);
        if (fractureSlot == KlamathMatSlot.RedBrick) fractureSlot = KlamathMatSlot.TrimBrickStone;
        WallMeshAccum fracture = accums[fractureSlot];
        WallMeshAccum core = accums[coreSlot];
        WallMeshAccum bars = accums[KlamathMatSlot.RustyRebar];
        const float coreInv = 1f / 1.6f;
        float[] ts = { 0f, 0.34f, 0.67f, 1f };

        void FractureQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            Vector3 nrm = (b - a).Cross(d - a);
            if (nrm.LengthSquared() < 1e-10f) nrm = outward;
            nrm = nrm.Normalized();
            if (nrm.Dot(outward) < 0f) nrm = -nrm;
            Vector2 Uv(Vector3 q) => axisX ? new Vector2(q.Z * coreInv, 1f - q.Y * coreInv) : new Vector2(q.X * coreInv, 1f - q.Y * coreInv);
            fracture.AddQuad(a, b, c, d, Uv(a), Uv(b), Uv(c), Uv(d), nrm);
        }

        foreach (var (eN, eP, sign, b0) in freeEdges)
        {
            Vector3 n = alongDir * sign;
            // per boundary bulges of the two inner seams
            var bulge = new float[nb, 4];
            for (int i = 0; i < nb; i++)
            {
                bulge[i, 1] = (Rand() - 0.35f) * 0.07f;
                bulge[i, 2] = (Rand() - 0.35f) * 0.07f;
            }
            Vector3 Pt(int i, int k, float y)
            {
                float e = eN[i] + (eP[i] - eN[i]) * ts[k];
                return P(e + sign * bulge[i, k], y, -ht + 2f * ht * ts[k]);
            }
            for (int b = Math.Max(1, b0); b < nb - 1; b++)
            {
                float y0 = MathF.Max(0f, ys[b]), y1 = MathF.Min(fullH, ys[b + 1]);
                if (y1 - y0 < 0.002f) continue;
                for (int k = 0; k < 3; k++)
                    FractureQuad(Pt(b, k, y0), Pt(b, k + 1, y0), Pt(b + 1, k + 1, y1), Pt(b + 1, k, y1), n);
                float ym = 0.5f * (y0 + y1);
                float extN = ProudAt(synth.NegFaceStyle, ym), extP = ProudAt(synth.PosFaceStyle, ym);
                FractureQuad(P(eN[b], y0, -ht - extN), P(eN[b], y0, -ht), P(eN[b + 1], y1, -ht), P(eN[b + 1], y1, -ht - extN), n);
                FractureQuad(P(eP[b], y0, ht), P(eP[b], y0, ht + extP), P(eP[b + 1], y1, ht + extP), P(eP[b + 1], y1, ht), n);
            }

            float EdgeAt(float y, float t)
            {
                int b = 1;
                while (b < nb - 2 && ys[b + 1] < y) b++;
                float ty = Math.Clamp((y - ys[b]) / MathF.Max(ys[b + 1] - ys[b], 1e-4f), 0f, 1f);
                return new RuinEdge(eN[b], eN[b + 1], eP[b], eP[b + 1]).At(ty, t);
            }
            float yStart = MathF.Max(0.05f, ys[Math.Max(1, b0)]);

            // aggregate: irregular concrete lumps half sunk into the fracture
            for (float y = yStart + 0.02f; y < fullH - 0.04f; y += 0.025f + 0.04f * Rand())
            {
                float t = 0.08f + 0.84f * Rand();
                float s = 0.032f + 0.075f * Rand();
                Vector3 c = P(EdgeAt(y, t) + sign * s * 0.20f, y, -ht + 2f * ht * t);
                (Rand() < 0.55f ? accums[KlamathMatSlot.RubbleStone] : fracture).AddRock(c, s, new Vector3(1f, 0.7f + 0.4f * Rand(), 0.8f + 0.4f * Rand()), Rand, 1.6f);
            }

            // rebar cage: horizontal bars out of the break and vertical bars rising out of the slope, two layers,
            // thin, dark and bent like the upscale
            const float r = 0.0085f;
            // a bar is a gently curving polyline that bends towards `curl` along its length, optionally ending in a hook
            void Bar(Vector3 a, Vector3 dir, float l, bool bend, Vector3 curl)
            {
                const int segs = 5;
                Vector3 p0 = a, d = dir;
                float segLen = l / segs;
                float k = 0.10f + 0.35f * Rand();
                for (int i = 0; i < segs; i++)
                {
                    Vector3 p1 = p0 + d * segLen;
                    bars.AddRod(p0, p1, r);
                    p0 = p1;
                    d = (d + curl * k * (i + 1) / segs + new Vector3(Rand() - 0.5f, Rand() - 0.5f, Rand() - 0.5f) * 0.08f).Normalized();
                }
                if (!bend) return;
                Vector3 hook = (d + curl * 1.6f).Normalized();
                Vector3 h1 = p0 + hook * (0.04f + 0.06f * Rand());
                bars.AddRod(p0, h1, r);
                bars.AddRod(h1, h1 + (hook + curl).Normalized() * (0.03f + 0.04f * Rand()), r);
            }
            for (float y = yStart + 0.10f + 0.08f * Rand(); y < fullH - 0.14f; y += 0.13f + 0.12f * Rand())
            {
                foreach (float t in new[] { 0.25f, 0.75f })
                {
                    if (Rand() < 0.40f) continue;
                    float e = EdgeAt(y, t);
                    float pp = -ht + 2f * ht * (t + (Rand() - 0.5f) * 0.10f);
                    Vector3 dir = (n + new Vector3(0f, (Rand() - 0.6f) * 0.30f, 0f) + perpDir * (Rand() - 0.5f) * 0.25f).Normalized();
                    Vector3 curl = (Vector3.Down * (0.6f + 0.6f * Rand()) + perpDir * (Rand() - 0.5f)).Normalized();
                    Bar(P(e - sign * 0.04f, y, pp), dir, 0.14f + 0.30f * Rand(), Rand() < 0.45f, curl);
                }
            }
            float eBottom = EdgeAt(yStart + 0.02f, 0.5f), eTop = EdgeAt(fullH - 0.15f, 0.5f);
            for (float d = 0.04f + 0.04f * Rand(); d < MathF.Abs(eBottom - eTop) - 0.03f; d += 0.06f + 0.05f * Rand())
            {
                float a = eBottom - sign * d;
                foreach (float t in new[] { 0.25f, 0.75f })
                {
                    if (Rand() < 0.25f) continue;
                    float y = yStart;
                    while (y < fullH - 0.1f && sign * (a - EdgeAt(y, t)) < 0f) y += 0.02f;      // where the bar leaves the concrete
                    if (y >= fullH - 0.12f) continue;
                    float pp = -ht + 2f * ht * (t + (Rand() - 0.5f) * 0.10f);
                    Vector3 dir = (Vector3.Up + n * (Rand() * 0.35f) + perpDir * (Rand() - 0.5f) * 0.25f).Normalized();
                    // tall bars bowing out of the break and curling over at the top
                    Vector3 curl = (n * (0.8f + 0.6f * Rand()) + perpDir * (Rand() - 0.5f) * 0.6f).Normalized();
                    Bar(P(a, y - 0.05f, pp), dir, 0.28f + 0.42f * Rand(), Rand() < 0.65f, curl);
                }
            }
        }

        // crack decals on both faces, entering the wall from each break (texture: broken edge on its left side)
        foreach (var (eN, eP, sign, b0) in freeEdges)
        {
            float yLo = MathF.Max(0.35f, ys[Math.Max(1, b0)] + 0.3f);
            for (int k = 0; k < 2; k++)
            {
                float y = yLo + (fullH - 0.45f - yLo) * (k == 0 ? 0.15f + 0.30f * Rand() : 0.55f + 0.35f * Rand());
                foreach (float face in new[] { -1f, 1f })
                {
                    if (Rand() < 0.15f) continue;
                    int bi = 1;
                    while (bi < nb - 2 && ys[bi + 1] < y) bi++;
                    float e = face < 0f ? eN[bi] : eP[bi];
                    Vector3 xAxis = -alongDir * sign;                     // texture u runs from the break into the wall
                    Vector3 yAxis = perpDir * face;                        // projection axis = outward face normal
                    Vector3 zAxis = xAxis.Cross(yAxis);
                    Vector3 pos = P(e - sign * 0.38f, y, face * (ht + 0.04f));
                    RuinCrackDecals.Add((pos, new Basis(xAxis, yAxis, zAxis), (int)(Rand() * 3f)));
                }
            }
        }

        // breach floor: the broken top of the low stub left between the two halves
        if (breach && ys[stubB] > 0.03f)
        {
            float yS = ys[stubB];
            Vector3 n = Vector3.Up;
            core.AddQuad(P(bLN![stubB], yS, -ht), P(bRN![stubB], yS, -ht), P(bRP![stubB], yS + 0.03f, ht), P(bLP![stubB], yS + 0.02f, ht),
                new(bLN[stubB] * coreInv, -ht * coreInv), new(bRN[stubB] * coreInv, -ht * coreInv), new(bRP[stubB] * coreInv, ht * coreInv), new(bLP[stubB] * coreInv, ht * coreInv), n);
        }

        // ---- rubble at the foot of every break: irregular grey rocks and gravel ----------------------------------------
        void Heap(float along, float outward, float radius, int pieces)
        {
            for (int i = 0; i < pieces; i++)
            {
                float rr = radius * MathF.Sqrt(Rand());
                float ang = Rand() * MathF.Tau;
                float da = MathF.Cos(ang) * rr * 0.9f + outward * radius * 0.25f;
                float dp = MathF.Sin(ang) * rr * 1.25f;
                float fall = 1f - rr / radius;
                float mound = 0.34f * MathF.Pow(fall, 0.95f);
                float s = (0.045f + 0.11f * Rand()) * (0.6f + 0.6f * fall);
                float y = MathF.Max(s * 0.45f, mound - s * 0.2f);
                float pick = Rand();
                WallMeshAccum acc = pick < 0.60f ? accums[KlamathMatSlot.RubbleStone] : pick < 0.90f ? fracture : core;
                acc.AddRock(P(along + da, y, dp), s, new Vector3(1f + 0.4f * Rand(), 0.55f + 0.35f * Rand(), 0.8f + 0.5f * Rand()), Rand, 1.6f);
            }
            for (int i = 0; i < pieces * 2; i++)
            {
                float rr = radius * 1.6f * MathF.Sqrt(Rand());
                float ang = Rand() * MathF.Tau;
                float s = 0.008f + 0.018f * Rand();
                (Rand() < 0.5f ? accums[KlamathMatSlot.RubbleStone] : core).AddRock(
                    P(along + MathF.Cos(ang) * rr + outward * radius * 0.25f, s * 0.4f, MathF.Sin(ang) * rr * 1.3f), s, new Vector3(1f, 0.6f, 1f), Rand, 1.6f);
            }
        }
        if (lN != null) Heap(from + lN[1], -1f, 0.62f, 60);
        if (rN != null) Heap(to - rN[1], +1f, 0.62f, 60);
        if (breach)
        {
            Heap(bLN![1] - 0.05f, +1f, 0.48f, 36);
            Heap(bRN![1] + 0.05f, -1f, 0.48f, 36);
        }
    }

    private static int UrbanRunPriority(KlamathWallRun r) =>
        (!r.IsInteriorDivider ? 2 : 0) + (r.Axis == WallAxis.X ? 1 : 0);

    private static List<(float A0, float A1)> SubtractFloatSpans(float from, float to, List<(float C0, float C1)> cuts)
    {
        var res = new List<(float A0, float A1)>();
        if (to <= from + 0.004f) return res;
        cuts.Sort((a, b) => a.C0.CompareTo(b.C0));
        float cur = from;
        foreach (var (c0, c1) in cuts)
        {
            if (c1 <= cur + 0.002f) continue;
            if (c0 > cur + 0.004f)
                res.Add((cur, MathF.Min(to, c0)));
            cur = MathF.Max(cur, c1);
            if (cur >= to - 0.002f) break;
        }
        if (to > cur + 0.004f)
            res.Add((cur, to));
        return res;
    }

    private static void EmitWallRunGeometry(
        KlamathWallRun run,
        IReadOnlyList<KlamathWallRun> allRuns,
        IReadOnlyList<KlamathCornerJoint> allCorners,
        Dictionary<KlamathMatSlot, WallMeshAccum> accums)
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
        float bodyTopY = isShack ? h : h - 0.045f;

        // Exact L / T / Cross junction welding for urban walls:
        // Higher-priority runs cover the intersection square; lower-priority perpendicular runs butt 100% flush against +-ht
        // with ZERO overlapping triangles, ZERO height step, and ZERO square cap bumps!
        var junctionCuts = new List<(float C0, float C1)>();
        if (!isShack)
        {
            int myPrio = UrbanRunPriority(run);
            bool HasSculptedCornerAt(float alongCoord)
            {
                double wx = axisX ? alongCoord : perp;
                double wz = axisX ? perp : alongCoord;
                foreach (var c in allCorners)
                {
                    if (KlamathSceneryCatalog.CornerModuleAsset(c.Kind) == null) continue;
                    if (Math.Abs(c.Center.X - wx) <= 0.35 && Math.Abs(c.Center.Z - wz) <= 0.35)
                        return true;
                }
                return false;
            }

            foreach (KlamathWallRun other in allRuns)
            {
                if (other.Axis == run.Axis) continue;
                if (IsShackStyle(other.NegFaceStyle) || IsShackStyle(other.PosFaceStyle)) continue;
                float oPerp = (float)other.Perp;
                float oHt = (float)(other.Thickness * 0.5);
                if (perp < (float)other.From - oHt - 0.36f || perp > (float)other.To + oHt + 0.36f) continue;
                if (oPerp < from - oHt - 0.36f || oPerp > to + oHt + 0.36f) continue;

                bool sculptedHere = HasSculptedCornerAt(oPerp);
                if (sculptedHere)
                {
                    // Sculpted KitV2 exterior corner owns [oPerp - 0.165, oPerp + 0.165] up to y = 2.600m!
                    junctionCuts.Add((oPerp - 0.165f, oPerp + 0.165f));
                }
                else if (UrbanRunPriority(other) > myPrio)
                {
                    junctionCuts.Add((oPerp - oHt, oPerp + oHt));
                }
                else
                {
                    if (MathF.Abs(oPerp - from) <= 0.36f) from = MathF.Min(from, oPerp - oHt);
                    if (MathF.Abs(oPerp - to) <= 0.36f) to = MathF.Max(to, oPerp + oHt);
                }
            }
        }
        if (to - from < 0.05f) return;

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
                foreach (var (seg0, seg1) in SubtractFloatSpans(cur, o0, junctionCuts))
                {
                    EmitDualWallSlab(seg0, seg1, 0f, bodyTopY, emitTop: isShack, emitBottom: false, emitStartCap: seg0 <= from + 0.01f, emitEndCap: true);
                    solidIntervals.Add((seg0, seg1));
                }
            }

            if (op.Kind is KlamathOpeningKind.VicBulkheadDoor or KlamathOpeningKind.VicShutterHatch)
            {
                cur = o1;
                continue;
            }

            float ob = Math.Clamp((float)op.BottomY, 0f, bodyTopY - 0.12f);
            float ot = Math.Clamp((float)op.TopY, ob + 0.15f, bodyTopY - 0.04f);

            // Emit solid wall ONLY below sill (0..ob) and above lintel (ot..bodyTopY) so windows & doorways are true full-depth hollow reveals!
            if (ob > 0.02f)
            {
                foreach (var (seg0, seg1) in SubtractFloatSpans(o0, o1, junctionCuts))
                    EmitDualWallSlab(seg0, seg1, 0f, ob, emitTop: true, emitBottom: false, emitStartCap: false, emitEndCap: false);
            }

            if (ot < bodyTopY - 0.01f)
            {
                foreach (var (seg0, seg1) in SubtractFloatSpans(o0, o1, junctionCuts))
                    EmitDualWallSlab(seg0, seg1, ot, bodyTopY, emitTop: isShack, emitBottom: true, emitStartCap: false, emitEndCap: false);
            }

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
            foreach (var (seg0, seg1) in SubtractFloatSpans(cur, to, junctionCuts))
            {
                EmitDualWallSlab(seg0, seg1, 0f, bodyTopY, emitTop: isShack, emitBottom: false, emitStartCap: seg0 <= from + 0.01f, emitEndCap: seg1 >= to - 0.01f);
                solidIntervals.Add((seg0, seg1));
            }
        }

        // Continuous, flush, thick matte-dark Fallout 2 top wall band across ALL exterior & interior urban walls (L, T & Cross junctions!)
        if (!isShack)
        {
            foreach (var (cap0, cap1) in SubtractFloatSpans(from, to, junctionCuts))
                EmitChamferedLocal(KlamathMatSlot.WallCap, cap0, cap1, bodyTopY, h, -ht, ht, bevel: 0.003f, uvScale: 2.0f, emitBottom: false);
        }

        // Industrial Warehouse Metal Detailing (ware001..020): weathered concrete base splash plinth, steel vertical corner ribs & window/garage-door frames!
        if (run.NegFaceStyle == KlamathWallStyle.WarehouseMetal || run.PosFaceStyle == KlamathWallStyle.WarehouseMetal)
        {
            foreach (var (s0, s1) in solidIntervals)
            {
                if (s1 - s0 < 0.12f) continue;
                // Weathered grey concrete foundation curb along base (0..0.30m) matching FO2 ware001..012 base splash!
                EmitChamferedLocal(KlamathMatSlot.Cinderblock, s0, s1, 0f, 0.30f, -ht - 0.018f, ht + 0.018f, bevel: 0.008f, uvScale: 1.8f);
                // Vertical industrial corrugated seam battens (~1.45m spacing)
                int bays = Math.Max(1, (int)MathF.Round((s1 - s0) / 1.45f));
                float step = (s1 - s0) / bays;
                for (int k = 1; k < bays; k++)
                {
                    float bx = s0 + k * step;
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, bx - 0.020f, bx + 0.020f, 0.30f, bodyTopY, -ht - 0.014f, ht + 0.014f, bevel: 0.004f);
                }
            }
            // Heavy steel frames around warehouse windows, roll-up garage bays, and man-doors
            foreach (KlamathWallOpening op in run.Openings)
            {
                float o0 = (float)(op.CenterAlong - op.Width * 0.5);
                float o1 = (float)(op.CenterAlong + op.Width * 0.5);
                float ob = (float)op.BottomY;
                float ot = (float)op.TopY;
                EmitChamferedLocal(KlamathMatSlot.TrimDark, o0 - 0.055f, o0 + 0.025f, ob, ot, -ht - 0.025f, ht + 0.025f, bevel: 0.006f);
                EmitChamferedLocal(KlamathMatSlot.TrimDark, o1 - 0.025f, o1 + 0.055f, ob, ot, -ht - 0.025f, ht + 0.025f, bevel: 0.006f);
                EmitChamferedLocal(KlamathMatSlot.TrimDark, o0 - 0.055f, o1 + 0.055f, ot - 0.025f, ot + 0.065f, -ht - 0.028f, ht + 0.028f, bevel: 0.006f, emitBottom: true);
                if (ob > 0.05f)
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, o0 - 0.055f, o1 + 0.055f, ob - 0.055f, ob + 0.020f, -ht - 0.032f, ht + 0.032f, bevel: 0.006f);
            }
            return;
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
        // - Subtle flush-integrated dark mortar floor line (0..0.075m)
        // - Authentic Fallout 2 vertical wall-panel segmentation joints & flat pilasters (~1.72m spacing, matching nec101/nec117!)
        // - ZERO protruding black horizontal bars or step-down caps!
        {
            void EmitInteriorFaceTrim(KlamathWallStyle faceStyle, float faceSign)
            {
                if (faceStyle != KlamathWallStyle.InteriorPlaster) return;
                float sk0 = faceSign > 0f ? ht - 0.003f : -ht - 0.006f;
                float sk1 = faceSign > 0f ? ht + 0.006f : -ht + 0.003f;
                foreach (var (s0, s1) in solidIntervals)
                {
                    float span = s1 - s0;
                    if (span < 0.16f) continue;
                    EmitChamferedLocal(KlamathMatSlot.TrimInteriorBase, s0, s1, 0.00f, 0.075f, sk0, sk1, bevel: 0.004f);
                    // No vertical seams or pilasters: each room wall reads as one continuous plastered wall.
                }
            }

            EmitInteriorFaceTrim(run.NegFaceStyle, -1f);
            EmitInteriorFaceTrim(run.PosFaceStyle, +1f);
        }

        // Deep Monumental Urban Exterior Relief (strictly on exterior faceSign so exterior trim NEVER bleeds onto interior plaster!):
        // - Buckner House (RedBrick): dark stone dado + recessed dado panels + dark vertical structural pilasters segmenting 6-course large masonry panels (nec052/nec058!)
        // - Dark Art-Deco: stepped basalt plinth, twin-stepped pilasters, dark coffer soffit & exterior frieze!
        if (!run.IsInteriorDivider)
        {
            void EmitExteriorDetailing(KlamathWallStyle faceStyle, float faceSign)
            {
                if (faceStyle is not (KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick)) return;
                bool isArtDeco = faceStyle == KlamathWallStyle.DarkArtDeco;

                void FaceBand(KlamathMatSlot mat, float a0, float a1, float y0, float y1, float depthOut, float bevel = 0.014f, bool bottom = false)
                {
                    foreach (var (seg0, seg1) in SubtractFloatSpans(a0, a1, junctionCuts))
                    {
                        float p0 = faceSign > 0f ? ht - 0.006f : -ht - depthOut;
                        float p1 = faceSign > 0f ? ht + depthOut : -ht + 0.006f;
                        EmitChamferedLocal(mat, seg0, seg1, y0, y1, p0, p1, bevel, 1.6f, bottom);
                    }
                }

                var baseSpans = new List<(float A0, float A1)>();
                float pCur = from;
                foreach (KlamathWallOpening op in run.Openings)
                {
                    if (!IsDoorOpeningKind(op.Kind)) continue;
                    float d0 = MathF.Max(pCur, (float)(op.CenterAlong - op.Width * 0.5) - 0.08f);
                    float d1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5) + 0.08f);
                    if (d0 > pCur + 0.05f) baseSpans.Add((pCur, d0));
                    pCur = d1;
                }
                if (to > pCur + 0.05f) baseSpans.Add((pCur, to));

                if (!isArtDeco)
                {
                    // Authentic Fallout 2 Buckner Masonry Facade (nec052/nec058/nec059):
                    // 1. Dark charcoal stone base dado (0..0.50m) + projecting water-table ledge (0.50..0.56m)
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.00f, 0.50f, 0.038f, bevel: 0.014f);
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.50f, 0.56f, 0.056f, bevel: 0.012f, bottom: true);
                    }
                    // 2. Dark charcoal stone upper entablature frieze on EXTERIOR face only (2.34..2.555m, flush under WallCap!)
                    FaceBand(KlamathMatSlot.TrimBrickStone, from, to, 2.34f, bodyTopY, 0.046f, bevel: 0.012f, bottom: true);

                    // 3. Dark vertical structural pilasters (~1.58m spacing) & top panel shadow reveals segmenting masonry bays!
                    const float brickPanelPitch = 1.58f;
                    foreach (var (s0, s1) in solidIntervals)
                    {
                        float span = s1 - s0;
                        if (span < 0.42f) continue;

                        // Recessed dark top soffit shadow right under the stone frieze inside each brick panel!
                        FaceBand(KlamathMatSlot.CavityShadow, s0 + 0.02f, s1 - 0.02f, 2.28f, 2.34f, 0.020f, bevel: 0.004f, bottom: true);

                        // Recessed dark coffer rectangles along the lower stone dado
                        if (span >= 0.72f)
                            FaceBand(KlamathMatSlot.CavityShadow, s0 + 0.12f, s1 - 0.12f, 0.10f, 0.42f, 0.041f, bevel: 0.006f);

                        if (span < 1.35f) continue;
                        int pCount = Math.Max(1, (int)MathF.Round(span / brickPanelPitch) - 1);
                        if (span >= 1.55f && pCount == 0) pCount = 1;
                        float step = span / (pCount + 1);
                        for (int k = 1; k <= pCount; k++)
                        {
                            float cx = s0 + k * step;
                            if (cx - s0 < 0.42f || s1 - cx < 0.42f) continue;
                            // Dark shadow reveal + bold dark charcoal stone structural vertical pilaster (nec058/nec059!)
                            FaceBand(KlamathMatSlot.CavityShadow, cx - 0.088f, cx + 0.088f, 0.56f, 2.34f, 0.018f, bevel: 0.004f);
                            FaceBand(KlamathMatSlot.TrimBrickStone, cx - 0.072f, cx + 0.072f, 0.00f, 2.36f, 0.050f, bevel: 0.012f);
                        }
                    }
                }
                else
                {
                    // Two-step plinth with chamfered edges.
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.00f, 0.30f, 0.070f, bevel: 0.018f);
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.30f, 0.40f, 0.050f, bevel: 0.016f);
                    }

                    // Frieze and cornice under the dark wall cap.
                    FaceBand(KlamathMatSlot.TrimDark, from, to, 2.34f, 2.46f, 0.052f, bevel: 0.014f, bottom: true);
                    FaceBand(KlamathMatSlot.TrimDark, from, to, 2.46f, bodyTopY, 0.072f, bevel: 0.016f, bottom: true);

                    // Framed panels of the Fallout 2 Art Deco facades: a proud frame (stiles, bottom rail, deep top rail),
                    // the panel field sunk 4 cm behind it, a stepped header at the top of every field and a thin bevelled
                    // bead running round the field.
                    const float pitch = 0.98f, frameOut = 0.040f, stileHalf = 0.095f;
                    const float railBot0 = 0.40f, railBot1 = 0.52f, railTop0 = 2.10f, railTop1 = 2.34f;
                    const float headerY0 = 1.97f, beadW = 0.024f, beadOut = 0.017f;
                    foreach (var (s0, s1) in solidIntervals)
                    {
                        float span = s1 - s0;
                        if (span < 0.60f)
                        {
                            FaceBand(KlamathMatSlot.TrimDark, s0, s1, railBot0, railTop1, frameOut, bevel: 0.012f);
                            continue;
                        }

                        FaceBand(KlamathMatSlot.TrimDark, s0, s1, railBot0, railBot1, frameOut, bevel: 0.012f);
                        FaceBand(KlamathMatSlot.TrimDark, s0, s1, railTop0, railTop1, frameOut, bevel: 0.012f, bottom: true);
                        // shadow groove splitting the top rail from the frieze
                        FaceBand(KlamathMatSlot.CavityShadow, s0, s1, 2.305f, 2.318f, frameOut + 0.002f, bevel: 0.002f);

                        int bays = Math.Max(1, (int)MathF.Round(span / pitch));
                        float bayW = span / bays;
                        for (int k = 0; k <= bays; k++)
                        {
                            float sx = s0 + k * bayW;
                            float st0 = k == 0 ? s0 : sx - stileHalf;
                            float st1 = k == bays ? s1 : sx + stileHalf;
                            if (k == 0) st1 = s0 + stileHalf * 1.1f;
                            if (k == bays) st0 = s1 - stileHalf * 1.1f;
                            FaceBand(KlamathMatSlot.TrimDark, st0, st1, railBot1 - 0.01f, railTop0 + 0.01f, frameOut, bevel: 0.012f);
                        }
                        for (int k = 0; k < bays; k++)
                        {
                            float f0 = s0 + k * bayW + (k == 0 ? stileHalf * 1.1f : stileHalf);
                            float f1 = s0 + (k + 1) * bayW - (k == bays - 1 ? stileHalf * 1.1f : stileHalf);
                            if (f1 - f0 < 0.20f) continue;
                            // stepped header block under the top rail
                            FaceBand(KlamathMatSlot.TrimDark, f0, f1, headerY0, railTop0, frameOut * 0.5f, bevel: 0.008f, bottom: true);
                            // bevelled bead round the sunk field
                            FaceBand(KlamathMatSlot.TrimDark, f0, f0 + beadW, railBot1, headerY0, beadOut, bevel: 0.007f);
                            FaceBand(KlamathMatSlot.TrimDark, f1 - beadW, f1, railBot1, headerY0, beadOut, bevel: 0.007f);
                            FaceBand(KlamathMatSlot.TrimDark, f0 + beadW, f1 - beadW, railBot1, railBot1 + beadW, beadOut, bevel: 0.007f);
                            FaceBand(KlamathMatSlot.TrimDark, f0 + beadW, f1 - beadW, headerY0 - beadW, headerY0, beadOut, bevel: 0.007f, bottom: true);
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

        if (corner.IsShackCorner)
        {
            float cx = (float)corner.Center.X;
            float cz = (float)corner.Center.Z;
            float h = (float)corner.Height;
            accums[KlamathMatSlot.ShackWood].AddChamferedBox(cx - 0.052f, cx + 0.052f, 0f, h - 0.12f, cz - 0.052f, cz + 0.052f, bevel: 0.010f);
            accums[StyleToMatSlot(corner.Style)].AddChamferedBox(cx - 0.038f, cx + 0.038f, 0f, h, cz - 0.038f, cz + 0.038f, bevel: 0.008f);
        }
        // Plain urban L / T / Cross intersections are 100% seamlessly welded by EmitWallRunGeometry priority extension & trimming!
    }

    private void BuildKlamathFittedRoof(Node3D bldgNode, KlamathRoofCluster cluster, KlamathWallPlan wallPlan, GroundPoint origin)
    {
        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);

        bool TryFindBoundaryWall(WallAxis axis, float rawEdge, float span0, float span1, bool wantShack, out KlamathWallRun matched, bool wantWarehouse = false)
        {
            matched = null!;
            double bestDist = wantWarehouse ? 2.45 : 1.45;
            foreach (KlamathWallRun r in wallPlan.Runs)
            {
                if (r.Axis != axis) continue;
                bool rShack = IsShackStyle(r.PosFaceStyle) || IsShackStyle(r.NegFaceStyle);
                if (rShack != wantShack) continue;
                bool rWarehouse = r.PosFaceStyle == KlamathWallStyle.WarehouseMetal || r.NegFaceStyle == KlamathWallStyle.WarehouseMetal;
                if (wantWarehouse != rWarehouse) continue;
                if (!wantShack && r.IsInteriorDivider) continue;
                double ov0 = Math.Max(r.From - 0.35, span0);
                double ov1 = Math.Min(r.To + 0.35, span1);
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
        var skylightGlassAccum = new WallMeshAccum();
        bool isRuined = cluster.Style == KlamathRoofStyle.RuinedRoof;
        HashSet<int>? skylightSet = cluster.SkylightSquares != null ? new HashSet<int>(cluster.SkylightSquares) : null;
        var roofKitBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);

        void AddRoofKit(string assetPath, Transform3D tf)
        {
            if (!roofKitBatches.TryGetValue(assetPath, out var list))
                roofKitBatches[assetPath] = list = new List<Transform3D>();
            list.Add(tf);
        }

        const float deckBottomY = 2.603f;
        const float deckTopY = 2.648f;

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

            bool isWarehouseRoof = cluster.Style == KlamathRoofStyle.WarehouseMetal;
            KlamathWallRun wnx = null!, wpx = null!, wnz = null!, wpz = null!;
            bool wallNegX = !hasNegX && TryFindBoundaryWall(WallAxis.Z, x0, z0, z1, false, out wnx, isWarehouseRoof);
            bool wallPosX = !hasPosX && TryFindBoundaryWall(WallAxis.Z, x1, z0, z1, false, out wpx, isWarehouseRoof);
            bool wallNegZ = !hasNegZ && TryFindBoundaryWall(WallAxis.X, z0, x0, x1, false, out wnz, isWarehouseRoof);
            bool wallPosZ = !hasPosZ && TryFindBoundaryWall(WallAxis.X, z1, x0, x1, false, out wpz, isWarehouseRoof);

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

                if (wallNegX) trimAccum.AddChamferedBox(x0 - 0.19f, x0 + 0.16f, 2.598f, deckTopY + 0.072f, z0 - 0.16f, z1 + 0.16f, bevel: 0.008f);
                if (wallPosX) trimAccum.AddChamferedBox(x1 - 0.16f, x1 + 0.19f, 2.598f, deckTopY + 0.072f, z0 - 0.16f, z1 + 0.16f, bevel: 0.008f);
                if (wallNegZ) trimAccum.AddChamferedBox(x0 - 0.16f, x1 + 0.16f, 2.598f, deckTopY + 0.072f, z0 - 0.19f, z0 + 0.16f, bevel: 0.008f);
                if (wallPosZ) trimAccum.AddChamferedBox(x0 - 0.16f, x1 + 0.16f, 2.598f, deckTopY + 0.072f, z1 - 0.16f, z1 + 0.19f, bevel: 0.008f);

                // Raised 3D industrial roof skylight monitor vent on exact FO2 extra004 warehouse roof tiles (merging adjacent skylight squares cleanly!)
                if (skylightSet != null && skylightSet.Contains(sq))
                {
                    bool skyNegX = gx > 0 && skylightSet.Contains(gz * 100 + (99 - (gx - 1)));
                    bool skyPosX = gx + 1 < 100 && skylightSet.Contains(gz * 100 + (99 - (gx + 1)));
                    float sx0 = skyNegX ? x0 : x0 + 0.14f;
                    float sx1 = skyPosX ? x1 : x1 - 0.14f;
                    float sz0 = z0 + 0.42f, sz1 = z1 - 0.42f;
                    if (sx1 - sx0 > 0.35f && sz1 - sz0 > 0.35f)
                    {
                        trimAccum.AddChamferedBox(sx0, sx1, deckTopY - 0.01f, deckTopY + 0.22f, sz0, sz1, bevel: 0.012f);
                        trimAccum.AddChamferedBox(skyNegX ? sx0 : sx0 - 0.04f, skyPosX ? sx1 : sx1 + 0.04f, deckTopY + 0.20f, deckTopY + 0.26f, sz0 - 0.04f, sz1 + 0.04f, bevel: 0.010f);
                        skylightGlassAccum.AddBox(skyNegX ? sx0 : sx0 + 0.06f, skyPosX ? sx1 : sx1 - 0.06f, deckTopY + 0.05f, deckTopY + 0.21f, sz0 - 0.018f, sz1 + 0.018f, uvScale: 1.2f,
                            emitTop: false, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: true, emitPosZ: true);
                    }
                }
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
                const float parapetBaseY = 2.60f;
                const float craterRimY = 2.58f;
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
                KlamathRoofStyle.WarehouseMetal => CreateKlamathAntiTiledRoofMaterial(
                    "KlaRoof_TarGravel", new Color(0.70f, 0.72f, 0.76f), uvWorldScale: 0.34f, roughnessScale: 0.94f, metallicScale: 0.0f, normalStrength: 1.05f, specular: 0.18f),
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
                "KlaWall_TrimDark", new Color(0.88f, 0.92f, 0.98f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.85f, useMetallicMap: false, specular: 0.12f, weatheringMode: 0f);
            bldgNode.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_ParapetFlashing",
                Mesh = _worldResources.Own(trimAccum.Commit(generateTangents: true)),
                MaterialOverride = trimMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (skylightGlassAccum.HasGeometry)
        {
            var skyMat = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.20f, 0.21f, 0.23f),
                Roughness = 0.34f,
                Metallic = 0.16f,
                EmissionEnabled = true,
                Emission = new Color(0.14f, 0.13f, 0.11f),
                EmissionEnergyMultiplier = 0.14f
            });
            bldgNode.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_SkylightGlass",
                Mesh = _worldResources.Own(skylightGlassAccum.Commit(generateTangents: false)),
                MaterialOverride = skyMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        if (roofKitBatches.Count > 0)
            EmitKlamathMultiMeshBatches(bldgNode, roofKitBatches, applyWallCutout: false, castShadow: true);
    }
}
