using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Stage 2 of the FO4 bursts: the effect-shaded meshes (plasma cores, glows and flares; the EMP plane) and the EMP's
/// procedural lightning, both on the burst's animated nodes. A billboard node faces the (orthographic) camera: modes
/// 1/5/9 turn about FO4's up only, the others take the view plane (local X right, Y up, Z towards the camera, which is
/// how the NIF's flat glows lie: in their XY plane, pushed along +Z). The shader is FO4's effect shader on a mesh:
/// texture × vertex colour, greyscale-to-palette, emissive colour and multiple, the emissive alpha the sequence keys,
/// view-angle falloff, soft depth fade, additive or normal blend. Not rebuilt: the plasma's refraction meshes.
/// </summary>
public partial class TemplePreview
{
    private Shader? _fo4BurstMeshAddShader, _fo4BurstMeshMixShader;

    private sealed class Fo4BurstMeshPart
    {
        public required Fo4BurstMesh Mesh { get; init; }
        public required MeshInstance3D Node { get; init; }
        public required ShaderMaterial Material { get; init; }
    }

    private sealed class Fo4BurstBoltPart
    {
        public required Fo4BurstLightning Bolt { get; init; }
        public required MeshInstance3D Node { get; init; }
        public required ImmediateMesh Mesh { get; init; }
        public required ShaderMaterial Material { get; init; }
        public required int Seed { get; init; }
    }

    private void EnsureFo4BurstMeshShaders()
    {
        if (_fo4BurstMeshAddShader != null) return;
        _fo4BurstMeshAddShader = _resources.Own(new Shader { Code = Fo4BurstMeshShaderCode.Replace("BLEND_MODE", "blend_add") });
        _fo4BurstMeshMixShader = _resources.Own(new Shader { Code = Fo4BurstMeshShaderCode.Replace("BLEND_MODE", "blend_mix") });
    }

    private ShaderMaterial Fo4EffectMaterial(Fo4EffectShader shader, float unit, bool forceVertexColors = false)
    {
        EnsureFo4BurstMeshShaders();
        var material = _resources.Own(new ShaderMaterial { Shader = shader.Blend == Fo4ParticleBlend.Additive ? _fo4BurstMeshAddShader : _fo4BurstMeshMixShader });
        Texture2D? palette = shader.GreyscaleTexture.Length > 0 ? Fo4BurstTexture(shader.GreyscaleTexture) : null;
        material.SetShaderParameter("base_tex", Fo4BurstTexture(shader.SourceTexture));
        if (palette != null) material.SetShaderParameter("palette_tex", palette);
        material.SetShaderParameter("has_palette", palette != null);
        material.SetShaderParameter("grey_color", shader.GreyscaleToPaletteColor);
        material.SetShaderParameter("grey_alpha", shader.GreyscaleToPaletteAlpha);
        material.SetShaderParameter("vertex_colors", forceVertexColors || shader.VertexColors);
        material.SetShaderParameter("use_falloff", shader.UseFalloff);
        material.SetShaderParameter("rgb_falloff", shader.RgbFalloff);
        material.SetShaderParameter("falloff", new Vector4((float)shader.Falloff[0], (float)shader.Falloff[1], (float)shader.Falloff[2], (float)shader.Falloff[3]));
        material.SetShaderParameter("soft", shader.SoftEffect);
        material.SetShaderParameter("soft_depth", (float)(shader.SoftFalloffDepth * unit));
        ApplyFo4EffectCurves(material, shader, 0);
        return material;
    }

    /// <summary>What the sequence keys on an effect shader at a time.</summary>
    private static void ApplyFo4EffectCurves(ShaderMaterial material, Fo4EffectShader shader, double t)
    {
        var (r, g, b, a) = shader.EmissiveAt(t);
        material.SetShaderParameter("emissive", new Color((float)r, (float)g, (float)b, (float)a));
        material.SetShaderParameter("emissive_mult", (float)(shader.CurveAt("emissive_multiple", t, shader.EmissiveMultiple) * Fo4BurstExposure));
        material.SetShaderParameter("uv_offset", new Vector2((float)shader.CurveAt("u_offset", t, shader.UvOffset[0]), (float)shader.CurveAt("v_offset", t, shader.UvOffset[1])));
        material.SetShaderParameter("uv_scale", new Vector2((float)shader.CurveAt("u_scale", t, shader.UvScale[0]), (float)shader.CurveAt("v_scale", t, shader.UvScale[1])));
    }

