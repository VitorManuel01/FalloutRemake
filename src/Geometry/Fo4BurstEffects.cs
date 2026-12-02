using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace FalloutRemake.Geometry;

/// <summary>
/// FO4 grenade explosions as tools/Export-Fo4ExplosionFx.py reads them (ExplosionGrenadePlasma.nif,
/// ExplosionGrenadeEmp.nif): the particle systems of <see cref="Fo4ParticleSystem"/> driven by the NIF's one
/// NiControllerSequence ("SpecialIdle_AreaEffect"), which keys each emitter's birth rate and on/off state, the emitter
/// nodes' motion and scale, the initial radius, the gravity strength, the drag modifiers' on/off state, the shaders'
/// emissive/alpha/UV values and the light's colour, dimmer and radius. FO4 units and axes, effect space.
/// <para>
/// <see cref="Fo4BurstSystem.Spawns"/> replays the emitter the way Gamebryo updates it, inferred from the data: a 60 Hz
/// step that adds birth rate × step to a carry while the emitter is active and emits its whole part, never more alive
/// than the system's max particles. The NIF's max particles match that count (PArrayArcsExt: a 1800/s peak over
/// 0.2–0.267 s, 60 particles, max 62; pDebris 70 / 72; pSmallDarkSpots 120 / 122), and an emitter on for a single key
/// at the start (EMP PCloudFireBall, 10⁶/s) emits its max at once. Not rebuilt: the animated meshes (plasma spheres and
/// flares, the EMP plane), the EMP's procedural lightning, BSWindModifier and BSPSysLODModifier.
/// </para>
/// </summary>
public sealed class Fo4BurstLibrary
{
    public IReadOnlyDictionary<string, Fo4Burst> Effects { get; }
    /// <summary>FO4 texture path (as the NIF names it, any case) → file beside the JSON.</summary>
    public IReadOnlyDictionary<string, string> Textures { get; }

    private Fo4BurstLibrary(Dictionary<string, Fo4Burst> effects, Dictionary<string, string> textures)
    {
        Effects = effects;
        Textures = textures;
    }

    public string? TextureFile(string fo4Path) =>
        Textures.TryGetValue(fo4Path.Replace('/', '\\').ToLowerInvariant(), out string? file) ? file : null;

    public static Fo4BurstLibrary Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        var effects = new Dictionary<string, Fo4Burst>(StringComparer.Ordinal);
        foreach (JsonProperty effect in root.GetProperty("effects").EnumerateObject())
            effects[effect.Name] = Fo4Burst.Parse(effect.Name, effect.Value);
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("textures", out JsonElement tex))
            foreach (JsonProperty t in tex.EnumerateObject())
                textures[t.Name.Replace('/', '\\').ToLowerInvariant()] = t.Value.GetProperty("file").GetString()!;
        return new Fo4BurstLibrary(effects, textures);
    }
}

/// <summary>A node of the effect: rest transform (row-major rotation, FO4 axes) and children.</summary>
/// <summary>A node of the effect: rest transform (row-major rotation, FO4 axes), children and, for a NiBillboardNode,
/// its billboard mode (0 always face camera, 1 rotate about up, 2 rigid face camera, 3 always face centre, 4 rigid face
/// centre, 5/9 Bethesda rotate about up; −1 not a billboard).</summary>
public sealed record Fo4BurstNode(string Name, string Type, double[] Rotation, Vec3d Translation, double Scale, int[] Children, int BillboardMode = -1);

/// <summary>A node's keyed motion in the sequence: translation and uniform scale (rotation keys are not rebuilt).</summary>
public sealed record Fo4NodeTrack(Fo4Vec3Curve? Translation, Fo4FloatCurve? Scale, bool RotationKeyed);

/// <summary>One particle as the emitter makes it: when, where and which way (effect space, FO4 units and axes).</summary>
public readonly record struct Fo4Spawn(double Time, Vec3d Position, Vec3d Direction, double Speed, double Life, double Radius);

public sealed class Fo4Burst
{
    public string Name { get; }
    /// <summary>The sequence's length (s).</summary>
    public double Duration { get; }
    public IReadOnlyList<Fo4BurstSystem> Systems { get; }
    public Fo4BurstLight? Light { get; }
    /// <summary>The effect-shaded meshes (plasma cores, glows, flares; the EMP plane).</summary>
    public IReadOnlyList<Fo4BurstMesh> Meshes { get; private set; } = Array.Empty<Fo4BurstMesh>();
    /// <summary>The procedural lightning bolts (EMP).</summary>
    public IReadOnlyList<Fo4BurstLightning> Bolts { get; private set; } = Array.Empty<Fo4BurstLightning>();
    public IReadOnlyDictionary<int, Fo4BurstNode> Nodes { get; }
    public IReadOnlyDictionary<string, Fo4NodeTrack> Tracks { get; }
    public IReadOnlyDictionary<string, Fo4StepCurve> Visibility { get; }
    private readonly Dictionary<int, int> _parent = new();

    private Fo4Burst(string name, double duration, Dictionary<int, Fo4BurstNode> nodes, Dictionary<string, Fo4NodeTrack> tracks,
        Dictionary<string, Fo4StepCurve> visibility, List<Fo4BurstSystem> systems, Fo4BurstLight? light)
    {
        Name = name;
        Duration = duration;
        Nodes = nodes;
        Tracks = tracks;
        Visibility = visibility;
        foreach (var (index, node) in nodes)
            foreach (int child in node.Children) _parent[child] = index;
        Systems = systems;
        Light = light;
    }

