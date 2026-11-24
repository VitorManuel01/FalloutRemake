using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Procedural continuous architectural mesh builder for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Renders dual-sided PBR walls with seamless world-space meter UVs, narrow Fallout 2 2x6 vertical barred
/// glass-block windows, compact wood/mesh shack windows, recessed doorframes, Art-Deco exterior relief pilasters,
/// watertight stepped bronze-finned Art-Deco corners, thin wood-framed corrugated tin shacks (Vic's Shack &amp;
/// Outhouses), and seamless crumbled Dark Art-Deco ruined walls with dark rubble &amp; exposed rusty rebar.
/// Every generated mesh integrates directly with <see cref="TemplePreview.ApplyWallCutoutToMesh"/>.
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

        /// <summary>
        /// Appends one outward-facing quad (p00=bottom-left, p10=bottom-right, p11=top-right, p01=top-left).
        /// Automatically enforces Godot 4 clockwise front-face winding relative to <paramref name="normal"/>.
        /// </summary>
        public void AddQuad(
            Vector3 p00, Vector3 p10, Vector3 p11, Vector3 p01,
            Vector2 uv00, Vector2 uv10, Vector2 uv11, Vector2 uv01,
            Vector3 normal)
        {
            Vector3 cross = (p10 - p00).Cross(p11 - p00);
            bool cw = cross.Dot(normal) < 0f;
            _hasVerts = true;
            if (cw)
            {
                EmitVert(p00, uv00, normal); EmitVert(p10, uv10, normal); EmitVert(p11, uv11, normal);
                EmitVert(p00, uv00, normal); EmitVert(p11, uv11, normal); EmitVert(p01, uv01, normal);
            }
            else
            {
                EmitVert(p00, uv00, normal); EmitVert(p11, uv11, normal); EmitVert(p10, uv10, normal);
                EmitVert(p00, uv00, normal); EmitVert(p01, uv01, normal); EmitVert(p11, uv11, normal);
            }
        }

        /// <summary>Appends a solid axis-aligned box with clean world-space meter UVs.</summary>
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
        bool useMetallicMap)
    {
        var mat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = tint,
            Roughness = roughnessScale,
            Metallic = metallic,
            MetallicSpecular = 0.45f,
            NormalEnabled = true,
            NormalScale = normalScale,
            AOEnabled = true,
            AOLightAffect = 0.45f,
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
            [KlamathMatSlot.DarkArtDeco] = LoadKlamathWallPbrMaterial(
                "KlaWall_DarkArtDeco", new Color(0.95f, 0.97f, 1.00f), roughnessScale: 0.92f, metallic: 0.06f, normalScale: 0.78f, useMetallicMap: false),
            [KlamathMatSlot.RedBrick] = LoadKlamathWallPbrMaterial(
                "KlaWall_RedBrick", new Color(0.84f, 0.76f, 0.72f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.92f, useMetallicMap: false),
            [KlamathMatSlot.InteriorPlaster] = LoadKlamathWallPbrMaterial(
                "KlaWall_InteriorPlaster", new Color(0.88f, 0.90f, 0.94f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.70f, useMetallicMap: false),
            [KlamathMatSlot.ShackCorrugated] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackCorrugated", new Color(0.84f, 0.82f, 0.80f), roughnessScale: 0.78f, metallic: 0.42f, normalScale: 1.15f, useMetallicMap: true),
            [KlamathMatSlot.ShackMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackMetal", new Color(0.82f, 0.78f, 0.74f), roughnessScale: 0.80f, metallic: 0.44f, normalScale: 1.10f, useMetallicMap: true),
            [KlamathMatSlot.Cinderblock] = LoadKlamathWallPbrMaterial(
                "KlaWall_Cinderblock", new Color(0.88f, 0.88f, 0.90f), roughnessScale: 0.96f, metallic: 0.0f, normalScale: 0.85f, useMetallicMap: false),

            [KlamathMatSlot.WallCap] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.14f, 0.15f, 0.16f),
                Roughness = 0.92f,
                Metallic = 0.0f,
                MetallicSpecular = 0.25f
            }),
            [KlamathMatSlot.TrimDark] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.23f, 0.24f, 0.27f),
                Roughness = 0.74f,
                Metallic = 0.16f,
                MetallicSpecular = 0.48f
            }),
            [KlamathMatSlot.TrimBrickStone] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.27f, 0.25f, 0.24f),
                Roughness = 0.86f,
                Metallic = 0.04f,
                MetallicSpecular = 0.32f
            }),
            [KlamathMatSlot.BronzeAccent] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.50f, 0.37f, 0.20f),
                Roughness = 0.48f,
                Metallic = 0.62f,
                MetallicSpecular = 0.65f
            }),
            [KlamathMatSlot.WindowGlass] = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.30f, 0.33f, 0.36f),
                Roughness = 0.24f,
                Metallic = 0.20f,
                MetallicSpecular = 0.78f
            }),
            [KlamathMatSlot.ShackWood] = _worldResources.Own(new StandardMaterial3D
            {
                // Weathered Oregon timber posts, top rails & framing beams inside corrugated tin shacks
                AlbedoColor = new Color(0.30f, 0.20f, 0.13f),
                Roughness = 0.92f,
                Metallic = 0.0f,
                MetallicSpecular = 0.18f
            }),
            [KlamathMatSlot.RustyRebar] = _worldResources.Own(new StandardMaterial3D
            {
                // Exposed oxidized iron rebar protruding from crumbled pre-war Dark Art-Deco ruins
                AlbedoColor = new Color(0.16f, 0.10f, 0.08f),
                Roughness = 0.82f,
                Metallic = 0.42f,
                MetallicSpecular = 0.38f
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
        KlamathWallStyle.InteriorPlaster => 2.5f,
        KlamathWallStyle.Cinderblock => 1.8f,
        KlamathWallStyle.ShackCorrugated => 2.55f,
        KlamathWallStyle.ShackMetal => 2.55f,
        _ => 2.4f
    };

    private static bool IsShackStyle(KlamathWallStyle s) =>
        s is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    /// <summary>
    /// Builds continuous procedural <see cref="ArrayMesh"/> batches for every <see cref="KlamathWallRun"/>,
    /// <see cref="KlamathCornerJoint"/>, and crumbled <see cref="KlamathRuinRun"/> in <paramref name="plan"/>.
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

        foreach (KlamathRuinRun ruin in plan.Ruins)
            EmitRuinRunGeometry(ruin, accums);

        foreach (var (slot, accum) in accums)
        {
            if (!accum.HasGeometry) continue;
            bool hasNormalMap = slot <= KlamathMatSlot.Cinderblock;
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

        void EmitDualWallSlab(
            float a0, float a1, float y0, float y1,
            bool emitTop, bool emitBottom, bool emitStartCap, bool emitEndCap)
        {
            if (a1 - a0 < 0.005f || y1 - y0 < 0.005f) return;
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
                    accums[capSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
                        emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);
                if (emitBottom || emitStartCap || emitEndCap)
                    accums[jambSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
                        emitTop: false, emitBottom: emitBottom, emitNegX: emitStartCap, emitPosX: emitEndCap, emitNegZ: false, emitPosZ: false);
            }
            else
            {
                accums[negSlot].AddBox(x0, x1, y0, y1, z0, z1, negUv,
                    emitTop: false, emitBottom: false, emitNegX: true, emitPosX: false, emitNegZ: false, emitPosZ: false);
                accums[posSlot].AddBox(x0, x1, y0, y1, z0, z1, posUv,
                    emitTop: false, emitBottom: false, emitNegX: false, emitPosX: true, emitNegZ: false, emitPosZ: false);
                if (emitTop)
                    accums[capSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
                        emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);
                if (emitBottom || emitStartCap || emitEndCap)
                    accums[jambSlot].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
                        emitTop: false, emitBottom: emitBottom, emitNegX: false, emitPosX: false, emitNegZ: emitStartCap, emitPosZ: emitEndCap);
            }
        }

        void EmitWallLocalBox(KlamathMatSlot slot, float a0, float a1, float y0, float y1, float p0, float p1, float uvScale = 1.5f)
        {
            if (a1 - a0 < 0.002f || y1 - y0 < 0.002f || p1 - p0 < 0.002f) return;
            if (axisX)
                accums[slot].AddBox(a0, a1, y0, y1, perp + p0, perp + p1, uvScale, emitTop: true, emitBottom: true);
            else
                accums[slot].AddBox(perp + p0, perp + p1, y0, y1, a0, a1, uvScale, emitTop: true, emitBottom: true);
        }

        var solidIntervals = new List<(float A0, float A1)>();
        float cur = from;

        foreach (KlamathWallOpening op in run.Openings)
        {
            float o0 = MathF.Max(cur, (float)(op.CenterAlong - op.Width * 0.5));
            float o1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5));
            if (o1 - o0 < 0.12f) continue;

            if (o0 > cur + 0.01f)
            {
                EmitDualWallSlab(cur, o0, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
                solidIntervals.Add((cur, o0));
            }

            float ob = Math.Clamp((float)op.BottomY, 0f, h - 0.15f);
            float ot = Math.Clamp((float)op.TopY, ob + 0.15f, h - 0.10f);

            if (ob > 0.02f)
                EmitDualWallSlab(o0, o1, 0f, ob, emitTop: true, emitBottom: false, emitStartCap: false, emitEndCap: false);

            if (ot < h - 0.02f)
                EmitDualWallSlab(o0, o1, ot, h, emitTop: true, emitBottom: true, emitStartCap: false, emitEndCap: false);

            if (op.Kind == KlamathOpeningKind.Door)
            {
                if (isShack)
                {
                    // Thin rusted sheet-metal doorway trim (NOT a chunky wooden or brick frame!)
                    float frameW = 0.036f;
                    float frameOut = ht + 0.022f;
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o0 + frameW, 0f, ot, -frameOut, frameOut);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o1 - frameW, o1, 0f, ot, -frameOut, frameOut);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o1, ot - 0.032f, ot + 0.032f, -frameOut, frameOut);
                }
                else
                {
                    float frameW = 0.062f;
                    float frameOut = ht + 0.032f;
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o0 + frameW, 0f, ot, -frameOut, frameOut);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o1 - frameW, o1, 0f, ot, -frameOut, frameOut);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.03f, o1 + 0.03f, ot - 0.04f, ot + 0.065f, -(ht + 0.038f), ht + 0.038f);
                }
            }
            else if (op.Kind == KlamathOpeningKind.ShackWindow)
            {
                // Compact wood/iron framed shack window with wire-mesh grille (Vic's Shack NW & SE windows!)
                float fW = 0.055f;
                float fOut = ht + 0.032f;
                EmitWallLocalBox(KlamathMatSlot.ShackWood, o0, o0 + fW, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.ShackWood, o1 - fW, o1, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.ShackWood, o0 - 0.03f, o1 + 0.03f, ob - 0.045f, ob + 0.045f, -(ht + 0.042f), ht + 0.042f);
                EmitWallLocalBox(KlamathMatSlot.ShackWood, o0 - 0.03f, o1 + 0.03f, ot - 0.045f, ot + 0.045f, -(ht + 0.042f), ht + 0.042f);

                float inner0 = o0 + fW;
                float inner1 = o1 - fW;
                float innerB = ob + 0.04f;
                float innerT = ot - 0.04f;
                EmitWallLocalBox(KlamathMatSlot.WindowGlass, inner0, inner1, innerB, innerT, -0.025f, 0.025f);

                // 4x3 weathered iron wire-mesh / shutter bars
                for (int c = 1; c < 4; c++)
                {
                    float xa = inner0 + (inner1 - inner0) * (c / 4f);
                    EmitWallLocalBox(KlamathMatSlot.RustyRebar, xa - 0.014f, xa + 0.014f, innerB, innerT, -0.042f, 0.042f);
                }
                for (int r = 1; r < 3; r++)
                {
                    float ya = innerB + (innerT - innerB) * (r / 3f);
                    EmitWallLocalBox(KlamathMatSlot.RustyRebar, inner0, inner1, ya - 0.014f, ya + 0.014f, -0.042f, 0.042f);
                }
            }
            else
            {
                // Narrow vertical Fallout 2 barred glass-block window (0.58m x 1.66m, 2 columns x 6 rows!)
                float fW = 0.048f;
                float fOut = ht + 0.024f;
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o0 + fW, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o1 - fW, o1, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.03f, o1 + 0.03f, ob - 0.045f, ob + 0.045f, -(ht + 0.04f), ht + 0.04f);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.03f, o1 + 0.03f, ot - 0.045f, ot + 0.045f, -(ht + 0.04f), ht + 0.04f);

                float inner0 = o0 + fW;
                float inner1 = o1 - fW;
                float innerB = ob + 0.04f;
                float innerT = ot - 0.04f;
                float glassHalfT = MathF.Max(0.03f, ht - 0.085f);
                EmitWallLocalBox(KlamathMatSlot.WindowGlass, inner0, inner1, innerB, innerT, -glassHalfT, glassHalfT);

                float barHalfT = glassHalfT + 0.032f;
                float midA = (inner0 + inner1) * 0.5f;
                EmitWallLocalBox(KlamathMatSlot.TrimDark, midA - 0.018f, midA + 0.018f, innerB, innerT, -barHalfT, barHalfT);
                for (int r = 1; r < 6; r++)
                {
                    float yBar = innerB + (innerT - innerB) * (r / 6f);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, inner0, inner1, yBar - 0.017f, yBar + 0.017f, -barHalfT, barHalfT);
                }
            }

            cur = o1;
        }

        if (to > cur + 0.01f)
        {
            EmitDualWallSlab(cur, to, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
            solidIntervals.Add((cur, to));
        }

        // Real 3D vertical corrugated galvanized/rusted sheet-metal ribs + recessed INTERIOR-ONLY wooden framing!
        // Exterior street faces are 100% pure thin vertical corrugated tin ("telha de zinco") with ZERO wood grid!
        if (isShack)
        {
            // Emit real 3D vertical corrugation ridges every 0.14m along every solid sheet-metal span!
            const float ribPitch = 0.14f;
            const float ribHalfW = 0.034f;
            float ribOut = ht + 0.020f;
            foreach (var (s0, s1) in solidIntervals)
            {
                for (float rx = s0 + 0.07f; rx < s1 - 0.05f; rx += ribPitch)
                {
                    EmitWallLocalBox(negSlot, rx - ribHalfW, rx + ribHalfW, 0f, h, -ribOut, ribOut, negUv);
                }
            }
            // Also emit corrugation ribs on window sills & door/window lintels
            foreach (KlamathWallOpening op in run.Openings)
            {
                float o0 = MathF.Max(from, (float)(op.CenterAlong - op.Width * 0.5));
                float o1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5));
                float ob = Math.Clamp((float)op.BottomY, 0f, h - 0.15f);
                float ot = Math.Clamp((float)op.TopY, ob + 0.15f, h - 0.10f);
                for (float rx = o0 + 0.07f; rx < o1 - 0.05f; rx += ribPitch)
                {
                    if (ob > 0.04f)
                        EmitWallLocalBox(negSlot, rx - ribHalfW, rx + ribHalfW, 0f, ob, -ribOut, ribOut, negUv);
                    if (ot < h - 0.04f)
                        EmitWallLocalBox(negSlot, rx - ribHalfW, rx + ribHalfW, ot, h, -ribOut, ribOut, negUv);
                }
            }

            // Recessed timber framing strictly on the INTERIOR face(s) — sitting 12cm BELOW the thin corrugated metal top
            // so the corrugated sheet edge sticks cleanly above the wood rail (exact Fallout 2 Vic's Shack & Outhouse look!)
            float beamIn = ht + 0.015f;
            float beamOut = ht + 0.095f;
            bool emitNegBeam = run.NegIsInside;
            bool emitPosBeam = run.PosIsInside;

            if (emitNegBeam)
                EmitWallLocalBox(KlamathMatSlot.ShackWood, from, to, h - 0.24f, h - 0.12f, -beamOut, -beamIn);
            if (emitPosBeam)
                EmitWallLocalBox(KlamathMatSlot.ShackWood, from, to, h - 0.24f, h - 0.12f, beamIn, beamOut);

            foreach (var (s0, s1) in solidIntervals)
            {
                if (s1 - s0 > 0.18f)
                {
                    if (emitNegBeam) EmitWallLocalBox(KlamathMatSlot.ShackWood, s0, s1, 0f, 0.09f, -beamOut, -beamIn);
                    if (emitPosBeam) EmitWallLocalBox(KlamathMatSlot.ShackWood, s0, s1, 0f, 0.09f, beamIn, beamOut);
                }
                float span = s1 - s0;
                if (span < 0.90f) continue;
                int studs = Math.Max(1, (int)MathF.Floor(span / 1.75f));
                float step = span / (studs + 1);
                for (int k = 1; k <= studs; k++)
                {
                    float sx = s0 + k * step;
                    if (emitNegBeam) EmitWallLocalBox(KlamathMatSlot.ShackWood, sx - 0.042f, sx + 0.042f, 0.09f, h - 0.24f, -beamOut, -beamIn);
                    if (emitPosBeam) EmitWallLocalBox(KlamathMatSlot.ShackWood, sx - 0.042f, sx + 0.042f, 0.09f, h - 0.24f, beamIn, beamOut);
                }
            }
            return;
        }

        // Exterior urban architectural detailing: plinth, cornice, and Art-Deco vertical pilasters
        if (!run.IsInteriorDivider)
        {
            void EmitExteriorDetailing(KlamathWallStyle faceStyle, float faceSign)
            {
                if (faceStyle is not (KlamathWallStyle.DarkArtDeco or KlamathWallStyle.RedBrick)) return;
                bool isArtDeco = faceStyle == KlamathWallStyle.DarkArtDeco;
                KlamathMatSlot trimMat = isArtDeco ? KlamathMatSlot.TrimDark : KlamathMatSlot.TrimBrickStone;

                float pInner = faceSign > 0f ? ht - 0.005f : -ht - 0.038f;
                float pOuter = faceSign > 0f ? ht + 0.038f : -ht + 0.005f;
                float plinthH = isArtDeco ? 0.36f : 0.20f;
                float corniceH = isArtDeco ? 0.20f : 0.14f;

                EmitWallLocalBox(trimMat, from, to, h - corniceH, h, pInner, pOuter);

                float pCur = from;
                foreach (KlamathWallOpening op in run.Openings)
                {
                    if (op.Kind != KlamathOpeningKind.Door) continue;
                    float d0 = MathF.Max(pCur, (float)(op.CenterAlong - op.Width * 0.5));
                    float d1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5));
                    if (d0 > pCur + 0.04f)
                        EmitWallLocalBox(trimMat, pCur, d0, 0f, plinthH, pInner, pOuter);
                    pCur = d1;
                }
                if (to > pCur + 0.04f)
                    EmitWallLocalBox(trimMat, pCur, to, 0f, plinthH, pInner, pOuter);

                if (isArtDeco)
                {
                    float ribHalfW = 0.055f;
                    float rInner = faceSign > 0f ? ht - 0.005f : -ht - 0.034f;
                    float rOuter = faceSign > 0f ? ht + 0.034f : -ht + 0.005f;
                    const float pitch = 1.08f;

                    foreach (var (s0, s1) in solidIntervals)
                    {
                        float span = s1 - s0;
                        if (span < 0.55f) continue;
                        int count = Math.Max(1, (int)MathF.Floor(span / pitch));
                        float step = span / (count + 1);
                        for (int k = 1; k <= count; k++)
                        {
                            float cx = s0 + k * step;
                            if (cx - from < 0.32f || to - cx < 0.32f) continue;
                            EmitWallLocalBox(KlamathMatSlot.TrimDark, cx - ribHalfW, cx + ribHalfW, plinthH, h - corniceH, rInner, rOuter);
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
        float cx = (float)corner.Center.X;
        float cz = (float)corner.Center.Z;
        float hs = (float)(corner.Size * 0.5);
        float h = (float)corner.Height;

        if (corner.IsShackCorner)
        {
            // Thin corrugated sheet-metal corner seam + 2 riveted iron strap brackets (NO thick wood/brick pillar!)
            KlamathMatSlot sSlot = StyleToMatSlot(corner.Style);
            float seamHs = 0.048f;
            accums[sSlot].AddBox(cx - seamHs, cx + seamHs, 0f, h, cz - seamHs, cz + seamHs, 2.55f);
            float strapHs = seamHs + 0.015f;
            accums[KlamathMatSlot.TrimDark].AddBox(cx - strapHs, cx + strapHs, 0.42f, 0.58f, cz - strapHs, cz + strapHs, 1.2f);
            accums[KlamathMatSlot.TrimDark].AddBox(cx - strapHs, cx + strapHs, 1.56f, 1.72f, cz - strapHs, cz + strapHs, 1.2f);
            return;
        }

        KlamathMatSlot bodySlot = StyleToMatSlot(corner.Style);
        float uvScale = StyleUvScale(corner.Style);
        accums[bodySlot].AddBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, uvScale,
            emitTop: false, emitBottom: false, emitNegX: true, emitPosX: true, emitNegZ: true, emitPosZ: true);
        accums[KlamathMatSlot.WallCap].AddBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, 1.5f,
            emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);

        if (corner.IsExteriorArtDecoCorner)
        {
            float plinthHs = hs + 0.045f;
            accums[KlamathMatSlot.TrimDark].AddBox(cx - plinthHs, cx + plinthHs, 0f, 0.44f, cz - plinthHs, cz + plinthHs, 1.5f);
            float midHs = hs + 0.024f;
            accums[KlamathMatSlot.TrimDark].AddBox(cx - midHs, cx + midHs, 0.44f, 0.72f, cz - midHs, cz + midHs, 1.5f);
            accums[KlamathMatSlot.TrimDark].AddBox(cx - plinthHs, cx + plinthHs, h - 0.16f, h, cz - plinthHs, cz + plinthHs, 1.5f);

            float finHs = hs + 0.048f;
            for (int tier = 0; tier < 3; tier++)
            {
                float fy0 = h - 0.62f + tier * 0.155f;
                float fy1 = fy0 + 0.082f;
                accums[KlamathMatSlot.BronzeAccent].AddBox(cx - finHs, cx + finHs, fy0, fy1, cz - finHs, cz + finHs, 1.2f);
            }
        }
        else if (corner.Style == KlamathWallStyle.RedBrick)
        {
            float trimHs = hs + 0.036f;
            accums[KlamathMatSlot.TrimBrickStone].AddBox(cx - trimHs, cx + trimHs, 0f, 0.20f, cz - trimHs, cz + trimHs, 1.5f);
            accums[KlamathMatSlot.TrimBrickStone].AddBox(cx - trimHs, cx + trimHs, h - 0.14f, h, cz - trimHs, cz + trimHs, 1.5f);
        }
    }

    /// <summary>
    /// Builds a crumbled pre-war Dark Art-Deco ruin wall segment (<c>nec129..140</c>) using the EXACT same dark
    /// charcoal Art-Deco PBR material as intact urban walls, with jagged stepped broken concrete masonry,
    /// exposed rusty iron rebar rods, and tumbled dark charcoal rubble chunks at the base.
    /// </summary>
    private static void EmitRuinRunGeometry(KlamathRuinRun ruin, Dictionary<KlamathMatSlot, WallMeshAccum> accums)
    {
        float from = (float)ruin.From;
        float to = (float)ruin.To;
        float len = to - from;
        if (len < 0.20f) return;

        float perp = (float)ruin.Perp;
        float ht = (float)(ruin.Thickness * 0.5);
        float maxH = (float)ruin.Height;
        bool axisX = ruin.Axis == WallAxis.X;

        void EmitLocalBox(KlamathMatSlot slot, float a0, float a1, float y0, float y1, float p0, float p1, float uvScale = 2.4f)
        {
            if (a1 - a0 < 0.004f || y1 - y0 < 0.004f || p1 - p0 < 0.004f) return;
            if (axisX)
                accums[slot].AddBox(a0, a1, y0, y1, perp + p0, perp + p1, uvScale, emitTop: true, emitBottom: false);
            else
                accums[slot].AddBox(perp + p0, perp + p1, y0, y1, a0, a1, uvScale, emitTop: true, emitBottom: false);
        }

        float Hash(int n)
        {
            uint x = (uint)(n * 747796405 + ruin.VariantSeed * 2891336453 + 277803737);
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFF) / 65535f;
        }

        int steps = Math.Clamp((int)MathF.Ceiling(len / 0.28f), 4, 18);
        float stepW = len / steps;

        for (int i = 0; i < steps; i++)
        {
            float a0 = from + i * stepW;
            float a1 = a0 + stepW + 0.004f;
            float t = (i + 0.5f) / steps;
            float jitter = (Hash(i * 13 + 3) - 0.5f) * 0.36f;

            float targetH;
            if (ruin.ConnectsAtFrom && !ruin.ConnectsAtTo)
                targetH = maxH * MathF.Pow(1f - t, 1.35f) + 0.26f + jitter;
            else if (ruin.ConnectsAtTo && !ruin.ConnectsAtFrom)
                targetH = maxH * MathF.Pow(t, 1.35f) + 0.26f + jitter;
            else if (ruin.ConnectsAtFrom && ruin.ConnectsAtTo)
            {
                float d = MathF.Abs(t - 0.5f) * 2f; // 1 at both ends, 0 at middle
                targetH = maxH * (0.20f + 0.80f * d * d) + jitter;
            }
            else
            {
                float arch = 1f - MathF.Abs(t - 0.5f) * 1.75f;
                targetH = maxH * Math.Clamp(arch, 0.14f, 0.78f) + jitter;
            }

            float colH = Math.Clamp(targetH, 0.24f, maxH);
            // Jagged broken dark Art-Deco masonry column (slightly narrower at the jagged crest!)
            EmitLocalBox(KlamathMatSlot.DarkArtDeco, a0, a1, 0f, colH, -ht, ht, 2.4f);

            // Lower Art-Deco plinth on taller surviving sections
            if (colH > 0.65f)
                EmitLocalBox(KlamathMatSlot.TrimDark, a0, a1, 0f, 0.34f, -(ht + 0.032f), ht + 0.032f, 1.5f);

            // Exposed rusty vertical & horizontal rebar rods sticking out of the shattered concrete!
            if (colH < maxH - 0.18f && (i % 2 == 0 || Hash(i * 7 + 1) > 0.45f))
            {
                float rx = a0 + stepW * (0.25f + 0.50f * Hash(i * 17 + 5));
                float rp = (Hash(i * 19 + 9) - 0.5f) * (ht * 1.15f);
                float rodH = 0.18f + 0.30f * Hash(i * 23 + 11);
                EmitLocalBox(KlamathMatSlot.RustyRebar, rx - 0.015f, rx + 0.015f, colH - 0.04f, colH + rodH, rp - 0.015f, rp + 0.015f, 1.0f);

                // Horizontal rebar protruding toward the broken direction
                float dir = ruin.ConnectsAtFrom && !ruin.ConnectsAtTo ? 1f : -1f;
                float hLen = 0.16f + 0.24f * Hash(i * 29 + 7);
                float hy = MathF.Max(0.12f, MathF.Min(colH - 0.05f, colH - 0.12f - 0.25f * Hash(i * 31 + 2)));
                float hx0 = dir > 0f ? a1 - 0.04f : a0 - hLen;
                float hx1 = dir > 0f ? a1 + hLen : a0 + 0.04f;
                EmitLocalBox(KlamathMatSlot.RustyRebar, hx0, hx1, hy - 0.014f, hy + 0.014f, rp - 0.014f, rp + 0.014f, 1.0f);
            }
        }

        // Tumbled dark concrete masonry rubble chunks along the base of the ruined wall
        int chunks = Math.Clamp((int)MathF.Ceiling(len * 4.5f), 5, 14);
        for (int c = 0; c < chunks; c++)
        {
            float ca = from - 0.15f + (len + 0.30f) * Hash(c * 37 + 101);
            float side = (c & 1) == 0 ? 1f : -1f;
            float cp = side * (ht * 0.6f + 0.34f * Hash(c * 41 + 103));
            float cw = 0.16f + 0.26f * Hash(c * 43 + 107);
            float cd = 0.14f + 0.22f * Hash(c * 47 + 109);
            float ch = 0.09f + 0.22f * Hash(c * 53 + 113);
            KlamathMatSlot rSlot = (c % 3 == 0) ? KlamathMatSlot.TrimDark : KlamathMatSlot.DarkArtDeco;
            EmitLocalBox(rSlot, ca - cw * 0.5f, ca + cw * 0.5f, 0f, ch, cp - cd * 0.5f, cp + cd * 0.5f, 1.6f);
        }
    }

    /// <summary>
    /// Builds an authentic thin 3D corrugated galvanized sheet-metal shed roof ("telha ondulada de zinco")
    /// with real 3D parallel corrugation ridges and weathered wooden under-eave rafters for every
    /// <see cref="KlamathRoofStyle.CorrugatedShack"/> building (Vic's Shack, Outhouses, Dunton's Shed),
    /// replacing flat orange-and-grey checkerboard roof tiles.
    /// </summary>
    private void BuildKlamathCorrugatedShackRoof(Node3D parent, KlamathRoofCluster cluster, GroundPoint origin)
    {
        var sheetAccum = new WallMeshAccum();
        var woodAccum = new WallMeshAccum();

        float roofBaseY = (float)KlamathWallBuilder.ShackWallHeight - 0.02f;
        float halfW = (float)(FalloutGrid.FloorWidth * 0.5);
        float halfD = (float)(FalloutGrid.FloorDepth * 0.5);
        const float eaveOverhang = 0.20f;
        const float sheetThick = 0.032f;
        const float ribPitch = 0.18f;
        const float ribHalfW = 0.044f;
        const float ribH = 0.038f;

        // Build non-overlapping corrugated metal roof deck (zero z-fighting!) with overhanging eaves ONLY on exterior edges!
        foreach (int sq in cluster.Squares)
        {
            int gz = sq / 100;
            int gx = 99 - (sq % 100);
            bool hasNegX = gx > 0 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx - 1)));
            bool hasPosX = gx + 1 < 100 && cluster.SquareSet.Contains(gz * 100 + (99 - (gx + 1)));
            bool hasNegZ = gz > 0 && cluster.SquareSet.Contains((gz - 1) * 100 + (99 - gx));
            bool hasPosZ = gz + 1 < 100 && cluster.SquareSet.Contains((gz + 1) * 100 + (99 - gx));

            GroundPoint c = FalloutGrid.SquareCenter(sq) - origin;
            float x0 = (float)c.X - halfW - (hasNegX ? 0f : eaveOverhang);
            float x1 = (float)c.X + halfW + (hasPosX ? 0f : eaveOverhang);
            float z0 = (float)c.Z - halfD - (hasNegZ ? 0f : eaveOverhang);
            float z1 = (float)c.Z + halfD + (hasPosZ ? 0f : eaveOverhang);

            // Thin galvanized metal deck slab (interior shared edges culled cleanly!)
            sheetAccum.AddBox(x0, x1, roofBaseY, roofBaseY + sheetThick, z0, z1, 2.2f,
                emitTop: true, emitBottom: true,
                emitNegX: !hasNegX, emitPosX: !hasPosX, emitNegZ: !hasNegZ, emitPosZ: !hasPosZ);

            // Real 3D parallel corrugated roof waves ("telha ondulada") aligned strictly to global ribPitch grid!
            float firstRib = MathF.Floor(x0 / ribPitch) * ribPitch;
            for (float rx = firstRib; rx <= x1 + ribPitch; rx += ribPitch)
            {
                float r0 = MathF.Max(x0, rx - ribHalfW);
                float r1 = MathF.Min(x1, rx + ribHalfW);
                if (r1 - r0 < 0.008f) continue;
                sheetAccum.AddBox(r0, r1, roofBaseY + sheetThick, roofBaseY + sheetThick + ribH, z0, z1, 2.2f,
                    emitTop: true, emitBottom: false,
                    emitNegX: true, emitPosX: true, emitNegZ: !hasNegZ, emitPosZ: !hasPosZ);
            }

            // Thin wooden purlin rafter strip tucked cleanly underneath the corrugated deck
            woodAccum.AddBox(x0 + (hasNegX ? 0f : 0.08f), x1 - (hasPosX ? 0f : 0.08f), roofBaseY - 0.055f, roofBaseY,
                z0 + (hasNegZ ? 0f : 0.08f), z1 - (hasPosZ ? 0f : 0.08f), 1.8f,
                emitTop: false, emitBottom: true,
                emitNegX: !hasNegX, emitPosX: !hasPosX, emitNegZ: !hasNegZ, emitPosZ: !hasPosZ);
        }

        if (sheetAccum.HasGeometry)
        {
            StandardMaterial3D sheetMat = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackCorrugated", new Color(0.86f, 0.85f, 0.84f), roughnessScale: 0.74f, metallic: 0.45f, normalScale: 1.05f, useMetallicMap: true);
            ArrayMesh sheetMesh = _worldResources.Own(sheetAccum.Commit(generateTangents: true));
            parent.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_CorrugatedSheet",
                Mesh = sheetMesh,
                MaterialOverride = sheetMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }

        if (woodAccum.HasGeometry)
        {
            var woodMat = _worldResources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(0.28f, 0.19f, 0.12f),
                Roughness = 0.92f,
                Metallic = 0.0f
            });
            ArrayMesh woodMesh = _worldResources.Own(woodAccum.Commit(generateTangents: false));
            parent.AddChild(new MeshInstance3D
            {
                Name = $"{cluster.Id}_Rafters",
                Mesh = woodMesh,
                MaterialOverride = woodMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
        }
    }
}