    private List<Fo4BurstMeshPart> BuildFo4BurstMeshes(Fo4Burst burst, Node3D root, float unit)
    {
        var parts = new List<Fo4BurstMeshPart>();
        foreach (Fo4BurstMesh mesh in burst.Meshes)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = mesh.Points.Select(p => Fo4G(p)).ToArray();
            if (mesh.Normals.Count == mesh.Points.Count) arrays[(int)Mesh.ArrayType.Normal] = mesh.Normals.Select(n => Fo4G(n)).ToArray();
            if (mesh.Uvs.Count == mesh.Points.Count) arrays[(int)Mesh.ArrayType.TexUV] = mesh.Uvs.Select(u => new Vector2((float)u.U, (float)u.V)).ToArray();
            if (mesh.Colors.Count == mesh.Points.Count) arrays[(int)Mesh.ArrayType.Color] = mesh.Colors.Select(c => new Color((float)c[0], (float)c[1], (float)c[2], (float)c[3])).ToArray();
            arrays[(int)Mesh.ArrayType.Index] = mesh.Triangles.ToArray();
            var arrayMesh = _resources.Own(new ArrayMesh());
            arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            ShaderMaterial material = Fo4EffectMaterial(mesh.Shader, unit);
            arrayMesh.SurfaceSetMaterial(0, material);
            var node = new MeshInstance3D { Name = $"Fo4BurstMesh_{mesh.Name.Replace(':', '_')}", Mesh = arrayMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            node.CustomAabb = new Aabb(new Vector3(-1e5f, -1e5f, -1e5f), new Vector3(2e5f, 2e5f, 2e5f));
            root.AddChild(node);
            parts.Add(new Fo4BurstMeshPart { Mesh = mesh, Node = node, Material = material });
        }
        return parts;
    }