    /// <summary>
    /// A node's world rotation, position and uniform scale at a sequence time (effect space). A billboard node takes the
    /// rotation <paramref name="billboard"/> gives for it (its mode and world position); without one it keeps its own.
    /// </summary>
    public (double[] Rotation, Vec3d Position, double Scale) World(int index, double time, Func<Fo4BurstNode, Vec3d, double[]>? billboard = null)
    {
        if (!Nodes.TryGetValue(index, out Fo4BurstNode? node)) return (Fo4Effect.Identity, default, 1);
        Vec3d translation = node.Translation;
        double scale = node.Scale;
        if (Tracks.TryGetValue(node.Name, out Fo4NodeTrack? track))
        {
            if (track.RotationKeyed) throw new NotSupportedException($"keyed rotation on {node.Name}");
            if (track.Translation != null) translation = track.Translation.At(time);
            if (track.Scale != null) scale = track.Scale.At(time);
        }
        if (!_parent.TryGetValue(index, out int parent)) return (node.Rotation, translation, scale);
        var (pr, pp, ps) = World(parent, time, billboard);
        Vec3d position = pp + Fo4Axes.Apply(pr, translation * ps);
        double[] rotation = node.BillboardMode >= 0 && billboard != null ? billboard(node, position) : Fo4Axes.Multiply(pr, node.Rotation);
        return (rotation, position, ps * scale);
    }

    /// <summary>Whether a node and every node above it are visible at a sequence time (NiVisController).</summary>
    public bool Visible(int index, double time)
    {
        for (int i = index; ; i = _parent[i])
        {
            if (Nodes.TryGetValue(i, out Fo4BurstNode? node) && Visibility.TryGetValue(node.Name, out Fo4StepCurve? vis) && !vis.At(time)) return false;
            if (!_parent.ContainsKey(i)) return true;
        }
    }

