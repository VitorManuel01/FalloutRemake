using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// FO4 grenade bursts (plasma, EMP) rebuilt from FO4's own explosion NIFs (<see cref="Fo4BurstLibrary"/>): each particle
/// system replays its emitter's sequence (<see cref="Fo4BurstSystem.Spawns"/>) through the FO4 particle shaders of the
/// fire, as a one-shot GPU particle node whose particles wait for their spawn time; the shader values the sequence keys
/// (emissive multiple and colour, alpha, UV offset), the gravity strength and the light follow the sequence time.
/// The animated meshes and the EMP's lightning: <see cref="BuildFo4BurstMeshes"/>, <see cref="BuildFo4BurstBolts"/>.
/// </summary>
public partial class TemplePreview
{
    private const string Fo4BurstDir = "res://Assets/Effects/Fo4Explosions/";
    /// <summary>Godot light energy per FO4 dimmer unit (FO4's plasma light peaks at 12.9, the EMP's at 18.5).</summary>
    private const float Fo4BurstLightEnergy = 1.2f;
    /// <summary>
    /// Scale on the additive systems' emissive multiples. 1 = FO4's values: with the colours' alpha applied (see the
    /// process shader's color_alpha) the plasma no longer clips to a white dome, so no compensation is needed.
    /// </summary>
    private const float Fo4BurstExposure = 1f;

    private Fo4BurstLibrary? _fo4Bursts;
    private bool _fo4BurstsTried;
    private readonly Dictionary<string, Texture2D?> _fo4BurstTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ActiveFo4Burst> _activeFo4Bursts = new();
    private int _fo4BurstCounter;

    private sealed class ActiveFo4Burst
    {
        public required Node3D Root { get; init; }
        public required Fo4Burst Burst { get; init; }
        public required List<(Fo4BurstSystem System, GpuParticles3D Node, ShaderMaterial Process, ShaderMaterial Draw)> Parts { get; init; }
        public OmniLight3D? Light { get; init; }
        public List<Fo4BurstMeshPart> Meshes { get; init; } = new();
        public List<Fo4BurstBoltPart> Bolts { get; init; } = new();
        public required float Unit { get; init; }
        public required float End { get; init; }
        public int MapIndex { get; init; }
        public int Elevation { get; init; }
        public float Elapsed { get; set; }
    }

    private Fo4BurstLibrary? Fo4Bursts()
    {
        if (_fo4BurstsTried) return _fo4Bursts;
        _fo4BurstsTried = true;
        string path = Fo4BurstDir + "fo4_explosion_fx.json";
        if (!FileAccess.FileExists(path)) { GD.PushWarning($"FO4 explosion data missing: {path}"); return null; }
        _fo4Bursts = Fo4BurstLibrary.Parse(FileAccess.GetFileAsString(path));
        EnsureFo4ParticleShaders();
        return _fo4Bursts;
    }

    private Texture2D? Fo4BurstTexture(string fo4Path)
    {
        if (_fo4BurstTextures.TryGetValue(fo4Path, out Texture2D? cached)) return cached;
        Texture2D? texture = null;
        if (_fo4Bursts?.TextureFile(fo4Path) is { } file && ResourceLoader.Exists(Fo4BurstDir + file))
            texture = ResourceLoader.Load<Texture2D>(Fo4BurstDir + file);
        if (texture == null) GD.PushWarning($"FO4 explosion texture missing: {fo4Path}");
        return _fo4BurstTextures[fo4Path] = texture;
    }

    /// <summary>The FO4 burst of a damage type, or null when it has none (plain explosions keep their own VFX).</summary>
    private static string? Fo4BurstFor(DamageType type) => type switch
    {
        DamageType.Plasma => "Plasma",
        DamageType.Emp => "Emp",
        _ => null,
    };