    private List<Fo4BurstBoltPart> BuildFo4BurstBolts(Fo4Burst burst, Node3D root, float unit, int seed)
    {
        var parts = new List<Fo4BurstBoltPart>();
        int index = 0;
        foreach (Fo4BurstLightning bolt in burst.Bolts)
        {
            var mesh = _resources.Own(new ImmediateMesh());
            var node = new MeshInstance3D { Name = $"Fo4BurstBolt_{index}", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            node.CustomAabb = new Aabb(new Vector3(-1e5f, -1e5f, -1e5f), new Vector3(2e5f, 2e5f, 2e5f));
            root.AddChild(node);
            parts.Add(new Fo4BurstBoltPart { Bolt = bolt, Node = node, Mesh = mesh, Material = Fo4EffectMaterial(bolt.Shader, unit, forceVertexColors: true), Seed = unchecked(seed * 131 + index++) });
        }
        return parts;
    }

    private static Vector3 Fo4G(Vec3d v) { Vec3d g = Fo4Axes.ToGodot(v); return new Vector3((float)g.X, (float)g.Y, (float)g.Z); }

    private static Vec3d Fo4Of(Vector3 g) => new(g.X, -g.Z, g.Y);

    /// <summary>The facing a billboard node of a mode takes under the current camera (effect space, FO4 axes).</summary>
    private Func<Fo4BurstNode, Vec3d, double[]> Fo4Billboard()
    {
        Basis cam = _camera.GlobalTransform.Basis;
        Vec3d toCamera = Fo4Of(cam.Z).Normalized(), up = Fo4Of(cam.Y).Normalized();
        return (node, _) =>
        {
            Vec3d x, y, z;
            if (node.BillboardMode is 1 or 5 or 9)
            {
                z = new Vec3d(0, 0, 1);
                y = new Vec3d(toCamera.X, toCamera.Y, 0).Normalized();
                if (y.Length < 1e-6) y = new Vec3d(0, 1, 0);
                x = Fo4Cross(y, z);
            }
            else
            {
                z = toCamera;
                y = up;
                x = Fo4Cross(y, z).Normalized();
            }
            return new[] { x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z };
        };
    }

    private static Vec3d Fo4Cross(Vec3d a, Vec3d b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static Transform3D Fo4Transform(double[] rotation, Vec3d position, double scale, float unit)
    {
        double[] r = Fo4Axes.RotationToGodot(rotation);
        float s = (float)scale * unit;
        var basis = new Basis(new Vector3((float)r[0], (float)r[3], (float)r[6]) * s, new Vector3((float)r[1], (float)r[4], (float)r[7]) * s,
            new Vector3((float)r[2], (float)r[5], (float)r[8]) * s);
        return new Transform3D(basis, Fo4G(position) * unit);
    }

    private void AdvanceFo4BurstMeshes(Fo4Burst burst, List<Fo4BurstMeshPart> meshes, List<Fo4BurstBoltPart> bolts, double t, float unit)
    {
        Func<Fo4BurstNode, Vec3d, double[]> billboard = Fo4Billboard();
        foreach (Fo4BurstMeshPart part in meshes)
        {
            bool visible = burst.Visible(part.Mesh.Node, t);
            part.Node.Visible = visible;
            if (!visible) continue;
            var (rotation, position, scale) = burst.World(part.Mesh.Node, t, billboard);
            part.Node.Transform = Fo4Transform(rotation, position, scale, unit);
            ApplyFo4EffectCurves(part.Material, part.Mesh.Shader, t);
        }
        Vector3 forward = -_camera.GlobalTransform.Basis.Z;
        int frame = (int)(t * 30);
        foreach (Fo4BurstBoltPart part in bolts)
        {
            part.Mesh.ClearSurfaces();
            IReadOnlyList<Fo4BoltStrand> strands = part.Bolt.Strands(part.Seed, t, frame);
            if (strands.Count == 0 || !burst.Visible(part.Bolt.Node, t)) { part.Node.Visible = false; continue; }
            part.Node.Visible = true;
            ApplyFo4EffectCurves(part.Material, part.Bolt.Shader, t);
            var (rotation, position, scale) = burst.World(part.Bolt.Node, t);
            part.Mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, part.Material);
            foreach (Fo4BoltStrand strand in strands)
            {
                int n = strand.Points.Count;
                var at = new Vector3[n];
                for (int i = 0; i < n; i++) at[i] = Fo4G(position + Fo4Axes.Apply(rotation, strand.Points[i] * scale)) * unit;
                float half = (float)(strand.Width * scale) * unit * 0.5f;
                for (int i = 0; i < n - 1; i++)
                {
                    Vector3 side0 = Fo4BoltSide(at, i, forward) * half, side1 = Fo4BoltSide(at, i + 1, forward) * half;
                    float u0 = i / (float)(n - 1), u1 = (i + 1) / (float)(n - 1);
                    float a0 = strand.Fade ? 1f - u0 : 1f, a1 = strand.Fade ? 1f - u1 : 1f;
                    Fo4BoltQuad(part.Mesh, at[i] - side0, at[i] + side0, at[i + 1] - side1, at[i + 1] + side1, u0, u1, a0, a1);
                }
            }
            part.Mesh.SurfaceEnd();
        }
    }

    private static Vector3 Fo4BoltSide(Vector3[] at, int i, Vector3 forward)
    {
        Vector3 tangent = (at[Math.Min(i + 1, at.Length - 1)] - at[Math.Max(i - 1, 0)]).Normalized();
        Vector3 side = tangent.Cross(forward);
        return side.LengthSquared() > 1e-10f ? side.Normalized() : Vector3.Right;
    }

    private static void Fo4BoltQuad(ImmediateMesh mesh, Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, float u0, float u1, float alpha0, float alpha1)
    {
        void V(Vector3 p, float u, float v, float alpha) { mesh.SurfaceSetColor(new Color(1, 1, 1, alpha)); mesh.SurfaceSetUV(new Vector2(u, v)); mesh.SurfaceAddVertex(p); }
        V(a0, u0, 0, alpha0); V(b0, u0, 1, alpha0); V(b1, u1, 1, alpha1);
        V(a0, u0, 0, alpha0); V(b1, u1, 1, alpha1); V(a1, u1, 0, alpha1);
    }

    // FO4's effect shader on a mesh (see Fo4ParticleDrawShaderCode for the palette lookups), plus the view-angle falloff:
    // NifSkope's smoothstep(stop, start, |N·V|) mapped from the stop to the start opacity.
    private const string Fo4BurstMeshShaderCode = @"
shader_type spatial;
render_mode BLEND_MODE, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform sampler2D base_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D palette_tex : source_color, filter_linear, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform bool has_palette = false;
uniform bool grey_color = false;
uniform bool grey_alpha = false;
uniform bool vertex_colors = false;
uniform bool use_falloff = false;
uniform bool rgb_falloff = false;
uniform vec4 falloff = vec4(1.0, 0.0, 1.0, 1.0);
uniform vec4 emissive = vec4(1.0);
uniform float emissive_mult = 1.0;
uniform vec2 uv_offset = vec2(0.0);
uniform vec2 uv_scale = vec2(1.0);
uniform bool soft = false;
uniform float soft_depth = 0.4;

void fragment() {
    vec4 tex = texture(base_tex, UV * uv_scale + uv_offset);
    vec4 C = vertex_colors ? COLOR : vec4(1.0);
    vec3 rgb;
    float a;
    if (grey_color && has_palette) rgb = textureLod(palette_tex, vec2(tex.g, clamp(emissive.r * C.r, 0.0, 1.0)), 0.0).rgb * emissive_mult;
    else rgb = tex.rgb * C.rgb * emissive.rgb * emissive_mult;
    if (grey_alpha && has_palette) a = textureLod(palette_tex, vec2(tex.a, clamp(C.a, 0.0, 1.0)), 0.0).a;
    else a = tex.a * C.a;
    a *= emissive.a * emissive.a;
    if (use_falloff || rgb_falloff) {
        float f = smoothstep(falloff.y, falloff.x, abs(dot(normalize(NORMAL), normalize(VIEW))));
        f = mix(max(falloff.w, 0.0), min(falloff.z, 1.0), f);
        if (use_falloff) a *= f;
        if (rgb_falloff) rgb *= f;
    }
    if (soft) {
        float depth = texture(depth_tex, SCREEN_UV).r;
        vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
        float scene_z = view.z / view.w;
        a *= clamp((VERTEX.z - scene_z) / max(soft_depth, 1e-4), 0.0, 1.0);
    }
    ALBEDO = rgb;
    ALPHA = clamp(a, 0.0, 1.0);
}
";
}