    internal static Fo4Burst Parse(string name, JsonElement e)
    {
        var nodes = new Dictionary<int, Fo4BurstNode>();
        foreach (JsonProperty n in e.GetProperty("nodes").EnumerateObject())
        {
            JsonElement v = n.Value;
            nodes[int.Parse(n.Name)] = new Fo4BurstNode(v.GetProperty("name").GetString() ?? "", v.GetProperty("type").GetString() ?? "",
                Fo4Effect.Doubles(v.GetProperty("rotation")), Vec(v.GetProperty("translation")), v.GetProperty("scale").GetDouble(),
                v.GetProperty("children").EnumerateArray().Select(c => c.GetInt32()).ToArray(),
                v.TryGetProperty("billboard_mode", out JsonElement bb) ? bb.GetInt32() : -1);
        }
        JsonElement seq = e.GetProperty("sequence");
        var blocks = seq.GetProperty("blocks").EnumerateArray().ToList();
        string S(JsonElement b, string k) => b.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var tracks = new Dictionary<string, Fo4NodeTrack>(StringComparer.Ordinal);
        var visibility = new Dictionary<string, Fo4StepCurve>(StringComparer.Ordinal);
        foreach (JsonElement b in blocks)
        {
            string ctype = S(b, "controller_type"), node = S(b, "node");
            if (ctype == "NiTransformController")
            {
                Fo4Vec3Curve? translation = b.TryGetProperty("translations", out JsonElement tr) ? Fo4Vec3Curve.FromKeys(tr) : null;
                Fo4FloatCurve? scale = b.TryGetProperty("scales", out JsonElement sc) ? Fo4FloatCurve.FromKeys(sc) : null;
                bool rotation = b.TryGetProperty("rotation_xyz", out JsonElement rot) && rot.EnumerateArray().Any(g => g.GetProperty("keys").GetArrayLength() > 0);
                tracks[node] = new Fo4NodeTrack(translation, scale, rotation);
            }
            else if (ctype == "NiVisController" && Fo4StepCurve.Parse(b) is { } vis) visibility[node] = vis;
        }
        var burst = new Fo4Burst(name, seq.GetProperty("stop_time").GetDouble() - seq.GetProperty("start_time").GetDouble(),
            nodes, tracks, visibility, new List<Fo4BurstSystem>(), null);
        var systems = (List<Fo4BurstSystem>)burst.Systems;
        foreach (JsonElement s in e.GetProperty("systems").EnumerateArray())
        {
            Fo4ParticleSystem particles = Fo4ParticleSystem.Parse(s, i => burst.World(i, 0).Rotation, i => burst.World(i, 0).Position);
            var mine = blocks.Where(b => S(b, "node") == particles.Name).ToList();
            JsonElement? Find(string ctype, string interpolatorId = "") =>
                mine.FirstOrDefault(b => S(b, "controller_type") == ctype && (interpolatorId.Length == 0 || S(b, "interpolator_id") == interpolatorId)) is { ValueKind: JsonValueKind.Object } f ? f : null;
            Fo4FloatCurve? birth = Find("NiPSysEmitterCtlr", "BirthRate") is { } br ? Fo4FloatCurve.Parse(br) : null;
            Fo4StepCurve? active = Find("NiPSysEmitterCtlr", "EmitterActive") is { } ea ? Fo4StepCurve.Parse(ea) : null;
            double dragUntil = double.PositiveInfinity;
            foreach (JsonElement b in mine.Where(b => S(b, "controller_type") == "NiPSysModifierActiveCtlr" && S(b, "controller_id").StartsWith("NiPSysDragModifier", StringComparison.Ordinal)))
                if (Fo4StepCurve.Parse(b) is { } on) dragUntil = Math.Min(dragUntil, on.FirstOff());
            var shader = new Dictionary<string, Fo4FloatCurve>(StringComparer.Ordinal);
            Fo4Vec3Curve? emissiveColor = null;
            foreach (JsonElement b in mine)
            {
                string ctype = S(b, "controller_type");
                if (ctype == "BSEffectShaderPropertyFloatController" && Fo4FloatCurve.Parse(b) is { } f) shader[S(b, "variable")] = f;
                else if (ctype == "BSEffectShaderPropertyColorController") emissiveColor = Fo4Vec3Curve.Parse(b);
            }
            systems.Add(new Fo4BurstSystem
            {
                Particles = particles,
                BirthRate = birth ?? Fo4FloatCurve.Constant(particles.BirthRate),
                Active = active ?? Fo4StepCurve.Always,
                InitialRadius = Find("NiPSysEmitterInitialRadiusCtlr") is { } ir ? Fo4FloatCurve.Parse(ir) : null,
                GravityStrength = Find("NiPSysGravityStrengthCtlr") is { } gs ? Fo4FloatCurve.Parse(gs) : null,
                DragUntil = dragUntil,
                Shader = shader,
                EmissiveColor = emissiveColor,
            });
        }
        JsonElement? lightJson = e.GetProperty("lights").GetArrayLength() > 0 ? e.GetProperty("lights")[0] : null;
        Fo4BurstLight? light = null;
        if (lightJson is { } l)
        {
            string lightName = l.GetProperty("name").GetString() ?? "";
            int index = nodes.First(n => n.Value.Type == "NiPointLight" && n.Value.Name == lightName).Key;
            JsonElement? Ctl(string ctype) => blocks.FirstOrDefault(b => S(b, "node") == lightName && S(b, "controller_type") == ctype) is { ValueKind: JsonValueKind.Object } c ? c : null;
            light = new Fo4BurstLight(index, Vec(l.GetProperty("diffuse")), l.GetProperty("dimmer").GetDouble(),
                Ctl("NiLightColorController") is { } cc ? Fo4Vec3Curve.Parse(cc) : null,
                Ctl("NiLightDimmerController") is { } dc ? Fo4FloatCurve.Parse(dc) : null,
                Ctl("NiLightRadiusController") is { } rc ? Fo4FloatCurve.Parse(rc) : null);
        }
        var result = new Fo4Burst(name, burst.Duration, nodes, tracks, visibility, systems, light);
        if (e.TryGetProperty("meshes", out JsonElement meshes))
            result.Meshes = meshes.EnumerateArray().Select(m => Fo4BurstMesh.Parse(m, blocks)).ToList();
        if (e.TryGetProperty("lightning", out JsonElement bolts))
            result.Bolts = bolts.EnumerateArray().Select(b => Fo4BurstLightning.Parse(b, blocks, nodes)).ToList();
        return result;
    }

    internal static string Str(JsonElement b, string k) => b.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    internal static Vec3d Vec(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble(), a[2].GetDouble());
}

/// <summary>A particle system of a burst and the sequence's keys on it.</summary>
public sealed record Fo4BurstSystem
{
    /// <summary>Gamebryo's emitter step (inferred: the game updates its controllers per frame; 60 Hz here).</summary>
    public const double Step = 1.0 / 60;

    public required Fo4ParticleSystem Particles { get; init; }
    public required Fo4FloatCurve BirthRate { get; init; }
    public required Fo4StepCurve Active { get; init; }
    /// <summary>NiPSysEmitterInitialRadiusCtlr: the emitter's base radius over time (the variation stays).</summary>
    public Fo4FloatCurve? InitialRadius { get; init; }
    /// <summary>NiPSysGravityStrengthCtlr: the gravity modifier's strength over time.</summary>
    public Fo4FloatCurve? GravityStrength { get; init; }
    /// <summary>Sequence time the drag modifiers switch off (their NiPSysModifierActiveCtlr); +∞ when they stay on.</summary>
    public double DragUntil { get; init; } = double.PositiveInfinity;
    /// <summary>BSEffectShaderPropertyFloatController curves by variable (emissive_multiple, alpha, u_offset, …).</summary>
    public IReadOnlyDictionary<string, Fo4FloatCurve> Shader { get; init; } = new Dictionary<string, Fo4FloatCurve>();
    public Fo4Vec3Curve? EmissiveColor { get; init; }

