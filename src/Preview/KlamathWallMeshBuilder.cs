using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Procedural continuous architectural mesh builder for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9).
/// Renders dual-sided PBR walls with seamless world-space meter UVs (FO4/SAG 1024px textures), narrow Fallout 2
/// 2x6 vertical barred glass-block windows, recessed dark doorframes, Art-Deco exterior relief pilasters/plinths/cornices,
/// watertight stepped Art-Deco corner pilasters with oxidized bronze fins, and matte charcoal interior cutaway caps.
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
        WindowGlass = 10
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
                "KlaWall_ShackCorrugated", new Color(0.93f, 0.91f, 0.88f), roughnessScale: 0.90f, metallic: 0.35f, normalScale: 0.92f, useMetallicMap: true),
            [KlamathMatSlot.ShackMetal] = LoadKlamathWallPbrMaterial(
                "KlaWall_ShackMetal", new Color(0.90f, 0.88f, 0.86f), roughnessScale: 0.88f, metallic: 0.38f, normalScale: 0.82f, useMetallicMap: true),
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
                // Opaque frosted dark grey glass blocks: authentic Fallout 2 look + compatible with player wall cutout!
                AlbedoColor = new Color(0.30f, 0.33f, 0.36f),
                Roughness = 0.24f,
                Metallic = 0.20f,
                MetallicSpecular = 0.78f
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
        KlamathWallStyle.ShackCorrugated => 2.2f,
        KlamathWallStyle.ShackMetal => 2.2f,
        _ => 2.4f
    };

    private static bool IsShackStyle(KlamathWallStyle s) =>
        s is KlamathWallStyle.ShackCorrugated or KlamathWallStyle.ShackMetal or KlamathWallStyle.Cinderblock;

    /// <summary>
    /// Builds continuous procedural <see cref="ArrayMesh"/> batches for every <see cref="KlamathWallRun"/> and
    /// <see cref="KlamathCornerJoint"/> in <paramref name="plan"/>, attaching them to <paramref name="parent"/>
    /// with Fallout 2 player-reveal wall cutout enabled.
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
        KlamathMatSlot capSlot = isShack ? KlamathMatSlot.TrimDark : KlamathMatSlot.WallCap;

        // Helper: emits a solid wall sub-block spanning along [a0, a1] and height [y0, y1]
        // with NegFace on negSlot, PosFace on posSlot, optional TopCap on capSlot, and optional jamb faces.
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
                    accums[KlamathMatSlot.TrimDark].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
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
                    accums[KlamathMatSlot.TrimDark].AddBox(x0, x1, y0, y1, z0, z1, 1.5f,
                        emitTop: false, emitBottom: emitBottom, emitNegX: false, emitPosX: false, emitNegZ: emitStartCap, emitPosZ: emitEndCap);
            }
        }

        // Helper: emits a box in wall-local coordinates (along [a0, a1], height [y0, y1], perp offset [p0, p1])
        void EmitWallLocalBox(KlamathMatSlot slot, float a0, float a1, float y0, float y1, float p0, float p1, float uvScale = 1.5f)
        {
            if (a1 - a0 < 0.002f || y1 - y0 < 0.002f || p1 - p0 < 0.002f) return;
            if (axisX)
                accums[slot].AddBox(a0, a1, y0, y1, perp + p0, perp + p1, uvScale, emitTop: true, emitBottom: true);
            else
                accums[slot].AddBox(perp + p0, perp + p1, y0, y1, a0, a1, uvScale, emitTop: true, emitBottom: true);
        }

        // Track solid piers [a0, a1] so exterior Art-Deco pilasters and base plinths skip doorways cleanly
        var solidIntervals = new List<(float A0, float A1)>();
        float cur = from;

        foreach (KlamathWallOpening op in run.Openings)
        {
            float o0 = MathF.Max(cur, (float)(op.CenterAlong - op.Width * 0.5));
            float o1 = MathF.Min(to, (float)(op.CenterAlong + op.Width * 0.5));
            if (o1 - o0 < 0.12f) continue;

            // Solid wall pier before this opening
            if (o0 > cur + 0.01f)
            {
                EmitDualWallSlab(cur, o0, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
                solidIntervals.Add((cur, o0));
            }

            float ob = Math.Clamp((float)op.BottomY, 0f, h - 0.15f);
            float ot = Math.Clamp((float)op.TopY, ob + 0.15f, h - 0.10f);

            // Sill below window opening (if any)
            if (ob > 0.02f)
                EmitDualWallSlab(o0, o1, 0f, ob, emitTop: true, emitBottom: false, emitStartCap: false, emitEndCap: false);

            // Lintel above door or window opening
            if (ot < h - 0.02f)
                EmitDualWallSlab(o0, o1, ot, h, emitTop: true, emitBottom: true, emitStartCap: false, emitEndCap: false);

            if (op.Kind == KlamathOpeningKind.Door)
            {
                // Crisp recessed dark doorframe jambs + header framing the 1.24m x 2.18m opening
                float frameW = 0.062f;
                float frameOut = ht + 0.032f;
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o0 + frameW, 0f, ot, -frameOut, frameOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o1 - frameW, o1, 0f, ot, -frameOut, frameOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.04f, o1 + 0.04f, ot - 0.045f, ot + 0.075f, -(ht + 0.045f), ht + 0.045f);
            }
            else
            {
                // Narrow vertical Fallout 2 barred glass-block window (0.58m x 1.66m, 2 columns x 6 rows!)
                float fW = 0.048f;
                float fOut = ht + 0.024f;
                // Outer vertical jambs + sill + head trim
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0, o0 + fW, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o1 - fW, o1, ob, ot, -fOut, fOut);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.03f, o1 + 0.03f, ob - 0.045f, ob + 0.045f, -(ht + 0.04f), ht + 0.04f);
                EmitWallLocalBox(KlamathMatSlot.TrimDark, o0 - 0.03f, o1 + 0.03f, ot - 0.045f, ot + 0.045f, -(ht + 0.04f), ht + 0.04f);

                // Recessed frosted glass-block core pane
                float inner0 = o0 + fW;
                float inner1 = o1 - fW;
                float innerB = ob + 0.04f;
                float innerT = ot - 0.04f;
                float glassHalfT = MathF.Max(0.03f, ht - 0.085f);
                EmitWallLocalBox(KlamathMatSlot.WindowGlass, inner0, inner1, innerB, innerT, -glassHalfT, glassHalfT);

                // 2x6 Art-Deco mullion grille (1 vertical center bar + 5 horizontal bars proud of glass!)
                float barHalfT = glassHalfT + 0.032f;
                float midA = (inner0 + inner1) * 0.5f;
                EmitWallLocalBox(KlamathMatSlot.TrimDark, midA - 0.018f, midA + 0.018f, innerB, innerT, -barHalfT, barHalfT);
                int rows = isShack ? 4 : 6;
                for (int r = 1; r < rows; r++)
                {
                    float yBar = innerB + (innerT - innerB) * (r / (float)rows);
                    EmitWallLocalBox(KlamathMatSlot.TrimDark, inner0, inner1, yBar - 0.017f, yBar + 0.017f, -barHalfT, barHalfT);
                }
            }

            cur = o1;
        }

        // Trailing solid wall segment
        if (to > cur + 0.01f)
        {
            EmitDualWallSlab(cur, to, 0f, h, emitTop: true, emitBottom: false, emitStartCap: cur <= from + 0.01f, emitEndCap: true);
            solidIntervals.Add((cur, to));
        }

        // Exterior architectural detailing: plinth, cornice, and Art-Deco vertical pilasters (strictly on exterior face!)
        if (!run.IsInteriorDivider && !isShack)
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

                // Continuous top cornice beam across entire run (above all doors & windows!)
                EmitWallLocalBox(trimMat, from, to, h - corniceH, h, pInner, pOuter);

                // Base plinth along every non-door span (continuing cleanly under windows!)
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

                // Iconic Fallout 2 Dark Art-Deco vertical pilasters / relief ribs along solid exterior piers!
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

        KlamathMatSlot bodySlot = StyleToMatSlot(corner.Style);
        float uvScale = StyleUvScale(corner.Style);
        bool isShack = IsShackStyle(corner.Style);
        KlamathMatSlot capSlot = isShack ? KlamathMatSlot.TrimDark : KlamathMatSlot.WallCap;

        // Main watertight corner shaft (sides on bodySlot, flat top on capSlot)
        accums[bodySlot].AddBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, uvScale,
            emitTop: false, emitBottom: false, emitNegX: true, emitPosX: true, emitNegZ: true, emitPosZ: true);
        accums[capSlot].AddBox(cx - hs, cx + hs, 0f, h, cz - hs, cz + hs, 1.5f,
            emitTop: true, emitBottom: false, emitNegX: false, emitPosX: false, emitNegZ: false, emitPosZ: false);

        if (corner.IsExteriorArtDecoCorner)
        {
            // Stepped lower Art-Deco plinth + upper cornice collar
            float plinthHs = hs + 0.045f;
            accums[KlamathMatSlot.TrimDark].AddBox(cx - plinthHs, cx + plinthHs, 0f, 0.44f, cz - plinthHs, cz + plinthHs, 1.5f);
            float midHs = hs + 0.024f;
            accums[KlamathMatSlot.TrimDark].AddBox(cx - midHs, cx + midHs, 0.44f, 0.72f, cz - midHs, cz + midHs, 1.5f);
            accums[KlamathMatSlot.TrimDark].AddBox(cx - plinthHs, cx + plinthHs, h - 0.16f, h, cz - plinthHs, cz + plinthHs, 1.5f);

            // Iconic 3-tier oxidized bronze Art-Deco horizontal corner fins near top (see Fallout 2 necrn* corners!)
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
            // Clean dark stone base plinth & top cornice collar matching Buckner House brick facade
            float trimHs = hs + 0.036f;
            accums[KlamathMatSlot.TrimBrickStone].AddBox(cx - trimHs, cx + trimHs, 0f, 0.20f, cz - trimHs, cz + trimHs, 1.5f);
            accums[KlamathMatSlot.TrimBrickStone].AddBox(cx - trimHs, cx + trimHs, h - 0.14f, h, cz - trimHs, cz + trimHs, 1.5f);
        }
    }
}
