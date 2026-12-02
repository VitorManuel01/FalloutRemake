using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace FalloutRemake.Geometry;

/// <summary>
/// FO4 particle effects as tools/Export-Fo4FireFx.py reads them from the game's NIFs (Fallout4 - Meshes.ba2): the
/// particle systems behind a fire's AddOnNode (MPSFireMed01, MPSFireSmall01/02, MPSSmokeFireMed01) and the flicker
/// light (FireFlickerLight01). FO4 units and FO4 axes (Z up) as stored; <see cref="Fo4Axes"/> turns them into Godot's.
/// What each value does is Gamebryo's/Bethesda's particle model:
/// <list type="bullet">
/// <item>emitter: a random point in its volume, a speed of Speed + SpeedVariation·(u − ½), a direction tilted from the
/// emitter's Z by Declination ± DeclinationVariation and turned about it by PlanarAngle ± PlanarAngleVariation, a size
/// (radius) of InitialRadius + RadiusVariation·(u − ½) and a life of LifeSpan + LifeSpanVariation·(u − ½);</item>
/// <item>planar gravity accelerates along its object's axis by Strength; drag removes a share of the velocity along
/// each axis (Percentage per 1/60 s); the scale modifier multiplies the size along the normalised age;</item>
/// <item>BSPSysSimpleColorModifier: alpha fades in over [0, FadeIn] and out over [FadeOut, 1]; the colour holds
/// Colors[0] until Color1End, blends to Colors[1] by Color1Start, holds it until Color2End and blends to Colors[2] by
/// Color2Start. The colours' own alpha is not used: SmokeStackSmallHalf's puffs would be gone at a fifth of their
/// five-second life (their colour alpha is 0 from 20% on) while their fades keep them until the end;</item>
/// <item>BSPSysSubTexModifier: a particle starts on frame StartFrame + StartFrameFudge·u and steps through FrameCount
/// (± FrameCountFudge·(u − ½)) frames of the atlas over its life, wrapping from EndFrame back to LoopStartFrame;</item>
/// <item>the effect shader with "greyscale to palette": colour = palette(texture.g, emissive.r · particle.r),
/// alpha = palette(texture.a, particle.a), times the emissive multiple (NifSkope's fo4_effectshader); NiAlphaProperty
/// (SRC_ALPHA, ONE) is additive, (SRC_ALPHA, INV_SRC_ALPHA) a normal blend; the soft flag fades the quad within
/// SoftFalloffDepth of the scene behind it.</item>
/// </list>
/// Inferred, not read from FO4's code: the (u − ½) and ± spreads, the drag per 1/60 s, alpha from the fades alone, the
/// meaning of FrameCount (frames over a life) and of speed-to-aspect (width / height from AspectRatio at Speed1 to
/// Aspect2 at Speed2). Not rebuilt: BSWindModifier (FO4's weather wind) and BSPSysLODModifier (distance thinning).
/// </summary>
public sealed class Fo4ParticleLibrary
{
    public IReadOnlyDictionary<string, Fo4Effect> Effects { get; }
    /// <summary>FO4 texture path (as the NIF names it, any case) → file beside the JSON.</summary>
    public IReadOnlyDictionary<string, string> Textures { get; }

    private Fo4ParticleLibrary(Dictionary<string, Fo4Effect> effects, Dictionary<string, string> textures)
    {
        Effects = effects;
        Textures = textures;
    }

    public string? TextureFile(string fo4Path) =>
        Textures.TryGetValue(fo4Path.Replace('/', '\\').ToLowerInvariant(), out string? file) ? file : null;

    public static Fo4ParticleLibrary Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        var effects = new Dictionary<string, Fo4Effect>(StringComparer.Ordinal);
        foreach (JsonProperty effect in root.GetProperty("effects").EnumerateObject())
            effects[effect.Name] = Fo4Effect.Parse(effect.Name, effect.Value);
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("textures", out JsonElement tex))
            foreach (JsonProperty t in tex.EnumerateObject())
                textures[t.Name.Replace('/', '\\').ToLowerInvariant()] = t.Value.GetProperty("file").GetString()!;
        return new Fo4ParticleLibrary(effects, textures);
    }
}