    /// <summary>
    /// Every particle the emitter makes over the sequence, in order: the 60 Hz carry of birth rate × step while active,
    /// spread evenly inside each step, skipped while max particles are alive; position on the emitter (volume or mesh
    /// points) under the emitter node's animated transform, direction from the declination/planar angles (mesh: the
    /// point's normal), and the speed, life and size spreads of <see cref="Fo4ParticleLibrary"/>.
    /// </summary>
    public IReadOnlyList<Fo4Spawn> Spawns(Fo4Burst burst, int seed)
    {
        var rng = new Random(seed);
        var spawns = new List<Fo4Spawn>();
        Fo4ParticleSystem s = Particles;
        double carry = 0;
        int steps = (int)Math.Ceiling(burst.Duration / Step - 1e-9);
        for (int k = 0; k < steps; k++)
        {
            double t = k * Step;
            if (!Active.At(t)) { carry = 0; continue; }
            carry += Math.Max(0, BirthRate.At(t)) * Step;
            int n = (int)Math.Floor(carry + 1e-9);
            if (n <= 0) continue;
            carry -= n;
            for (int j = 0; j < n; j++)
            {
                double at = t + (j + 0.5) / n * Step;
                int alive = 0;
                foreach (Fo4Spawn p in spawns) if (p.Time + p.Life > at) alive++;
                if (alive >= Math.Max(s.MaxParticles, 1)) break;
                spawns.Add(Make(burst, at, rng));
            }
        }
        return spawns;
    }

    private Fo4Spawn Make(Fo4Burst burst, double time, Random rng)
    {
        Fo4ParticleSystem s = Particles;
        double U() => rng.NextDouble();
        Vec3d local, dir;
        if (s.Shape == Fo4EmitterShape.Mesh)
        {
            if (s.MeshPoints.Count == 0) throw new InvalidOperationException($"{s.Name}: mesh emitter without points");
            int i = rng.Next(s.MeshPoints.Count);
            local = s.MeshPoints[i];
            dir = s.MeshVelocityType == 2 ? s.MeshEmissionAxis : s.MeshNormals[i];
        }
        else
        {
            local = s.Shape switch
            {
                Fo4EmitterShape.Cylinder => CylinderPoint(s.EmitterSize, U(), U(), U()),
                Fo4EmitterShape.Sphere => SpherePoint(s.EmitterSize[0], U(), U(), U()),
                _ => new Vec3d((U() - 0.5) * s.EmitterSize[0], (U() - 0.5) * s.EmitterSize[1], (U() - 0.5) * s.EmitterSize[2]),
            };
            double d = s.Declination + s.DeclinationVariation * (U() * 2 - 1);
            double pl = s.PlanarAngle + s.PlanarAngleVariation * (U() * 2 - 1);
            dir = new Vec3d(Math.Sin(d) * Math.Cos(pl), Math.Sin(d) * Math.Sin(pl), Math.Cos(d));
        }
        var (rotation, position, scale) = burst.World(s.EmitterNode, time);
        double baseRadius = InitialRadius?.At(time) ?? s.InitialRadius;
        return new Fo4Spawn(time,
            position + Fo4Axes.Apply(rotation, local * scale),
            Fo4Axes.Apply(rotation, dir).Normalized(),
            s.Speed + s.SpeedVariation * (U() - 0.5),
            Math.Max(s.LifeSpan + s.LifeSpanVariation * (U() - 0.5), 0.02),
            Math.Max(baseRadius + s.RadiusVariation * (U() - 0.5), 0));
    }

    private static Vec3d CylinderPoint(double[] size, double u1, double u2, double u3)
    {
        double r = size[0] * Math.Sqrt(u1), a = 2 * Math.PI * u2;
        return new Vec3d(r * Math.Cos(a), r * Math.Sin(a), (u3 - 0.5) * size[1]);
    }

    private static Vec3d SpherePoint(double radius, double u1, double u2, double u3)
    {
        double z = u1 * 2 - 1, a = 2 * Math.PI * u2, r = radius * Math.Cbrt(u3), s = Math.Sqrt(Math.Max(1 - z * z, 0));
        return new Vec3d(s * Math.Cos(a) * r, s * Math.Sin(a) * r, z * r);
    }
}

/// <summary>The burst's point light: colour, dimmer and radius (FO4 units) over the sequence, at a node.</summary>
public sealed record Fo4BurstLight(int Node, Vec3d Diffuse, double Dimmer, Fo4Vec3Curve? Color, Fo4FloatCurve? DimmerCurve, Fo4FloatCurve? RadiusCurve)
{
    public Vec3d ColorAt(double t) => Color?.At(t) ?? Diffuse;
    public double DimmerAt(double t) => DimmerCurve?.At(t) ?? Dimmer;
    public double? RadiusAt(double t) => RadiusCurve?.At(t);
}

/// <summary>
/// A Gamebryo float key group: linear (1), quadratic (2: Hermite with each key's forward and backward tangents),
/// TBC (3: Kochanek–Bartels tangents from the neighbours, uniform spacing assumed) or constant (5); a constant value
/// when there are no keys. Held at the first and last key outside them.
/// </summary>
public sealed class Fo4FloatCurve
{
    private readonly double[] _time, _value, _out, _in;
    private readonly int _kind;
    private readonly double _constant;

    private Fo4FloatCurve(int kind, double[] time, double[] value, double[] outgoing, double[] incoming, double constant)
    {
        _kind = kind; _time = time; _value = value; _out = outgoing; _in = incoming; _constant = constant;
    }

