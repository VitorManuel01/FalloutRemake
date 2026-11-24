using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Procedural architectural wall &amp; wall-snapped roof mesh builder for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Pairs continuous dual-sided PBR walls (45°-beveled Dark Art-Deco basalt panels, 3-zone Buckner terracotta masonry over
/// dark stone dado &amp; parapet coping, smooth sinusoidal corrugated tin shacks with interior timber framing &amp; cross-braces)
/// with sculpted Blender <c>KitV2</c> corners, windows, doorways, organic fractured ruins, recessed parapet roofs, and
/// vaporized 2nd-story blasted roofs with crater-rim joists &amp; sheared rebar parapets.
/// </summary>
public partial class TemplePreview
{
    private const string KlamathWallTexDir = "res://Assets/Klamath/Downtown/Textures/";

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
        BronzeAccent = 9,
        WindowGlass = 10,
        ShackWood = 11,
        RustyRebar = 12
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

        /// <summary>
        /// Emits a 45°-chamfered architectural stone/metal trim block (pilasters, plinths, belt-courses, copings)
        /// so edges catch natural Fallout-grade bevel speculars instead of sharp voxel 90° corners.
        /// </summary>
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

        /// <summary>
        /// Emits a true smooth sinusoidal vertical corrugated tin sheet span (front &amp; back faces + thin top lip)
        /// with continuous analytical normals instead of blocky square ribs.
        /// </summary>
        public void AddSinusoidalCorrugatedWall(
            bool axisX, float perp, float a0, float a1, float y0, float y1,
            float halfThick = 0.013f, float waveAmp = 0.022f, float wavePitch = 0.155f, float uvScale = 2.4f)
        {
            float span = a1 - a0;
            if (span < 0.012f || y1 - y0 < 0.012f) return;
            int steps = Math.Max(2, (int)MathF.Ceiling(span / 0.036f));
            float da = span / steps;
            float k = MathF.Tau / wavePitch;
            float inv = 1f / uvScale;
            float vy0 = 1f - y0 * inv, vy1 = 1f - y1 * inv;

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
                        new(u0 * inv, vy0), new(u1 * inv, vy0), new(u1 * inv, vy1), new(u0 * inv, vy1),
                        nPos0, nPos1, nPos1, nPos0);
                    AddQuadSmooth(
                        new(u1, y0, zNeg1), new(u0, y0, zNeg0), new(u0, y1, zNeg0), new(u1, y1, zNeg1),
                        new(u1 * inv, vy0), new(u0 * inv, vy0), new(u0 * inv, vy1), new(u1 * inv, vy1),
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
                        new(u1 * inv, vy0), new(u0 * inv, vy0), new(u0 * inv, vy1), new(u1 * inv, vy1),
                        nPos1, nPos0, nPos0, nPos1);
                    AddQuadSmooth(
                        new(xNeg0, y0, u0), new(xNeg1, y0, u1), new(xNeg1, y1, u1), new(xNeg0, y1, u0),
                        new(u0 * inv, vy0), new(u1 * inv, vy0), new(u1 * inv, vy1), new(u0 * inv, vy1),
                        -nPos0, -nPos1, -nPos1, -nPos0);
                    AddQuad(
                        new(xNeg0, y1, u0), new(xPos0, y1, u0), new(xPos1, y1, u1), new(xNeg1, y1, u1),
                        new(xNeg0 * inv, u0 * inv), new(xPos0 * inv, u0 * inv), new(xPos1 * inv, u1 * inv), new(xNeg1 * inv, u1 * inv),
                        Vector3.Up);
                }
            }
        }

        /// <summary>
        /// Emits a true smooth sinusoidal corrugated sheet-metal roof patch over [x0..x1] x [z0..z1] with visible undulating eaves.
        /// </summary>
        public void AddSinusoidalCorrugatedRoof(
            float x0, float x1, float z0, float z1, float baseY,
            bool emitNegX, bool emitPosX, bool emitNegZ, bool emitPosZ,
            float sheetThick = 0.024f, float waveAmp = 0.022f, float wavePitch = 0.17f, float uvScale = 2.2f)
        {
            if (x1 - x0 < 0.02f || z1 - z0 < 0.02f) return;
            int steps = Math.Max(3, (int)MathF.Ceiling((x1 - x0) / 0.042f));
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
                    new(u0 * inv, z0 * inv), new(u1 * inv, z0 * inv), new(u1 * inv, z1 * inv), new(u0 * inv, z1 * inv),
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
        float specular = 0.22f)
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
            AOLightAffect = 0.55f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic
        });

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

    private Dictionary<KlamathMatSlot, StandardMaterial3D> CreateKlamathWallMaterials()
    {
        var mats = new Dictionary<KlamathMatSlot, StandardMaterial3D>
        {
            // Matte pitted pre-war dark basalt/cast-stone (metallic=0, specular=0.18 -> ZERO plastic sheen!)
            [KlamathMatSlot.DarkArtDeco] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.94f, 0.96f, 0.99f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.92f, useMetallicMap: false, specular: 0.18f),
            [KlamathMatSlot.RedBrick] = LoadKlamathWallPbrMaterial(
                "KlaWall_RedBrick", new Color(0.82f, 0.76f, 0.73f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.98f, useMetallicMap: false, specular: 0.16f),
            [KlamathMatSlot.InteriorPlaster] = LoadKlamathWallPbrMaterial(
                "KlaWall_InteriorPlaster", new Color(0.92f, 0.93f, 0.95f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.80f, useMetallicMap: false, specular: 0.16f),
            [KlamathMatSlot.ShackCorrugated] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackCorrugated", new Color(0.92f, 0.90f, 0.88f), roughnessScale: 0.84f, metallic: 0.34f, normalScale: 1.05f, useMetallicMap: true, specular: 0.34f),
            [KlamathMatSlot.ShackMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackMetal", new Color(0.92f, 0.90f, 0.88f), roughnessScale: 0.84f, metallic: 0.36f, normalScale: 1.02f, useMetallicMap: true, specular: 0.34f),
            [KlamathMatSlot.Cinderblock] = LoadKlamathWallPbrMaterial(
                "KlaWall_Cinderblock", new Color(0.88f, 0.88f, 0.90f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.85f, useMetallicMap: false, specular: 0.18f),

            [KlamathMatSlot.WallCap] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.76f, 0.78f, 0.82f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.72f, useMetallicMap: false, specular: 0.16f),
            [KlamathMatSlot.TrimDark] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(1.14f, 1.15f, 1.18f), roughnessScale: 0.92f, metallic: 0.0f, normalScale: 0.78f, useMetallicMap: false, specular: 0.22f),
            [KlamathMatSlot.TrimBrickStone] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(1.06f, 1.04f, 1.04f), roughnessScale: 0.94f, metallic: 0.0f, normalScale: 0.80f, useMetallicMap: false, specular: 0.20f),
            [KlamathMatSlot.BronzeAccent] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.50f, 0.36f, 0.20f),
                Roughness = 0.50f,
                Metallic = 0.64f,
                MetallicSpecular = 0.55f
            }),
            [KlamathMatSlot.WindowGlass] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.28f, 0.31f, 0.34f),
                Roughness = 0.26f,
                Metallic = 0.18f,
                MetallicSpecular = 0.65f
            }),
            [KlamathMatSlot.ShackWood] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.30f, 0.20f, 0.13f),
                Roughness = 0.93f,
                Metallic = 0.0f,
                MetallicSpecular = 0.14f
            }),
            [KlamathMatSlot.RustyRebar] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.11f, 0.08f),
                Roughness = 0.84f,
                Metallic = 0.38f,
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
        KlamathWallStyle.RedBrick => 1.65f,
        KlamathWallStyle.InteriorPlaster => 2.4f,
        KlamathWallStyle.Cinderblock => 1.8f,
        KlamathWallStyle.ShackCorrugated => 2.4f,
        KlamathWallStyle.ShackMetal => 2.2f,
        _ => 2.2f
    };

    private static bool IsShackStyle(KlamathWallStyle s) =>
        s is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    private static bool IsDoorOpeningKind(KlamathOpeningKind k) =>
        k is KlamathOpeningKind.Door or KlamathOpeningKind.ArtDecoDoor or KlamathOpeningKind.VicBulkheadDoor;

    /// <summary>
    /// Builds continuous procedural <see cref="ArrayMesh"/> batches for every <see cref="KlamathWallRun"/> and
    /// interior <see cref="KlamathCornerJoint"/> (exterior corners, windows, Art-Deco doorways, Vic's hero modules,
    /// and fractured ruins are spawned as sculpted Blender <c>KitV2</c> GLB batches in <see cref="BuildKlamathDowntown"/>).
    /// </summary>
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
            bool hasNormalMap = slot <= KlamathMatSlot.TrimBrickStone;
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
        bool isCorrugated = run.NegFaceStyle == KlamathWallStyle.ShackCorrugated || run.PosFaceStyle == KlamathWallStyle.ShackCorrugated;
        KlamathMatSlot capSlot = isShack ? negSlot : KlamathMatSlot.WallCap;
        KlamathMatSlot jambSlot = isShack ? KlamathMatSlot.ShackWood : KlamathMatSlot.TrimDark;

        void EmitDualWallSlab(
            float a0, float a1, float y0, float y1,
            bool emitTop, bool emitBottom, bool emitStartCap, bool emitEndCap)
        {
            if (a1 - a0 < 0.005f || y1 - y0 < 0.005f) return;
            if (isCorrugated)
            {
                accums[KlamathMatSlot.ShackCorrugated].AddSinusoidalCorrugatedWall(axisX, perp, a0, a1, y0, y1, uvScale: negUv);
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

        void EmitChamferedLocal(KlamathMatSlot slot, float a0, float a1, float y0, float y1, float p0, float p1, float bevel = 0.016f, float uvScale = 1.6f, bool emitBottom = false)
        {
            if (a1 - a0 < 0.003f || y1 - y0 < 0.003f || p1 - p0 < 0.003f) return;
            if (axisX)
                accums[slot].AddChamferedBox(a0, a1, y0, y1, perp + p0, perp + p1, bevel, uvScale, emitBottom);
            else
                accums[slot].AddChamferedBox(perp + p0, perp + p1, y0, y1, a0, a1, bevel, uvScale, emitBottom);
        }

        var solidIntervals = new List<(float A0, float A1)>();
        float cur = from;

        foreach (KlamathWallOpening op in run.Openings)
        {
            // VicBulkheadDoor & VicShutterHatch are full-height sculpted Blender hero wall bays!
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

            if (ob > 0.02f)
                EmitDualWallSlab(o0, o1, 0f, ob, emitTop: true, emitBottom: false, emitStartCap: false, emitEndCap: false);

            if (ot < h - 0.02f)
                EmitDualWallSlab(o0, o1, ot, h, emitTop: true, emitBottom: true, emitStartCap: false, emitEndCap: false);

            // Standard interior / brick / shack doorways get 45°-chamfered doorframes;
            // ArtDecoDoor, Window, and ShackWindow use sculpted Blender KitV2 GLBs!
            if (op.Kind == KlamathOpeningKind.Door)
            {
                if (isShack)
                {
                    float frameW = 0.045f;
                    float frameOut = ht + 0.028f;
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, o0, o0 + frameW, 0f, ot, -frameOut, frameOut, bevel: 0.008f);
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, o1 - frameW, o1, 0f, ot, -frameOut, frameOut, bevel: 0.008f);
                    EmitChamferedLocal(KlamathMatSlot.ShackWood, o0 - 0.02f, o1 + 0.02f, ot - 0.035f, ot + 0.035f, -frameOut, frameOut, bevel: 0.008f, emitBottom: true);
                }
                else
                {
                    float frameW = 0.068f;
                    float frameOut = ht + 0.036f;
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, o0, o0 + frameW, 0f, ot, -frameOut, frameOut, bevel: 0.014f);
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, o1 - frameW, o1, 0f, ot, -frameOut, frameOut, bevel: 0.014f);
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, o0 - 0.045f, o1 + 0.045f, ot - 0.03f, ot + 0.085f, -(ht + 0.046f), ht + 0.046f, bevel: 0.016f, emitBottom: true);
                }
            }

            cur = o1;
        }

        if (to > cur + 0.01f)
        {
            EmitDualWallSlab(cur, to, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
            solidIntervals.Add((cur, to));
        }

        // Shack interior wooden rails, vertical studs & standing seams (strictly on interior face(s), 12cm below tin lip!)
        if (isShack)
        {
            if (!isCorrugated)
            {
                // Riveted steel panel standing seams on ShackMetal runs (outside Vic's bulkhead bay)
                foreach (var (s0, s1) in solidIntervals)
                {
                    for (float sx = s0 + 0.95f; sx < s1 - 0.35f; sx += 0.95f)
                        EmitChamferedLocal(KlamathMatSlot.TrimDark, sx - 0.022f, sx + 0.022f, 0f, h, -(ht + 0.014f), ht + 0.014f, bevel: 0.006f);
                }
            }

            float beamIn = ht + 0.014f;
            float beamOut = ht + 0.092f;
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

                // Mid-height horizontal waist girt on interior dividers (matching Vic's interior partition!)
                if (run.IsInteriorDivider && span > 1.35f)
                {
                    if (emitNegBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 1.08f, 1.17f, -beamOut, -beamIn, bevel: 0.009f, emitBottom: true);
                    if (emitPosBeam) EmitChamferedLocal(KlamathMatSlot.ShackWood, s0, s1, 1.08f, 1.17f, beamIn, beamOut, bevel: 0.009f, emitBottom: true);
                }
            }
            return;
        }

        // Exterior urban architectural detailing:
        // - Buckner House (RedBrick): 3-zone dark stone dado (0..0.56) + belt-course (0.56..0.68) + terracotta blocks + entablature (2.30..2.46) + coping (2.46..2.60)
        // - Dark Art-Deco: beveled plinth (0..0.36), recessed basalt panels w/ chamfered vertical pilasters & upper panel header (2.28..2.38), stepped parapet coping (2.38..2.60)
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

                // Non-door intervals along the lower wall for plinth/dado moldings
                var baseSpans = new List<(float A0, float A1)>();
                float pCur = from;
                foreach (KlamathWallOpening op in run.Openings)
                {
                    if (!IsDoorOpeningKind(op.Kind)) continue;
                    float d0 = MathF.Max(pCur, (float)(op.CenterAlong - op.Width * 0.5) - 0.04f);
                    float d1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5) + 0.04f);
                    if (d0 > pCur + 0.05f) baseSpans.Add((pCur, d0));
                    pCur = d1;
                }
                if (to > pCur + 0.05f) baseSpans.Add((pCur, to));

                if (!isArtDeco)
                {
                    // Buckner House 3-zone elevation (exact match to nec058 & Kla_V2_Corner_BrickQuoin!)
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.00f, 0.56f, 0.036f, bevel: 0.018f);
                        FaceBand(KlamathMatSlot.TrimBrickStone, b0, b1, 0.56f, 0.68f, 0.052f, bevel: 0.015f, bottom: true);
                    }
                    FaceBand(KlamathMatSlot.TrimBrickStone, from, to, h - 0.30f, h - 0.14f, 0.038f, bevel: 0.014f, bottom: true);
                    // Full-width parapet coping cap across top of wall
                    EmitChamferedLocal(KlamathMatSlot.TrimBrickStone, from, to, h - 0.14f, h + 0.01f, -(ht + 0.052f), ht + 0.052f, bevel: 0.018f, emitBottom: true);
                }
                else
                {
                    // Dark Art-Deco stepped plinth, sunken panel header, chamfered pilasters, and stepped parapet coping!
                    foreach (var (b0, b1) in baseSpans)
                    {
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.00f, 0.30f, 0.042f, bevel: 0.018f);
                        FaceBand(KlamathMatSlot.TrimDark, b0, b1, 0.30f, 0.37f, 0.028f, bevel: 0.012f);
                    }

                    // Stepped upper frieze + full-width overhanging stone parapet coping
                    FaceBand(KlamathMatSlot.TrimDark, from, to, h - 0.22f, h - 0.11f, 0.034f, bevel: 0.014f, bottom: true);
                    EmitChamferedLocal(KlamathMatSlot.TrimDark, from, to, h - 0.11f, h + 0.01f, -(ht + 0.050f), ht + 0.050f, bevel: 0.018f, emitBottom: true);

                    const float pitch = 1.05f;
                    foreach (var (s0, s1) in solidIntervals)
                    {
                        float span = s1 - s0;
                        if (span < 0.52f) continue;
                        // Upper recessed panel header bar framing each solid Art-Deco panel bay
                        FaceBand(KlamathMatSlot.TrimDark, s0 + 0.04f, s1 - 0.04f, h - 0.31f, h - 0.22f, 0.020f, bevel: 0.010f, bottom: true);

                        int count = Math.Max(1, (int)MathF.Floor(span / pitch));
                        float step = span / (count + 1);
                        for (int k = 1; k <= count; k++)
                        {
                            float cx = s0 + k * step;
                            if (cx - from < 0.30f || to - cx < 0.30f) continue;
                            // Twin-stepped chamfered Art-Deco vertical pilaster
                            FaceBand(KlamathMatSlot.TrimDark, cx - 0.068f, cx + 0.068f, 0.36f, h - 0.22f, 0.026f, bevel: 0.012f);
                            FaceBand(KlamathMatSlot.TrimDark, cx - 0.034f, cx + 0.034f, 0.40f, h - 0.26f, 0.042f, bevel: 0.010f);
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
        // All exterior urban, brick & shack corners use sculpted Blender KitV2 GLBs!
        if (KlamathSceneryCatalog.CornerModuleAsset(corner.Kind) != null)
            return;

        float cx = (float)corner.Center.X;
        float cz = (float)corner.Center.Z;
        float hs = (float)(corner.Size * 0.5);
        float h = (float)corner.Height;

        if (corner.IsShackCorner)
        {
            accums[KlamathMatSlot.ShackWood].AddChamferedBox(cx - 0.052f, cx + 0.052f, 0f, h - 0.12f, cz - 0.052f, cz + 0.052f, bevel: 0.010f);
            accums[StyleToMatSlot(corner.Style)].AddChamferedBox(cx - 0.036f, cx + 0.036f, 0f, h, cz - 0.036f, cz + 0.036f, bevel: 0.008f);
            return;
        }

        KlamathMatSlot bodySlot = StyleToMatSlot(corner.Style);
        accums[bodySlot].AddChamferedBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, bevel: 0.016f, uvScale: StyleUvScale(corner.Style));
    }

    /// <summary>
    /// Builds a precision wall-snapped 3D roof for <paramref name="cluster"/>:
    /// - <see cref="KlamathRoofStyle.FlatWoodMetal"/> &amp; <see cref="KlamathRoofStyle.FlatTar"/>: recessed 15cm inside enclosing parapet walls (ZERO street overhang!).
    /// - <see cref="KlamathRoofStyle.CorrugatedShack"/>: sinusoidal corrugated tin sheet snapped to exact shack walls + crisp 22cm eaves + wooden rafters.
    /// - <see cref="KlamathRoofStyle.RuinedRoof"/>: scorched 2nd-story floor rubble snapped inside enclosing walls, sagging toward open blast craters,
    ///   paired with <c>Kla_V2_RuinedRoof_CraterRim_2m.glb</c> cantilevered charred joists and <c>Kla_V2_UpperBlastParapet_2m.glb</c> sheared 2nd-story rebar parapets!
    /// </summary>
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
            var woodAccum = new WallMeshAccum();
            float roofBaseY = (float)KlamathWallBuilder.ShackWallHeight - 0.015f;
            const float eaveOverhang = 0.22f;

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

                float ex0 = x0 - (hasNegX ? 0f : eaveOverhang);
                float ex1 = x1 + (hasPosX ? 0f : eaveOverhang);
                float ez0 = z0 - (hasNegZ ? 0f : eaveOverhang);
                float ez1 = z1 + (hasPosZ ? 0f : eaveOverhang);

                sheetAccum.AddSinusoidalCorrugatedRoof(
                    ex0, ex1, ez0, ez1, roofBaseY,
                    emitNegX: !hasNegX, emitPosX: !hasPosX, emitNegZ: !hasNegZ, emitPosZ: !hasPosZ);

                // Under-eave timber purlin rafters tucked cleanly along exterior edges
                if (!hasPosZ) woodAccum.AddChamferedBox(ex0 + 0.04f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, z1 - 0.08f, ez1 - 0.04f, bevel: 0.008f, emitBottom: true);
                if (!hasNegZ) woodAccum.AddChamferedBox(ex0 + 0.04f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, ez0 + 0.04f, z0 + 0.08f, bevel: 0.008f, emitBottom: true);
                if (!hasNegX) woodAccum.AddChamferedBox(ex0 + 0.04f, x0 + 0.08f, roofBaseY - 0.055f, roofBaseY + 0.005f, z0, z1, bevel: 0.008f, emitBottom: true);
                if (!hasPosX) woodAccum.AddChamferedBox(x1 - 0.08f, ex1 - 0.04f, roofBaseY - 0.055f, roofBaseY + 0.005f, z0, z1, bevel: 0.008f, emitBottom: true);
            }

            if (sheetAccum.HasGeometry)
            {
                StandardMaterial3D sheetMat = LoadKlamathWallPbrMaterial(
                    "KlaWall_ShackCorrugated", new Color(0.90f, 0.88f, 0.86f), roughnessScale: 0.80f, metallic: 0.38f, normalScale: 1.05f, useMetallicMap: true, specular: 0.36f);
                bldgNode.AddChild(new MeshInstance3D
                {
                    Name = $"{cluster.Id}_CorrugatedSheet",
                    Mesh = _worldResources.Own(sheetAccum.Commit(generateTangents: true)),
                    MaterialOverride = sheetMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                });
            }
            if (woodAccum.HasGeometry)
            {
                var woodMat = _worldResources.Own(new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.19f, 0.12f), Roughness = 0.93f });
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
        var parapetTransforms = new List<Transform3D>();
        var craterTransforms = new List<Transform3D>();

        // Recessed at Y = 2.39..2.45m so 2.60m exterior walls form a crisp 15cm 4-sided raised parapet!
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

                // Dark inner parapet flashing cant-strip along wall perimeter (grounds roof cleanly into parapet!)
                if (wallNegX) trimAccum.AddChamferedBox(x0, x0 + 0.22f, deckTopY, deckTopY + 0.045f, z0, z1, bevel: 0.012f);
                if (wallPosX) trimAccum.AddChamferedBox(x1 - 0.22f, x1, deckTopY, deckTopY + 0.045f, z0, z1, bevel: 0.012f);
                if (wallNegZ) trimAccum.AddChamferedBox(x0, x1, deckTopY, deckTopY + 0.045f, z0, z0 + 0.22f, bevel: 0.012f);
                if (wallPosZ) trimAccum.AddChamferedBox(x0, x1, deckTopY, deckTopY + 0.045f, z1 - 0.22f, z1, bevel: 0.012f);
            }
            else
            {
                bool craterNegX = !hasNegX && !wallNegX;
                bool craterPosX = !hasPosX && !wallPosX;
                bool craterNegZ = !hasNegZ && !wallNegZ;
                bool craterPosZ = !hasPosZ && !wallPosZ;

                // Sag roof corners organically downward (-7cm) wherever the 2nd-story floor collapsed into a blast crater!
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

                // Scorched collapsed 2nd-story beam / rubble mound relief on surviving roof squares
                uint hSeed = (uint)(sq * 2654435761u);
                if ((hSeed % 5u) == 0u && !craterNegX && !craterPosX && !craterNegZ && !craterPosZ)
                {
                    float mx = 0.5f * (x0 + x1) + (((hSeed >> 8) & 15) / 15f - 0.5f) * 0.45f;
                    float mz = 0.5f * (z0 + z1) + (((hSeed >> 12) & 15) / 15f - 0.5f) * 0.45f;
                    trimAccum.AddChamferedBox(mx - 0.55f, mx + 0.55f, deckTopY - 0.01f, deckTopY + 0.085f, mz - 0.14f, mz + 0.14f, bevel: 0.022f);
                }

                // Queue sheared-off 2nd-story concrete + bent rebar parapets on exterior walls, and cantilevered charred joists on crater rims!
                const float parapetBaseY = 2.55f;
                const float craterRimY = 2.39f;
                float spanZ = z1 - z0, spanX = x1 - x0;
                float midZ = 0.5f * (z0 + z1), midX = 0.5f * (x0 + x1);

                if (wallNegX)
                    parapetTransforms.Add(new Transform3D(new Basis(Vector3.Up, -Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 2.0f, 1f, 1f)), new Vector3((float)wnx.Perp, parapetBaseY, midZ)));
                else if (craterNegX)
                    craterTransforms.Add(new Transform3D(new Basis(Vector3.Up, -Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 1.8f, 1f, 1f)), new Vector3(x0, craterRimY, midZ)));

                if (wallPosX)
                    parapetTransforms.Add(new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 2.0f, 1f, 1f)), new Vector3((float)wpx.Perp, parapetBaseY, midZ)));
                else if (craterPosX)
                    craterTransforms.Add(new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(spanZ / 1.8f, 1f, 1f)), new Vector3(x1, craterRimY, midZ)));

                if (wallNegZ)
                    parapetTransforms.Add(new Transform3D(new Basis(Vector3.Up, Mathf.Pi) * Basis.FromScale(new Vector3(spanX / 2.0f, 1f, 1f)), new Vector3(midX, parapetBaseY, (float)wnz.Perp)));
                else if (craterNegZ)
                    craterTransforms.Add(new Transform3D(new Basis(Vector3.Up, Mathf.Pi) * Basis.FromScale(new Vector3(spanX / 1.8f, 1f, 1f)), new Vector3(midX, craterRimY, z0)));

                if (wallPosZ)
                    parapetTransforms.Add(new Transform3D(Basis.FromScale(new Vector3(spanX / 2.0f, 1f, 1f)), new Vector3(midX, parapetBaseY, (float)wpz.Perp)));
                else if (craterPosZ)
                    craterTransforms.Add(new Transform3D(Basis.FromScale(new Vector3(spanX / 1.8f, 1f, 1f)), new Vector3(midX, craterRimY, z1)));
            }
        }

        if (deckAccum.HasGeometry)
        {
            StandardMaterial3D deckMat = cluster.Style switch
            {
                KlamathRoofStyle.FlatTar => LoadKlamathWallPbrMaterial(
                    "KlaRoof_TarGravel", new Color(0.92f, 0.92f, 0.94f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.92f, useMetallicMap: false, specular: 0.16f),
                KlamathRoofStyle.RuinedRoof => LoadKlamathWallPbrMaterial(
                    "KlaRoof_Blasted2F", new Color(0.95f, 0.92f, 0.90f), roughnessScale: 0.97f, metallic: 0.0f, normalScale: 1.05f, useMetallicMap: false, specular: 0.14f),
                _ => LoadKlamathWallPbrMaterial(
                    "KlaRoof_RibbedRust", new Color(0.92f, 0.90f, 0.88f), roughnessScale: 0.88f, metallic: 0.18f, normalScale: 0.96f, useMetallicMap: true, specular: 0.24f)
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
                "KlaWall_DarkArtDeco", new Color(0.86f, 0.86f, 0.88f), roughnessScale: 0.95f, metallic: 0.0f, normalScale: 0.78f, useMetallicMap: false, specular: 0.16f);
            bldgNode.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_ParapetFlashing",
                Mesh = _worldResources.Own(trimAccum.Commit(generateTangents: true)),
                MaterialOverride = trimMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (parapetTransforms.Count > 0 || craterTransforms.Count > 0)
        {
            var roofKitBatches = new Dictionary<string, List<Transform3D>>(StringComparer.OrdinalIgnoreCase);
            if (parapetTransforms.Count > 0)
                roofKitBatches[KlamathSceneryCatalog.UpperBlastParapetAsset] = parapetTransforms;
            if (craterTransforms.Count > 0)
                roofKitBatches[KlamathSceneryCatalog.RuinedRoofCraterRimAsset] = craterTransforms;
            EmitKlamathMultiMeshBatches(bldgNode, roofKitBatches, applyWallCutout: false, castShadow: true);
        }
    }
}