public sealed record Fo4Effect(string Name, IReadOnlyList<Fo4ParticleSystem> Systems, IReadOnlyList<Fo4FlickerLight> Lights)
{
    internal static Fo4Effect Parse(string name, JsonElement e)
    {
        var nodes = new Dictionary<int, (double[] Rotation, double[] Translation, int[] Children)>();
        foreach (JsonProperty n in e.GetProperty("nodes").EnumerateObject())
            nodes[int.Parse(n.Name)] = (Doubles(n.Value.GetProperty("rotation")),
                n.Value.TryGetProperty("translation", out JsonElement t) ? Doubles(t) : new double[3],
                n.Value.GetProperty("children").EnumerateArray().Select(c => c.GetInt32()).ToArray());
        var parent = new Dictionary<int, int>();
        foreach (var (index, node) in nodes)
            foreach (int child in node.Children) parent[child] = index;
        double[] WorldRotation(int index)
        {
            double[] r = nodes.TryGetValue(index, out var node) ? node.Rotation : Identity;
            return parent.TryGetValue(index, out int p) ? Fo4Axes.Multiply(WorldRotation(p), r) : r;
        }
        Vec3d WorldPosition(int index)
        {
            var local = nodes.TryGetValue(index, out var node) ? new Vec3d(node.Translation[0], node.Translation[1], node.Translation[2]) : new Vec3d(0, 0, 0);
            return parent.TryGetValue(index, out int p) ? WorldPosition(p) + Fo4Axes.Apply(WorldRotation(p), local) : local;
        }
        var systems = e.GetProperty("systems").EnumerateArray().Select(s => Fo4ParticleSystem.Parse(s, WorldRotation, WorldPosition)).ToList();
        var lights = new List<Fo4FlickerLight>();
        JsonElement motion = e.GetProperty("node_motion");
        foreach (JsonElement l in e.GetProperty("lights").EnumerateArray())
            lights.Add(Fo4FlickerLight.Parse(l, motion.GetArrayLength() > 0 ? motion[0] : (JsonElement?)null));
        return new Fo4Effect(name, systems, lights);
    }