    public int KeyCount => _time.Length;
    public double FirstTime => _time.Length > 0 ? _time[0] : 0;
    public double LastTime => _time.Length > 0 ? _time[^1] : 0;

    public static Fo4FloatCurve Constant(double value) => new(0, Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), value);

    public static Fo4FloatCurve Keys(int kind, IReadOnlyList<(double Time, double Value, double Forward, double Backward)> keys,
        IReadOnlyList<(double Tension, double Bias, double Continuity)>? tbc = null)
    {
        int n = keys.Count;
        double[] time = keys.Select(k => k.Time).ToArray(), value = keys.Select(k => k.Value).ToArray();
        double[] outgoing = keys.Select(k => k.Forward).ToArray(), incoming = keys.Select(k => k.Backward).ToArray();
        if (kind == 3)
        {
            for (int i = 0; i < n; i++)
            {
                var (tension, bias, continuity) = tbc != null && i < tbc.Count ? tbc[i] : (0, 0, 0);
                double prev = i > 0 ? value[i] - value[i - 1] : (n > 1 ? value[1] - value[0] : 0);
                double next = i < n - 1 ? value[i + 1] - value[i] : prev;
                if (i == 0) prev = next;
                outgoing[i] = (1 - tension) * (1 - continuity) * (1 + bias) / 2 * prev + (1 - tension) * (1 + continuity) * (1 - bias) / 2 * next;
                incoming[i] = (1 - tension) * (1 + continuity) * (1 + bias) / 2 * prev + (1 - tension) * (1 - continuity) * (1 - bias) / 2 * next;
            }
        }
        return new Fo4FloatCurve(kind, time, value, outgoing, incoming, n > 0 ? value[0] : 0);
    }

    public double At(double t)
    {
        int n = _time.Length;
        if (n == 0) return _constant;
        if (t <= _time[0]) return _value[0];
        if (t >= _time[^1]) return _value[^1];
        int i = 0;
        while (i < n - 2 && t >= _time[i + 1]) i++;
        double dt = _time[i + 1] - _time[i], s = dt > 0 ? (t - _time[i]) / dt : 1;
        switch (_kind)
        {
            case 5: return _value[i];
            case 2:
            case 3:
            {
                double s2 = s * s, s3 = s2 * s;
                return (2 * s3 - 3 * s2 + 1) * _value[i] + (s3 - 2 * s2 + s) * _out[i] + (-2 * s3 + 3 * s2) * _value[i + 1] + (s3 - s2) * _in[i + 1];
            }
            default: return _value[i] + (_value[i + 1] - _value[i]) * s;
        }
    }

    /// <summary>From an exported key group ({interpolation, keys}) or null when it has no keys.</summary>
    internal static Fo4FloatCurve? FromKeys(JsonElement group, int component = -1)
    {
        if (!group.TryGetProperty("keys", out JsonElement keys) || keys.GetArrayLength() == 0) return null;
        int kind = group.GetProperty("interpolation").GetInt32();
        double C(JsonElement v) => component < 0 ? v.GetDouble() : v[component].GetDouble();
        var list = new List<(double, double, double, double)>();
        var tbc = new List<(double, double, double)>();
        foreach (JsonElement k in keys.EnumerateArray())
        {
            list.Add((k.GetProperty("time").GetDouble(), C(k.GetProperty("value")),
                k.TryGetProperty("forward", out JsonElement f) ? C(f) : 0, k.TryGetProperty("backward", out JsonElement b) ? C(b) : 0));
            if (k.TryGetProperty("tbc", out JsonElement t)) tbc.Add((t[0].GetDouble(), t[1].GetDouble(), t[2].GetDouble()));
        }
        return Keys(kind, list, tbc.Count > 0 ? tbc : null);
    }

    /// <summary>A sequence block's float: its keys, else its constant; null when neither (FLT_MAX marks no constant).</summary>
    internal static Fo4FloatCurve? Parse(JsonElement block)
    {
        if (FromKeys(block) is { } keyed) return keyed;
        if (block.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.Number && Math.Abs(v.GetDouble()) < 1e30)
            return Constant(v.GetDouble());
        return null;
    }
}

/// <summary>Three float key groups, one per component (a NiPosData / point3 interpolator).</summary>
public sealed record Fo4Vec3Curve(Fo4FloatCurve X, Fo4FloatCurve Y, Fo4FloatCurve Z)
{
    public Vec3d At(double t) => new(X.At(t), Y.At(t), Z.At(t));

    internal static Fo4Vec3Curve? FromKeys(JsonElement group) =>
        Fo4FloatCurve.FromKeys(group, 0) is { } x ? new Fo4Vec3Curve(x, Fo4FloatCurve.FromKeys(group, 1)!, Fo4FloatCurve.FromKeys(group, 2)!) : null;

    internal static Fo4Vec3Curve? Parse(JsonElement block)
    {
        if (FromKeys(block) is { } keyed) return keyed;
        if (block.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.Array && Math.Abs(v[0].GetDouble()) < 1e30)
            return new Fo4Vec3Curve(Fo4FloatCurve.Constant(v[0].GetDouble()), Fo4FloatCurve.Constant(v[1].GetDouble()), Fo4FloatCurve.Constant(v[2].GetDouble()));
        return null;
    }
}