    /// <summary>Plays a FO4 burst at a world position; false without the FO4 data or the effect.</summary>
    private bool SpawnFo4Burst(string effect, Vector3 worldPos, int mapIndex, int elevation, float scale = 1f, string? onlySystem = null)
    {
        if (Fo4Bursts() is not { } library || !library.Effects.TryGetValue(effect, out Fo4Burst? burst)) return false;
        if (_explosionVfxLayer == null || !IsInstanceValid(_explosionVfxLayer))
        {
            _explosionVfxLayer = new Node3D { Name = "ExplosionVfxLayer" };
            AddChild(_explosionVfxLayer);
        }
        int id = _fo4BurstCounter++;
        var root = new Node3D { Name = $"Fo4Burst_{effect}_{id}", Position = worldPos };
        _explosionVfxLayer.AddChild(root);
        float unit = Fo4WorldScale * scale;
        var parts = new List<(Fo4BurstSystem, GpuParticles3D, ShaderMaterial, ShaderMaterial)>();
        float end = 0f;
        int index = 0;
        foreach (Fo4BurstSystem system in burst.Systems)
        {
            if (onlySystem != null && system.Particles.Name != onlySystem) { index++; continue; }
            int seed = unchecked(id * 7919 + index++ * 104729 + 17);
            IReadOnlyList<Fo4Spawn> spawns = system.Spawns(burst, seed);
            if (spawns.Count == 0) continue;
            GpuParticles3D node = Fo4Particles(effect, system.Particles, scale, seed, Fo4BurstTexture);
            var process = (ShaderMaterial)node.ProcessMaterial;
            process.SetShaderParameter("scripted", true);
            process.SetShaderParameter("color_alpha", true);
            process.SetShaderParameter("spawn_tex", _resources.Own(ImageTexture.CreateFromImage(SpawnImage(spawns))));
            process.SetShaderParameter("drag_until", (float)Math.Min(system.DragUntil, 1e9));
            if (system.Particles.Gravity.FirstOrDefault(g => g.Spherical) is { } sphere)
            {
                process.SetShaderParameter("sph_gravity", true);
                process.SetShaderParameter("sph_center", new Vector3((float)sphere.Center.X, (float)sphere.Center.Y, (float)sphere.Center.Z));
                process.SetShaderParameter("sph_strength", (float)sphere.Strength);
            }
            // The draw material is the burst's own: the sequence animates it.
            var quad = (QuadMesh)node.DrawPass1;
            var draw = (ShaderMaterial)_resources.Own((ShaderMaterial)quad.Material.Duplicate());
            quad.Material = draw;
            float last = (float)spawns.Max(p => p.Time + p.Life);
            end = Math.Max(end, last);
            node.Amount = spawns.Count;
            node.Lifetime = last + 0.05f;
            node.Preprocess = 0;
            node.OneShot = true;
            node.Explosiveness = 1f;
            float extent = 8f * scale;
            node.VisibilityAabb = new Aabb(new Vector3(-extent, -extent * 0.5f, -extent), new Vector3(extent * 2, extent * 2, extent * 2));
            root.AddChild(node);
            node.Emitting = true;
            parts.Add((system, node, process, draw));
        }
        List<Fo4BurstMeshPart> meshes = onlySystem == null ? BuildFo4BurstMeshes(burst, root, unit) : new();
        List<Fo4BurstBoltPart> bolts = onlySystem == null ? BuildFo4BurstBolts(burst, root, unit, id) : new();
        if (meshes.Count > 0) end = Math.Max(end, MeshesEnd(burst));
        foreach (Fo4BurstBoltPart bolt in bolts) end = Math.Max(end, (float)Math.Min(bolt.Bolt.StopTime, burst.Duration));
        OmniLight3D? light = null;
        if (burst.Light is { } l)
        {
            light = new OmniLight3D { Name = "Fo4BurstLight", ShadowEnabled = false, OmniAttenuation = 1.4f };
            root.AddChild(light);
            end = Math.Max(end, LightEnd(burst, l));
        }
        var active = new ActiveFo4Burst
        {
            Root = root, Burst = burst, Parts = parts, Light = light, Meshes = meshes, Bolts = bolts, Unit = unit, End = end + 0.1f,
            MapIndex = mapIndex, Elevation = elevation,
        };
        _activeFo4Bursts.Add(active);
        AdvanceFo4Burst(active, 0f);
        return true;
    }

    /// <summary>When the light is gone for good: dimmer at zero (or the node hidden) from there to the sequence end.</summary>
    private static float LightEnd(Fo4Burst burst, Fo4BurstLight light)
    {
        const double step = 1.0 / 60;
        double lastLit = 0;
        for (double t = 0; t <= burst.Duration; t += step)
            if (burst.Visible(light.Node, t) && light.DimmerAt(t) > 1e-3) lastLit = t;
        return (float)(lastLit + step);
    }

    /// <summary>When the last mesh is gone: hidden, or its emissive alpha at zero, from there to the sequence end.</summary>
    private static float MeshesEnd(Fo4Burst burst)
    {
        const double step = 1.0 / 60;
        double last = 0;
        for (double t = 0; t <= burst.Duration; t += step)
            foreach (Fo4BurstMesh mesh in burst.Meshes)
                if (burst.Visible(mesh.Node, t) && mesh.Shader.EmissiveAt(t).A > 1e-3) { last = t; break; }
        return (float)(last + step);
    }

    /// <summary>One row per particle, three RGBA float texels (see the process shader's scripted emission).</summary>
    private static Image SpawnImage(IReadOnlyList<Fo4Spawn> spawns)
    {
        var data = new float[spawns.Count * 12];
        for (int i = 0; i < spawns.Count; i++)
        {
            Fo4Spawn p = spawns[i];
            int o = i * 12;
            data[o] = (float)p.Position.X; data[o + 1] = (float)p.Position.Y; data[o + 2] = (float)p.Position.Z; data[o + 3] = (float)p.Time;
            data[o + 4] = (float)p.Direction.X; data[o + 5] = (float)p.Direction.Y; data[o + 6] = (float)p.Direction.Z; data[o + 7] = (float)p.Radius;
            data[o + 8] = (float)p.Life; data[o + 9] = (float)p.Speed;
        }
        return Image.CreateFromData(3, spawns.Count, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(data.AsSpan()).ToArray());
    }