    internal static readonly double[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
    internal static double[] Doubles(JsonElement a) => a.EnumerateArray().Select(x => x.GetDouble()).ToArray();
}

/// <summary>Volume emitters, or a mesh emitter (NiPSysMeshEmitter: points on a shape, velocity along their normals).</summary>
public enum Fo4EmitterShape { Cylinder, Sphere, Box, Mesh }

public enum Fo4ParticleBlend { Additive, Mix }

/// <summary>
/// One gravity pull: planar, an acceleration (FO4 units/s²) along a world axis (FO4 axes); or spherical, towards the
/// gravity object's position (<see cref="Center"/>, effect space) by Strength. The spherical direction (towards the
/// object for a positive strength) is inferred, not read from FO4's code.
/// </summary>
public sealed record Fo4Gravity(Vec3d Axis, double Strength, double Turbulence, double TurbulenceScale, bool Spherical = false, Vec3d Center = default, int Node = -1);

public readonly record struct Vec3d(double X, double Y, double Z)
{
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public static Vec3d operator +(Vec3d a, Vec3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3d operator *(Vec3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3d operator -(Vec3d a, Vec3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public Vec3d Normalized() => Length > 1e-12 ? this * (1 / Length) : this;
}

/// <summary>FO4 is Z up (X right, Y forward); Godot is Y up with −Z forward: (x, y, z) → (x, z, −y).</summary>
public static class Fo4Axes
{
    public static Vec3d ToGodot(Vec3d v) => new(v.X, v.Z, -v.Y);

    /// <summary>A row-major FO4 rotation (v' = R·v) as a row-major Godot one: C·R·Cᵀ.</summary>
    public static double[] RotationToGodot(double[] r) => new[]
    {
        r[0], r[2], -r[1],
        r[6], r[8], -r[7],
        -r[3], -r[5], r[4],
    };

    public static Vec3d Apply(double[] r, Vec3d v) =>
        new(r[0] * v.X + r[1] * v.Y + r[2] * v.Z, r[3] * v.X + r[4] * v.Y + r[5] * v.Z, r[6] * v.X + r[7] * v.Y + r[8] * v.Z);

    public static double[] Multiply(double[] a, double[] b)
    {
        var m = new double[9];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                m[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        return m;
    }
}

public sealed record Fo4ParticleSystem
{
    public required string Name { get; init; }
    public double BirthRate { get; init; }
    public int MaxParticles { get; init; }
    public Fo4EmitterShape Shape { get; init; }
    /// <summary>Cylinder: radius, height; sphere: radius; box: width, height, depth (FO4 units).</summary>
    public double[] EmitterSize { get; init; } = Array.Empty<double>();
    /// <summary>The emitter object's world rotation, row-major, FO4 axes.</summary>
    public double[] EmitterRotation { get; init; } = Fo4Effect.Identity;
    /// <summary>The emitter object's node index (a mesh emitter's first shape).</summary>
    public int EmitterNode { get; init; } = -1;
    /// <summary>Mesh emitter: the points it emits from and their normals (node-local, FO4 axes).</summary>
    public IReadOnlyList<Vec3d> MeshPoints { get; init; } = Array.Empty<Vec3d>();
    public IReadOnlyList<Vec3d> MeshNormals { get; init; } = Array.Empty<Vec3d>();
    /// <summary>Mesh emitter initial velocity: 0 vertex normals, 1 face normals, 2 the emission axis.</summary>
    public int MeshVelocityType { get; init; }
    public Vec3d MeshEmissionAxis { get; init; }
    /// <summary>The emitter object's position in the effect (FO4 units and axes).</summary>
    public Vec3d EmitterOffset { get; init; }
    public double Speed { get; init; }
    public double SpeedVariation { get; init; }
    public double Declination { get; init; }
    public double DeclinationVariation { get; init; }
    public double PlanarAngle { get; init; }
    public double PlanarAngleVariation { get; init; }
    public double[] InitialColor { get; init; } = { 1, 1, 1, 1 };
    public double InitialRadius { get; init; }
    public double RadiusVariation { get; init; }
    public double LifeSpan { get; init; }
    public double LifeSpanVariation { get; init; }
    public IReadOnlyList<Fo4Gravity> Gravity { get; init; } = Array.Empty<Fo4Gravity>();
    /// <summary>Drag share per 1/60 s along each FO4 world axis (X, Y, Z).</summary>
    public Vec3d Drag { get; init; }
    public double FadeIn { get; init; }
    public double FadeOut { get; init; } = 1;
    public double Color1End { get; init; }
    public double Color1Start { get; init; }
    public double Color2End { get; init; }
    public double Color2Start { get; init; } = 1;
    public double[][] Colors { get; init; } = { new double[] { 1, 1, 1, 1 }, new double[] { 1, 1, 1, 1 }, new double[] { 1, 1, 1, 1 } };
    public bool HasColorModifier { get; init; }
    public double[] Scales { get; init; } = Array.Empty<double>();
    public bool HasSubTex { get; init; }
    public double StartFrame { get; init; }
    public double StartFrameFudge { get; init; }
    public double EndFrame { get; init; }
    public double LoopStartFrame { get; init; }
    public double FrameCount { get; init; }
    public double FrameCountFudge { get; init; }
    public bool HasRotation { get; init; }
    public double RotationSpeed { get; init; }
    public double RotationSpeedVariation { get; init; }
    public double RotationAngle { get; init; }
    public double RotationAngleVariation { get; init; }
    public bool RandomRotationSign { get; init; }
    /// <summary>(u, width, v, height) of each atlas frame.</summary>
    public IReadOnlyList<double[]> Subtextures { get; init; } = Array.Empty<double[]>();
    public double AspectRatio { get; init; } = 1;
    public int AspectFlags { get; init; }
    public double Aspect2 { get; init; }
    public double AspectSpeed1 { get; init; }
    public double AspectSpeed2 { get; init; }
    public uint ShaderFlags1 { get; init; }
    public uint ShaderFlags2 { get; init; }
    public string SourceTexture { get; init; } = "";
    public string GreyscaleTexture { get; init; } = "";
    public double[] EmissiveColor { get; init; } = { 1, 1, 1, 1 };
    public double EmissiveMultiple { get; init; } = 1;
    public double SoftFalloffDepth { get; init; }
    /// <summary>How much the scene's light colours the effect, 0..1 (the NIF's 0..255 byte).</summary>
    public double LightingInfluence { get; init; }
    public double[] UvOffset { get; init; } = { 0, 0 };
    public double[] UvScale { get; init; } = { 1, 1 };
    public int AlphaFlags { get; init; }

    public bool GreyscaleToPaletteColor => (ShaderFlags1 & 0x10) != 0;
    public bool GreyscaleToPaletteAlpha => (ShaderFlags1 & 0x20) != 0;
    public bool SoftEffect => (ShaderFlags1 & (1u << 30)) != 0;
    public bool VelocityOriented => (AspectFlags & 1) != 0;
    public bool SpeedToAspect => (AspectFlags & 0x100) != 0;

    /// <summary>NiAlphaProperty: (SRC_ALPHA, ONE) adds, anything else with blending on mixes.</summary>
    public Fo4ParticleBlend Blend => ((AlphaFlags >> 5) & 0xF) == 0 ? Fo4ParticleBlend.Additive : Fo4ParticleBlend.Mix;

    public double MaxLife => LifeSpan + LifeSpanVariation / 2;

    /// <summary>Particles alive at once at the birth rate (what a fixed-size GPU pool needs).</summary>
    public int PoolSize => Math.Max(1, (int)Math.Ceiling(BirthRate * MaxLife - 1e-9));

    /// <summary>The pool's emission cycle: PoolSize particles spread over it give exactly BirthRate per second.</summary>
    public double PoolCycle => BirthRate > 0 ? PoolSize / BirthRate : MaxLife;

    /// <summary>Sum of the planar gravities as one acceleration (FO4 units/s², FO4 axes).</summary>
    public Vec3d GravityAcceleration => Gravity.Where(g => !g.Spherical).Aggregate(new Vec3d(0, 0, 0), (sum, g) => sum + g.Axis * g.Strength);

    /// <summary>Continuous drag rate per axis (1/s): a share p per 1/60 s is −ln(1 − p)·60.</summary>
    public Vec3d DragRate => new(Rate(Drag.X), Rate(Drag.Y), Rate(Drag.Z));
    private static double Rate(double p) => p <= 0 ? 0 : -Math.Log(1 - Math.Min(p, 0.999)) * 60;

    /// <summary>Regular atlas grid (columns, rows) when the subtextures tile it row by row; null otherwise.</summary>
    public (int Columns, int Rows)? AtlasGrid
    {
        get
        {
            if (Subtextures.Count == 0) return null;
            double w = Subtextures[0][1], h = Subtextures[0][3];
            if (w <= 0 || h <= 0) return null;
            int cols = (int)Math.Round(1 / w), rows = (int)Math.Round(1 / h);
            if (cols * rows != Subtextures.Count) return null;
            for (int i = 0; i < Subtextures.Count; i++)
            {
                double[] s = Subtextures[i];
                if (Math.Abs(s[0] - (i % cols) * w) > 1e-4 || Math.Abs(s[2] - (i / cols) * h) > 1e-4) return null;
            }
            return (cols, rows);
        }
    }

    /// <summary>Size multiplier at a normalised age (BSPSysScaleModifier, linear between its samples).</summary>
    public double ScaleAt(double age)
    {
        if (Scales.Length == 0) return 1;
        if (Scales.Length == 1) return Scales[0];
        double x = Math.Clamp(age, 0, 1) * (Scales.Length - 1);
        int i = Math.Min((int)x, Scales.Length - 2);
        return Scales[i] + (Scales[i + 1] - Scales[i]) * (x - i);
    }

    /// <summary>Particle colour at a normalised age: RGB along the three colours, alpha from the fades.</summary>
    public (double R, double G, double B, double A) ColorAt(double age)
    {
        age = Math.Clamp(age, 0, 1);
        double[] ic = InitialColor;
        if (!HasColorModifier) return (ic[0], ic[1], ic[2], ic[3]);
        double[] c0 = Colors[0], c1 = Colors[1], c2 = Colors[2];
        double[] rgb;
        if (age <= Color1End) rgb = c0;
        else if (age < Color1Start) rgb = Lerp(c0, c1, (age - Color1End) / Math.Max(Color1Start - Color1End, 1e-6));
        else if (age <= Color2End) rgb = c1;
        else if (age < Color2Start) rgb = Lerp(c1, c2, (age - Color2End) / Math.Max(Color2Start - Color2End, 1e-6));
        else rgb = c2;
        double alpha = 1;
        if (FadeIn > 0 && age < FadeIn) alpha = age / FadeIn;
        if (FadeOut < 1 && age > FadeOut) alpha = Math.Min(alpha, (1 - age) / (1 - FadeOut));
        return (rgb[0] * ic[0], rgb[1] * ic[1], rgb[2] * ic[2], alpha * ic[3]);
    }

    private static double[] Lerp(double[] a, double[] b, double t) =>
        new[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t };

    /// <summary>Width / height at a speed (FO4 units/s): AspectRatio, or with speed-to-aspect from it to Aspect2.</summary>
    public double AspectAt(double speed)
    {
        if (!SpeedToAspect || AspectSpeed2 <= AspectSpeed1) return AspectRatio;
        double t = Math.Clamp((speed - AspectSpeed1) / (AspectSpeed2 - AspectSpeed1), 0, 1);
        return AspectRatio + (Aspect2 - AspectRatio) * t;
    }

    internal static Fo4ParticleSystem Parse(JsonElement s, Func<int, double[]> worldRotation, Func<int, Vec3d> worldPosition)
    {
        JsonElement shader = s.GetProperty("shader"), data = s.GetProperty("data");
        double D(JsonElement e, string k) => e.GetProperty(k).GetDouble();
        var mods = s.GetProperty("modifiers").EnumerateArray().ToList();
        JsonElement? Mod(string type) => mods.FirstOrDefault(m => m.GetProperty("type").GetString() == type) is { ValueKind: JsonValueKind.Object } m ? m : null;
        JsonElement emitter = mods.First(m => m.GetProperty("type").GetString()!.EndsWith("Emitter", StringComparison.Ordinal));
        string emitterType = emitter.GetProperty("type").GetString()!;
        bool mesh = emitterType == "NiPSysMeshEmitter";
        int emitterNode = mesh ? emitter.GetProperty("emitter_meshes")[0].GetInt32() : emitter.GetProperty("emitter_object").GetInt32();
        Vec3d V(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble(), a[2].GetDouble());
        IReadOnlyList<Vec3d> MeshList(string key) => mesh
            ? emitter.GetProperty("meshes").EnumerateArray().SelectMany(m => m.GetProperty(key).EnumerateArray().Select(V)).ToList()
            : Array.Empty<Vec3d>();
        if (mesh && emitter.GetProperty("meshes").GetArrayLength() != 1) throw new NotSupportedException("mesh emitter with several shapes");
        var gravity = mods.Where(m => m.GetProperty("type").GetString() == "NiPSysGravityModifier" && m.GetProperty("active").GetBoolean())
            .Select(m =>
            {
                var axis = new Vec3d(m.GetProperty("axis")[0].GetDouble(), m.GetProperty("axis")[1].GetDouble(), m.GetProperty("axis")[2].GetDouble());
                int node = m.GetProperty("gravity_object").GetInt32();
                if (!m.GetProperty("world_aligned").GetBoolean()) axis = Fo4Axes.Apply(worldRotation(node), axis);
                bool spherical = m.GetProperty("force_type").GetInt32() switch
                {
                    0 => false,
                    1 => true,
                    int other => throw new NotSupportedException($"gravity force type {other}"),
                };
                double len = axis.Length;
                return new Fo4Gravity(len > 0 ? axis * (1 / len) : axis, D(m, "strength"), D(m, "turbulence"), D(m, "turbulence_scale"),
                    spherical, spherical ? worldPosition(node) : default, node);
            }).ToList();
        Vec3d drag = new(0, 0, 0);
        foreach (JsonElement m in mods.Where(m => m.GetProperty("type").GetString() == "NiPSysDragModifier"))
        {
            var axis = Fo4Axes.Apply(worldRotation(m.GetProperty("drag_object").GetInt32()),
                new Vec3d(m.GetProperty("axis")[0].GetDouble(), m.GetProperty("axis")[1].GetDouble(), m.GetProperty("axis")[2].GetDouble()));
            double p = D(m, "percentage");
            if (Math.Abs(Math.Abs(axis.X) - 1) < 1e-4) drag = drag with { X = p };
            else if (Math.Abs(Math.Abs(axis.Y) - 1) < 1e-4) drag = drag with { Y = p };
            else if (Math.Abs(Math.Abs(axis.Z) - 1) < 1e-4) drag = drag with { Z = p };
            else throw new NotSupportedException("drag along a non-world axis");
        }
        JsonElement? color = Mod("BSPSysSimpleColorModifier"), subtex = Mod("BSPSysSubTexModifier"), scale = Mod("BSPSysScaleModifier"), rotation = Mod("NiPSysRotationModifier");
        return new Fo4ParticleSystem
        {
            Name = s.GetProperty("name").GetString() ?? "",
            BirthRate = s.GetProperty("birth_rate").ValueKind == JsonValueKind.Number ? s.GetProperty("birth_rate").GetDouble() : 0,
            MaxParticles = data.GetProperty("max_particles").GetInt32(),
            Shape = emitterType switch
            {
                "NiPSysCylinderEmitter" => Fo4EmitterShape.Cylinder,
                "NiPSysSphereEmitter" => Fo4EmitterShape.Sphere,
                "NiPSysBoxEmitter" => Fo4EmitterShape.Box,
                "NiPSysMeshEmitter" => Fo4EmitterShape.Mesh,
                _ => throw new NotSupportedException(emitterType),
            },
            EmitterSize = emitterType switch
            {
                "NiPSysCylinderEmitter" => new[] { D(emitter, "radius"), D(emitter, "height") },
                "NiPSysSphereEmitter" => new[] { D(emitter, "radius") },
                "NiPSysMeshEmitter" => new[] { 0.0 },
                _ => new[] { D(emitter, "width"), D(emitter, "height"), D(emitter, "depth") },
            },
            EmitterRotation = worldRotation(emitterNode),
            EmitterOffset = worldPosition(emitterNode),
            EmitterNode = emitterNode,
            MeshPoints = MeshList("points"),
            MeshNormals = MeshList("normals"),
            MeshVelocityType = mesh ? emitter.GetProperty("initial_velocity_type").GetInt32() : 0,
            MeshEmissionAxis = mesh ? V(emitter.GetProperty("emission_axis")) : default,
            Speed = D(emitter, "speed"), SpeedVariation = D(emitter, "speed_variation"),
            Declination = D(emitter, "declination"), DeclinationVariation = D(emitter, "declination_variation"),
            PlanarAngle = D(emitter, "planar_angle"), PlanarAngleVariation = D(emitter, "planar_angle_variation"),
            InitialColor = Fo4Effect.Doubles(emitter.GetProperty("initial_color")),
            InitialRadius = D(emitter, "initial_radius"), RadiusVariation = D(emitter, "radius_variation"),
            LifeSpan = D(emitter, "life_span"), LifeSpanVariation = D(emitter, "life_span_variation"),
            Gravity = gravity,
            Drag = drag,
            HasColorModifier = color != null,
            FadeIn = color is { } c ? D(c, "fade_in_percent") : 0,
            FadeOut = color is { } c2 ? D(c2, "fade_out_percent") : 1,
            Color1End = color is { } c3 ? D(c3, "color1_end_percent") : 0,
            Color1Start = color is { } c4 ? D(c4, "color1_start_percent") : 0,
            Color2End = color is { } c5 ? D(c5, "color2_end_percent") : 0,
            Color2Start = color is { } c6 ? D(c6, "color2_start_percent") : 1,
            Colors = color is { } c7 ? c7.GetProperty("colors").EnumerateArray().Select(Fo4Effect.Doubles).ToArray() : new[] { new double[] { 1, 1, 1, 1 }, new double[] { 1, 1, 1, 1 }, new double[] { 1, 1, 1, 1 } },
            Scales = scale is { } sc ? Fo4Effect.Doubles(sc.GetProperty("scales")) : Array.Empty<double>(),
            HasSubTex = subtex != null,
            StartFrame = subtex is { } t1 ? D(t1, "start_frame") : 0,
            StartFrameFudge = subtex is { } t2 ? D(t2, "start_frame_fudge") : 0,
            EndFrame = subtex is { } t3 ? D(t3, "end_frame") : 0,
            LoopStartFrame = subtex is { } t4 ? D(t4, "loop_start_frame") : 0,
            FrameCount = subtex is { } t5 ? D(t5, "frame_count") : 0,
            FrameCountFudge = subtex is { } t6 ? D(t6, "frame_count_fudge") : 0,
            HasRotation = rotation != null,
            RotationSpeed = rotation is { } r1 ? D(r1, "rotation_speed") : 0,
            RotationSpeedVariation = rotation is { } r2 ? D(r2, "rotation_speed_variation") : 0,
            RotationAngle = rotation is { } r3 ? D(r3, "rotation_angle") : 0,
            RotationAngleVariation = rotation is { } r4 ? D(r4, "rotation_angle_variation") : 0,
            RandomRotationSign = rotation is { } r5 && r5.GetProperty("random_rot_speed_sign").GetBoolean(),
            Subtextures = data.GetProperty("subtexture_offsets").EnumerateArray().Select(Fo4Effect.Doubles).ToList(),
            AspectRatio = D(data, "aspect_ratio"),
            AspectFlags = data.GetProperty("aspect_flags").GetInt32(),
            Aspect2 = D(data, "speed_to_aspect_aspect2"),
            AspectSpeed1 = D(data, "speed_to_aspect_speed1"),
            AspectSpeed2 = D(data, "speed_to_aspect_speed2"),
            ShaderFlags1 = shader.GetProperty("flags1").GetUInt32(),
            ShaderFlags2 = shader.GetProperty("flags2").GetUInt32(),
            SourceTexture = shader.GetProperty("source_texture").GetString() ?? "",
            GreyscaleTexture = shader.GetProperty("greyscale_texture").GetString() ?? "",
            EmissiveColor = Fo4Effect.Doubles(shader.GetProperty("emissive_color")),
            EmissiveMultiple = D(shader, "emissive_multiple"),
            SoftFalloffDepth = D(shader, "soft_falloff_depth"),
            LightingInfluence = shader.TryGetProperty("lighting_influence", out JsonElement li) ? li.GetInt32() / 255.0 : 0,
            UvOffset = Fo4Effect.Doubles(shader.GetProperty("uv_offset")),
            UvScale = Fo4Effect.Doubles(shader.GetProperty("uv_scale")),
            AlphaFlags = s.GetProperty("alpha").ValueKind == JsonValueKind.Object ? s.GetProperty("alpha").GetProperty("flags").GetInt32() : 0,
        };
    }
}

/// <summary>
/// FireFlickerLight01: a point light whose dimmer follows a looping key curve (quadratic keys, Hermite between them) and
/// whose node shakes along translation keys. Dimmer and offsets as stored (offsets in FO4 units, FO4 axes).
/// </summary>
public sealed record Fo4FlickerLight(double BaseDimmer, double CycleSeconds, IReadOnlyList<(double Time, double Value, double Forward, double Backward)> DimmerKeys,
    double MotionCycleSeconds, IReadOnlyList<(double Time, Vec3d Offset)> MotionKeys)
{
    /// <summary>The dimmer at a time, looping over the curve's cycle.</summary>
    public double DimmerAt(double t)
    {
        if (DimmerKeys.Count == 0) return BaseDimmer;
        if (DimmerKeys.Count == 1 || CycleSeconds <= 0) return DimmerKeys[0].Value;
        t %= CycleSeconds; if (t < 0) t += CycleSeconds;
        for (int i = 0; i < DimmerKeys.Count - 1; i++)
        {
            var (t0, v0, f0, _) = DimmerKeys[i];
            var (t1, v1, _, b1) = DimmerKeys[i + 1];
            if (t > t1) continue;
            double dt = t1 - t0, s = dt > 0 ? (t - t0) / dt : 0;
            double h00 = 2 * s * s * s - 3 * s * s + 1, h10 = s * s * s - 2 * s * s + s, h01 = -2 * s * s * s + 3 * s * s, h11 = s * s * s - s * s;
            return h00 * v0 + h10 * f0 + h01 * v1 + h11 * b1;
        }
        return DimmerKeys[^1].Value;
    }

    /// <summary>Mean dimmer over a cycle (to keep a scene light's average while it flickers).</summary>
    public double MeanDimmer
    {
        get
        {
            if (DimmerKeys.Count < 2 || CycleSeconds <= 0) return DimmerAt(0);
            const int samples = 600;
            double sum = 0;
            for (int i = 0; i < samples; i++) sum += DimmerAt(CycleSeconds * i / samples);
            return sum / samples;
        }
    }

    /// <summary>The node's shake at a time (linear between keys), FO4 units and axes.</summary>
    public Vec3d OffsetAt(double t)
    {
        if (MotionKeys.Count == 0 || MotionCycleSeconds <= 0) return new Vec3d(0, 0, 0);
        t %= MotionCycleSeconds; if (t < 0) t += MotionCycleSeconds;
        for (int i = 0; i < MotionKeys.Count - 1; i++)
        {
            var (t0, a) = MotionKeys[i];
            var (t1, b) = MotionKeys[i + 1];
            if (t > t1) continue;
            double s = t1 > t0 ? (t - t0) / (t1 - t0) : 0;
            return new Vec3d(a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s, a.Z + (b.Z - a.Z) * s);
        }
        return MotionKeys[^1].Offset;
    }

    internal static Fo4FlickerLight Parse(JsonElement l, JsonElement? motion)
    {
        var keys = new List<(double, double, double, double)>();
        double cycle = 0;
        if (l.TryGetProperty("dimmer_curve", out JsonElement curve))
        {
            cycle = curve.GetProperty("controller").GetProperty("stop_time").GetDouble() - curve.GetProperty("controller").GetProperty("start_time").GetDouble();
            foreach (JsonElement k in curve.GetProperty("keys").EnumerateArray())
                keys.Add((k.GetProperty("time").GetDouble(), k.GetProperty("value").GetDouble(),
                    k.TryGetProperty("forward", out JsonElement f) ? f.GetDouble() : 0, k.TryGetProperty("backward", out JsonElement b) ? b.GetDouble() : 0));
        }
        var motionKeys = new List<(double, Vec3d)>();
        double motionCycle = 0;
        if (motion is { } m)
        {
            motionCycle = m.GetProperty("controller").GetProperty("stop_time").GetDouble() - m.GetProperty("controller").GetProperty("start_time").GetDouble();
            foreach (JsonElement k in m.GetProperty("translations").GetProperty("keys").EnumerateArray())
            {
                JsonElement v = k.GetProperty("value");
                motionKeys.Add((k.GetProperty("time").GetDouble(), new Vec3d(v[0].GetDouble(), v[1].GetDouble(), v[2].GetDouble())));
            }
        }
        return new Fo4FlickerLight(l.GetProperty("dimmer").GetDouble(), cycle, keys, motionCycle, motionKeys);
    }
}