/// <summary>
/// A Gamebryo bool key group stepped (constant keys): before or at the first key its value (an emitter keyed on and off
/// at the same instant is on for that first update, inferred), then the last key at or before the time.
/// </summary>
public sealed class Fo4StepCurve
{
    private readonly (double Time, bool Value)[] _keys;
    private readonly bool _constant;

    private Fo4StepCurve((double, bool)[] keys, bool constant) { _keys = keys; _constant = constant; }

    public static Fo4StepCurve Always { get; } = new(Array.Empty<(double, bool)>(), true);

    public static Fo4StepCurve Keys(IReadOnlyList<(double Time, bool Value)> keys) => new(keys.ToArray(), keys.Count > 0 && keys[0].Value);

    public bool At(double t)
    {
        if (_keys.Length == 0) return _constant;
        if (t <= _keys[0].Time + 1e-6) return _keys[0].Value;
        bool v = _keys[0].Value;
        foreach (var (time, value) in _keys)
        {
            if (time > t + 1e-6) break;
            v = value;
        }
        return v;
    }

    /// <summary>How many times it has turned on (off → on, the first key counting when on) up to a time.</summary>
    public int RisingEdges(double t)
    {
        if (_keys.Length == 0) return _constant ? 1 : 0;
        int edges = 0;
        bool last = false;
        foreach (var (time, value) in _keys)
        {
            if (time > t + 1e-6) break;
            if (value && !last) edges++;
            last = value;
        }
        return edges;
    }

    /// <summary>The first key time it turns off after being on (+∞ when it never does).</summary>
    public double FirstOff()
    {
        if (_keys.Length == 0) return _constant ? double.PositiveInfinity : 0;
        foreach (var (time, value) in _keys) if (!value) return time;
        return double.PositiveInfinity;
    }

    internal static Fo4StepCurve? Parse(JsonElement block)
    {
        if (block.TryGetProperty("keys", out JsonElement keys) && keys.GetArrayLength() > 0)
        {
            int kind = block.GetProperty("interpolation").GetInt32();
            if (kind is not (1 or 5)) throw new NotSupportedException($"bool key type {kind}");
            return Keys(keys.EnumerateArray().Select(k => (k.GetProperty("time").GetDouble(), k.GetProperty("value").GetInt32() != 0)).ToList());
        }
        return block.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.Number ? new Fo4StepCurve(Array.Empty<(double, bool)>(), v.GetInt32() != 0) : null;
    }
}

/// <summary>
/// A BSEffectShaderProperty as a mesh or bolt draws it, with what the sequence keys on it (emissive multiple, the
/// emissive alpha FO4 calls "alpha transparency", U/V offset and scale, the emissive colour). Flags: shader flags 1
/// bit 4 greyscale-to-palette colour, 5 palette alpha, 6 falloff (alpha by view angle), 8 RGB falloff, 30 soft effect;
/// shader flags 2 bit 5 vertex colours. NiAlphaProperty: additive (destination ONE) or a normal blend.
/// </summary>
public sealed record Fo4EffectShader
{
    public uint Flags1 { get; init; }
    public uint Flags2 { get; init; }
    public string SourceTexture { get; init; } = "";
    public string GreyscaleTexture { get; init; } = "";
    public double[] EmissiveColor { get; init; } = { 1, 1, 1, 1 };
    public double EmissiveMultiple { get; init; } = 1;
    public double[] UvOffset { get; init; } = { 0, 0 };
    public double[] UvScale { get; init; } = { 1, 1 };
    /// <summary>Falloff: start and stop angle (as cosines), start and stop opacity.</summary>
    public double[] Falloff { get; init; } = { 1, 0, 1, 1 };
    public double SoftFalloffDepth { get; init; }
    public int AlphaFlags { get; init; }
    public IReadOnlyDictionary<string, Fo4FloatCurve> Curves { get; init; } = new Dictionary<string, Fo4FloatCurve>();
    public Fo4Vec3Curve? EmissiveColorCurve { get; init; }

    public bool GreyscaleToPaletteColor => (Flags1 & 0x10) != 0;
    public bool GreyscaleToPaletteAlpha => (Flags1 & 0x20) != 0;
    public bool UseFalloff => (Flags1 & 0x40) != 0;
    public bool RgbFalloff => (Flags1 & 0x100) != 0;
    public bool SoftEffect => (Flags1 & (1u << 30)) != 0;
    public bool VertexColors => (Flags2 & 0x20) != 0;
    public Fo4ParticleBlend Blend => ((AlphaFlags >> 5) & 0xF) == 0 ? Fo4ParticleBlend.Additive : Fo4ParticleBlend.Mix;

    public double CurveAt(string variable, double t, double rest) => Curves.TryGetValue(variable, out Fo4FloatCurve? c) ? c.At(t) : rest;

    /// <summary>Emissive colour (RGB) and alpha at a sequence time.</summary>
    public (double R, double G, double B, double A) EmissiveAt(double t)
    {
        Vec3d c = EmissiveColorCurve?.At(t) ?? new Vec3d(EmissiveColor[0], EmissiveColor[1], EmissiveColor[2]);
        return (c.X, c.Y, c.Z, CurveAt("alpha", t, EmissiveColor[3]));
    }

