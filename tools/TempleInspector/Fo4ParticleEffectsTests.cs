using FalloutRemake.Geometry;

/// <summary>FO4 fire (presentation): the particle and flicker data read from FO4's NIFs, as the Godot fire rebuilds it.</summary>
internal static class Fo4ParticleEffectsTests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static bool Near(double a, double b, double eps = 1e-4) => Math.Abs(a - b) <= eps;

    // A trimmed copy of what tools/Export-Fo4FireFx.py writes for MPSFireMed01's flame: a cylinder emitter on a node,
    // gravity on a node turned 180° about Z, drag on X/Y/Z, the colour, scale and sub-texture modifiers, a 4×2 atlas.
    private const string Json = """
    {"effects": {
      "Fire": {
        "systems": [{
          "name": "pFire", "birth_rate": 12.0,
          "shader": {"flags1": 3758096432, "flags2": 1073741856, "source_texture": "textures\\effects\\FireTorchFlameAnim.dds",
                     "greyscale_texture": "textures\\effects\\gradients\\FireFlameBasic01Grad.dds", "emissive_color": [0.62, 0.62, 0.62, 1.0],
                     "emissive_multiple": 1.25, "soft_falloff_depth": 32.0, "uv_offset": [0, 0], "uv_scale": [1, 1]},
          "alpha": {"flags": 4109, "threshold": 20},
          "data": {"max_particles": 224, "subtexture_offsets": [[0, 0.25, 0, 0.5], [0.25, 0.25, 0, 0.5], [0.5, 0.25, 0, 0.5], [0.75, 0.25, 0, 0.5],
                                                                [0, 0.25, 0.5, 0.5], [0.25, 0.25, 0.5, 0.5], [0.5, 0.25, 0.5, 0.5], [0.75, 0.25, 0.5, 0.5]],
                   "aspect_ratio": 1.1, "aspect_flags": 257, "speed_to_aspect_aspect2": 0.5, "speed_to_aspect_speed1": 0.3, "speed_to_aspect_speed2": 34.5},
          "modifiers": [
            {"type": "NiPSysCylinderEmitter", "active": true, "speed": 60.0, "speed_variation": 39.6, "declination": 0.0, "declination_variation": 0.565,
             "planar_angle": 0.0, "planar_angle_variation": 1.13, "initial_color": [1, 1, 1, 1], "initial_radius": 28.0, "radius_variation": 5.6,
             "life_span": 1.1, "life_span_variation": 0.333333, "emitter_object": 38, "radius": 32.0, "height": 5.0},
            {"type": "BSPSysSimpleColorModifier", "active": true, "fade_in_percent": 0.25, "fade_out_percent": 0.26, "color1_end_percent": 0.0,
             "color1_start_percent": 0.3, "color2_end_percent": 0.31, "color2_start_percent": 0.9,
             "colors": [[0.145, 0.145, 0.145, 0.0], [1.0, 1.0, 1.0, 1.0], [0.0, 0.0, 0.0, 0.0]]},
            {"type": "BSPSysSubTexModifier", "active": true, "start_frame": 0.0, "start_frame_fudge": 8.0, "end_frame": 7.0, "loop_start_frame": 0.0,
             "loop_start_frame_fudge": 0.0, "frame_count": 43.0, "frame_count_fudge": 5.0},
            {"type": "BSPSysScaleModifier", "active": true, "scales": [0.4, 1.0, 0.85]},
            {"type": "NiPSysDragModifier", "active": true, "drag_object": 4, "axis": [1, 0, 0], "percentage": 0.008},
            {"type": "NiPSysDragModifier", "active": true, "drag_object": 4, "axis": [0, 1, 0], "percentage": 0.008},
            {"type": "NiPSysDragModifier", "active": true, "drag_object": 4, "axis": [0, 0, 1], "percentage": 0.04},
            {"type": "NiPSysGravityModifier", "active": true, "gravity_object": 3, "axis": [0, 0, 1], "decay": 0, "strength": 90.0, "force_type": 0,
             "turbulence": 0, "turbulence_scale": 1, "world_aligned": false},
            {"type": "NiPSysGravityModifier", "active": true, "gravity_object": 5, "axis": [0, 0, 1], "decay": 0, "strength": 10.0, "force_type": 0,
             "turbulence": 0, "turbulence_scale": 1, "world_aligned": false}
          ]}],
        "lights": [{"dimmer": 2.5, "dimmer_curve": {"controller": {"start_time": 0.0, "stop_time": 2.0},
                    "keys": [{"time": 0.0, "value": 2.0, "forward": 0, "backward": 0}, {"time": 1.0, "value": 4.0, "forward": 0, "backward": 0},
                             {"time": 2.0, "value": 2.0, "forward": 0, "backward": 0}]}}],
        "node_motion": [{"controller": {"start_time": 0.0, "stop_time": 1.0},
                         "translations": {"keys": [{"time": 0.0, "value": [0, 0, 0]}, {"time": 1.0, "value": [2, 0, -4]}]}}],
        "nodes": {"1": {"rotation": [1, 0, 0, 0, 1, 0, 0, 0, 1], "translation": [10, 0, 0], "children": [3, 4, 5, 38]},
                  "3": {"rotation": [-1, 0, 0, 0, -1, 0, 0, 0, 1], "children": []},
                  "4": {"rotation": [1, 0, 0, 0, 1, 0, 0, 0, 1], "children": []},
                  "5": {"rotation": [1, 0, 0, 0, 0, -1, 0, 1, 0], "children": []},
                  "38": {"rotation": [1, 0, 0, 0, 1, 0, 0, 0, 1], "translation": [0, 0, -25.5], "children": []}}
      }},
     "textures": {"textures\\effects\\FireTorchFlameAnim.dds": {"file": "FireTorchFlameAnim.dds"}}}
    """;

    public static void Run(Action<string, Action> check)
    {
        check("FO4 fire particles keep the NIF's emitter, gravity, drag, pool and blend", () =>
        {
            var library = Fo4ParticleLibrary.Parse(Json);
            Fo4ParticleSystem fire = library.Effects["Fire"].Systems.Single();
            Assert(fire.Shape == Fo4EmitterShape.Cylinder && fire.EmitterSize.SequenceEqual(new[] { 32.0, 5.0 }), "cylinder emitter radius 32, height 5");
            Assert(fire.EmitterOffset == new Vec3d(10, 0, -25.5), $"emitter at {fire.EmitterOffset} (its node under its parent)");
            // 12/s living up to 1.1 + 0.333/2 s: a pool of 16 cycling every 16/12 s keeps exactly 12 births a second.
            Assert(Near(fire.MaxLife, 1.2666665) && fire.PoolSize == 16 && Near(fire.PoolCycle, 16 / 12.0), $"pool {fire.PoolSize} over {fire.PoolCycle}s");
            // The 180° turn about Z leaves +Z; the 90° turn about X sends the second pull to −Y (FO4 axes).
            Vec3d g = fire.GravityAcceleration;
            Assert(Near(g.X, 0) && Near(g.Y, -10) && Near(g.Z, 90), $"gravity {g}");
            Vec3d drag = fire.DragRate;
            Assert(Near(drag.X, -Math.Log(0.992) * 60) && Near(drag.Z, -Math.Log(0.96) * 60), $"drag {drag}");
            Assert(fire.Blend == Fo4ParticleBlend.Additive && fire.GreyscaleToPaletteColor && fire.GreyscaleToPaletteAlpha && fire.SoftEffect, "additive, palette colour/alpha, soft");
            Assert(fire.VelocityOriented && fire.SpeedToAspect, "velocity orientation and speed to aspect");
            Assert((fire with { AlphaFlags = 0x10ED }).Blend == Fo4ParticleBlend.Mix, "SRC_ALPHA, INV_SRC_ALPHA mixes");
            Assert(library.TextureFile("Textures\\Effects\\FIRETORCHFLAMEANIM.dds") == "FireTorchFlameAnim.dds", "texture lookup ignores case");
        });

        check("FO4 fire particles age through the colour, fade, scale, atlas and aspect of their modifiers", () =>
        {
            Fo4ParticleSystem fire = Fo4ParticleLibrary.Parse(Json).Effects["Fire"].Systems.Single();
            var born = fire.ColorAt(0);
            Assert(Near(born.R, 0.145) && Near(born.A, 0), $"born {born}");
            var hot = fire.ColorAt(0.305);
            Assert(Near(hot.R, 1) && Near(hot.A, (1 - 0.305) / 0.74), $"at 30.5% {hot}");
            var cooling = fire.ColorAt(0.605);
            // Halfway from Colors[1] to Colors[2] in colour; the alpha is the fade out alone (Colors[2]'s alpha 0 ignored).
            Assert(Near(cooling.R, 0.5) && Near(cooling.A, (1 - 0.605) / 0.74), $"at 60.5% {cooling}");
            Assert(Near(fire.ColorAt(0.125).A, 0.5), "half faded in at 12.5%");
            Assert(Near(fire.ScaleAt(0), 0.4) && Near(fire.ScaleAt(0.25), 0.7) && Near(fire.ScaleAt(1), 0.85), "scale curve");
            Assert(fire.AtlasGrid == (4, 2), $"atlas {fire.AtlasGrid}");
            var shuffled = fire with { Subtextures = fire.Subtextures.Reverse().ToList() };
            Assert(shuffled.AtlasGrid == null, "a shuffled atlas is no grid");
            Assert(Near(fire.AspectAt(0), 1.1) && Near(fire.AspectAt(17.4), 0.8) && Near(fire.AspectAt(100), 0.5), "speed to aspect");
        });

        check("FO4 gore sets are FO4 models and FO4 blood decals, found by the names the Klamath catalog gives", () =>
        {
            var sets = Fo4GoreCatalog.All.ToList();
            Assert(sets.Select(g => g.Name).Distinct().Count() == sets.Count, "set names are unique");
            foreach (Fo4GoreSet set in sets)
            {
                Assert(Fo4GoreCatalog.ByName(set.Name) == set, $"{set.Name} is found by name");
                Assert(set.Parts.Count > 0 && set.Parts.All(p => p.Asset.StartsWith(Fo4GoreCatalog.GoreDir, StringComparison.Ordinal) && p.Asset.EndsWith(".glb", StringComparison.Ordinal)),
                    $"{set.Name}: FO4 models under {Fo4GoreCatalog.GoreDir}");
                Assert(set.Blood.Count > 0 && set.Blood.All(b => Fo4GoreCatalog.BloodTextures.Contains(b.Texture) && b.Width > 0), $"{set.Name}: FO4 blood decals");
            }
            // Corpses that keep their own bodies get generous layered blood only; every variant picks existing FO4 textures.
            for (int v = -3; v < 40; v++)
            {
                Fo4GoreSet blood = Fo4GoreCatalog.BloodOnly(v, 1.4);
                Assert(blood.Parts.Count == 0 && blood.Blood.Count >= 2 && blood.Blood.All(b => Fo4GoreCatalog.BloodTextures.Contains(b.Texture)), $"blood-only variant {v}");
            }
            Assert(KlamathSceneryCatalog.TryResolveProp("bone05.frm", 1)?.GoreSet == Fo4GoreCatalog.BoneHeap.Name, "bone05 uses DeadBrahmin01 BoneHeap set");
            Assert(KlamathSceneryCatalog.TryResolveProp("dedbrom2.frm", 1)?.GoreSet == Fo4GoreCatalog.BrahminTornParts.Name, "dedbrom2 uses modular BrahminTornParts set");
            Assert(KlamathSceneryCatalog.TryResolveProp("dedbrom4.frm", 1)?.GoreSet == Fo4GoreCatalog.BrahminLegOnly.Name, "dedbrom4 uses BrahminLegOnly set");
            Assert(KlamathSceneryCatalog.TryResolveProp("dedbrom5.frm", 1)?.GoreSet == Fo4GoreCatalog.BrahminHeadOnlyAlt.Name, "dedbrom5 uses BrahminHeadOnlyAlt set");
            Assert(KlamathSceneryCatalog.TryResolveProp("dedbrom6.frm", 1)?.GoreSet == Fo4GoreCatalog.BrahminHeadOnly.Name, "dedbrom6 uses BrahminHeadOnly set");
            Assert(KlamathSceneryCatalog.TryResolveProp("blood09.frm", 1)?.GoreSet == Fo4GoreCatalog.BloodWithBones.Name, "blood09 uses BloodWithBones set");
            var arbones = KlamathSceneryCatalog.TryResolveProp("arbones.frm", 14703);
            Assert(arbones != null && arbones.AssetPath.EndsWith("SkeletonBareBody01.glb", StringComparison.Ordinal) && arbones.LayFlatOnBack,
                $"arbones must use complete Temple skeleton SkeletonBareBody01.glb laid flat on back, got {arbones?.AssetPath}");
        });

        check("FO4 axes and the flicker light's curve and shake", () =>
        {
            Vec3d up = Fo4Axes.ToGodot(new Vec3d(0, 0, 1)), forward = Fo4Axes.ToGodot(new Vec3d(0, 1, 0));
            Assert(up == new Vec3d(0, 1, 0) && forward == new Vec3d(0, 0, -1), "Z up → Y up, Y forward → −Z");
            // 90° about FO4's Z (up) is 90° about Godot's Y: FO4 X → FO4 Y, i.e. Godot X → Godot −Z.
            double[] turn = Fo4Axes.RotationToGodot(new double[] { 0, -1, 0, 1, 0, 0, 0, 0, 1 });
            Vec3d x = Fo4Axes.Apply(turn, new Vec3d(1, 0, 0));
            Assert(Near(x.X, 0) && Near(x.Y, 0) && Near(x.Z, -1), $"turned X {x}");
            Fo4FlickerLight light = Fo4ParticleLibrary.Parse(Json).Effects["Fire"].Lights.Single();
            Assert(Near(light.DimmerAt(0), 2) && Near(light.DimmerAt(1), 4) && Near(light.DimmerAt(0.5), 3) && Near(light.DimmerAt(2.5), 3), "Hermite keys, looping");
            Assert(Near(light.MeanDimmer, 3, 1e-2), $"mean {light.MeanDimmer}");
            Vec3d shake = light.OffsetAt(0.25);
            Assert(Near(shake.X, 0.5) && Near(shake.Z, -1), $"shake {shake}");
        });
    }
}