    private void UpdateFo4Bursts(double delta)
    {
        float dt = (float)Math.Clamp(delta, 0.0, 0.12);
        int curMap = _campaign?.CurrentMap ?? -1;
        for (int i = _activeFo4Bursts.Count - 1; i >= 0; i--)
        {
            ActiveFo4Burst burst = _activeFo4Bursts[i];
            if (!IsInstanceValid(burst.Root) || burst.MapIndex != curMap || burst.Elevation != _elevation)
            {
                if (IsInstanceValid(burst.Root)) burst.Root.QueueFree();
                _activeFo4Bursts.RemoveAt(i);
                continue;
            }
            AdvanceFo4Burst(burst, dt);
            if (burst.Elapsed >= burst.End)
            {
                burst.Root.QueueFree();
                _activeFo4Bursts.RemoveAt(i);
            }
        }
    }

    private void ClearFo4Bursts()
    {
        foreach (ActiveFo4Burst burst in _activeFo4Bursts)
            if (IsInstanceValid(burst.Root)) burst.Root.QueueFree();
        _activeFo4Bursts.Clear();
    }

    /// <summary>Moves a burst's sequence time on and applies what the sequence keys at it.</summary>
    private void AdvanceFo4Burst(ActiveFo4Burst burst, float dt)
    {
        burst.Elapsed += dt;
        double t = burst.Elapsed;
        foreach (var (system, _, process, draw) in burst.Parts)
        {
            Fo4ParticleSystem s = system.Particles;
            float exposure = s.Blend == Fo4ParticleBlend.Additive ? Fo4BurstExposure : 1f;
            draw.SetShaderParameter("emissive_mult", (float)(system.Shader.TryGetValue("emissive_multiple", out Fo4FloatCurve? em) ? em.At(t) : s.EmissiveMultiple) * exposure);
            if (system.Shader.TryGetValue("alpha", out Fo4FloatCurve? alpha)) draw.SetShaderParameter("alpha_mult", (float)alpha.At(t));
            if (system.Shader.ContainsKey("u_offset") || system.Shader.ContainsKey("v_offset"))
                draw.SetShaderParameter("uv_offset", new Vector2(
                    (float)(system.Shader.TryGetValue("u_offset", out Fo4FloatCurve? u) ? u.At(t) : s.UvOffset[0]),
                    (float)(system.Shader.TryGetValue("v_offset", out Fo4FloatCurve? v) ? v.At(t) : s.UvOffset[1])));
            if (system.Shader.ContainsKey("u_scale") || system.Shader.ContainsKey("v_scale"))
                draw.SetShaderParameter("uv_scale", new Vector2(
                    (float)(system.Shader.TryGetValue("u_scale", out Fo4FloatCurve? us) ? us.At(t) : s.UvScale[0]),
                    (float)(system.Shader.TryGetValue("v_scale", out Fo4FloatCurve? vs) ? vs.At(t) : s.UvScale[1])));
            if (system.EmissiveColor is { } color)
            {
                Vec3d c = color.At(t);
                draw.SetShaderParameter("emissive", new Color((float)c.X, (float)c.Y, (float)c.Z, (float)s.EmissiveColor[3]));
            }
            if (system.GravityStrength is { } strength && s.Gravity.FirstOrDefault(g => !g.Spherical) is { } planar)
            {
                Vec3d g = Fo4Axes.ToGodot(planar.Axis * strength.At(t));
                process.SetShaderParameter("gravity", new Vector3((float)g.X, (float)g.Y, (float)g.Z));
            }
        }
        AdvanceFo4BurstMeshes(burst.Burst, burst.Meshes, burst.Bolts, t, burst.Unit);
        if (burst.Light is { } light && burst.Burst.Light is { } spec)
        {
            bool on = burst.Burst.Visible(spec.Node, t);
            double dimmer = Math.Max(spec.DimmerAt(t), 0);
            light.Visible = on && dimmer > 1e-3;
            Vec3d c = spec.ColorAt(t);
            light.LightColor = new Color((float)Math.Clamp(c.X, 0, 1), (float)Math.Clamp(c.Y, 0, 1), (float)Math.Clamp(c.Z, 0, 1));
            light.LightEnergy = (float)dimmer * Fo4BurstLightEnergy;
            light.OmniRange = (float)Math.Max(spec.RadiusAt(t) ?? 500, 1) * burst.Unit;
            Vec3d p = Fo4Axes.ToGodot(burst.Burst.World(spec.Node, t).Position);
            light.Position = new Vector3((float)p.X, (float)p.Y, (float)p.Z) * burst.Unit;
        }
    }
}
