using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _fo4FireTest;

    /// <summary>
    /// FO4 scenery fire in Klamath Downtown: the woodfire is FO4's CampFireMed01_Off; its fire is FXFireMed01's
    /// MPSFireMed01 (flame and sparks) under a thin chimney puff, each particle system sized from its NIF (pool = birth rate × longest life) and
    /// drawn with its own atlas and palette; the light follows FireFlickerLight01. With --capture, three moments of the
    /// fire and a close view.
    /// </summary>
    private async Task CheckFo4SceneryFire()
    {
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        if (_campaign?.CurrentMap != PrologueWorldMap.Downtown) throw new InvalidDataException($"FO4 fire: started on map {_campaign?.CurrentMap}, not Klamath Downtown.");
        Fo4ParticleLibrary library = Fo4Fire() ?? throw new InvalidDataException("FO4 fire: Assets/Effects/Fo4Fire/fo4_fire_fx.json did not load.");
        if (_fo4Flicker == null || _fo4Flicker.DimmerKeys.Count < 10) throw new InvalidDataException("FO4 fire: FireFlickerLight01's dimmer curve is missing.");

        Node3D[] fires = FindChildren("Fo4Fire_Campfire_*", "Node3D", true, false).OfType<Node3D>().ToArray();
        if (fires.Length == 0) throw new InvalidDataException("FO4 fire: no campfire fire in Klamath Downtown.");
        string[] expected = Fo4FireFor(TempleFireKind.Campfire)
            .SelectMany(part => library.Effects[part.Effect].Systems.Where(s => part.System == null || s.Name == part.System).Select(s => $"{part.Effect}_{s.Name}")).ToArray();
        foreach (Node3D fire in fires)
        {
            GpuParticles3D[] systems = fire.GetChildren().OfType<GpuParticles3D>().ToArray();
            if (!systems.Select(p => p.Name.ToString()).OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)))
                throw new InvalidDataException($"FO4 fire: {fire.Name} has [{string.Join(", ", systems.Select(p => p.Name))}], expected [{string.Join(", ", expected)}].");
            foreach (GpuParticles3D p in systems)
            {
                string[] parts = p.Name.ToString().Split('_', 2);
                Fo4ParticleSystem s = library.Effects[parts[0]].Systems.Single(x => x.Name == parts[1]);
                if (p.Amount != s.PoolSize || Math.Abs(p.Lifetime - s.PoolCycle) > 1e-6 || p.LocalCoords)
                    throw new InvalidDataException($"FO4 fire: {p.Name} pool {p.Amount}/{p.Lifetime:0.###}s, the NIF {s.PoolSize}/{s.PoolCycle:0.###}s.");
                var draw = (ShaderMaterial)((QuadMesh)p.DrawPass1).Material;
                if (draw.GetShaderParameter("base_tex").AsGodotObject() is not Texture2D baseTex || draw.GetShaderParameter("palette_tex").AsGodotObject() is not Texture2D)
                    throw new InvalidDataException($"FO4 fire: {p.Name} is missing {s.SourceTexture} or {s.GreyscaleTexture}.");
                (int cols, int rows) = s.AtlasGrid ?? (1, 1);
                if ((int)draw.GetShaderParameter("cols") != cols || (int)draw.GetShaderParameter("rows") != rows)
                    throw new InvalidDataException($"FO4 fire: {p.Name} atlas {draw.GetShaderParameter("cols")}x{draw.GetShaderParameter("rows")}, the NIF {cols}x{rows}.");
                if (s.HasSubTex && baseTex.GetWidth() / cols != baseTex.GetHeight() / rows)
                    throw new InvalidDataException($"FO4 fire: {p.Name} atlas cells are not square ({baseTex.GetWidth()}x{baseTex.GetHeight()} in {cols}x{rows}).");
            }
        }
        // The woodfire is FO4's own campfire model.
        if (!FindChildren("*", "MultiMeshInstance3D", true, false).OfType<MultiMeshInstance3D>().Any(m => m.Name.ToString().Contains("CampFireMed01_Off", StringComparison.Ordinal))
            && !FindChildren("*CampFireMed01*", "Node3D", true, false).Any())
            throw new InvalidDataException("FO4 fire: the woodfire is not drawn with CampFireMed01_Off.");

        // The campfire's light flickers along the FO4 curve.
        TempleFlickerLight flame = _templeFlickerLights.FirstOrDefault(l => l.Kind == TempleFireKind.Campfire && IsInstanceValid(l.Light))
            ?? throw new InvalidDataException("FO4 fire: the campfire light is not flickering.");
        float energyA = flame.Light.LightEnergy;
        await Frames(9);
        float energyB = flame.Light.LightEnergy;
        if (Math.Abs(energyA - energyB) < 1e-5) throw new InvalidDataException($"FO4 fire: the campfire light holds at {energyA}.");

        if (_capture != null)
        {
            Node3D fire = fires.OrderBy(f => f.GlobalPosition.DistanceTo(Point(FalloutGrid.HexCenter(22958) - _layout!.Origin, 0f))).First();
            _hud.Filters["roof"] = false;
            ApplyFilters();
            _walkerNode.Position = fire.GlobalPosition + new Vector3(2.4f, -fire.GlobalPosition.Y, 1.6f);
            _occlusionDirty = true;
            UpdateWallOcclusion();
            _camera.Size = 6.5f;
            _focus = new Vector3(fire.GlobalPosition.X, 0f, fire.GlobalPosition.Z);
            UpdateCamera();
            await Frames(45);
            foreach (string moment in new[] { "a", "b", "c" })
            {
                await Capture(Path.ChangeExtension(_capture, $"fo4-fire-{moment}.png"));
                await Frames(11);
            }
            _camera.Size = 3.2f;
            UpdateCamera();
            await Frames(20);
            await Capture(Path.ChangeExtension(_capture, "fo4-fire-close.png"));
            _hud.Filters["roof"] = true;
            ApplyFilters();
        }
        GD.Print($"FO4_FIRE_OK: {fires.Length} Klamath campfire(s) burn FO4's {string.Join(" + ", Fo4FireFor(TempleFireKind.Campfire).Select(p => p.System == null ? p.Effect : $"{p.Effect}/{p.System} ×{p.Scale}"))} "
            + $"({string.Join(", ", expected)}) on CampFireMed01_Off, the light following FireFlickerLight01 ({energyA:0.###} → {energyB:0.###}).");
    }
}