    internal static Fo4EffectShader Parse(JsonElement shader, JsonElement? alpha, string owner, IReadOnlyList<JsonElement> blocks)
    {
        double D(string k) => shader.GetProperty(k).GetDouble();
        var curves = new Dictionary<string, Fo4FloatCurve>(StringComparer.Ordinal);
        Fo4Vec3Curve? color = null;
        foreach (JsonElement b in blocks.Where(b => Fo4Burst.Str(b, "node") == owner))
        {
            string ctype = Fo4Burst.Str(b, "controller_type");
            if (ctype == "BSEffectShaderPropertyFloatController" && Fo4FloatCurve.Parse(b) is { } f) curves[Fo4Burst.Str(b, "variable")] = f;
            else if (ctype == "BSEffectShaderPropertyColorController") color = Fo4Vec3Curve.Parse(b);
        }
        return new Fo4EffectShader
        {
            Flags1 = shader.GetProperty("flags1").GetUInt32(),
            Flags2 = shader.GetProperty("flags2").GetUInt32(),
            SourceTexture = shader.GetProperty("source_texture").GetString() ?? "",
            GreyscaleTexture = shader.GetProperty("greyscale_texture").GetString() ?? "",
            EmissiveColor = Fo4Effect.Doubles(shader.GetProperty("emissive_color")),
            EmissiveMultiple = D("emissive_multiple"),
            UvOffset = Fo4Effect.Doubles(shader.GetProperty("uv_offset")),
            UvScale = Fo4Effect.Doubles(shader.GetProperty("uv_scale")),
            Falloff = new[] { D("falloff_start_angle"), D("falloff_stop_angle"), D("falloff_start_opacity"), D("falloff_stop_opacity") },
            SoftFalloffDepth = D("soft_falloff_depth"),
            AlphaFlags = alpha is { ValueKind: JsonValueKind.Object } a ? a.GetProperty("flags").GetInt32() : 0,
            Curves = curves,
            EmissiveColorCurve = color,
        };
    }
}

/// <summary>An effect-shaded mesh of a burst: its shape (node-local, FO4 units and axes) on its node.</summary>
public sealed record Fo4BurstMesh(int Node, string Name, IReadOnlyList<Vec3d> Points, IReadOnlyList<Vec3d> Normals,
    IReadOnlyList<(double U, double V)> Uvs, IReadOnlyList<double[]> Colors, IReadOnlyList<int> Triangles, Fo4EffectShader Shader)
{
    internal static Fo4BurstMesh Parse(JsonElement m, IReadOnlyList<JsonElement> blocks)
    {
        string name = m.GetProperty("name").GetString() ?? "";
        return new Fo4BurstMesh(m.GetProperty("node").GetInt32(), name,
            m.GetProperty("points").EnumerateArray().Select(Fo4Burst.Vec).ToList(),
            m.GetProperty("normals").EnumerateArray().Select(Fo4Burst.Vec).ToList(),
            m.GetProperty("uvs").EnumerateArray().Select(u => (u[0].GetDouble(), u[1].GetDouble())).ToList(),
            m.GetProperty("colors").EnumerateArray().Select(Fo4Effect.Doubles).ToList(),
            m.GetProperty("triangles").EnumerateArray().SelectMany(t => t.EnumerateArray().Select(i => i.GetInt32())).ToList(),
            Fo4EffectShader.Parse(m.GetProperty("shader"), m.TryGetProperty("alpha", out JsonElement a) ? a : null, name, blocks));
    }
}

/// <summary>One strand of a bolt: points along it (node-local), its width and whether it fades towards its tip.</summary>
public sealed record Fo4BoltStrand(IReadOnlyList<Vec3d> Points, double Width, bool Fade);

/// <summary>
/// A BSProceduralLightningController bolt (EMP): its node, the rest values and the sequence's keys on it (Generation,
/// Mutation, Length, Width, ArcOffset). How the bolt is built is inferred, not read from FO4's code: a main strand along
/// the node's +Y (the six EMP bolt nodes point their Y outwards) of the keyed length, its points displaced sideways by
/// midpoint subdivision (<see cref="Subdivisions"/> levels, the arc offset halving per level), and NumBranches ±
/// variation child strands of half its length and <see cref="ChildWidthMult"/> of its width from points along it. A new
/// shape at each rising Generation key; while Mutation is on it shifts every frame. Drawn until the controller's stop.
/// </summary>
public sealed record Fo4BurstLightning
{
    public required int Node { get; init; }
    public required string Name { get; init; }
    public double StopTime { get; init; }
    public int Subdivisions { get; init; }
    public int NumBranches { get; init; }
    public int NumBranchesVariation { get; init; }
    public double LengthVariation { get; init; }
    public double ChildWidthMult { get; init; } = 0.5;
    public bool FadeMainBolt { get; init; }
    public bool FadeChildBolts { get; init; }
    public required Fo4FloatCurve Length { get; init; }
    public required Fo4FloatCurve Width { get; init; }
    public required Fo4FloatCurve ArcOffset { get; init; }
    public required Fo4StepCurve Generation { get; init; }
    public required Fo4StepCurve Mutation { get; init; }
    public required Fo4EffectShader Shader { get; init; }

