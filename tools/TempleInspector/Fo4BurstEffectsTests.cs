using FalloutRemake.Geometry;

/// <summary>FO4 grenade bursts (presentation): the sequence-driven emission read from FO4's explosion NIFs.</summary>
internal static class Fo4BurstEffectsTests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static bool Near(double a, double b, double eps = 1e-4) => Math.Abs(a - b) <= eps;

    private const string Shader = """
        "shader": {"flags1": 3758096400, "flags2": 0, "source_texture": "textures\\Effects\\BitsBokehBitsAtlas.dds",
                   "greyscale_texture": "textures\\Effects\\Gradients\\PlasmaImpactWaveGrad.dds", "emissive_color": [1, 1, 1, 1],
                   "emissive_multiple": 4.0, "soft_falloff_depth": 0.0, "uv_offset": [0, 0], "uv_scale": [1, 1]},
        "alpha": {"flags": 4109, "threshold": 0}
        """;

    private static string Data(int max) => $$"""
        "data": {"max_particles": {{max}}, "subtexture_offsets": [], "aspect_ratio": 1.0, "aspect_flags": 0,
                 "speed_to_aspect_aspect2": 1.0, "speed_to_aspect_speed1": 0.0, "speed_to_aspect_speed2": 0.0}
        """;

    private static string Emitter(string type, string extra) => $$"""
        {"type": "{{type}}", "active": true, "speed": 100.0, "speed_variation": 0.0, "declination": 0.0, "declination_variation": 0.0,
         "planar_angle": 0.0, "planar_angle_variation": 0.0, "initial_color": [1, 1, 1, 1], "initial_radius": 10.0, "radius_variation": 0.0,
         "life_span": {{(type == "NiPSysMeshEmitter" ? "2.0" : "0.666667")}}, "life_span_variation": 0.0, {{extra}}}
        """;

    // Trimmed from what tools/Export-Fo4ExplosionFx.py writes: PArrayArcsExt (a mesh emitter on a sphere whose node grows
    // 1 → 26 by 0.333 s, birth rate 0 → 1800 → 0 over 0.2–0.267 s, max 62), EMP's PCloudFireBall (10⁶/s on for one
    // key at 0, max 32) and PArrayArcs (30/s for 1.2 s, life 0.667 s, max 17), a drag switched off at 0.4 s, the
    // shader's emissive multiple keyed, and the plasma light (colour, dimmer, radius; hidden after 2.033 s).
    private static readonly string Json = $$"""
    {"effects": {"Test": {
      "nodes": {
        "0": {"name": "Root", "type": "NiNode", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": [1, 2, 3, 6, 7, 9]},
        "1": {"name": "ArcEmit", "type": "NiNode", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": [10]},
        "10": {"name": "ArcEmit:0", "type": "BSTriShape", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 0.5, "children": []},
        "2": {"name": "FireBall-Emitter", "type": "NiNode", "translation": [0, 0, 50], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": []},
        "3": {"name": "MarkLight", "type": "NiNode", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": [4]},
        "4": {"name": "object0", "type": "NiPointLight", "translation": [0, 0, 20], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": []},
        "6": {"name": "Drag", "type": "NiNode", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": []},
        "7": {"name": "Glow", "type": "NiBillboardNode", "billboard_mode": 2, "translation": [0, 0, 30], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": [8]},
        "8": {"name": "Glow:0", "type": "BSTriShape", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 2.0, "children": []},
        "9": {"name": "Bolt", "type": "NiNode", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": [11]},
        "11": {"name": "object1", "type": "BSTriShape", "translation": [0, 0, 0], "rotation": [1,0,0,0,1,0,0,0,1], "scale": 1.0, "children": []}
      },
      "systems": [
        {"name": "Arcs", "birth_rate": null, {{Shader}}, {{Data(62)}},
         "modifiers": [{{Emitter("NiPSysMeshEmitter", """
            "emitter_meshes": [10], "initial_velocity_type": 0, "emission_type": 1, "emission_axis": [1, 0, 0],
            "meshes": [{"node": 10, "name": "ArcEmit:0", "points": [[10, 0, 0], [0, 0, 10]], "normals": [[1, 0, 0], [0, 0, 1]]}]
            """)}},
           {"type": "NiPSysDragModifier", "name": "NiPSysDragModifier(X-Axis)", "active": true, "drag_object": 6, "axis": [1, 0, 0], "percentage": 0.3}]},
        {"name": "FireBall", "birth_rate": null, {{Shader}}, {{Data(32)}},
         "modifiers": [{{Emitter("NiPSysSphereEmitter", "\"emitter_object\": 2, \"radius\": 5.0")}}]},
        {"name": "Slow", "birth_rate": 30.0, {{Shader}}, {{Data(17)}},
         "modifiers": [{{Emitter("NiPSysBoxEmitter", "\"emitter_object\": 2, \"width\": 0.0, \"height\": 0.0, \"depth\": 0.0")}}]}
      ],
      "lights": [{"name": "object0", "dimmer": 3.0, "diffuse": [0.259, 0.608, 0.0], "ambient": [0,0,0], "specular": [0,0,0], "attenuation": [0,0,0], "translation": [0,0,20]}],
      "sequence": {"name": "SpecialIdle_AreaEffect", "cycle_type": 2, "frequency": 1.0, "start_time": 0.0, "stop_time": 6.666667, "blocks": [
        {"node": "ArcEmit", "controller_type": "NiTransformController", "controller_id": null, "interpolator_id": null, "property_type": null, "kind": "transform",
         "translations": {"interpolation": 0, "keys": []}, "scales": {"interpolation": 1, "keys": [{"time": 0.0, "value": 1.0}, {"time": 0.333333, "value": 26.0}, {"time": 6.666667, "value": 26.0}]} },
        {"node": "Arcs", "controller_type": "NiPSysEmitterCtlr", "controller_id": "NiPSysMeshEmitter:0", "interpolator_id": "BirthRate", "property_type": null, "kind": "float",
         "value": -3.4028234663852886e+38, "interpolation": 1, "keys": [{"time": 0.0, "value": 0.0}, {"time": 0.2, "value": 0.0}, {"time": 0.233333, "value": 1800.0}, {"time": 0.266667, "value": 0.0}]},
        {"node": "Arcs", "controller_type": "NiPSysEmitterCtlr", "controller_id": "NiPSysMeshEmitter:0", "interpolator_id": "EmitterActive", "property_type": null, "kind": "bool",
         "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 0.2, "value": 1}, {"time": 0.266667, "value": 0}, {"time": 6.666667, "value": 0}]},
        {"node": "Arcs", "controller_type": "NiPSysModifierActiveCtlr", "controller_id": "NiPSysDragModifier(X-Axis):9", "interpolator_id": null, "property_type": null, "kind": "bool",
         "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 0.4, "value": 0}, {"time": 6.666667, "value": 0}]},
        {"node": "Arcs", "controller_type": "BSEffectShaderPropertyFloatController", "controller_id": "0", "variable": "emissive_multiple", "interpolator_id": null, "property_type": null,
         "kind": "float", "value": -3.4028234663852886e+38, "interpolation": 2,
         "keys": [{"time": 0.0, "value": 4.0, "forward": 0.0, "backward": 0.0}, {"time": 1.0, "value": 2.0, "forward": 0.0, "backward": 0.0}]},
        {"node": "FireBall", "controller_type": "NiPSysEmitterCtlr", "controller_id": "NiPSysSphereEmitter:0", "interpolator_id": "BirthRate", "property_type": null, "kind": "float", "value": 1000000.0},
        {"node": "FireBall", "controller_type": "NiPSysEmitterCtlr", "controller_id": "NiPSysSphereEmitter:0", "interpolator_id": "EmitterActive", "property_type": null, "kind": "bool",
         "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 0.0, "value": 0}, {"time": 3.333, "value": 0}]},
        {"node": "Slow", "controller_type": "NiPSysEmitterCtlr", "controller_id": "NiPSysBoxEmitter:0", "interpolator_id": "EmitterActive", "property_type": null, "kind": "bool",
         "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 1.2, "value": 0}]},
        {"node": "MarkLight", "controller_type": "NiVisController", "controller_id": null, "interpolator_id": null, "property_type": null, "kind": "bool",
         "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 2.0, "value": 1}, {"time": 2.033, "value": 0}]},
        {"node": "object0", "controller_type": "NiLightDimmerController", "controller_id": null, "interpolator_id": null, "property_type": null, "kind": "float",
         "value": -3.4028234663852886e+38, "interpolation": 2,
         "keys": [{"time": 0.0, "value": 3.0, "forward": 0.0, "backward": 0.0}, {"time": 0.8, "value": 12.9, "forward": 0.0, "backward": 0.0}, {"time": 2.0, "value": 0.0, "forward": 0.0, "backward": 0.0}]},
        {"node": "object0", "controller_type": "NiLightRadiusController", "controller_id": null, "interpolator_id": null, "property_type": null, "kind": "float",
         "value": -3.4028234663852886e+38, "interpolation": 3,
         "keys": [{"time": 0.0, "value": 500.0, "tbc": [0, 0, 0]}, {"time": 0.8, "value": 600.0, "tbc": [0, 0, 0]}, {"time": 2.0, "value": 12.0, "tbc": [0, 0, 0]}]},
        {"node": "object0", "controller_type": "NiLightColorController", "controller_id": null, "interpolator_id": null, "property_type": "Diffuse", "kind": "point3",
         "value": [-3.4028234663852886e+38, -3.4028234663852886e+38, -3.4028234663852886e+38], "interpolation": 1,
         "keys": [{"time": 0.0, "value": [0.259, 0.608, 0.0]}, {"time": 0.233333, "value": [0.6, 1.0, 0.506]}]},
        {"node": "Glow:0", "controller_type": "BSEffectShaderPropertyFloatController", "controller_id": "5", "variable": "alpha", "interpolator_id": null, "property_type": null,
         "kind": "float", "value": -3.4028234663852886e+38, "interpolation": 1, "keys": [{"time": 0.0, "value": 0.1}, {"time": 1.0, "value": 0.5}]},
        {"node": "Bolt", "controller_type": "BSProceduralLightningController", "controller_id": "ProcLightningController", "interpolator_id": "Generation", "property_type": null,
         "kind": "bool", "value": 2, "interpolation": 5, "keys": [{"time": 0.0, "value": 1}, {"time": 0.1, "value": 0}, {"time": 0.2, "value": 1}, {"time": 1.0, "value": 0}]},
        {"node": "Bolt", "controller_type": "BSProceduralLightningController", "controller_id": "ProcLightningController", "interpolator_id": "Mutation", "property_type": null,
         "kind": "bool", "value": 0},
        {"node": "Bolt", "controller_type": "BSProceduralLightningController", "controller_id": "ProcLightningController", "interpolator_id": "Length", "property_type": null,
         "kind": "float", "value": -3.4028234663852886e+38, "interpolation": 1, "keys": [{"time": 0.0, "value": 10.0}, {"time": 0.3, "value": 64.0}]},
        {"node": "Bolt", "controller_type": "BSProceduralLightningController", "controller_id": "ProcLightningController", "interpolator_id": "Width", "property_type": null,
         "kind": "float", "value": -3.4028234663852886e+38, "interpolation": 1, "keys": [{"time": 0.0, "value": 5.0}, {"time": 0.333333, "value": 1.0}]}
      ]},
      "meshes": [{"node": 8, "name": "Glow:0", "points": [[-10, -10, 0], [10, -10, 0], [10, 10, 0]], "normals": [[0, 0, 1], [0, 0, 1], [0, 0, 1]],
                  "uvs": [[0, 0], [1, 0], [1, 1]], "colors": [[1, 1, 1, 1], [1, 1, 1, 0], [1, 1, 1, 0]], "triangles": [[0, 1, 2]],
                  "shader": {"flags1": 3221225552, "flags2": 32, "source_texture": "textures\\Effects\\GlowWhite01.dds", "greyscale_texture": "",
                             "emissive_color": [0.25, 0.25, 0.25, 3.0], "emissive_multiple": 1.0, "uv_offset": [0, 0], "uv_scale": [1, 1],
                             "falloff_start_angle": 0.906, "falloff_stop_angle": 0.087, "falloff_start_opacity": 1.0, "falloff_stop_opacity": 0.0, "soft_falloff_depth": 100.0},
                  "alpha": {"flags": 4109, "threshold": 0} }],
      "lightning": [{"node": 9, "name": "Bolt", "shape": "object1", "start_time": 0.0, "stop_time": 1.8, "subdivisions": 5, "num_branches": 2,
                     "num_branches_variation": 1, "length": 10.0, "length_variation": 0.0, "width": 5.0, "child_width_mult": 0.5, "arc_offset": 0.17,
                     "fade_main_bolt": false, "fade_child_bolts": true, "animate_arc_offset": true,
                     "shader": {"flags1": 3221225488, "flags2": 16, "source_texture": "textures\\Effects\\GlowSpotLaserNoise.dds",
                                "greyscale_texture": "textures\\Effects\\Gradients\\EMPgrad_d.dds", "emissive_color": [1, 1, 1, 2.0], "emissive_multiple": 3.0,
                                "uv_offset": [0, 0], "uv_scale": [1, 1], "falloff_start_angle": 1.0, "falloff_stop_angle": 1.0, "falloff_start_opacity": 0.0,
                                "falloff_stop_opacity": 0.0, "soft_falloff_depth": 10.0},
                     "alpha": {"flags": 4109, "threshold": 0} }],
      "not_rebuilt": {"meshes": []}
    } }, "textures": {} }
    """;

    public static void Run(Action<string, Action> check)
    {
        check("FO4 burst curves: quadratic Hermite, TBC through its keys, stepped bools on at a same-instant on/off", () =>
        {
            var quad = Fo4FloatCurve.Keys(2, new[] { (0.0, 0.0, 0.0, 0.0), (1.0, 10.0, 0.0, 0.0) });
            Assert(Near(quad.At(0.5), 5) && Near(quad.At(-1), 0) && Near(quad.At(2), 10), "quadratic keys with flat tangents ease through the midpoint");
            Assert(quad.At(0.25) < 2.5, "flat tangents ease in");
            var tbc = Fo4FloatCurve.Keys(3, new[] { (0.0, 500.0, 0.0, 0.0), (0.8, 600.0, 0.0, 0.0), (2.0, 12.0, 0.0, 0.0) });
            Assert(Near(tbc.At(0.8), 600) && Near(tbc.At(2.0), 12), "TBC passes through its keys");
            var pulse = Fo4StepCurve.Keys(new[] { (0.0, true), (0.0, false), (3.333, false) });
            Assert(pulse.At(0) && !pulse.At(1.0 / 60), "on and off at the same instant: on for the first update only");
            var window = Fo4StepCurve.Keys(new[] { (0.0, true), (0.2, true), (0.266667, false) });
            Assert(window.At(0.25) && !window.At(16.0 / 60) && Near(window.FirstOff(), 0.266667), "a window ends at its off key");
        });

        check("FO4 burst emits what the NIF's max particles budget: 60 arcs in 0.2–0.267 s on a growing sphere", () =>
        {
            Fo4Burst burst = Fo4BurstLibrary.Parse(Json).Effects["Test"];
            Fo4BurstSystem arcs = burst.Systems.Single(s => s.Particles.Name == "Arcs");
            Assert(arcs.Particles.Shape == Fo4EmitterShape.Mesh && arcs.Particles.EmitterNode == 10, "mesh emitter on its shape");
            var spawns = arcs.Spawns(burst, seed: 7);
            // 60 by the integral; the keys stored to six digits (0.233333) leave the last one in the carry.
            Assert(spawns.Count is 59 or 60, $"triangle of 1800/s over 1/15 s: 60 particles, got {spawns.Count}");
            Assert(spawns.All(p => p.Time > 0.2 && p.Time < 0.2667), "only inside the active window");
            Assert(spawns.Zip(spawns.Skip(1)).All(p => p.First.Time <= p.Second.Time), "in time order");
            // ArcEmit's scale at t: 1 + 25·t/0.333; the shape's own 0.5; the points 10 units out.
            foreach (Fo4Spawn p in spawns)
            {
                double expected = 10 * 0.5 * (1 + 25 * p.Time / 0.333333);
                Assert(Near(p.Position.Length, expected, 1e-3), $"point on the grown sphere at {p.Time:0.000}: {p.Position.Length:0.00} vs {expected:0.00}");
                Assert(Near(p.Direction.Length, 1) && (Near(p.Direction.X, 1) || Near(p.Direction.Z, 1)), "along the point's normal");
                Assert(Near(p.Speed, 100) && Near(p.Life, 2) && Near(p.Radius, 10), "speed, life and size");
            }
            Assert(Near(arcs.DragUntil, 0.4), "drag switched off by its active controller");
            Assert(Near(arcs.Shader["emissive_multiple"].At(0), 4) && Near(arcs.Shader["emissive_multiple"].At(1), 2), "shader emissive keyed");
        });

        check("FO4 burst: an emitter on for one key emits its max at once; a slow one never exceeds max alive", () =>
        {
            Fo4Burst burst = Fo4BurstLibrary.Parse(Json).Effects["Test"];
            var fireball = burst.Systems.Single(s => s.Particles.Name == "FireBall").Spawns(burst, seed: 3);
            Assert(fireball.Count == 32 && fireball.All(p => p.Time < 1.0 / 60), $"10⁶/s for one update, capped at 32: {fireball.Count}");
            Assert(fireball.All(p => p.Position.Z >= 45 - 1e-9 && p.Position.Z <= 55 + 1e-9), "inside the sphere on its node (z 50 ± 5)");
            var slow = burst.Systems.Single(s => s.Particles.Name == "Slow").Spawns(burst, seed: 3);
            for (double t = 0; t < 2; t += 0.01)
                Assert(slow.Count(p => p.Time <= t && p.Time + p.Life > t) <= 17, $"at most 17 alive at {t:0.00}");
            Assert(slow.Count > 17 && slow.All(p => p.Time < 1.2), $"keeps emitting as old ones die, only while on: {slow.Count}");
            Assert(burst.Systems.Single(s => s.Particles.Name == "Slow").Spawns(burst, seed: 3).Select(p => p.Time).SequenceEqual(slow.Select(p => p.Time)),
                "deterministic for a seed");
        });

        check("FO4 burst meshes: effect shader with its keyed alpha; a billboard node takes the facing it is given", () =>
        {
            Fo4Burst burst = Fo4BurstLibrary.Parse(Json).Effects["Test"];
            Fo4BurstMesh glow = burst.Meshes.Single();
            Assert(glow.Name == "Glow:0" && glow.Triangles.SequenceEqual(new[] { 0, 1, 2 }) && glow.Colors[1][3] == 0, "shape, triangles and vertex colours");
            Fo4EffectShader sh = glow.Shader;
            Assert(sh.Blend == Fo4ParticleBlend.Additive && sh.VertexColors && sh.UseFalloff && sh.GreyscaleToPaletteColor && !sh.GreyscaleToPaletteAlpha, "flags 0xC0000050: palette colour, falloff; additive");
            Assert(Near(sh.EmissiveAt(0).A, 0.1) && Near(sh.EmissiveAt(0.5).A, 0.3) && Near(sh.EmissiveAt(0).R, 0.25), "alpha transparency keys the emissive alpha");
            double[] facing = { 0, 0, 1, 1, 0, 0, 0, 1, 0 };
            var (rotation, position, scale) = burst.World(glow.Node, 0, (node, at) => node.BillboardMode == 2 ? facing : Fo4Effect.Identity);
            Assert(rotation.SequenceEqual(facing) && Near(position.Z, 30) && Near(scale, 2), "billboard rotation, its position and the shape's scale");
            Assert(burst.World(glow.Node, 0).Rotation.SequenceEqual(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }), "without a facing: its own rotation");
        });

        check("FO4 burst lightning: keyed length and width, branches, a new shape per Generation key, gone after its stop", () =>
        {
            Fo4Burst burst = Fo4BurstLibrary.Parse(Json).Effects["Test"];
            Fo4BurstLightning bolt = burst.Bolts.Single();
            Assert(bolt.Shader.GreyscaleToPaletteColor && Near(bolt.Shader.EmissiveMultiple, 3), "the bolt shape's shader");
            var a = bolt.Strands(seed: 5, t: 0.05);
            Assert(a.Count is >= 2 and <= 4, $"main strand and 2 ± 1 branches: {a.Count}");
            Assert(a[0].Points.Count == 33 && !a[0].Fade && a.Skip(1).All(s => s.Fade && Near(s.Width, a[0].Width * 0.5)), "5 subdivisions; branches fade at half width");
            Assert(Near(a[0].Points[^1].Y, 10 + 54 * 0.05 / 0.3, 1e-6) && Near(a[0].Width, 5 - 4 * 0.05 / 0.333333, 1e-4), "keyed length and width");
            var same = bolt.Strands(seed: 5, t: 0.05, frame: 9);
            Assert(same[0].Points.SequenceEqual(a[0].Points), "no mutation: the same shape every frame");
            var regenerated = bolt.Strands(seed: 5, t: 0.25);
            Assert(!regenerated[0].Points.Skip(1).Take(5).SequenceEqual(a[0].Points.Skip(1).Take(5)), "a new shape after the next Generation key");
            Assert(bolt.Strands(seed: 5, t: 1.9).Count == 0, "gone after the controller's stop");
        });

        check("FO4 burst light: colour, dimmer and radius keyed; hidden with its marker node", () =>
        {
            Fo4Burst burst = Fo4BurstLibrary.Parse(Json).Effects["Test"];
            Fo4BurstLight light = burst.Light ?? throw new Exception("light");
            Assert(Near(light.DimmerAt(0), 3) && Near(light.DimmerAt(0.8), 12.9) && Near(light.DimmerAt(3), 0), "dimmer keys");
            Assert(Near(light.RadiusAt(0.8) ?? 0, 600), "radius keys");
            Assert(Near(light.ColorAt(0.233333).Y, 1.0) && Near(light.ColorAt(5).X, 0.6), "colour keys, held after the last");
            Assert(burst.Visible(light.Node, 1.5) && !burst.Visible(light.Node, 2.1), "visible until its marker node hides");
            Assert(Near(burst.World(light.Node, 0).Position.Z, 20), "at its node");
        });
    }
}