    /// <summary>The bolt's strands at a sequence time (none after its stop); <paramref name="frame"/> moves a mutating bolt.</summary>
    public IReadOnlyList<Fo4BoltStrand> Strands(int seed, double t, int frame = 0)
    {
        if (t > StopTime) return Array.Empty<Fo4BoltStrand>();
        int generation = Generation.RisingEdges(t);
        var shape = new Random(unchecked(seed * 7919 + generation * 104729));
        var jitter = Mutation.At(t) ? new Random(unchecked(seed * 31 + generation * 977 + frame * 13)) : null;
        double length = Math.Max(Length.At(t) + LengthVariation * (shape.NextDouble() - 0.5), 1);
        double width = Math.Max(Width.At(t), 0);
        double arc = Math.Max(ArcOffset.At(t), 0);
        var strands = new List<Fo4BoltStrand>();
        List<Vec3d> main = Subdivide(new Vec3d(0, 0, 0), new Vec3d(0, length, 0), Subdivisions, arc, shape, jitter);
        strands.Add(new Fo4BoltStrand(main, width, FadeMainBolt));
        int branches = Math.Max(0, NumBranches + shape.Next(-NumBranchesVariation, NumBranchesVariation + 1));
        for (int i = 0; i < branches && main.Count > 2; i++)
        {
            Vec3d start = main[1 + shape.Next(main.Count - 2)];
            Vec3d side = new Vec3d(shape.NextDouble() * 2 - 1, 0, shape.NextDouble() * 2 - 1).Normalized();
            Vec3d dir = (new Vec3d(0, 1, 0) + side * 0.8).Normalized();
            double childLength = length * 0.5 * (0.5 + shape.NextDouble() * 0.5);
            strands.Add(new Fo4BoltStrand(Subdivide(start, start + dir * childLength, Math.Max(Subdivisions - 1, 1), arc * 0.5, shape, jitter),
                width * ChildWidthMult, FadeChildBolts));
        }
        return strands;
    }

    private static List<Vec3d> Subdivide(Vec3d a, Vec3d b, int levels, double amplitude, Random shape, Random? jitter)
    {
        var points = new List<Vec3d> { a, b };
        for (int level = 0; level < levels; level++, amplitude *= 0.5)
        {
            var next = new List<Vec3d>(points.Count * 2);
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vec3d p = points[i], q = points[i + 1];
                Vec3d axis = (q - p).Normalized();
                Vec3d any = Math.Abs(axis.Y) < 0.9 ? new Vec3d(0, 1, 0) : new Vec3d(1, 0, 0);
                Vec3d u = Cross(axis, any).Normalized(), v = Cross(axis, u);
                double angle = shape.NextDouble() * 2 * Math.PI, size = shape.NextDouble() * amplitude;
                if (jitter != null) { angle += (jitter.NextDouble() - 0.5) * 1.2; size *= 0.75 + jitter.NextDouble() * 0.5; }
                next.Add(p);
                next.Add((p + q) * 0.5 + (u * Math.Cos(angle) + v * Math.Sin(angle)) * size);
            }
            next.Add(points[^1]);
            points = next;
        }
        return points;
    }

    private static Vec3d Cross(Vec3d a, Vec3d b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    internal static Fo4BurstLightning Parse(JsonElement b, IReadOnlyList<JsonElement> blocks, IReadOnlyDictionary<int, Fo4BurstNode> nodes)
    {
        string name = b.GetProperty("name").GetString() ?? "";
        JsonElement? Key(string id) => blocks.FirstOrDefault(x => Fo4Burst.Str(x, "node") == name && Fo4Burst.Str(x, "controller_type") == "BSProceduralLightningController"
            && Fo4Burst.Str(x, "interpolator_id") == id) is { ValueKind: JsonValueKind.Object } k ? k : null;
        Fo4FloatCurve F(string id, string rest) => (Key(id) is { } k ? Fo4FloatCurve.Parse(k) : null) ?? Fo4FloatCurve.Constant(b.GetProperty(rest).GetDouble());
        Fo4StepCurve S(string id) => (Key(id) is { } k ? Fo4StepCurve.Parse(k) : null) ?? Fo4StepCurve.Always;
        string shape = b.TryGetProperty("shape", out JsonElement sh) && sh.ValueKind == JsonValueKind.String ? sh.GetString()! : name;
        return new Fo4BurstLightning
        {
            Node = b.GetProperty("node").GetInt32(),
            Name = name,
            StopTime = b.GetProperty("stop_time").GetDouble(),
            Subdivisions = b.GetProperty("subdivisions").GetInt32(),
            NumBranches = b.GetProperty("num_branches").GetInt32(),
            NumBranchesVariation = b.GetProperty("num_branches_variation").GetInt32(),
            LengthVariation = b.GetProperty("length_variation").GetDouble(),
            ChildWidthMult = b.GetProperty("child_width_mult").GetDouble(),
            FadeMainBolt = b.GetProperty("fade_main_bolt").GetBoolean(),
            FadeChildBolts = b.GetProperty("fade_child_bolts").GetBoolean(),
            Length = F("Length", "length"),
            Width = F("Width", "width"),
            ArcOffset = F("ArcOffset", "arc_offset"),
            Generation = S("Generation"),
            Mutation = S("Mutation"),
            Shader = Fo4EffectShader.Parse(b.GetProperty("shader"), b.TryGetProperty("alpha", out JsonElement a) ? a : null, shape, blocks),
        };
    }
}
